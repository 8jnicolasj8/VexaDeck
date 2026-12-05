namespace VexaDeck.Server.Services;

/// <summary>
/// Seeds and normalizes the v3 mode model (modes, home widgets, deck bindings,
/// telemetry bar and media source). It never overwrites a mode the user already
/// owns: templates are only used when the configuration has no modes yet.
/// </summary>
internal static class ModeTemplates
{
    public const string NormalId = "mode_normal";
    public const string GamingId = "mode_gaming";
    public const string CreationId = "mode_creation";

    public static readonly string[] SeedModeIds = [NormalId, GamingId, CreationId];

    public static AppConfig Ensure(AppConfig config)
    {
        var changed = false;
        var modes = config.Modes?.ToList() ?? [];

        if (modes.Count == 0)
        {
            modes = BuildSeedModes(config);
            changed = true;
        }

        var defaultModeId = config.DefaultModeId;
        if (string.IsNullOrWhiteSpace(defaultModeId) || modes.All(mode => mode.Id != defaultModeId))
        {
            defaultModeId = modes[0].Id;
            changed = true;
        }

        // Fill only missing scalar fields; a user may legitimately empty a mode.
        var normalized = modes.Select(mode =>
        {
            var accent = string.IsNullOrWhiteSpace(mode.Accent) ? AccentFor(mode.Id) : mode.Accent;
            var telemetry = mode.TelemetryBar is { Count: > 0 } ? mode.TelemetryBar : DefaultTelemetry(mode.Id);
            var home = mode.Home ?? new HomeConfig();
            var deck = mode.Deck ?? new DeckConfig(config.DefaultBoardId);
            var screen = mode.Screen ?? new ScreenConfig();
            if (accent != mode.Accent || !ReferenceEquals(telemetry, mode.TelemetryBar) ||
                !ReferenceEquals(home, mode.Home) || !ReferenceEquals(deck, mode.Deck) || !ReferenceEquals(screen, mode.Screen))
            {
                changed = true;
            }
            return mode with
            {
                Accent = accent,
                TelemetryBar = telemetry,
                Home = home,
                Deck = deck,
                Screen = screen
            };
        }).ToList();

        var media = config.Media ?? new MediaConfig();
        if (!ReferenceEquals(media, config.Media)) changed = true;

        return changed ? config with { Modes = normalized, DefaultModeId = defaultModeId, Media = media } : config;
    }

