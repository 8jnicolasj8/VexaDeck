namespace VexaDeck.Server.Services;

/// <summary>A manual mode choice made on a phone; it lasts until the active app changes.</summary>
internal sealed record ManualModeLock(string ModeId, string? ProcessAtLock);

/// <summary>
/// Per-device context state. The server owns it (never the client): one phone's
/// manual choice can never rewrite another phone's context.
/// </summary>
internal sealed class DeviceContextState
{
    public string? ActiveBoardId { get; set; }
    public string? ActiveModeId { get; set; }
    public string? PinnedBoardId { get; set; }
    public ManualModeLock? ManualLock { get; set; }
    public int Seq { get; set; }
    public ResolvedContext? LastSent { get; set; }
    public string? LastProcess { get; set; }
    public string Corr { get; set; } = "";
}

/// <summary>The single decision for one device: which board and which mode.</summary>
internal sealed record ResolvedContext(string BoardId, string ModeId, string? Process, string Reason, bool Pinned);

/// <summary>
/// One atomic context frame. `Epoch` identifies this Core session: the phone
/// resets its sequence memory whenever the epoch changes, so a Core restart
/// cannot make every new context look stale (J10). `Corr` links E1 → E4.
/// </summary>
internal sealed record ContextSnapshot(int Seq, string BoardId, string ModeId, string? Process, string Reason, bool Pinned)
{
    public string Epoch { get; init; } = "";
    public string Corr { get; init; } = "";
}

/// <summary>
/// Pure context resolver (no I/O): foreground process + device state + config
/// decide the board and the mode together. Board mode wins over remembered state,
/// which is what keeps the two from drifting apart.
/// </summary>
internal static class ContextResolver
{
    public const string ReasonPinned = "pinned";
    public const string ReasonApp = "app";
    public const string ReasonDefault = "default";
    public const string ReasonManual = "manual";

    private static readonly HashSet<string> IgnoredProcesses = new(StringComparer.OrdinalIgnoreCase)
    {
        // VexaDeck itself must never steal the phone's context.
        "vexadeck.exe",
        "startmenuexperiencehost.exe",
        "shellexperiencehost.exe",
        "searchhost.exe",
        "lockapp.exe",
        "textinputhost.exe",
        "applicationframehost.exe",
    };

