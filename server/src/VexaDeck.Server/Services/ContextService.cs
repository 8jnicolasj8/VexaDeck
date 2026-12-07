namespace VexaDeck.Server.Services;

/// <summary>
/// Owns the per-device context (board + mode + pin + manual lock) and turns
/// foreground events into one atomic change per device. This is the only place
/// that decides a context: clients only display what it sends.
/// </summary>
internal sealed class ContextService
{
    private readonly ConfigService _config;
    private readonly object _lock = new();
    private readonly Dictionary<string, DeviceContextState> _devices = new(StringComparer.Ordinal);
    private readonly string _epoch = Guid.NewGuid().ToString("N")[..8];
    private string? _process;

    /// <summary>Identifies this Core session; the phone resets `lastSeq` when it changes (J10).</summary>
    public string Epoch => _epoch;

    /// <summary>Fired outside the lock: deviceId, new snapshot, previous snapshot (null on attach).</summary>
    public event Action<string, ContextSnapshot, ContextSnapshot?>? ContextChanged;

    public ContextService(ConfigService config) => _config = config;

    public string? Process
    {
        get { lock (_lock) return _process; }
    }

    public IReadOnlyList<string> AttachedDevices
    {
        get { lock (_lock) return _devices.Keys.ToList(); }
    }

    /// <summary>Registers a phone and returns the context it should receive in `welcome`.</summary>
    public ContextSnapshot Attach(string deviceId, string? storedModeId = null)
    {
        ContextSnapshot snapshot;
        lock (_lock)
        {
            var cfg = _config.Read();
            var mode = cfg.Modes.Any(item => item.Id == storedModeId) ? storedModeId : cfg.DefaultModeId;
            var state = new DeviceContextState { ActiveModeId = mode };
            var resolved = ContextResolver.Resolve(cfg, _process, state);
            state.ActiveBoardId = resolved.BoardId;
            state.ActiveModeId = resolved.ModeId;
            state.LastProcess = resolved.Process;
            state.LastSent = resolved;
            snapshot = Snapshot(state, resolved);
            _devices[deviceId] = state;
        }
        return snapshot;
    }

    public void Detach(string deviceId)
    {
        lock (_lock) _devices.Remove(deviceId);
    }

    public ContextSnapshot? SnapshotFor(string deviceId)
    {
        lock (_lock)
        {
            if (!_devices.TryGetValue(deviceId, out var state)) return null;
            var cfg = _config.Read();
            var resolved = ContextResolver.Resolve(cfg, _process, state);
            return Snapshot(state, resolved);
        }
    }

    /// <summary>
    /// A new foreground app. Returns the changes that must be pushed; transient
    /// windows (taskbar, Alt-Tab, search) are ignored and never touch a device.
    /// </summary>
    public IReadOnlyList<(string DeviceId, ContextSnapshot Snapshot, ContextSnapshot Previous)> OnForeground(string? process, string? windowClass = null, string? corr = null)
    {
        if (ContextResolver.IsTransient(process, windowClass))
        {
            ContextTrace.Write(corr ?? "", "E1 normalized", $"process={ContextResolver.Normalize(process)} ignored=true");
            return [];
        }
        ContextTrace.Write(corr ?? "", "E1 normalized", $"process={ContextResolver.Normalize(process)} ignored=false");

        var changes = new List<(string, ContextSnapshot, ContextSnapshot)>();
        lock (_lock)
        {
            var normalized = ContextResolver.Normalize(process);
            _process = normalized;
            var cfg = _config.Read();
            var id = corr ?? "";

            foreach (var (deviceId, state) in _devices)
            {
                // The manual lock lasts only while the app it was made in stays in front.
                if (state.ManualLock is { } manual && manual.ProcessAtLock != normalized) state.ManualLock = null;

                var resolved = ContextResolver.Resolve(cfg, normalized, state);
                state.Corr = id;
                if (Apply(state, resolved) is { } previous)
                {
                    changes.Add((deviceId, Snapshot(state, resolved), previous));
                }
            }
        }
        Publish(changes);
        return changes;
    }

