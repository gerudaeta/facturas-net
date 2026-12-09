using AwesomeAssertions;

namespace Facturas.Net.Cli.Tests;

public class ClipboardTests
{
    private const string Csr = "-----BEGIN CERTIFICATE REQUEST-----\nMIIC\n";

    private enum Answer { Ok, Fails, ExitsWithError, Hangs, SpawnThrows, WriteThrows }

    private sealed class FakeProcess(Answer answer) : IClipboardProcess
    {
        public List<string> Written { get; } = [];

        public bool Killed { get; private set; }

        public Task WriteAsync(string text, CancellationToken cancellationToken)
        {
            if (answer == Answer.WriteThrows)
            {
                throw new IOException("EPIPE");
            }

            Written.Add(text);
            return Task.CompletedTask;
        }

        public async Task<int> WaitForExitAsync(CancellationToken cancellationToken)
        {
            switch (answer)
            {
                case Answer.Fails:
                    throw new InvalidOperationException("spawn ENOENT");
                case Answer.Hangs:
                    await Task.Delay(Timeout.Infinite, cancellationToken);
                    return 0;
                case Answer.ExitsWithError:
                    return 1;
                default:
                    return 0;
            }
        }

        public void Kill() => Killed = true;

        public void Dispose()
        {
        }
    }

    private sealed class Spawner(Dictionary<string, Answer> answers)
    {
        public List<(string Command, string[] Args)> Calls { get; } = [];

        public List<FakeProcess> Children { get; } = [];

        public IClipboardProcess Spawn(string command, IReadOnlyList<string> args)
        {
            Calls.Add((command, [.. args]));
            var answer = answers.GetValueOrDefault(command, Answer.Hangs);
            if (answer == Answer.SpawnThrows)
            {
                throw new InvalidOperationException("spawn EACCES");
            }

            var child = new FakeProcess(answer);
            Children.Add(child);
            return child;
        }
    }

    private static ClipboardOptions Options(Spawner spawner, ClipboardPlatform platform, Dictionary<string, string?>? env = null) =>
        new(spawner.Spawn, platform, env ?? [], TimeSpan.FromMilliseconds(50));

    [Fact]
    public void Uses_pbcopy_on_macos_and_clip_on_windows()
    {
        Clipboard.Commands(ClipboardPlatform.MacOs, []).Should().Equal(new ClipboardCommand("pbcopy", []));
        Clipboard.Commands(ClipboardPlatform.Windows, []).Should().Equal(new ClipboardCommand("clip", []));
    }

    [Fact]
    public void Prefers_wl_copy_under_wayland_and_falls_back_to_xclip_and_xsel()
    {
        var both = Clipboard.Commands(ClipboardPlatform.Linux, new() { ["WAYLAND_DISPLAY"] = "wayland-0", ["DISPLAY"] = ":0" });
        both.Select(c => c.Command).Should().Equal("wl-copy", "xclip", "xsel");
        both[1].Args.Should().Equal("-selection", "clipboard");
        both[2].Args.Should().Equal("--clipboard", "--input");

        Clipboard.Commands(ClipboardPlatform.Linux, new() { ["DISPLAY"] = ":0" }).Select(c => c.Command).Should().Equal("xclip", "xsel");
    }

    [Fact]
    public void Has_nothing_to_offer_without_a_display_or_over_ssh()
    {
        Clipboard.Commands(ClipboardPlatform.Linux, []).Should().BeEmpty();
        Clipboard.Commands(ClipboardPlatform.MacOs, new() { ["SSH_CONNECTION"] = "10.0.0.1" }).Should().BeEmpty();
        Clipboard.Commands(ClipboardPlatform.MacOs, new() { ["SSH_TTY"] = "/dev/ttys000" }).Should().BeEmpty();
        Clipboard.Commands(ClipboardPlatform.Other, []).Should().BeEmpty();
    }

    [Fact]
    public async Task Feeds_the_text_to_the_tool_through_stdin_and_reports_success()
    {
        var spawner = new Spawner(new() { ["pbcopy"] = Answer.Ok });

        var copied = await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.MacOs), CancellationToken.None);

        copied.Should().BeTrue();
        spawner.Calls.Should().ContainSingle().Which.Command.Should().Be("pbcopy");
        spawner.Children[0].Written.Should().Equal(Csr);
    }

    [Fact]
    public async Task Is_false_when_the_tool_is_not_installed()
    {
        var spawner = new Spawner(new() { ["clip"] = Answer.Fails });

        (await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.Windows), CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Is_false_when_the_tool_exits_with_an_error()
    {
        var spawner = new Spawner(new() { ["pbcopy"] = Answer.ExitsWithError });

        (await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.MacOs), CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Is_false_and_kills_the_tool_when_it_hangs()
    {
        var spawner = new Spawner(new() { ["pbcopy"] = Answer.Hangs });

        var copied = await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.MacOs), CancellationToken.None);

        copied.Should().BeFalse();
        spawner.Children[0].Killed.Should().BeTrue();
    }

    [Fact]
    public async Task Is_false_when_spawn_itself_throws()
    {
        var spawner = new Spawner(new() { ["pbcopy"] = Answer.SpawnThrows });

        (await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.MacOs), CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Tries_the_next_tool_when_the_first_one_is_missing()
    {
        var spawner = new Spawner(new() { ["xclip"] = Answer.Fails, ["xsel"] = Answer.Ok });

        var copied = await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.Linux, new() { ["DISPLAY"] = ":0" }), CancellationToken.None);

        copied.Should().BeTrue();
        spawner.Calls.Select(c => c.Command).Should().Equal("xclip", "xsel");
    }

    [Fact]
    public async Task Is_false_when_the_pipe_breaks_mid_write()
    {
        var spawner = new Spawner(new() { ["pbcopy"] = Answer.WriteThrows });

        (await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.MacOs), CancellationToken.None)).Should().BeFalse();
    }

    [Fact]
    public async Task Does_not_spawn_anything_when_the_platform_has_no_clipboard()
    {
        var spawner = new Spawner([]);

        (await Clipboard.CopyAsync(Csr, Options(spawner, ClipboardPlatform.Linux), CancellationToken.None)).Should().BeFalse();
        spawner.Calls.Should().BeEmpty();
    }
}
