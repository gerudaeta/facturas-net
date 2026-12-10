using AwesomeAssertions;
using Microsoft.Extensions.Time.Testing;

namespace Facturas.Net.Cli.Tests;

public sealed class SealedTokenCacheTests : IDisposable
{
    private const string Key = "test:wsfe:abc";
    private static readonly DateTimeOffset _now = new(2026, 9, 6, 0, 0, 0, TimeSpan.Zero);

    private readonly string _root = Directory.CreateTempSubdirectory("facturas-cache-").FullName;
    private readonly FakeTimeProvider _time = new(_now);

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task Hands_back_the_ticket_it_was_given()
    {
        var cache = NewCache();
        var ticket = new WsaaTicket("TOKEN-SECRETO", "FIRMA-SECRETA", _now.AddHours(12));

        await cache.SetAsync(Key, ticket, TestContext.Current.CancellationToken);

        (await NewCache().GetAsync(Key, TestContext.Current.CancellationToken)).Should().Be(ticket);
    }

    [Fact]
    public async Task Misses_when_nothing_was_stored() =>
        (await NewCache().GetAsync(Key, TestContext.Current.CancellationToken)).Should().BeNull();

    [Fact]
    public async Task Never_writes_the_ticket_in_clear()
    {
        await NewCache().SetAsync(Key, new WsaaTicket("TOKEN-SECRETO", "FIRMA-SECRETA", _now.AddHours(12)), TestContext.Current.CancellationToken);

        var files = Directory.GetFiles(Path.Combine(_root, CacheDirectoryName), "*", SearchOption.AllDirectories);
        files.Should().ContainSingle();
        var text = await File.ReadAllTextAsync(files[0], TestContext.Current.CancellationToken);
        text.Should().NotContain("TOKEN-SECRETO").And.NotContain("FIRMA-SECRETA").And.NotContain(Key);
        Path.GetFileName(files[0]).Should().NotContain(Key);
    }

    [Fact]
    public async Task A_ticket_sealed_for_one_key_opens_for_no_other()
    {
        await NewCache().SetAsync(Key, new WsaaTicket("t", "s", _now.AddHours(12)), TestContext.Current.CancellationToken);

        (await NewCache(TestIo.NewKeyPem()).GetAsync(Key, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task A_tampered_file_is_a_miss_not_a_throw()
    {
        var cache = NewCache();
        await cache.SetAsync(Key, new WsaaTicket("t", "s", _now.AddHours(12)), TestContext.Current.CancellationToken);
        var file = Directory.GetFiles(Path.Combine(_root, CacheDirectoryName)).Single();
        var sealedText = await File.ReadAllTextAsync(file, TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(file, sealedText.Replace("\"data\":\"", "\"data\":\"AAAA"), TestContext.Current.CancellationToken);

        (await cache.GetAsync(Key, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task Garbage_in_the_file_is_a_miss()
    {
        var cache = NewCache();
        await cache.SetAsync(Key, new WsaaTicket("t", "s", _now.AddHours(12)), TestContext.Current.CancellationToken);
        await File.WriteAllTextAsync(Directory.GetFiles(Path.Combine(_root, CacheDirectoryName)).Single(), "no es json", TestContext.Current.CancellationToken);

        (await cache.GetAsync(Key, TestContext.Current.CancellationToken)).Should().BeNull();
    }

    [Fact]
    public async Task A_ticket_about_to_expire_is_a_miss_and_does_not_count_as_reused()
    {
        var cache = NewCache();
        await cache.SetAsync(Key, new WsaaTicket("t", "s", _now.AddSeconds(30)), TestContext.Current.CancellationToken);

        (await cache.GetAsync(Key, TestContext.Current.CancellationToken)).Should().BeNull();
        cache.WasReused.Should().BeFalse();
    }

    [Fact]
    public async Task Says_when_a_stored_ticket_was_handed_back()
    {
        var cache = NewCache();
        await cache.SetAsync(Key, new WsaaTicket("t", "s", _now.AddHours(12)), TestContext.Current.CancellationToken);
        cache.WasReused.Should().BeFalse();

        await cache.GetAsync(Key, TestContext.Current.CancellationToken);

        cache.WasReused.Should().BeTrue();
    }

    [Fact]
    public async Task Replaces_the_previous_ticket()
    {
        var cache = NewCache();
        await cache.SetAsync(Key, new WsaaTicket("viejo", "s", _now.AddHours(1)), TestContext.Current.CancellationToken);
        await cache.SetAsync(Key, new WsaaTicket("nuevo", "s", _now.AddHours(12)), TestContext.Current.CancellationToken);

        (await cache.GetAsync(Key, TestContext.Current.CancellationToken))!.Token.Should().Be("nuevo");
        Directory.GetFiles(Path.Combine(_root, CacheDirectoryName)).Should().ContainSingle();
    }

    [Fact]
    public async Task Keeps_the_directory_private_and_the_files_readable_only_by_their_owner()
    {
        if (OperatingSystem.IsWindows())
        {
            // Los permisos Unix no existen en Windows.
            return;
        }

        await NewCache().SetAsync(Key, new WsaaTicket("t", "s", _now.AddHours(12)), TestContext.Current.CancellationToken);

        var directory = Path.Combine(_root, CacheDirectoryName);
        File.GetUnixFileMode(directory).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        File.GetUnixFileMode(Directory.GetFiles(directory).Single()).Should().Be(UnixFileMode.UserRead | UnixFileMode.UserWrite);
        Directory.GetFiles(directory).Select(Path.GetFileName).Should().ContainSingle().Which.Should().NotContain(".tmp");
    }

    private static string CacheDirectoryName => SealedTokenCache.DirectoryName;

    private SealedTokenCache NewCache(string? privateKeyPem = null) => new(_root, privateKeyPem ?? Pairs.Valid.PrivateKeyPem, _time);
}
