using System.Text.Json;
using VexaDeck.Server.Services;
using Xunit;

namespace VexaDeck.Tests;

public sealed class ContextResolverTests
{
    [Fact]
    public void AppInAnotherModeStillMatches()
    {
        // H1: the assignment was inside a mode, so a different active mode never saw it.
        var config = TestConfig.Build();
        var device = new DeviceContextState { ActiveModeId = TestConfig.Gaming };
        var resolved = ContextResolver.Resolve(config, "code.exe", device);
        Assert.Equal(TestConfig.CodeBoard, resolved.BoardId);
        Assert.Equal(TestConfig.Creation, resolved.ModeId);
        Assert.Equal(ContextResolver.ReasonApp, resolved.Reason);
    }

    [Fact]
    public void BoardModeDrivesTheMode()
    {
        var config = TestConfig.Build();
        var device = new DeviceContextState { ActiveModeId = TestConfig.Gaming };
        var resolved = ContextResolver.Resolve(config, "game.exe", device);
        Assert.Equal(TestConfig.GameBoard, resolved.BoardId);
        Assert.Equal(TestConfig.Gaming, resolved.ModeId);
    }

    [Fact]
    public void BoardWithoutModeKeepsCurrentMode()
    {
        var config = TestConfig.Build();
        var device = new DeviceContextState { ActiveModeId = TestConfig.Gaming };
        var resolved = ContextResolver.Resolve(config, "palette.exe", device);
        Assert.Equal("board_plain", resolved.BoardId);
        Assert.Equal(TestConfig.Gaming, resolved.ModeId);
    }

    [Fact]
    public void UnmatchedAppKeepsModeByDefault()
    {
        var config = TestConfig.Build();
        var device = new DeviceContextState { ActiveModeId = TestConfig.Gaming };
        var resolved = ContextResolver.Resolve(config, "paint.exe", device);
        Assert.Equal(TestConfig.Gaming, resolved.ModeId);
        Assert.Equal(TestConfig.GameBoard, resolved.BoardId);
        Assert.Equal(ContextResolver.ReasonDefault, resolved.Reason);
    }

    [Fact]
    public void BaseModeFallbackGoesBackToDefault()
    {
        var config = TestConfig.Build() with { AutoSwitch = new AutoSwitchConfig(true, "baseMode") };
        var device = new DeviceContextState { ActiveModeId = TestConfig.Gaming };
        var resolved = ContextResolver.Resolve(config, "paint.exe", device);
        Assert.Equal(TestConfig.Normal, resolved.ModeId);
        Assert.Equal(TestConfig.NormalBoard, resolved.BoardId);
    }

    [Fact]
    public void PinnedBoardWins()
    {
        var config = TestConfig.Build();
        var device = new DeviceContextState { ActiveModeId = TestConfig.Normal, PinnedBoardId = TestConfig.GameBoard };
        var resolved = ContextResolver.Resolve(config, "code.exe", device);
        Assert.Equal(TestConfig.GameBoard, resolved.BoardId);
        Assert.Equal(TestConfig.Gaming, resolved.ModeId);
        Assert.True(resolved.Pinned);
    }

    [Fact]
    public void ManualModeHoldsOnlyWhileTheSameAppIsInFront()
    {
        var config = TestConfig.Build();
        var device = new DeviceContextState
        {
            ActiveModeId = TestConfig.Normal,
            ManualLock = new ManualModeLock(TestConfig.Normal, "code.exe")
        };
        var held = ContextResolver.Resolve(config, "code.exe", device);
        Assert.Equal(TestConfig.Normal, held.ModeId);
        Assert.Equal(ContextResolver.ReasonManual, held.Reason);

        var released = ContextResolver.Resolve(config, "game.exe", device);
        Assert.Equal(TestConfig.Gaming, released.ModeId);
        Assert.Equal(ContextResolver.ReasonApp, released.Reason);
    }

    [Theory]
    [InlineData("C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe", "chrome.exe")]
    [InlineData("CHROME.EXE", "chrome.exe")]
    [InlineData("chrome", "chrome.exe")]
    [InlineData("  ", "")]
    public void ProcessNamesAreNormalized(string raw, string expected) =>
        Assert.Equal(expected, ContextResolver.Normalize(raw));

