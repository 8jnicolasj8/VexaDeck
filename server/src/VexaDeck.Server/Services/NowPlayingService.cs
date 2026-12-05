using System.Security.Cryptography;
using System.Text.Json.Serialization;
using Windows.Media;
using Windows.Media.Control;

namespace VexaDeck.Server.Services;

/// <summary>
/// State pushed to clients as <c>media.state</c>. The phone interpolates the
/// progress from <see cref="CapturedAt"/> and <see cref="PositionMs"/>.
/// </summary>
internal sealed record MediaState(
    string Source,
    string App,
    string Title,
    string Artist,
    string Album,
    string Status,
    long PositionMs,
    long DurationMs,
    long CapturedAt,
    bool CanSeek,
    bool CanNext,
    bool CanPrev,
    bool? Shuffle,
    string? Repeat,
    string? ArtHash
)
{
    public static MediaState Empty { get; } = new(
        "auto", "", "", "", "", "stopped", 0, 0,
        DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
        false, false, false, null, null, null);

    [JsonIgnore] public bool IsPlaying => Status == "playing";
    [JsonIgnore] public string? ArtUrl => ArtHash is null ? null : $"/media/art/{ArtHash}.jpg";
}

/// <summary>
/// Windows SMTC provider. It is the only media source of v1.0: no accounts, no
/// OAuth and no network. Spotify desktop is just another SMTC session.
/// </summary>
internal sealed class NowPlayingService : IDisposable
{
    private readonly string _artDirectory;
    private readonly ConfigService _config;
    private readonly object _lock = new();
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private GlobalSystemMediaTransportControlsSession? _session;
    private MediaState _state = MediaState.Empty;
    private byte[]? _artBytes;
    private string? _artHash;
    private bool _disposed;

    public event Action<MediaState>? MediaChanged;

    public NowPlayingService(string dataDir, ConfigService config)
    {
        _config = config;
        _artDirectory = Path.Combine(dataDir, "media", "art");
        Directory.CreateDirectory(_artDirectory);
        _ = InitializeAsync();
    }

    public MediaState CurrentState
    {
        get { lock (_lock) return _state; }
    }

    public byte[]? GetCurrentThumbnail()
    {
        lock (_lock) return _artBytes;
    }

    public string? GetArtPath(string hash)
    {
        if (string.IsNullOrWhiteSpace(hash) || hash.Length > 64) return null;
        if (!hash.All(Uri.IsHexDigit)) return null;
        var path = Path.Combine(_artDirectory, hash + ".jpg");
        return File.Exists(path) ? path : null;
    }

    private async Task InitializeAsync()
    {
        try
        {
            _manager = await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            if (_manager is null) return;
            _manager.CurrentSessionChanged += OnCurrentSessionChanged;
            Attach(_manager.GetCurrentSession());
            await RefreshAsync();
        }
        catch (Exception ex)
        {
            AppLog.Warn($"SMTC no disponible: {ex.Message}");
        }
    }

    private void OnCurrentSessionChanged(GlobalSystemMediaTransportControlsSessionManager sender, CurrentSessionChangedEventArgs args)
    {
        Attach(sender.GetCurrentSession());
        _ = RefreshAsync();
    }

    private void Attach(GlobalSystemMediaTransportControlsSession? session)
    {
        lock (_lock)
        {
            if (_session is not null)
            {
                try
                {
                    _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                    _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                    _session.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
                }
                catch { }
            }

            _session = session;

            if (_session is not null)
            {
                try
                {
                    _session.MediaPropertiesChanged += OnMediaPropertiesChanged;
                    _session.PlaybackInfoChanged += OnPlaybackInfoChanged;
                    _session.TimelinePropertiesChanged += OnTimelinePropertiesChanged;
                }
                catch { }
            }
        }
    }

