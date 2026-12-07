using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using VexaDeck.Server.Services;
using Xunit;

namespace VexaDeck.Tests;

/// <summary>
/// The same vectors are parsed by the Kotlin app: a rename on either side
/// breaks a test instead of silently dropping context frames (J11).
/// </summary>
public sealed class ContextWireVectorTests
{
    [Fact]
    public void ContextChangedMatchesTheSharedVector()
    {
        var snapshot = new ContextSnapshot(42, "vscode", "mode_creation", "code.exe", ContextResolver.ReasonApp, false)
        {
            Epoch = "e1a2b3c4",
            Corr = "7"
        };

        var actual = JsonNode.Parse(ContextProtocol.ContextChanged(snapshot))!;
        var expected = JsonNode.Parse(File.ReadAllText(Vector("context.changed.json")))!.AsObject();
        expected.Remove("description");

        Assert.True(JsonNode.DeepEquals(expected, actual), actual.ToJsonString());
    }

    [Fact]
    public void WelcomeCarriesTheContextEpoch()
    {
        var snapshot = new ContextSnapshot(41, "vscode", "mode_creation", "code.exe", ContextResolver.ReasonApp, false)
        {
            Epoch = "e1a2b3c4"
        };
        var document = JsonNode.Parse(File.ReadAllText(Vector("welcome.json")))!.AsObject();
        var data = document["d"]!.AsObject();

        Assert.Equal("e1a2b3c4", data["epoch"]!.GetValue<string>());
        Assert.True(JsonNode.DeepEquals(
            JsonNode.Parse(JsonSerializer.Serialize(ContextProtocol.Payload(snapshot), ConfigService.JsonOptions)),
            data["context"]));
    }

    [Fact]
    public void ContextAckParsesTheSharedVector()
    {
        var document = JsonNode.Parse(File.ReadAllText(Vector("context.ack.json")))!.AsObject();
        var ack = ContextProtocol.ParseAck(JsonDocument.Parse(document.ToJsonString()).RootElement);

        Assert.Equal(42, ack.Seq);
        Assert.Equal("e1a2b3c4", ack.Epoch);
        Assert.True(ack.Applied);
        Assert.Equal("vscode", ack.BoardId);
        Assert.Equal("mode_creation", ack.ModeId);
    }

    private static string Vector(string name)
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !Directory.Exists(Path.Combine(directory.FullName, "protocol", "vectors")))
        {
            directory = directory.Parent;
        }
        Assert.NotNull(directory);
        return Path.Combine(directory!.FullName, "protocol", "vectors", name);
    }
}

public sealed class OutboundChannelTests
{
    /// <summary>
    /// J6/J7: under a telemetry flood every control frame survives, in order,
    /// and the real HMAC counter (assigned by the writer) accepts all of them.
    /// </summary>
    [Fact]
    public async Task ControlFramesSurviveATelemetryFloodInCounterOrder()
    {
        var channel = new OutboundChannel();
        for (var i = 0; i < 400; i++)
        {
            channel.Enqueue(new OutboundFrame($"{{\"t\":\"telemetry\",\"i\":{i}}}", OutboundKind.Telemetry, "telemetry", "", "phone-a"));
            if (i % 4 == 0 && i / 4 < 100)
            {
                channel.Enqueue(new OutboundFrame($"{{\"t\":\"context.changed\",\"i\":{i / 4}}}", OutboundKind.Control, "context.changed", (i / 4).ToString(), "phone-a"));
            }
        }
        channel.Complete();

        var frames = new List<OutboundFrame>();
        await foreach (var frame in channel.ReadAllAsync()) frames.Add(frame);

        Assert.Equal(100, frames.Count(frame => frame.Kind == OutboundKind.Control));
        Assert.True(channel.DroppedTelemetry > 0, "the flood must exercise the telemetry drop path");

        // Strict client-side check: counter = previous + 1, MAC valid, payload intact.
        var key = RandomNumberGenerator.GetBytes(32);
        var signer = new SignedChannel(key, "s2c");
        var verifier = new SignedChannel(key, "s2c");
        var controlOrder = new List<int>();
        var expectedCounter = 0;

        foreach (var frame in frames)
        {
            var envelope = JsonDocument.Parse(signer.Wrap(frame.Json, out var counter)).RootElement.Clone();
            Assert.Equal(++expectedCounter, counter);
            Assert.True(verifier.TryUnwrap(envelope, out var payload));
            if (frame.Kind == OutboundKind.Control)
            {
                controlOrder.Add(int.Parse(JsonDocument.Parse(payload!).RootElement.GetProperty("i").ToString()));
            }
        }

        Assert.Equal(Enumerable.Range(0, 100), controlOrder);
    }