    [Fact]
    public void ShellTransientsAreIgnored()
    {
        Assert.True(ContextResolver.IsTransient("explorer.exe", "Shell_TrayWnd"));
        Assert.True(ContextResolver.IsTransient("explorer.exe", "Progman"));
        Assert.True(ContextResolver.IsTransient("explorer.exe", "MultitaskingViewFrame"));
        Assert.True(ContextResolver.IsTransient("SearchHost.exe"));
        Assert.True(ContextResolver.IsTransient("VexaDeck.exe"));
        Assert.False(ContextResolver.IsTransient("explorer.exe", "CabinetWClass"));
        Assert.False(ContextResolver.IsTransient("chrome.exe", "Chrome_WidgetWin_1"));
    }

    [Fact]
    public void DuplicateAppAssignmentsAreRejected()
    {
        var config = TestConfig.Build() with
        {
            AppMap =
            [
                new AppBoardRule(["code.exe"], TestConfig.CodeBoard),
                new AppBoardRule(["CODE.EXE"], TestConfig.GameBoard)
            ]
        };
        var errors = ContextResolver.Validate(config);
        Assert.Contains(errors, error => error.Code == "duplicate_app");
    }
}

public sealed class ContextMigrationTests
{
    [Fact]
    public void AppBoardsMoveToTheGlobalMapAndConflictsAreReported()
    {
        var config = TestConfig.Build() with
        {
            Version = 3,
            AppMap = [],
            Modes =
            [
                TestConfig.NormalMode with
                {
                    Deck = new DeckConfig(TestConfig.NormalBoard, [new AppBoardRule(["code.exe"], TestConfig.NormalBoard)])
                },
                TestConfig.GamingMode with
                {
                    Deck = new DeckConfig(TestConfig.GameBoard, [new AppBoardRule(["code.exe"], TestConfig.CodeBoard)])
                },
                TestConfig.CreationMode
            ]
        };

        var result = ContextMigration.Apply(config);

        Assert.Equal(ContextMigration.Version, result.Config.Version);
        var rule = Assert.Single(result.Config.AppMap!, rule => rule.Processes.Contains("code.exe"));
        Assert.Equal(TestConfig.NormalBoard, rule.BoardId);
        Assert.Single(result.Conflicts);
        Assert.All(result.Config.Modes, mode => Assert.Empty(mode.Deck.AppBoards ?? []));
        Assert.All(result.Config.Boards, board => Assert.Null(board.Match));
    }

    [Fact]
    public void BoardGetsTheOnlyModeThatUsedIt()
    {
        var config = TestConfig.Build() with
        {
            Version = 3,
            AppMap = [],
            Boards = TestConfig.Build().Boards.Select(board =>
                board.Id == TestConfig.CodeBoard ? board with { ModeId = null } : board).ToList(),
            Modes = [TestConfig.NormalMode, TestConfig.GamingMode, TestConfig.CreationMode]
        };

        var result = ContextMigration.Apply(config);
        var code = result.Config.Boards.Single(board => board.Id == TestConfig.CodeBoard);
        Assert.Equal(TestConfig.Creation, code.ModeId);
    }
}

public sealed class ContextServiceTests
{
    [Fact]
    public void OneChangePerRealChangeAndIncreasingSeq()
    {
        using var fixture = new ContextFixture();
        var device = fixture.Context.Attach("phone-a");
        Assert.Equal(TestConfig.NormalBoard, device.BoardId);

        var events = fixture.Collect();
        fixture.Context.OnForeground("code.exe");
        fixture.Context.OnForeground("code.exe");
        fixture.Context.OnForeground("game.exe");
        fixture.Context.OnForeground("paint.exe"); // unmatched: keepMode → same context
        fixture.Context.OnForeground("code.exe");

        Assert.Equal(3, events.Count);
        Assert.Equal([TestConfig.CodeBoard, TestConfig.GameBoard, TestConfig.CodeBoard], events.Select(item => item.Snapshot.BoardId));
        Assert.True(events[0].Snapshot.Seq < events[1].Snapshot.Seq && events[1].Snapshot.Seq < events[2].Snapshot.Seq);
        Assert.All(events, item => Assert.Equal(item.Snapshot.Seq, item.Previous.Seq + 1));
    }

