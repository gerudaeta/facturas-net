using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Facturas.Net.Cli;

/// <summary>
/// El ticket de WSAA en disco, para que <c>check</c> e <c>issue</c> lo reusen las 12 horas que vive en lugar de volver a iniciar sesión,
/// cosa que ARCA rechaza unos minutos después del login anterior (2 en producción, 10 en homologación).
/// Nunca queda en claro: se sella con AES-256-GCM con una clave derivada (HKDF) de la clave privada que el cliente ya tiene. Quien tiene ese PEM
/// puede iniciar sesión por su cuenta, así que sellar con él no agrega exposición ni pide un segundo secreto.
/// El directorio se crea 0700 y los archivos 0600 en Unix. No se guarda nada más.
/// </summary>
internal sealed class SealedTokenCache : ITokenCache
{
    /// <summary>Subdirectorio de <see cref="CliIo.CacheDir"/> donde vive la caché.</summary>
    public const string DirectoryName = "facturas-cli";

    private const string HkdfSalt = "facturas:wsaa:v2";
    private const int RecordVersion = 2;
    private const int NonceSize = 12;
    private const int TagSize = 16;
    private const int KeySize = 32;
    private const string VersionField = "v";
    private const string NonceField = "iv";
    private const string DataField = "data";
    private const string TagField = "tag";
    private const string TokenField = "token";
    private const string SignField = "sign";
    private const string ExpiresField = "expiresAt";
    private const UnixFileMode DirectoryMode = UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute;
    private const UnixFileMode FileUnixMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;

    /// <summary>Igual margen que <see cref="WsaaClient"/>: un ticket que está por vencer no cuenta como reusado.</summary>
    private static readonly TimeSpan _margin = TimeSpan.FromSeconds(60);

    private readonly string _directory;
    private readonly byte[] _secret;
    private readonly TimeProvider _time;
    private bool _reused;

    /// <summary>Crea la caché en <c>&lt;baseDirectory&gt;/facturas-cli</c>; el directorio aparece recién al guardar.</summary>
    /// <param name="baseDirectory">Directorio base (<see cref="CliIo.CacheDir"/>).</param>
    /// <param name="privateKeyPem">Clave privada de la que sale la clave de sellado.</param>
    /// <param name="time">Reloj, para no devolver un ticket vencido.</param>
    public SealedTokenCache(string baseDirectory, string privateKeyPem, TimeProvider time)
    {
        _directory = Path.Combine(baseDirectory, DirectoryName);
        _secret = Encoding.UTF8.GetBytes(privateKeyPem);
        _time = time;
    }

    /// <summary>True si algún <see cref="GetAsync"/> devolvió un ticket guardado en lugar de que hiciera falta un login.</summary>
    public bool WasReused => _reused;

    /// <inheritdoc />
    public async ValueTask<WsaaTicket?> GetAsync(string key, CancellationToken cancellationToken)
    {
        string json;
        try
        {
            json = await File.ReadAllTextAsync(PathOf(key), cancellationToken).ConfigureAwait(false);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return null;
        }

        var ticket = Open(json, key);
        if (ticket is null || ticket.ExpiresAt - _time.GetUtcNow() <= _margin)
        {
            return null;
        }

        _reused = true;
        return ticket;
    }

    /// <inheritdoc />
    public async ValueTask SetAsync(string key, WsaaTicket ticket, CancellationToken cancellationToken)
    {
        CreateDirectory();
        var path = PathOf(key);
        var temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            var options = new FileStreamOptions { Mode = System.IO.FileMode.CreateNew, Access = FileAccess.Write };
            if (!OperatingSystem.IsWindows())
            {
                options.UnixCreateMode = FileUnixMode;
            }

            var stream = new FileStream(temporary, options);
            await using (stream.ConfigureAwait(false))
            {
                await stream.WriteAsync(Encoding.UTF8.GetBytes(Seal(ticket, key)), cancellationToken).ConfigureAwait(false);
            }

            File.Move(temporary, path, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private string PathOf(string key) =>
        Path.Combine(_directory, Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key))));

    private void CreateDirectory()
    {
        if (Directory.Exists(_directory))
        {
            return;
        }

        if (OperatingSystem.IsWindows())
        {
            Directory.CreateDirectory(_directory);
        }
        else
        {
            Directory.CreateDirectory(_directory, DirectoryMode);
        }
    }

    /// <summary>Una clave por clave de sesión: un ticket sellado para un certificado no abre para ningún otro.</summary>
    private byte[] CipherKey(string key) =>
        HKDF.DeriveKey(HashAlgorithmName.SHA256, _secret, KeySize, Encoding.UTF8.GetBytes(HkdfSalt), Encoding.UTF8.GetBytes(key));

    private string Seal(WsaaTicket ticket, string key)
    {
        var plaintext = Encoding.UTF8.GetBytes(new JsonObject
        {
            [TokenField] = ticket.Token,
            [SignField] = ticket.Sign,
            [ExpiresField] = ticket.ExpiresAt.ToString("O", System.Globalization.CultureInfo.InvariantCulture),
        }.ToJsonString());
        var nonce = RandomNumberGenerator.GetBytes(NonceSize);
        var data = new byte[plaintext.Length];
        var tag = new byte[TagSize];
        using var aes = new AesGcm(CipherKey(key), TagSize);
        aes.Encrypt(nonce, plaintext, data, tag);
        return (new JsonObject
        {
            [VersionField] = RecordVersion,
            [NonceField] = Base64Url.EncodeToString(nonce),
            [DataField] = Base64Url.EncodeToString(data),
            [TagField] = Base64Url.EncodeToString(tag),
        }).ToJsonString();
    }

    /// <summary>Cualquier cosa que no abra limpia es un fallo de caché, nunca una excepción.</summary>
    private WsaaTicket? Open(string json, string key)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject record || record[VersionField]?.GetValue<int>() != RecordVersion)
            {
                return null;
            }

            if (record[NonceField]?.GetValue<string>() is not { } nonceText
                || record[DataField]?.GetValue<string>() is not { } dataText
                || record[TagField]?.GetValue<string>() is not { } tagText)
            {
                return null;
            }

            var data = Base64Url.DecodeFromChars(dataText);
            var plaintext = new byte[data.Length];
            using var aes = new AesGcm(CipherKey(key), TagSize);
            aes.Decrypt(Base64Url.DecodeFromChars(nonceText), data, Base64Url.DecodeFromChars(tagText), plaintext);

            var ticket = JsonNode.Parse(plaintext);
            return ticket?[TokenField]?.GetValue<string>() is { } token
                && ticket[SignField]?.GetValue<string>() is { } sign
                && ticket[ExpiresField]?.GetValue<string>() is { } expires
                    ? new WsaaTicket(token, sign, DateTimeOffset.Parse(expires, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind))
                    : null;
        }
        catch (Exception error) when (error is JsonException or FormatException or CryptographicException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }
}