    private static readonly HashSet<string> IgnoredExplorerClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "Progman",
        "WorkerW",
        "XamlExplorerHostIslandWindow",
        "MultitaskingViewFrame",
        "ForegroundStaging",
    };

    /// <summary>Lowercase file name with a .exe extension: "C:\\X\\Chrome.EXE" → "chrome.exe".</summary>
    public static string Normalize(string? process)
    {
        if (string.IsNullOrWhiteSpace(process)) return "";
        var name = Path.GetFileName(process.Trim().Replace('/', '\\')).Trim().ToLowerInvariant();
        if (name.Length == 0) return "";
        return name.Contains('.') ? name : name + ".exe";
    }

    /// <summary>
    /// Windows briefly gives focus to the shell while switching apps; those
    /// foreground events must not change the context at all.
    /// </summary>
    public static bool IsTransient(string? process, string? windowClass = null)
    {
        var normalized = Normalize(process);
        if (normalized.Length == 0) return true;
        if (IgnoredProcesses.Contains(normalized)) return true;
        return normalized == "explorer.exe" && !string.IsNullOrWhiteSpace(windowClass) && IgnoredExplorerClasses.Contains(windowClass);
    }

    public static ResolvedContext Resolve(AppConfig config, string? process, DeviceContextState device)
    {
        var normalized = Normalize(process);
        var current = normalized.Length == 0 ? null : normalized;

        string ValidMode(string? modeId) =>
            !string.IsNullOrWhiteSpace(modeId) && config.Modes.Any(mode => mode.Id == modeId) ? modeId! : "";

        var fallbackMode = ValidMode(device.ActiveModeId);
        if (fallbackMode.Length == 0) fallbackMode = ValidMode(config.DefaultModeId);
        if (fallbackMode.Length == 0) fallbackMode = config.Modes.FirstOrDefault()?.Id ?? "";

        string DefaultBoard(string modeId)
        {
            var deckBoard = config.Modes.FirstOrDefault(mode => mode.Id == modeId)?.Deck?.DefaultBoardId;
            if (!string.IsNullOrWhiteSpace(deckBoard) && config.Boards.Any(board => board.Id == deckBoard)) return deckBoard!;
            if (!string.IsNullOrWhiteSpace(config.DefaultBoardId) && config.Boards.Any(board => board.Id == config.DefaultBoardId))
                return config.DefaultBoardId;
            return config.Boards.FirstOrDefault()?.Id ?? "";
        }

        string ModeForBoard(string boardId)
        {
            var boardMode = config.Boards.FirstOrDefault(board => board.Id == boardId)?.ModeId;
            var valid = ValidMode(boardMode);
            return valid.Length > 0 ? valid : fallbackMode;
        }

        // 1. A pinned board wins until the user releases it.
        var pinnedBoard = device.PinnedBoardId;
        if (!string.IsNullOrWhiteSpace(pinnedBoard) && config.Boards.Any(board => board.Id == pinnedBoard))
        {
            return new ResolvedContext(pinnedBoard!, ModeForBoard(pinnedBoard!), current, ReasonPinned, true);
        }

        // 2. A manual mode stays while the same app is in front, then the app wins again.
        if (device.ManualLock is { } manual && ValidMode(manual.ModeId).Length > 0 && manual.ProcessAtLock == current)
        {
            return new ResolvedContext(DefaultBoard(manual.ModeId), manual.ModeId, current, ReasonManual, false);
        }

        // 3. The global app map: one process belongs to exactly one board.
        if (config.AutoSwitch?.Enabled != false && current is not null)
        {
            var match = config.AppMap?.FirstOrDefault(rule =>
                rule.Processes is not null &&
                rule.Processes.Any(entry => Normalize(entry) == current) &&
                !string.IsNullOrWhiteSpace(rule.BoardId) &&
                config.Boards.Any(board => board.Id == rule.BoardId));
            if (match is not null)
            {
                return new ResolvedContext(match.BoardId, ModeForBoard(match.BoardId), current, ReasonApp, false);
            }
        }

        // 4. No assignment: keep the mode (default) or go back to the base mode.
        var keepMode = fallbackMode;
        var baseMode = ValidMode(config.DefaultModeId);
        if (baseMode.Length == 0) baseMode = keepMode;
        var modeId = config.AutoSwitch?.Fallback == "baseMode" ? baseMode : keepMode;
        var boardId = config.AutoSwitch?.Enabled == false && !string.IsNullOrWhiteSpace(device.ActiveBoardId) &&
                      config.Boards.Any(board => board.Id == device.ActiveBoardId)
            ? device.ActiveBoardId!
            : DefaultBoard(modeId);
        return new ResolvedContext(boardId, modeId, current, ReasonDefault, false);
    }

    /// <summary>Config-level checks the server and Studio share: one process, one board.</summary>
    public static List<(string Code, string Message, string? Process, string? BoardId)> Validate(AppConfig config)
    {
        var errors = new List<(string, string, string?, string?)>();

        foreach (var group in (config.AppMap ?? [])
                     .SelectMany(rule => rule.Processes.Select(process => (Process: Normalize(process), rule.BoardId)))
                     .Where(item => item.Process.Length > 0)
                     .GroupBy(item => item.Process, StringComparer.OrdinalIgnoreCase)
                     .Where(group => group.Count() > 1))
        {
            errors.Add(("duplicate_app", $"La app «{group.Key}» está asignada más de una vez.", group.Key, null));
        }

        foreach (var rule in config.AppMap ?? [])
        {
            if (config.Boards.All(board => board.Id != rule.BoardId))
            {
                errors.Add(("unknown_board", $"La botonera «{rule.BoardId}» no existe.", rule.Processes.FirstOrDefault(), rule.BoardId));
            }
        }

        foreach (var board in config.Boards)
        {
            if (!string.IsNullOrWhiteSpace(board.ModeId) && config.Modes.All(mode => mode.Id != board.ModeId))
            {
                errors.Add(("unknown_mode", $"La botonera «{board.Name}» apunta a un modo que no existe.", null, board.Id));
            }
        }

        return errors;
    }
}