    public static List<ModeConfig> BuildSeedModes(AppConfig config)
    {
        var defaultBoard = string.IsNullOrWhiteSpace(config.DefaultBoardId) ? "global" : config.DefaultBoardId;
        var appBoards = config.Boards
            .Where(profile => profile.Match?.Processes is { Count: > 0 })
            .Select(profile => new AppBoardRule(profile.Match!.Processes, profile.Id))
            .ToList();

        var creationBoard = config.Boards.FirstOrDefault(profile => profile.Id == "creacion")?.Id ?? defaultBoard;

        return
        [
            new ModeConfig(
                Id: NormalId,
                Name: "Normal",
                Icon: "monitor",
                Accent: "#FF7A3D",
                Home: new HomeConfig(12, 6, [
                    Widget("w_nowplaying", "nowplaying", 0, 0, 7, 6, new()
                    {
                        ["source"] = "auto",
                        ["showArt"] = true,
                        ["showProgress"] = true,
                        ["showShuffleRepeat"] = true,
                        ["ambient"] = false
                    }),
                    Widget("w_clock", "clock", 7, 0, 5, 2, new() { ["format"] = "24", ["seconds"] = false }),
                    Widget("w_mixer", "mixer", 7, 2, 5, 2, new() { ["channels"] = Array.Empty<string>() }),
                    Widget("w_activeapp", "activeapp", 7, 4, 5, 2, new())
                ]),
                Deck: new DeckConfig(defaultBoard, appBoards),
                TelemetryBar: ["cpu.load", "cpu.temp", "gpu.load", "gpu.temp", "ram.used", "ping.app"],
                Screen: new ScreenConfig(false, 5)),

            new ModeConfig(
                Id: GamingId,
                Name: "Gaming",
                Icon: "game-controller",
                Accent: "#9B87FF",
                Home: new HomeConfig(12, 6, [
                    Widget("w_telemetry", "telemetry", 0, 0, 6, 3, new()
                    {
                        ["metrics"] = new[] { "gpu.load", "gpu.temp", "cpu.load", "cpu.temp" },
                        ["style"] = "segmented"
                    }),
                    Widget("w_nowplaying", "nowplaying", 6, 0, 6, 3, new()
                    {
                        ["source"] = "auto",
                        ["showArt"] = true,
                        ["showProgress"] = true,
                        ["showShuffleRepeat"] = true,
                        ["ambient"] = false
                    }),
                    Widget("w_mixer", "mixer", 0, 3, 3, 3, new() { ["channels"] = Array.Empty<string>() }),
                    Widget("w_audio", "audiooutput", 3, 3, 3, 3, new()),
                    Widget("w_activeapp", "activeapp", 6, 3, 3, 3, new()),
                    Widget("w_quickkeys", "quickkeys", 9, 3, 3, 3, new() { ["buttons"] = Array.Empty<string>() })
                ]),
                Deck: new DeckConfig(config.Boards.FirstOrDefault(profile => profile.Id == "gamer")?.Id ?? defaultBoard, appBoards),
                TelemetryBar: ["gpu.load", "gpu.temp", "cpu.load", "cpu.temp", "ram.used", "ping.app"],
                Screen: new ScreenConfig(false, 0)),

            new ModeConfig(
                Id: CreationId,
                Name: "Creación",
                Icon: "pen-nib",
                Accent: "#3DDBC4",
                Home: new HomeConfig(12, 6, [
                    Widget("w_nowplaying", "nowplaying", 0, 0, 5, 3, new()
                    {
                        ["source"] = "auto",
                        ["showArt"] = true,
                        ["showProgress"] = true,
                        ["showShuffleRepeat"] = false,
                        ["ambient"] = false
                    }),
                    Widget("w_quickkeys", "quickkeys", 5, 0, 7, 3, new() { ["buttons"] = Array.Empty<string>() }),
                    Widget("w_timer", "timer", 0, 3, 2, 3, new() { ["minutes"] = 25, ["mode"] = "pomodoro" }),
                    Widget("w_clock", "clock", 2, 3, 3, 3, new() { ["format"] = "24", ["seconds"] = true }),
                    Widget("w_telemetry", "telemetry", 5, 3, 4, 3, new()
                    {
                        ["metrics"] = new[] { "cpu.load", "ram.used", "gpu.load" },
                        ["style"] = "smooth"
                    }),
                    Widget("w_activeapp", "activeapp", 9, 3, 3, 3, new())
                ]),
                Deck: new DeckConfig(creationBoard, appBoards),
                TelemetryBar: ["cpu.load", "ram.used", "gpu.load", "ping.app"],
                Screen: new ScreenConfig(false, 3))
        ];
    }

    public static string AccentFor(string modeId) => modeId switch
    {
        GamingId => "#9B87FF",
        CreationId => "#3DDBC4",
        _ => "#FF7A3D"
    };

    private static List<string> DefaultTelemetry(string modeId) => modeId switch
    {
        GamingId => ["gpu.load", "gpu.temp", "cpu.load", "cpu.temp", "ram.used", "ping.app"],
        CreationId => ["cpu.load", "ram.used", "gpu.load", "ping.app"],
        _ => ["cpu.load", "cpu.temp", "gpu.load", "gpu.temp", "ram.used", "ping.app"]
    };

    private static WidgetInstanceConfig Widget(
        string id,
        string type,
        int col,
        int row,
        int w,
        int h,
        Dictionary<string, object?> config) =>
        new(id, type, new WidgetPos(col, row, w, h), config);
}