    /// <summary>A tap on a mode: kept until the active app changes.</summary>
    public ContextSnapshot? SetManualMode(string deviceId, string modeId)
    {
        ContextSnapshot? snapshot = null;
        ContextSnapshot? previous = null;
        lock (_lock)
        {
            if (!_devices.TryGetValue(deviceId, out var state)) return null;
            var cfg = _config.Read();
            if (cfg.Modes.All(mode => mode.Id != modeId)) return null;

            // A tap on the mode that is already active changes nothing.
            if (state.ActiveModeId == modeId)
            {
                return Snapshot(state, ContextResolver.Resolve(cfg, _process, state));
            }

            state.ManualLock = new ManualModeLock(modeId, _process);
            state.Corr = ContextTrace.NextCorr();
            var resolved = ContextResolver.Resolve(cfg, _process, state);
            previous = Apply(state, resolved);
            snapshot = Snapshot(state, resolved);
        }
        // The server ignores a mode.set that does not change anything.
        if (snapshot is not null && previous is not null) Publish([(deviceId, snapshot, previous)]);
        return snapshot;
    }

    /// <summary>Pins one board for one phone; null releases it.</summary>
    public ContextSnapshot? Pin(string deviceId, string? boardId)
    {
        ContextSnapshot? snapshot = null;
        ContextSnapshot? previous = null;
        lock (_lock)
        {
            if (!_devices.TryGetValue(deviceId, out var state)) return null;
            var cfg = _config.Read();
            if (!string.IsNullOrWhiteSpace(boardId) && cfg.Boards.All(board => board.Id != boardId)) return null;

            previous = state.LastSent is { } last ? Snapshot(state, last) : null;
            state.PinnedBoardId = string.IsNullOrWhiteSpace(boardId) ? null : boardId;
            state.Corr = ContextTrace.NextCorr();
            var resolved = ContextResolver.Resolve(cfg, _process, state);
            state.LastSent = resolved;
            state.ActiveBoardId = resolved.BoardId;
            state.ActiveModeId = resolved.ModeId;
            state.LastProcess = resolved.Process;
            state.Seq++;
            snapshot = Snapshot(state, resolved);
        }
        if (snapshot is not null) Publish([(deviceId, snapshot, previous ?? snapshot)]);
        return snapshot;
    }

    /// <summary>A temporary board switch from a phone: releases the pin, no manual lock.</summary>
    public ContextSnapshot? SelectBoard(string deviceId, string boardId)
    {
        ContextSnapshot? snapshot = null;
        var changes = new List<(string, ContextSnapshot, ContextSnapshot)>();
        lock (_lock)
        {
            if (!_devices.TryGetValue(deviceId, out var state)) return null;
            var cfg = _config.Read();
            if (cfg.Boards.All(board => board.Id != boardId)) return null;
            state.PinnedBoardId = null;
            ApplyBoard(state, cfg, boardId, changes, deviceId);
            if (state.LastSent is { } last) snapshot = Snapshot(state, last);
        }
        if (changes.Count > 0) Publish(changes);
        return snapshot;
    }

    /// <summary>A deck button asked for a specific board (not a pin).</summary>
    public void SelectBoardForAll(string boardId) => MutateAll(state => state.PinnedBoardId = null, boardId);

    public void CycleBoardForAll(int delta)
    {
        var cfg = _config.Read();
        if (cfg.Boards.Count == 0) return;
        lock (_lock)
        {
            var changes = new List<(string, ContextSnapshot, ContextSnapshot)>();
            foreach (var (deviceId, state) in _devices)
            {
                var index = cfg.Boards.FindIndex(board => board.Id == state.ActiveBoardId);
                if (index < 0) index = 0;
                var next = ((index + delta) % cfg.Boards.Count + cfg.Boards.Count) % cfg.Boards.Count;
                ApplyBoard(state, cfg, cfg.Boards[next].Id, changes, deviceId);
            }
            Publish(changes);
        }
    }