    [Fact]
    public void ManualModeHoldsUntilTheAppChanges()
    {
        using var fixture = new ContextFixture();
        fixture.Context.Attach("phone-a");
        fixture.Context.OnForeground("code.exe");

        var manual = fixture.Context.SetManualMode("phone-a", TestConfig.Normal);
        Assert.NotNull(manual);
        Assert.Equal(TestConfig.Normal, manual!.ModeId);
        Assert.Equal(TestConfig.NormalBoard, manual.BoardId);

        var events = fixture.Collect();
        fixture.Context.OnForeground("code.exe");
        Assert.Empty(events);

        fixture.Context.OnForeground("game.exe");
        var change = Assert.Single(events);
        Assert.Equal(TestConfig.Gaming, change.Snapshot.ModeId);
        Assert.Equal(TestConfig.GameBoard, change.Snapshot.BoardId);
    }

    [Fact]
    public void TwoPhonesKeepTheirOwnContext()
    {
        using var fixture = new ContextFixture();
        fixture.Context.Attach("phone-a", TestConfig.Normal);
        fixture.Context.Attach("phone-b", TestConfig.Normal);
        fixture.Context.Pin("phone-b", TestConfig.NormalBoard);

        var events = fixture.Collect();
        fixture.Context.OnForeground("game.exe");

        // Only the phone whose context actually changed receives a message.
        var change = Assert.Single(events);
        Assert.Equal("phone-a", change.DeviceId);
        Assert.Equal(TestConfig.GameBoard, change.Snapshot.BoardId);

        var pinned = fixture.Context.SnapshotFor("phone-b")!;
        Assert.Equal(TestConfig.NormalBoard, pinned.BoardId);
        Assert.True(pinned.Pinned);
    }

    [Fact]
    public void PinAndReleaseReturnToTheAutomaticContext()
    {
        using var fixture = new ContextFixture();
        fixture.Context.Attach("phone-a");
        fixture.Context.OnForeground("code.exe");
        fixture.Context.Pin("phone-a", TestConfig.GameBoard);

        var pinned = fixture.Context.SnapshotFor("phone-a")!;
        Assert.Equal(TestConfig.GameBoard, pinned.BoardId);
        Assert.True(pinned.Pinned);

        fixture.Context.Pin("phone-a", null);
        var released = fixture.Context.SnapshotFor("phone-a")!;
        Assert.Equal(TestConfig.CodeBoard, released.BoardId);
        Assert.False(released.Pinned);
    }

    [Fact]
    public void ShellTransientDoesNotChangeTheContext()
    {
        using var fixture = new ContextFixture();
        fixture.Context.Attach("phone-a");
        fixture.Context.OnForeground("code.exe");
        var events = fixture.Collect();

        var changed = fixture.Context.OnForeground("explorer.exe", "Shell_TrayWnd");

        Assert.Empty(changed);
        Assert.Empty(events);
        Assert.Equal(TestConfig.CodeBoard, fixture.Context.SnapshotFor("phone-a")!.BoardId);
    }

    [Fact]
    public void RapidSwitchesEndOnTheLastApp()
    {
        using var fixture = new ContextFixture();
        fixture.Context.Attach("phone-a");
        var events = fixture.Collect();

        for (var i = 0; i < 50; i++)
        {
            fixture.Context.OnForeground(i % 2 == 0 ? "code.exe" : "game.exe");
        }

        Assert.Equal(TestConfig.GameBoard, fixture.Context.SnapshotFor("phone-a")!.BoardId);
        Assert.Equal(50, events.Count);
        Assert.Equal(Enumerable.Range(1, 50), events.Select(item => item.Snapshot.Seq));
    }
}