    private void OnMediaPropertiesChanged(GlobalSystemMediaTransportControlsSession sender, MediaPropertiesChangedEventArgs args) => _ = RefreshAsync();
    private void OnPlaybackInfoChanged(GlobalSystemMediaTransportControlsSession sender, PlaybackInfoChangedEventArgs args) => _ = RefreshAsync();
    private void OnTimelinePropertiesChanged(GlobalSystemMediaTransportControlsSession sender, TimelinePropertiesChangedEventArgs args) => _ = RefreshAsync();

    /// <summary>Picks the session according to <c>media.source</c>.</summary>
    private GlobalSystemMediaTransportControlsSession? SelectSession()
    {
        if (_manager is null) return null;
        var source = (_config.Read().Media?.Source ?? "auto").Trim();
        var sessions = _manager.GetSessions();

        static string AppOf(GlobalSystemMediaTransportControlsSession session) =>
            session.SourceAppUserModelId ?? "";

        if (!source.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var match = sessions.FirstOrDefault(session =>
                AppOf(session).Contains(source, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
            if (source.Equals("spotify", StringComparison.OrdinalIgnoreCase)) return null;
        }

        // Auto: Spotify wins when several sessions exist, then the current one,
        // then the first session that reports playback.
        var spotify = sessions.FirstOrDefault(session =>
            AppOf(session).Contains("spotify", StringComparison.OrdinalIgnoreCase) && IsPlaying(session));
        if (spotify is not null) return spotify;

        var current = _manager.GetCurrentSession();
        if (current is not null) return current;

        return sessions.FirstOrDefault(IsPlaying) ?? sessions.FirstOrDefault();
    }

    private static bool IsPlaying(GlobalSystemMediaTransportControlsSession session)
    {
        try
        {
            return session.GetPlaybackInfo()?.PlaybackStatus ==
                   GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
        }
        catch { return false; }
    }

    public async Task RefreshAsync()
    {
        if (_disposed) return;
        try
        {
            var session = SelectSession();
            if (!ReferenceEquals(session, _session))
            {
                Attach(session);
                session = _session;
            }

            if (session is null)
            {
                Publish(MediaState.Empty with
                {
                    Source = _config.Read().Media?.Source ?? "auto",
                    CapturedAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
                });
                return;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var info = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();
            var controls = info?.Controls;

            var status = info?.PlaybackStatus switch
            {
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing => "playing",
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Paused => "paused",
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Stopped => "stopped",
                GlobalSystemMediaTransportControlsSessionPlaybackStatus.Changing => "changing",
                _ => "stopped"
            };

            var positionMs = (long)Math.Max(0, timeline?.Position.TotalMilliseconds ?? 0);
            var durationMs = (long)Math.Max(0, (timeline?.EndTime - timeline?.StartTime)?.TotalMilliseconds ?? 0);

            string? artHash = null;
            if (props?.Thumbnail is not null)
            {
                try
                {
                    using var stream = await props.Thumbnail.OpenReadAsync();
                    using var ms = new MemoryStream();
                    using var netStream = stream.AsStreamForRead();
                    await netStream.CopyToAsync(ms);
                    artHash = StoreArt(ms.ToArray());
                }
                catch { }
            }

            var app = NormalizeApp(session.SourceAppUserModelId ?? "");
            var shuffle = info?.IsShuffleActive;
            var repeat = info?.AutoRepeatMode switch
            {
                MediaPlaybackAutoRepeatMode.Track => "track",
                MediaPlaybackAutoRepeatMode.List => "list",
                _ => "none"
            };

            Publish(new MediaState(
                Source: _config.Read().Media?.Source ?? "auto",
                App: app,
                Title: props?.Title ?? "",
                Artist: props?.Artist ?? "",
                Album: props?.AlbumTitle ?? "",
                Status: status,
                PositionMs: positionMs,
                DurationMs: durationMs,
                CapturedAt: DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(),
                CanSeek: controls?.IsPlaybackPositionEnabled == true && durationMs > 0,
                CanNext: controls?.IsNextEnabled == true,
                CanPrev: controls?.IsPreviousEnabled == true,
                Shuffle: shuffle,
                Repeat: repeat,
                ArtHash: artHash
            ));
        }
        catch (Exception ex)
        {
            AppLog.Warn($"SMTC refresh: {ex.Message}");
        }
    }

    private void Publish(MediaState next)
    {
        bool changed;
        lock (_lock)
        {
            changed = next.Title != _state.Title ||
                      next.Artist != _state.Artist ||
                      next.Album != _state.Album ||
                      next.Status != _state.Status ||
                      next.App != _state.App ||
                      next.ArtHash != _state.ArtHash ||
                      Math.Abs(next.PositionMs - _state.PositionMs) > 1200 ||
                      next.CanSeek != _state.CanSeek ||
                      next.CanNext != _state.CanNext ||
                      next.CanPrev != _state.CanPrev ||
                      next.Shuffle != _state.Shuffle ||
                      next.Repeat != _state.Repeat;
            _state = next;
        }
        if (changed) MediaChanged?.Invoke(next);
    }

    private string StoreArt(byte[] bytes)
    {
        var hash = Convert.ToHexString(SHA256.HashData(bytes))[..16].ToLowerInvariant();
        lock (_lock)
        {
            _artBytes = bytes;
            if (_artHash == hash) return hash;
            _artHash = hash;
        }

        var path = Path.Combine(_artDirectory, hash + ".jpg");
        if (!File.Exists(path))
        {
            try { File.WriteAllBytes(path, bytes); } catch { }
        }
        return hash;
    }

    private static string NormalizeApp(string source)
    {
        if (string.IsNullOrWhiteSpace(source)) return "";
        var value = source;
        var bang = value.IndexOf('!');
        if (bang > 0) value = value[..bang];
        var slash = value.LastIndexOf('\\');
        if (slash >= 0) value = value[(slash + 1)..];
        if (value.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return value[..^4].ToLowerInvariant();
        return value.ToLowerInvariant();
    }

    /// <summary>Executes a media command on the session selected by the user.</summary>
    public async Task<bool> ExecuteAsync(string command, double? value)
    {
        var session = SelectSession();
        if (session is null) return false;

        try
        {
            switch (command.Trim().ToLowerInvariant())
            {
                case "playpause":
                    return await session.TryTogglePlayPauseAsync();
                case "next":
                    return await session.TrySkipNextAsync();
                case "prev":
                case "previous":
                    return await session.TrySkipPreviousAsync();
                case "seek":
                    if (value is null) return false;
                    var ticks = (long)Math.Clamp(value.Value, 0, TimeSpan.MaxValue.TotalMilliseconds) * TimeSpan.TicksPerMillisecond;
                    return await session.TryChangePlaybackPositionAsync(ticks);
                case "shuffle":
                    if (value is null) return false;
                    return await session.TryChangeShuffleActiveAsync(value.Value >= 0.5);
                case "repeat":
                    var mode = (value ?? 0) switch
                    {
                        >= 2 => MediaPlaybackAutoRepeatMode.List,
                        >= 1 => MediaPlaybackAutoRepeatMode.Track,
                        _ => MediaPlaybackAutoRepeatMode.None
                    };
                    return await session.TryChangeAutoRepeatModeAsync(mode);
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"SMTC command {command}: {ex.Message}");
        }
        return false;
    }

    public void Dispose()
    {
        _disposed = true;
        lock (_lock)
        {
            if (_manager is not null)
            {
                try { _manager.CurrentSessionChanged -= OnCurrentSessionChanged; } catch { }
            }
            if (_session is not null)
            {
                try
                {
                    _session.MediaPropertiesChanged -= OnMediaPropertiesChanged;
                    _session.PlaybackInfoChanged -= OnPlaybackInfoChanged;
                    _session.TimelinePropertiesChanged -= OnTimelinePropertiesChanged;
                }
                catch { }
            }
        }
    }
}
