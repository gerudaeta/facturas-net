using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using System.Xml.Linq;
using Facturas.Net.Internal;
using Microsoft.Extensions.Logging;

namespace Facturas.Net;

/// <summary>Obtiene y cachea los tickets de acceso (token + sign) de WSAA para los servicios de ARCA.</summary>
public sealed partial class WsaaClient
{
    private const string LoginCmsOperation = "loginCms";
    private const string InputName = "in0";
    private const string AlreadyAuthenticatedFaultCode = "ns1:coe.alreadyAuthenticated";
    private const string AnotherProcessMessage =
        "WSAA login failed because another process likely owns a valid TA. Configure a durable ITokenCache for multi-process or serverless deployments.";
    private const string TestEnvironmentName = "test";
    private const string ProductionEnvironmentName = "production";
    private static readonly TimeSpan _refreshMargin = TimeSpan.FromSeconds(60);

    private readonly ArcaOptions _options;
    private readonly ITokenCache _cache;
    private readonly TimeProvider _timeProvider;
    private readonly ILogger _logger;
    private readonly SoapTransport _transport;
    private readonly Uri _url;
    private readonly string _keyPrefix;
    private readonly string _certificateFingerprint;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, Task<WsaaTicket>> _ordinaryInFlight = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Task<WsaaTicket>> _forcedInFlight = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WsaaTicket> _local = new(StringComparer.Ordinal);