    public void PinAll(string? boardId) => MutateAll(state => state.PinnedBoardId = string.IsNullOrWhiteSpace(boardId) ? null : boardId);

    /// <summary>Re-resolves every device after a config change; pushes only real differences.</summary>
    public void Reevaluate()
    {
        var changes = new List<(string, ContextSnapshot, ContextSnapshot)>();
        lock (_lock)
        {
            var cfg = _config.Read();
            foreach (var (deviceId, state) in _devices)
            {
                var resolved = ContextResolver.Resolve(cfg, _process, state);
                if (Apply(state, resolved) is { } previous)
                {
                    changes.Add((deviceId, Snapshot(state, resolved), previous));
                }
            }
        }
        Publish(changes);
    }

    private void MutateAll(Action<DeviceContextState> mutate, string? boardId = null)
    {
        var changes = new List<(string, ContextSnapshot, ContextSnapshot)>();
        lock (_lock)
        {
            var cfg = _config.Read();
            foreach (var (deviceId, state) in _devices)
            {
                mutate(state);
                if (boardId is not null) ApplyBoard(state, cfg, boardId, changes, deviceId);
                else
                {
                    var resolved = ContextResolver.Resolve(cfg, _process, state);
                    if (Apply(state, resolved) is { } previous) changes.Add((deviceId, Snapshot(state, resolved), previous));
                }
            }
        }
        Publish(changes);
    }

    private void ApplyBoard(DeviceContextState state, AppConfig cfg, string boardId, List<(string, ContextSnapshot, ContextSnapshot)> changes, string deviceId)
    {
        var board = cfg.Boards.FirstOrDefault(item => item.Id == boardId);
        if (board is null) return;
        var modeId = !string.IsNullOrWhiteSpace(board.ModeId) && cfg.Modes.Any(mode => mode.Id == board.ModeId)
            ? board.ModeId!
            : (state.ActiveModeId ?? cfg.DefaultModeId);
        var resolved = new ResolvedContext(boardId, modeId, ContextResolver.Normalize(_process), ContextResolver.ReasonApp, state.PinnedBoardId is not null);
        if (Apply(state, resolved) is { } previous) changes.Add((deviceId, Snapshot(state, resolved), previous));
    }

    /// <summary>E4: the phone confirms what it drew, or why it discarded the frame.</summary>
    public bool Ack(string deviceId, ContextAck ack)
    {
        // The trace line itself is written by the server, which also knows the
        // corr and connection of the frame being confirmed.
        return string.IsNullOrEmpty(ack.Epoch) || ack.Epoch == _epoch;
    }

    /// <summary>Stores the new context; returns the previous snapshot when something changed.</summary>
    private static ContextSnapshot? Apply(DeviceContextState state, ResolvedContext resolved)
    {
        var previous = state.LastSent is { } last
            ? new ContextSnapshot(state.Seq, last.BoardId, last.ModeId, last.Process, last.Reason, last.Pinned)
            : null;

        var changed = previous is null ||
                      previous.BoardId != resolved.BoardId ||
                      previous.ModeId != resolved.ModeId ||
                      previous.Pinned != resolved.Pinned;

        state.LastSent = resolved;
        state.LastProcess = resolved.Process;
        state.ActiveModeId = resolved.ModeId;
        state.ActiveBoardId = resolved.BoardId;
        if (!changed) return null;

        state.Seq++;
        return previous;
    }

    private ContextSnapshot Snapshot(DeviceContextState state, ResolvedContext resolved) =>
        new(state.Seq, resolved.BoardId, resolved.ModeId, resolved.Process, resolved.Reason, resolved.Pinned)
        {
            Epoch = _epoch,
            Corr = state.Corr
        };

    private void Publish(List<(string DeviceId, ContextSnapshot Snapshot, ContextSnapshot Previous)> changes)
    {
        var handler = ContextChanged;
        if (handler is null) return;
        foreach (var (deviceId, snapshot, previous) in changes)
        {
            try { handler(deviceId, snapshot, previous); }
            catch { }
        }
    }
}
