namespace VexaDeck.Server.Services;

internal sealed class ProfileResolver
{
    private readonly ConfigService _config;
    private readonly GameDetector _games;
    private readonly object _lock = new();

    public event Action<string, string, bool>? ProfileChanged;
    public event Action<string, string>? ModeChanged;

    public string? PinnedProfileId { get; private set; }
    public string ActiveProfileId { get; private set; }
    public string ActiveModeId { get; private set; }
    public string ActiveProcess { get; private set; } = "";
    public bool IsPinned => PinnedProfileId is not null;

    public ProfileResolver(ConfigService config, GameDetector? games = null)
    {
        _config = config;
        _games = games ?? new GameDetector();
        var cfg = _config.Read();
        ActiveProfileId = cfg.DefaultBoardId;
        ActiveModeId = ModeForBoardLocked(cfg, ActiveProfileId);
    }

    /// <summary>Temporary override from the phone; the next board switch wins again.</summary>
    public void SetManualMode(string? modeId)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(modeId)) return;
            if (_config.Read().Modes.All(mode => mode.Id != modeId)) return;
            ActiveModeId = modeId;
        }
    }

    public void Reevaluate()
    {
        lock (_lock)
        {
            var cfg = _config.Read();
            SyncModeForBoardLocked(cfg, ActiveProfileId);
        }
    }

    private static bool MatchesRuleProcess(string candidate, string normalizedProcess)
    {
        var candFile = Path.GetFileName(candidate.Trim()).ToLowerInvariant();
        if (string.IsNullOrEmpty(candFile)) return false;
        if (candFile == normalizedProcess) return true;
        var candBase = Path.GetFileNameWithoutExtension(candFile);
        var procBase = Path.GetFileNameWithoutExtension(normalizedProcess);
        return !string.IsNullOrEmpty(candBase) && candBase == procBase;
    }

    /// <summary>
    /// The board decides the mode, with no other memory: a board without an
    /// assigned mode (or one whose mode was deleted) uses the default mode —
    /// Normal — instead of leaving the phone on whatever was active before.
    /// </summary>
    private static string ModeForBoardLocked(AppConfig cfg, string boardId)
    {
        var modeId = cfg.Boards.FirstOrDefault(board => board.Id == boardId)?.ModeId;
        if (!string.IsNullOrWhiteSpace(modeId) && cfg.Modes.Any(mode => mode.Id == modeId)) return modeId;
        if (!string.IsNullOrWhiteSpace(cfg.DefaultModeId) && cfg.Modes.Any(mode => mode.Id == cfg.DefaultModeId))
            return cfg.DefaultModeId;
        return cfg.Modes.FirstOrDefault()?.Id ?? cfg.DefaultModeId;
    }

    private void SyncModeForBoardLocked(AppConfig cfg, string boardId)
    {
        var nextModeId = ModeForBoardLocked(cfg, boardId);
        if (string.IsNullOrWhiteSpace(nextModeId) || nextModeId == ActiveModeId) return;

        ActiveModeId = nextModeId;
        ModeChanged?.Invoke(ActiveModeId, ActiveProcess);
    }

    public string Resolve(string processName, string? fullPath = null)
    {
        lock (_lock)
        {
            var normalizedProcess = Path.GetFileName(processName).ToLowerInvariant();
            ActiveProcess = normalizedProcess;

            // If a profile is manually pinned, stay on it
            if (PinnedProfileId is not null)
            {
                return ActiveProfileId;
            }

            var cfg = _config.Read();
            var currentMode = cfg.Modes.FirstOrDefault(m => m.Id == ActiveModeId)
                              ?? cfg.Modes.FirstOrDefault(m => m.Id == cfg.DefaultModeId)
                              ?? cfg.Modes.FirstOrDefault();

            // 1. Check active mode's AppBoards first, then any other mode's AppBoards
            //    (so rules configured in Studio work regardless of which mode was active).
            AppBoardRule? matchedRule = currentMode?.Deck?.AppBoards?.FirstOrDefault(r =>
                r.Processes is not null && r.Processes.Any(p => MatchesRuleProcess(p, normalizedProcess)));

            if (matchedRule is null)
            {
                foreach (var mode in cfg.Modes)
                {
                    if (mode.Id == currentMode?.Id) continue;
                    matchedRule = mode.Deck?.AppBoards?.FirstOrDefault(r =>
                        r.Processes is not null && r.Processes.Any(p => MatchesRuleProcess(p, normalizedProcess)));
                    if (matchedRule is not null) break;
                }
            }

            string? nextProfileId = null;
            if (matchedRule is not null && !string.IsNullOrWhiteSpace(matchedRule.BoardId) &&
                cfg.Boards.Any(b => b.Id == matchedRule.BoardId))
            {
                nextProfileId = matchedRule.BoardId;
            }

            if (nextProfileId is null)
            {
                // 2. Fallback to legacy Board.Match.Processes (built-in spotify, gamer, etc.)
                var targetProfile = cfg.Boards.FirstOrDefault(p =>
                    p.Match?.Processes is not null &&
                    p.Match.Processes.Any(m => MatchesRuleProcess(m, normalizedProcess))
                );

                // 3. No explicit match: the Gamer profile catches anything that looks like a game.
                targetProfile ??= cfg.Boards.FirstOrDefault(p => p.Id == "gamer" && _games.IsGame(normalizedProcess, fullPath));

                nextProfileId = targetProfile?.Id
                                ?? currentMode?.Deck?.DefaultBoardId
                                ?? cfg.DefaultBoardId;
            }

            if (string.IsNullOrEmpty(nextProfileId))
            {
                nextProfileId = "global";
            }

            if (nextProfileId != ActiveProfileId)
            {
                ActiveProfileId = nextProfileId;
                ProfileChanged?.Invoke(ActiveProfileId, ActiveProcess, false);
            }

            SyncModeForBoardLocked(cfg, ActiveProfileId);

            return ActiveProfileId;
        }
    }

    /// <summary>
    /// Temporary switch: moves the active profile without pinning it, so the next
    /// foreground app change hands control back to the automatic switching.
    /// </summary>
    public void SelectProfile(string? profileId)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(profileId)) return;

            var cfg = _config.Read();
            if (!cfg.Boards.Any(p => p.Id == profileId)) return;

            PinnedProfileId = null;
            ActiveProfileId = profileId;
            ProfileChanged?.Invoke(ActiveProfileId, ActiveProcess, false);
            SyncModeForBoardLocked(cfg, ActiveProfileId);
        }
    }

    /// <summary>Steps through the configured profiles in order, without pinning.</summary>
    public void CycleProfile(int delta)
    {
        lock (_lock)
        {
            var cfg = _config.Read();
            var count = cfg.Boards.Count;
            if (count == 0 || delta == 0) return;

            var index = cfg.Boards.FindIndex(p => p.Id == ActiveProfileId);
            if (index < 0) index = 0;

            var nextIndex = ((index + delta) % count + count) % count;
            SelectProfile(cfg.Boards[nextIndex].Id);
        }
    }

    public void PinProfile(string? profileId)
    {
        lock (_lock)
        {
            if (string.IsNullOrWhiteSpace(profileId))
            {
                // Unpin
                PinnedProfileId = null;
                var currentProcess = ActiveProcess;
                var oldProfile = ActiveProfileId;
                var resolved = Resolve(currentProcess);
                if (resolved == oldProfile)
                {
                    // Profile didn't switch, but pin state changed
                    ProfileChanged?.Invoke(ActiveProfileId, ActiveProcess, false);
                }
            }
            else
            {
                var cfg = _config.Read();
                var exists = cfg.Boards.Any(p => p.Id == profileId);
                if (exists)
                {
                    PinnedProfileId = profileId;
                    ActiveProfileId = profileId;
                    ProfileChanged?.Invoke(ActiveProfileId, ActiveProcess, true);
                    SyncModeForBoardLocked(cfg, ActiveProfileId);
                }
            }
        }
    }
}