    /// <summary>Crea el cliente. Valida <paramref name="options"/> (y recorta sus espacios).</summary>
    /// <param name="httpClientFactory">Fábrica de clientes HTTP con la que se llama a WSAA.</param>
    /// <param name="options">Configuración de ARCA.</param>
    /// <param name="cache">Caché de tickets; use <see cref="InMemoryTokenCache"/> si no necesita persistencia.</param>
    /// <param name="timeProvider">Fuente de tiempo.</param>
    /// <param name="logger">Logger.</param>
    /// <exception cref="ArcaConfigurationException">Si la configuración es inválida.</exception>
    public WsaaClient(IHttpClientFactory httpClientFactory, ArcaOptions options, ITokenCache cache, TimeProvider timeProvider, ILogger<WsaaClient> logger)
    {
        ArgumentNullException.ThrowIfNull(httpClientFactory);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();
        _options = options;
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _transport = new SoapTransport(httpClientFactory, options.Timeout, logger);
        var environment = options.Environment!.Value;
        _url = ArcaEndpoints.GetUrl(ArcaService.Wsaa, environment);
        _keyPrefix = environment == ArcaEnvironment.Production ? ProductionEnvironmentName : TestEnvironmentName;
        _certificateFingerprint = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(options.CertificatePem)));
    }

    /// <summary>
    /// Devuelve un ticket vigente para el servicio: del caché si todavía le quedan más de 60 segundos, o uno nuevo.
    /// Los logins en curso para la misma clave se comparten entre los llamadores.
    /// </summary>
    /// <param name="service">Servicio de ARCA para el que se pide el ticket (no puede ser <see cref="ArcaService.Wsaa"/>).</param>
    /// <param name="forceRefresh">Si es <see langword="true"/>, ignora el caché y pide un ticket nuevo.</param>
    /// <param name="cancellationToken">Cancela solo la espera de este llamador; el login compartido sigue su curso.</param>
    /// <returns>El ticket.</returns>
    /// <exception cref="ArcaTransportException">Si falla el transporte o la respuesta de WSAA no tiene la estructura esperada.</exception>
    /// <exception cref="ArcaSoapFaultException">Si WSAA responde con un fault.</exception>
    /// <exception cref="ArcaConfigurationException">
    /// Si WSAA indica que otro proceso posee un ticket vigente y no hay un caché durable, o si falló la escritura en el <see cref="ITokenCache"/>
    /// (la causa es la excepción interna; el ticket queda disponible en el proceso y la siguiente llamada lo reutiliza sin otro login).
    /// </exception>
    public async Task<WsaaTicket> GetTicketAsync(ArcaService service, bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        var serviceId = LoginTicketRequest.ServiceId(service);
        var key = $"{_keyPrefix}:{serviceId}:{_certificateFingerprint}";
        var login = StartOrJoin(service, key, forceRefresh);
        return await login.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private Task<WsaaTicket> StartOrJoin(ArcaService service, string key, bool forceRefresh)
    {
        lock (_gate)
        {
            _ordinaryInFlight.TryGetValue(key, out var ordinary);
            _forcedInFlight.TryGetValue(key, out var forced);
            if (forceRefresh)
            {
                return forced ?? Track(_forcedInFlight, key, async () =>
                {
                    await WaitIgnoringErrors(ordinary).ConfigureAwait(false);
                    return await LoginAsync(service, key, forceRefresh: true).ConfigureAwait(false);
                });
            }

            return ordinary ?? forced ?? Track(_ordinaryInFlight, key, () => LoginAsync(service, key, forceRefresh: false));
        }
    }

    private Task<WsaaTicket> Track(Dictionary<string, Task<WsaaTicket>> inFlight, string key, Func<Task<WsaaTicket>> login)
    {
        // El login compartido no depende del token del llamador: corre en el pool y se quita del mapa al terminar.
        var task = Task.Run(login);
        inFlight[key] = task;
        _ = task.ContinueWith(
            finished =>
            {
                lock (_gate)
                {
                    if (inFlight.TryGetValue(key, out var current) && ReferenceEquals(current, finished))
                    {
                        inFlight.Remove(key);
                    }
                }

                _ = finished.Exception;
            },
            CancellationToken.None,
            TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
        return task;
    }

    private static async Task WaitIgnoringErrors(Task? task)
    {
        if (task is null)
        {
            return;
        }

        try
        {
            await task.ConfigureAwait(false);
        }
        catch (Exception)
        {
            // El resultado del login ordinario no importa: el forzado hace su propio pedido.
        }
    }

    private async Task<WsaaTicket> LoginAsync(ArcaService service, string key, bool forceRefresh)
    {
        var serviceId = LoginTicketRequest.ServiceId(service);
        if (!forceRefresh && await ReadUsableAsync(key).ConfigureAwait(false) is { } cached)
        {
            LogAttempt(_logger, serviceId, "cached");
            return cached;
        }

        LogAttempt(_logger, serviceId, "fresh");
        try
        {
            var ticket = await RequestTicketAsync(service).ConfigureAwait(false);
            LogSucceeded(_logger, serviceId, ticket.ExpiresAt);
            await StoreAsync(key, ticket).ConfigureAwait(false);
            return ticket;
        }
        catch (ArcaSoapFaultException ex) when (ex.FaultCode == AlreadyAuthenticatedFaultCode)
        {
            if (await ReadUsableAsync(key).ConfigureAwait(false) is { } recovered)
            {
                LogRecovered(_logger, serviceId, ex.FaultCode);
                return recovered;
            }

            if (_cache is InMemoryTokenCache)
            {
                throw new ArcaConfigurationException(AnotherProcessMessage, ex);
            }

            LogFault(_logger, serviceId, LoginCmsOperation, _url, ex.FaultCode);
            throw;
        }
        catch (ArcaSoapFaultException ex)
        {
            LogFault(_logger, serviceId, LoginCmsOperation, _url, ex.FaultCode);
            throw;
        }
    }

    // Como el original: la copia del proceso se escribe primero, así un ticket recién emitido no se pierde si falla el caché durable.
    private async Task StoreAsync(string key, WsaaTicket ticket)
    {
        _local[key] = ticket;
        try
        {
            await _cache.SetAsync(key, ticket, CancellationToken.None).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            throw new ArcaConfigurationException("WSAA token cache write failed.", ex);
        }
    }

    private bool IsUsable(WsaaTicket? ticket) => ticket is not null && ticket.ExpiresAt - _timeProvider.GetUtcNow() > _refreshMargin;

    private async Task<WsaaTicket?> ReadUsableAsync(string key)
    {
        if (_local.TryGetValue(key, out var local) && IsUsable(local))
        {
            return local;
        }

        var ticket = await _cache.GetAsync(key, CancellationToken.None).ConfigureAwait(false);
        if (!IsUsable(ticket))
        {
            return null;
        }

        _local[key] = ticket!;
        return ticket;
    }

    private async Task<WsaaTicket> RequestTicketAsync(ArcaService service)
    {
        var now = _timeProvider.GetUtcNow();
        var request = LoginTicketRequest.Build(service, now);
        var cms = LoginTicketSigner.Sign(request, _options.CertificatePem, _options.PrivateKeyPem, now);
        var ns = XNamespace.Get(ArcaServiceProfiles.Get(ArcaService.Wsaa).Namespace);
        var operation = new XElement(ns + LoginCmsOperation, new XElement(ns + InputName, cms));
        var response = await _transport.PostAsync(_url, ArcaService.Wsaa, operation, CancellationToken.None).ConfigureAwait(false);
        return WsaaTicketParser.FromLoginCmsResponse(response);
    }

    [LoggerMessage(EventId = 10, Level = LogLevel.Debug, Message = "Attempting WSAA login {Service} source={Source}")]
    private static partial void LogAttempt(ILogger logger, string service, string source);

    [LoggerMessage(EventId = 11, Level = LogLevel.Information, Message = "WSAA login succeeded {Service} expiresAt={ExpiresAt}")]
    private static partial void LogSucceeded(ILogger logger, string service, DateTimeOffset expiresAt);

    [LoggerMessage(EventId = 12, Level = LogLevel.Warning, Message = "Recovered WSAA coe.alreadyAuthenticated fault {Service} faultCode={FaultCode}")]
    private static partial void LogRecovered(ILogger logger, string service, string? faultCode);

    [LoggerMessage(EventId = 13, Level = LogLevel.Error, Message = "WSAA SOAP fault response {Service} {Operation} {Url} faultCode={FaultCode}")]
    private static partial void LogFault(ILogger logger, string service, string operation, Uri url, string? faultCode);
}