/// <summary>Optional check against a real config file: set VEXADECK_REAL_CONFIG to its path.</summary>
public sealed class RealConfigMigrationTests
{
    [Fact]
    public void MigratesTheProvidedRealConfig()
    {
        var source = Environment.GetEnvironmentVariable("VEXADECK_REAL_CONFIG");
        if (string.IsNullOrWhiteSpace(source) || !File.Exists(source)) return;

        var directory = Path.Combine(Path.GetTempPath(), "vexadeck-real-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        try
        {
            File.Copy(source, Path.Combine(directory, "config.json"));
            var service = new ConfigService(directory, new ActionSchemaService());
            var config = service.Read();

            Assert.Equal(ContextMigration.Version, config.Version);
            Assert.Contains(config.AppMap!, rule => rule.Processes.Contains("chrome.exe") && rule.BoardId == "chrome");
            Assert.Contains(config.AppMap!, rule => rule.Processes.Contains("code.exe") && rule.BoardId == "vscode");
            Assert.All(config.Modes, mode => Assert.Empty(mode.Deck.AppBoards ?? []));
            Assert.All(config.Boards, board => Assert.Null(board.Match));
            Assert.Contains(config.Boards, board => board.Id == "chrome" && board.ModeId == "mode_normal");
        }
        finally
        {
            Directory.Delete(directory, recursive: true);
        }
    }
}

internal static class TestConfig
{
    public const string Normal = "mode_normal";
    public const string Gaming = "mode_gaming";
    public const string Creation = "mode_creation";
    public const string NormalBoard = "board_normal";
    public const string GameBoard = "board_game";
    public const string CodeBoard = "board_code";

    public static ModeConfig NormalMode => new(Normal, "Normal", "monitor", "#1",
        new HomeConfig(12, 6, []), new DeckConfig(NormalBoard), ["cpu.load"], new ScreenConfig());

    public static ModeConfig GamingMode => new(Gaming, "Gaming", "pad", "#2",
        new HomeConfig(12, 6, []), new DeckConfig(GameBoard), ["gpu.load"], new ScreenConfig());

    public static ModeConfig CreationMode => new(Creation, "Creación", "pen", "#3",
        new HomeConfig(12, 6, []), new DeckConfig(CodeBoard), ["cpu.load"], new ScreenConfig());

    public static AppConfig Build() => new()
    {
        Version = 4,
        DefaultBoardId = NormalBoard,
        DefaultModeId = Normal,
        Boards =
        [
            new(NormalBoard, "Normal", "#1", new GridConfig(4, 3), [], ModeId: Normal),
            new(GameBoard, "Juegos", "#2", new GridConfig(4, 3), [], ModeId: Gaming),
            // No mode assigned: the board must not change the mode.
            new(CodeBoard, "Código", "#3", new GridConfig(4, 3), [], ModeId: Creation),
            new("board_plain", "Sin modo", "#4", new GridConfig(4, 3), [])
        ],
        Modes = [NormalMode, GamingMode, CreationMode],
        AppMap =
        [
            new AppBoardRule(["code.exe"], CodeBoard),
            new AppBoardRule(["game.exe"], GameBoard),
            new AppBoardRule(["palette.exe"], "board_plain")
        ]
    };
}

internal sealed class ContextFixture : IDisposable
{
    private readonly string _directory;

    public ContextFixture()
    {
        _directory = Path.Combine(Path.GetTempPath(), "vexadeck-context-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "config.json"), JsonSerializer.Serialize(TestConfig.Build(), ConfigService.JsonOptions));
        Config = new ConfigService(_directory, new ActionSchemaService());
        Context = new ContextService(Config);
    }

    public ConfigService Config { get; }
    public ContextService Context { get; }

    public List<(string DeviceId, ContextSnapshot Snapshot, ContextSnapshot Previous)> Collect()
    {
        var events = new List<(string, ContextSnapshot, ContextSnapshot)>();
        Context.ContextChanged += (deviceId, snapshot, previous) =>
            events.Add((deviceId, snapshot, previous ?? snapshot));
        return events;
    }

    public void Dispose()
    {
        try { Directory.Delete(_directory, recursive: true); } catch { }
    }
}