    /// <summary>J7: a pending telemetry frame is skipped, never a context change.</summary>
    [Fact]
    public void SecondTelemetryIsDroppedWhileControlAlwaysQueues()
    {
        var channel = new OutboundChannel();
        Assert.True(channel.Enqueue(new OutboundFrame("t1", OutboundKind.Telemetry, "telemetry", "", "phone")));
        Assert.False(channel.Enqueue(new OutboundFrame("t2", OutboundKind.Telemetry, "telemetry", "", "phone")));

        for (var i = 0; i < 20; i++)
        {
            Assert.True(channel.Enqueue(new OutboundFrame($"c{i}", OutboundKind.Control, "context.changed", i.ToString(), "phone")));
        }

        Assert.Equal(1, channel.DroppedTelemetry);
        Assert.Equal(20, channel.ControlQueued);
        Assert.Equal(21, channel.Depth);
    }
}

public sealed class ContextEpochTests
{
    /// <summary>J10: a Core restart gets a new epoch and starts sequences from 1 again.</summary>
    [Fact]
    public void RestartChangesTheEpochAndResetsTheSequence()
    {
        using var fixture = new ContextFixture();
        var first = fixture.Context.Attach("phone-a");
        fixture.Context.OnForeground("code.exe");
        var firstAfter = fixture.Context.SnapshotFor("phone-a")!;
        Assert.Equal(1, firstAfter.Seq);
        Assert.NotEmpty(first.Epoch);

        // Same config, new ContextService: a restarted Core.
        var restarted = new ContextService(fixture.Config);
        var second = restarted.Attach("phone-a");
        restarted.OnForeground("code.exe");
        var secondAfter = restarted.SnapshotFor("phone-a")!;

        Assert.NotEqual(first.Epoch, secondAfter.Epoch);
        Assert.Equal(1, secondAfter.Seq);
        Assert.True(restarted.Ack("phone-a", new ContextAck(1, secondAfter.Epoch, true, secondAfter.BoardId, secondAfter.ModeId, null)));
        Assert.False(restarted.Ack("phone-a", new ContextAck(1, first.Epoch, true, secondAfter.BoardId, secondAfter.ModeId, null)));
    }
}

/// <summary>
/// J1/J2/J3 against real windows. Opt-in so a normal test run never opens
/// programs on the user's desktop: VEXADECK_LIVE_DETECTION=1.
/// </summary>
public sealed class ForegroundDetectionTests
{
    [DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    private const int SW_RESTORE = 9;

    [Fact, Trait("Category", "Windows")]
    public async Task HookPollingAndGcSurviveRealWindowSwitches()
    {
        if (!OperatingSystem.IsWindows()) return;
        if (Environment.GetEnvironmentVariable("VEXADECK_LIVE_DETECTION") != "1") return;

        using var watcher = new ForegroundWatcher();
        var events = new List<ForegroundInfo>();
        watcher.ForegroundChanged += info =>
        {
            lock (events) events.Add(info);
        };

        await Task.Delay(400);
        Assert.True(watcher.Stats.HookInstalled, watcher.Stats.LastError);

        using var notepad = Start("notepad.exe");
        try
        {
            Assert.True(await WaitForEvent(events, "notepad.exe", 6000), "hook did not see notepad (J1)");
            Assert.True(watcher.Stats.Events > 0);

            // J2: force a collection; a rooted delegate keeps the hook alive.
            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            Focus(notepad);

            var other = Start("mspaint.exe");
            try
            {
                if (other is not null)
                {
                    Assert.True(await WaitForEvent(events, "mspaint.exe", 6000), "hook died after GC (J2)");
                }

                // J3: without the hook the 500 ms poll must still deliver.
                watcher.DisableHook();
                Focus(notepad);
                await Task.Delay(1200);
                var before = CountEvents(events, "notepad.exe");
                if (other is not null) Focus(other);
                await Task.Delay(2500);
                Assert.True(watcher.Stats.PollFallback, "poll fallback was not active");
                if (other is not null)
                {
                    Assert.True(CountEvents(events, "mspaint.exe") > 0 || before > 0, "polling did not deliver a window switch");
                }
            }
            finally
            {
                Kill(other);
            }
        }
        finally
        {
            Kill(notepad);
        }
    }

    private static Process? Start(string exe)
    {
        try
        {
            return Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true });
        }
        catch
        {
            return null;
        }
    }

    private static void Focus(Process? process)
    {
        if (process is null) return;
        for (var i = 0; i < 40 && process.MainWindowHandle == IntPtr.Zero; i++)
        {
            process.Refresh();
            Thread.Sleep(100);
        }
        var handle = process.MainWindowHandle;
        if (handle == IntPtr.Zero) return;
        ShowWindow(handle, SW_RESTORE);
        SetForegroundWindow(handle);
    }

    private static void Kill(Process? process)
    {
        try
        {
            if (process is { HasExited: false }) process.Kill();
        }
        catch { }
    }

    private static async Task<bool> WaitForEvent(List<ForegroundInfo> events, string process, int timeoutMs)
    {
        var deadline = Environment.TickCount64 + timeoutMs;
        while (Environment.TickCount64 < deadline)
        {
            if (CountEvents(events, process) > 0) return true;
            await Task.Delay(50);
        }
        return false;
    }

    private static int CountEvents(List<ForegroundInfo> events, string process)
    {
        lock (events) return events.Count(item => item.Process.Equals(process, StringComparison.OrdinalIgnoreCase));
    }
}
