using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using VexaDeck.Server.Services;
using VexaDeck.Server.Studio;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using QRCoder;

namespace VexaDeck.Server.Hosting;

internal sealed class LocalServer : IAsyncDisposable, IDisposable
{
    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool LockWorkStation();

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    /// <summary>Versión pública del ensamblado; única fuente para el panel y la PWA.</summary>
    internal static string AppVersion =>
        typeof(LocalServer).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "0.0.0";

    private sealed class WindowWrapper : IWin32Window
    {
        private readonly IntPtr _hwnd;
        public WindowWrapper(IntPtr hwnd) => _hwnd = hwnd;
        public IntPtr Handle => _hwnd;
    }

    private sealed class ClientSession
    {
        public required string DeviceId { get; init; }
        public required System.Net.WebSockets.WebSocket Socket { get; init; }
        /// <summary>Short id of this connection, printed in the trace (J8).</summary>
        public string ConnId { get; init; } = Guid.NewGuid().ToString("N")[..4];
        public bool IsPaused { get; set; }
        public bool IsV2 { get; init; }
        /// <summary>True when the client asked for the atomic context message.</summary>
        public bool ContextCap { get; set; }
        public string ClientVersion { get; init; } = "";
        public List<string> Caps { get; init; } = [];
        public SignedChannel? Outbound { get; init; }
        public SignedChannel? Inbound { get; init; }
        /// <summary>Serializes sends so signed counters always leave in order.</summary>
        public SemaphoreSlim SendGate { get; } = new(1, 1);
        /// <summary>Single writer queue: control frames are never dropped (J6/J7).</summary>
        public OutboundChannel Outbox { get; } = new();
        public Task? Writer { get; set; }
        /// <summary>Last E4 confirmation the phone sent.</summary>
        public ContextAck? LastAck { get; set; }
        /// <summary>Corr of the last context frame, so its ack closes the same timeline.</summary>
        public string LastContextCorr { get; set; } = "";
    }

    private readonly string _dataDir;
    private readonly ActionSchemaService _schemas;
    private readonly ConfigService _config;
    private readonly PairingService _pairing;
    private readonly CertificateService _certificates;
    private readonly TelemetryService _telemetry;
    private readonly InputService _input;
    private readonly MediaService _media;
    private readonly AudioService _audio;
    private readonly IconService _iconService;
    private readonly AppCatalogService _apps;
    private readonly ForegroundWatcher _foregroundWatcher;
    private readonly ContextService _context;
    private readonly ScriptService _scripts;
    private readonly PowerService _power;
    private readonly ClipboardService _clipboard;
    private readonly NowPlayingService _nowPlaying;
    private readonly HostIdentityService _identity;
    private readonly AdbService _adb;
    private readonly SpotifyAuthService _spotify;
    private readonly ConcurrentDictionary<string, ClientSession> _sessions = new();
    private readonly ConcurrentDictionary<string, (long Window, int Count)> _identRate = new();
    private MdnsAdvertiser? _mdns;
    private readonly CancellationTokenSource _stop = new();
    private WebApplication? _app;
    private Task? _certificateWatcher;
    private Task? _telemetryLoop;
    private Task? _audioSessionsLoop;
    private volatile string _foregroundTitle = "";
    private readonly Dictionary<string, (DateTimeOffset Since, DateTimeOffset? LastFired)> _alertState = new();

    public LocalServer(string dataDir)
    {
        _dataDir = dataDir;
        _schemas = new ActionSchemaService();
        _config = new ConfigService(dataDir, _schemas);
        _pairing = new PairingService(_config);
        _certificates = new CertificateService(dataDir);
        _telemetry = new TelemetryService();
        _input = new InputService();
        _media = new MediaService();
        _audio = new AudioService();
        _iconService = new IconService(dataDir);
        _apps = new AppCatalogService();
        _foregroundWatcher = new ForegroundWatcher();
        _context = new ContextService(_config);
        _scripts = new ScriptService(dataDir, _config);
        _power = new PowerService();
        _clipboard = new ClipboardService();
        _nowPlaying = new NowPlayingService(dataDir, _config);
        _identity = new HostIdentityService(_config);
        _identity.Ensure();
        _adb = new AdbService(_config, dataDir);
        _spotify = new SpotifyAuthService(dataDir);

        _audio.StateChanged += (key, value) =>
        {
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                v = 1,
                t = "state.update",
                d = new { key, value }
            });
            Broadcast(payload);
        };

        _context.ContextChanged += OnContextChanged;

        _foregroundWatcher.ForegroundChanged += foreground =>
        {
            if (ContextResolver.IsTransient(foreground.Process, foreground.WindowClass))
            {
                ContextTrace.Write(foreground.Corr, "E1 normalized", $"process={foreground.Process} ignored=true");
                return;
            }

            _foregroundTitle = foreground.Title;
            if (!string.IsNullOrEmpty(foreground.FullPath))
            {
                _ = Task.Run(() => _iconService.GetOrExtractIcon(foreground.FullPath));
            }

            // One atomic push per device happens inside the context service.
            _context.OnForeground(foreground.Process, foreground.WindowClass, foreground.Corr);

            // The "app activa" widget also needs the process and window caption.
            foreach (var session in _sessions.Values)
            {
                var snapshot = _context.SnapshotFor(session.DeviceId);
                var foregroundPayload = JsonSerializer.Serialize(new
                {
                    v = 3,
                    t = "foreground",
                    d = new
                    {
                        process = foreground.Process,
                        name = PrettyProcess(foreground.Process),
                        title = foreground.Title,
                        boardId = snapshot?.BoardId ?? ""
                    }
                }, ConfigService.JsonOptions);
                SendSession(session, foregroundPayload);
            }
        };

        _clipboard.ClipboardChanged += (text, ts) =>
        {
            // Blueprint 12: PC→phone is opt-in, and the history never persists.
            if (!_config.Read().Clipboard.Enabled) return;
            var payload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                v = 1,
                t = "clipboard.changed",
                d = new { text, ts }
            });
            BroadcastActive(payload);
        };

        _nowPlaying.MediaChanged += (media) =>
        {
            // v3 clients get the full SMTC state (album, timeline, controls).
            var statePayload = JsonSerializer.SerializeToUtf8Bytes(new
            {
                v = 3,
                t = "media.state",
                d = media
            }, ConfigService.JsonOptions);
            BroadcastActive(statePayload);

            // The frozen PWA and the v1 Android shell still read this shape.
            var legacy = new
            {
                v = 1,
                t = "media.nowplaying",
                d = new
                {
                    title = media.Title,
                    artist = media.Artist,
                    playing = media.IsPlaying,
                    artUrl = media.ArtUrl,
                    app = media.App
                }
            };
            BroadcastActive(JsonSerializer.SerializeToUtf8Bytes(legacy, ConfigService.JsonOptions));
        };

        AppLog.Init(dataDir);
        try
        {
            EnsureAutomaticIcons();
        }
        catch (Exception ex)
        {
            // A bad icon must never keep the server from starting.
            AppLog.Warn($"Automatic icon resolution failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Resolves automatic icons (and regenerates stale ones) before the panel opens.
    /// Only automatic/exe-backed icons are touched; manual library picks are preserved.
    /// </summary>
    private void EnsureAutomaticIcons()
    {
        var config = _config.Read();
        var changed = false;
        var profiles = config.Boards.Select(profile => profile with
        {
            Pages = profile.Pages.Select(page => page with
            {
                Buttons = page.Buttons.Select(button =>
                {
                    var resolved = ResolveIcon(button, out var updated);
                    if (updated) changed = true;
                    return resolved.Icon is null ? resolved with { Icon = new IconConfig("lucide", "circle") } : resolved;
                }).ToList()
            }).ToList()
        }).ToList();

        if (changed)
        {
            _config.Save(config with { Boards = profiles });
        }
    }

    private ButtonConfig ResolveIcon(ButtonConfig button, out bool updated)
    {
        updated = false;
        if (button.Action is null) return button;

        var kind = button.Action.Kind;
        // Legacy configs may deserialize without an icon object.
        var icon = button.Icon ?? new IconConfig("auto", "auto");
        var path = ParamReader.GetString(button.Action.Params, "path");

        if (kind == "launch" && !string.IsNullOrWhiteSpace(path))
        {
            var needsResolve = icon.Kind is "auto" or "exe" ||
                               (icon.Kind == "image" && icon.Source is not null && _iconService.IconFileMissing(icon.Value));
            if (!needsResolve) return button;

            if (icon.Kind == "exe" && icon.Source == path && !_iconService.IconFileMissing(icon.Value))
            {
                return button;
            }

            var result = _iconService.GetIconUrl(path);
            if (result?.Url is not null)
            {
                updated = true;
                return button with { Icon = new IconConfig("exe", result.Url, path) };
            }

            var fallback = _schemas.SuggestedIcon(kind) ?? "circle";
            updated = true;
            return button with { Icon = new IconConfig("lucide", fallback) };
        }

        if (icon.Kind == "auto")
        {
            updated = true;
            return button with { Icon = new IconConfig("lucide", _schemas.SuggestedIcon(kind) ?? "circle") };
        }

        return button;
    }

    /// <summary>
    /// Pushes the context decided for one device. New clients receive the atomic
    /// <c>context.changed</c>; the frozen PWA still receives board/mode separately.
    /// </summary>
    private void OnContextChanged(string deviceId, ContextSnapshot snapshot, ContextSnapshot? previous)
    {
        ContextTrace.Write(snapshot.Corr, "E2 resolved", $"device={deviceId} board={snapshot.BoardId} mode={snapshot.ModeId} reason={snapshot.Reason} seq={snapshot.Seq} epoch={snapshot.Epoch}");
        AppLog.Info($"Contexto: {snapshot.BoardId} · {snapshot.ModeId} ({snapshot.Reason}, seq {snapshot.Seq})");

        if (_sessions.TryGetValue(deviceId, out var session))
        {
            if (session.IsV2 && session.ContextCap)
            {
                session.LastContextCorr = snapshot.Corr;
                SendSession(session, ContextProtocol.ContextChanged(snapshot), OutboundKind.Control, "context.changed", snapshot.Corr);
            }
            else
            {
                var payload = JsonSerializer.Serialize(new { v = 1, t = "profile.changed", d = new { profileId = snapshot.BoardId, process = snapshot.Process ?? "", pinned = snapshot.Pinned } }, ConfigService.JsonOptions);
                SendSession(session, payload, OutboundKind.Control, "profile.changed", snapshot.Corr);
            }
        }

        // Legacy clients (frozen PWA, older APKs) only get the two old messages.
        foreach (var legacy in _sessions.Values.Where(item => !item.ContextCap))
        {
            if (previous is null || previous.BoardId != snapshot.BoardId)
            {
                SendSession(legacy, JsonSerializer.Serialize(new
                {
                    v = 3,
                    t = "board.changed",
                    d = new
                    {
                        boardId = snapshot.BoardId,
                        process = snapshot.Process ?? "",
                        pinned = snapshot.Pinned,
                        modeId = snapshot.ModeId
                    }
                }, ConfigService.JsonOptions), OutboundKind.Control, "board.changed", snapshot.Corr);
            }
            if (previous is null || previous.ModeId != snapshot.ModeId)
            {
                SendSession(legacy, JsonSerializer.Serialize(new
                {
                    v = 3,
                    t = "mode.changed",
                    d = new { modeId = snapshot.ModeId, by = snapshot.Reason == ContextResolver.ReasonManual ? "device" : "auto", process = snapshot.Process ?? "" }
                }, ConfigService.JsonOptions), OutboundKind.Control, "mode.changed", snapshot.Corr);
            }
        }
    }

    private static object ContextPayload(ContextSnapshot snapshot) => ContextProtocol.Payload(snapshot);

    private void Broadcast(byte[] payload)
    {
        string text;
        try { text = Encoding.UTF8.GetString(payload); }
        catch { return; }
        foreach (var session in _sessions.Values) SendSession(session, text);
    }

    /// <summary>Media and telemetry only go to clients that are actually viewing this PC.</summary>
    private void BroadcastActive(byte[] payload)
    {
        string text;
        try { text = Encoding.UTF8.GetString(payload); }
        catch { return; }
        foreach (var session in _sessions.Values)
        {
            if (!session.IsPaused) SendSession(session, text);
        }
    }

    /// <summary>
    /// v2 sessions enqueue on their single writer, so the signed counter is
    /// assigned exactly where the frame is written. v1 sessions still receive
    /// raw JSON directly.
    /// </summary>
    private static void SendSession(ClientSession session, string json, OutboundKind kind = OutboundKind.Control, string tag = "control", string corr = "")
    {
        if (!session.IsV2)
        {
            _ = SendSessionAsync(session, json, CancellationToken.None);
            return;
        }

        var frame = new OutboundFrame(json, kind, tag, corr, session.DeviceId);
        if (!session.Outbox.Enqueue(frame))
        {
            if (corr.Length > 0)
                ContextTrace.Write(corr, "E3 dropped", $"device={session.DeviceId} conn={session.ConnId} tag={tag} reason=telemetry-in-flight");
            return;
        }
        if (kind == OutboundKind.Control && corr.Length > 0)
            ContextTrace.Write(corr, "E3 enqueued", $"device={session.DeviceId} conn={session.ConnId} tag={tag} queue={session.Outbox.Depth}");
    }

    /// <summary>The only place a v2 session writes to its socket.</summary>
    private static async Task RunWriterAsync(ClientSession session, CancellationToken token)
    {
        try
        {
            await foreach (var frame in session.Outbox.ReadAllAsync(token))
            {
                if (session.Socket.State != System.Net.WebSockets.WebSocketState.Open) break;

                string payload;
                var counter = 0;
                if (session.Outbound is null)
                {
                    payload = frame.Json;
                }
                else
                {
                    payload = session.Outbound.Wrap(frame.Json, out counter);
                }

                try
                {
                    await session.Socket.SendAsync(Encoding.UTF8.GetBytes(payload), System.Net.WebSockets.WebSocketMessageType.Text, true, token);
                }
                catch { break; }

                session.Outbox.MarkSent(frame);
                if (frame.Corr.Length > 0)
                {
                    ContextTrace.Write(frame.Corr, "E3 sent", $"device={session.DeviceId} conn={session.ConnId} n={counter} tag={frame.Tag} queue={session.Outbox.Depth}");
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private static async Task SendSessionAsync(ClientSession session, string json, CancellationToken token)
    {
        if (session.Socket.State != System.Net.WebSockets.WebSocketState.Open) return;
        await session.SendGate.WaitAsync(token);
        try
        {
            // Wrapping inside the gate keeps envelope counters in wire order.
            var payload = session.Outbound is null ? json : session.Outbound.Wrap(json);
            await session.Socket.SendAsync(Encoding.UTF8.GetBytes(payload), System.Net.WebSockets.WebSocketMessageType.Text, true, token);
        }
        catch { }
        finally { session.SendGate.Release(); }
    }

    public static async Task<HttpResponseMessage?> TryShowExistingWindowAsync()
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMilliseconds(350) };
        using var health = await client.GetAsync("http://127.0.0.1:47802/api/health");
        if (!health.IsSuccessStatusCode) return null;
        return await client.PostAsync("http://127.0.0.1:47802/api/admin/show-window", null);
    }

    public async Task StartAsync()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            ContentRootPath = AppContext.BaseDirectory,
            WebRootPath = Path.Combine(AppContext.BaseDirectory, "wwwroot")
        });
        builder.WebHost.ConfigureKestrel(options =>
        {
            options.ListenAnyIP(_config.Read().Server.HttpsPort, listen => listen.UseHttps(https =>
                https.ServerCertificateSelector = (_, _) => _certificates.CurrentServerCertificate));
            options.ListenAnyIP(_config.Read().Server.HttpPort);
            options.ListenLocalhost(47802);
        });
        builder.Logging.ClearProviders();
        builder.Services.AddSingleton(_config);
        _app = builder.Build();
        _app.Use(async (context, next) =>
        {
            var localPort = context.Connection.LocalPort;
            var remote = context.Connection.RemoteIpAddress;
            if (localPort == 47802 && remote is not null && !IPAddress.IsLoopback(remote)) { context.Response.StatusCode = 403; return; }
            if (localPort == 47801 && remote is not null && !IsPrivateOrLoopback(remote)) { context.Response.StatusCode = 403; return; }
            if ((context.Request.Path.StartsWithSegments("/admin") ||
                 context.Request.Path.StartsWithSegments("/api/admin") ||
                 context.Request.Path.StartsWithSegments("/studio")) && localPort != 47802)
            {
                context.Response.StatusCode = 403;
                return;
            }
            await next();
        });
        _app.UseDefaultFiles();
        _app.UseStaticFiles();
        _app.UseWebSockets();
        var root = Path.Combine(AppContext.BaseDirectory, "wwwroot");
        _app.MapGet("/admin", async context => { context.Response.ContentType = "text/html; charset=utf-8"; await context.Response.SendFileAsync(Path.Combine(root, "admin.html")); });
        _app.MapGet("/setup", async context => { context.Response.ContentType = "text/html; charset=utf-8"; await context.Response.SendFileAsync(Path.Combine(root, "setup.html")); });
        _app.MapGet("/ca.crt", async context =>
        {
            context.Response.ContentType = "application/x-x509-ca-cert";
            context.Response.Headers.ContentDisposition = "attachment; filename=VexaDeck-CA.crt";
            await context.Response.Body.WriteAsync(_certificates.ExportAuthorityCertificate(), context.RequestAborted);
        });
        _app.MapGet("/api/health", () => Results.Json(new
        {
            status = "ok",
            version = AppVersion
        }));

        // Public discovery endpoint: no secrets, only identity and LAN addresses.
        _app.MapGet("/api/ident", (HttpContext context) =>
        {
            if (!AllowIdent(context.Connection.RemoteIpAddress)) return Results.StatusCode(StatusCodes.Status429TooManyRequests);
            context.Response.Headers.CacheControl = "no-store";
            return Results.Json(_identity.Ident());
        });

        _app.MapGet("/api/admin/host", () =>
        {
            var host = _identity.Ensure();
            var adapters = NetworkInfo.GetAdapters();
            return Results.Json(new
            {
                host,
                adapters,
                ident = _identity.Ident(),
                serverId = host.ServerId,
                version = AppVersion
            });
        });
        _app.MapPost("/api/admin/host", async (HttpContext context) =>
        {
            try
            {
                var request = await JsonSerializer.DeserializeAsync<HostUpdateRequest>(context.Request.Body, ConfigService.JsonOptions);
                if (request is null) return Results.BadRequest();
                var host = _identity.Ensure();
                var name = (request.PcName ?? host.PcName ?? Environment.MachineName).Trim();
                if (name.Length == 0) name = Environment.MachineName;
                var color = string.IsNullOrWhiteSpace(request.PcColor) ? host.PcColor : request.PcColor!;
                _config.SaveHost(host with
                {
                    PcName = name[..Math.Min(name.Length, 48)],
                    PcColor = color,
                    PcIcon = string.IsNullOrWhiteSpace(request.PcIcon) ? host.PcIcon : request.PcIcon!,
                    UsbEnabled = request.UsbEnabled ?? host.UsbEnabled,
                    WolEnabled = request.WolEnabled ?? host.WolEnabled,
                    WolPort = request.WolPort is >= 1 and <= 65535 ? request.WolPort!.Value : host.WolPort
                });
                Broadcast(JsonSerializer.SerializeToUtf8Bytes(new
                {
                    v = 1,
                    t = "host.updated",
                    d = new { configRevision = _config.Read().Revision, pcName = name, pcColor = color }
                }, ConfigService.JsonOptions));
                return Results.Json(new { ok = true, host = _identity.Ensure(), ident = _identity.Ident() });
            }
            catch (JsonException) { return Results.BadRequest(); }
        });
        _app.MapPost("/api/admin/host/regenerate", () =>
        {
            _config.RegenerateServerId();
            foreach (var session in _sessions.Values.Where(session => session.IsV2)) session.Socket.Abort();
            return Results.Json(new { ok = true, ident = _identity.Ident() });
        });
        _app.MapGet("/api/admin/wol", () =>
        {
            var host = _identity.Ensure();
            var adapters = NetworkInfo.GetAdapters();
            return Results.Json(new
            {
                enabled = host.WolEnabled,
                port = host.WolPort,
                macs = adapters.Select(a => new { a.Name, a.Description, a.Mac, a.Addresses, a.IsVirtual }).Where(a => a.Mac.Length == 17).ToList(),
                targets = NetworkInfo.GetBroadcastTargets()
            });
        });
        _app.MapPost("/api/admin/wol/test", (WolTestRequest? request) =>
        {
            var host = _identity.Ensure();
            var mac = string.IsNullOrWhiteSpace(request?.Mac) ? NetworkInfo.GetPrimaryMac() : request!.Mac;
            if (string.IsNullOrWhiteSpace(mac)) return Results.Json(new { ok = false, error = "No se encontró una MAC en esta PC." });
            var sent = WakeOnLan.Send(mac, host.WolPort);
            return Results.Json(new { ok = sent, mac, port = host.WolPort, targets = NetworkInfo.GetBroadcastTargets() });
        });
        // --- Spotify (OAuth 2.0 + PKCE, sin Client Secret) ---
        _app.MapGet("/api/admin/spotify", () => Results.Json(_spotify.GetStatus()));
        _app.MapPost("/api/admin/spotify/client-id", async (HttpContext context) =>
        {
            try
            {
                var request = await JsonSerializer.DeserializeAsync<SpotifyClientIdRequest>(context.Request.Body, ConfigService.JsonOptions);
                _spotify.SetClientId(request?.ClientId);
                return Results.Json(_spotify.GetStatus());
            }
            catch (JsonException) { return Results.BadRequest(new { error = "JSON inválido." }); }
            catch (SpotifyException ex) { return Results.BadRequest(new { error = ex.Message }); }
        });
        _app.MapPost("/api/admin/spotify/connect", async (HttpContext context) =>
        {
            try
            {
                var status = await _spotify.LinkAsync(context.RequestAborted);
                return Results.Json(new { ok = true, status });
            }
            catch (SpotifyException ex) { return Results.Json(new { ok = false, error = ex.Message }); }
            catch (HttpRequestException ex) { return Results.Json(new { ok = false, error = $"No se pudo conectar con Spotify: {ex.Message}" }); }
            catch (OperationCanceledException) { return Results.Json(new { ok = false, error = "La vinculación se canceló." }); }
        });
        _app.MapPost("/api/admin/spotify/disconnect", () =>
        {
            _spotify.Unlink();
            return Results.Json(new { ok = true, status = _spotify.GetStatus() });
        });
        _app.MapGet("/api/admin/spotify/now-playing", async (HttpContext context) =>
        {
            try
            {
                var track = await _spotify.GetCurrentlyPlayingAsync(context.RequestAborted);
                return Results.Json(new { ok = true, track });
            }
            catch (SpotifyException ex) { return Results.Json(new { ok = false, error = ex.Message }); }
            catch (HttpRequestException) { return Results.Json(new { ok = false, error = "No se pudo conectar con Spotify." }); }
            catch (OperationCanceledException) { return Results.Json(new { ok = false, error = "Se canceló la consulta." }); }
        });
        _app.MapPost("/api/admin/spotify/command", async (HttpContext context) =>
        {
            try
            {
                var request = await JsonSerializer.DeserializeAsync<SpotifyCommandRequest>(context.Request.Body, ConfigService.JsonOptions);
                var command = (request?.Command ?? "").Trim().ToLowerInvariant();
                var track = await RunSpotifyCommandAsync(command, context.RequestAborted);
                return Results.Json(new { ok = true, track });
            }
            catch (JsonException) { return Results.BadRequest(new { ok = false, error = "JSON inválido." }); }
            catch (SpotifyException ex) { return Results.Json(new { ok = false, error = ex.Message }); }
            catch (HttpRequestException) { return Results.Json(new { ok = false, error = "No se pudo conectar con Spotify." }); }
            catch (OperationCanceledException) { return Results.Json(new { ok = false, error = "Se canceló la acción." }); }
        });

        // --- USB (ADB) ---
        _app.MapGet("/api/admin/usb", async () => Results.Json(await _adb.GetStateAsync()));
        _app.MapPost("/api/admin/usb/enable", async (UsbToggleRequest? request) =>
        {
            _adb.SetEnabled(request?.Enabled ?? false);
            if (request?.Enabled == true) await _adb.EnsureReverseAsync();
            return Results.Json(await _adb.GetStateAsync());
        });
        _app.MapPost("/api/admin/usb/adb-path", (AdbPathRequest? request) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Path) || !File.Exists(request.Path)) return Results.BadRequest(new { error = "Elegí un archivo adb.exe válido." });
            _adb.SetAdbPath(request.Path!);
            return Results.Json(new { ok = true, path = request.Path });
        });
        _app.MapPost("/api/admin/usb/download-adb", () =>
        {
            _ = _adb.DownloadAdbAsync();
            return Results.Json(new { started = true, url = "https://dl.google.com/android/repository/platform-tools-latest-windows.zip" });
        });
        _app.MapPost("/api/admin/usb/approve", async (UsbApproveRequest? request) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Serial)) return Results.BadRequest();
            _adb.SetApproved(request.Serial!, request.Approved);
            if (request.Approved) await _adb.ReverseAsync(request.Serial!);
            return Results.Json(await _adb.GetStateAsync());
        });
        _app.MapPost("/api/admin/usb/reverse", async (SerialRequest? request) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Serial)) return Results.BadRequest();
            return Results.Json(await _adb.ReverseAsync(request.Serial!));
        });
        _app.MapPost("/api/admin/usb/install", async (SerialRequest? request) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Serial)) return Results.BadRequest();
            return Results.Json(await _adb.InstallAsync(request.Serial!));
        });
        _app.MapPost("/api/admin/usb/pair", async (SerialRequest? request) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Serial)) return Results.BadRequest();
            var (secret, expiresAt) = _pairing.CreateAndroidSecret();
            var link = _identity.PairLink(secret, expiresAt, "127.0.0.1");
            return Results.Json(await _adb.OpenPairLinkAsync(request.Serial!, link));
        });

        _app.MapGet("/api/admin/pairing/android", () =>
        {
            var (secret, expiresAt) = _pairing.CreateAndroidSecret();
            var link = _identity.PairLink(secret, expiresAt);
            using var generator = new QRCodeGenerator();
            using var qr = generator.CreateQrCode(link, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(qr).GetGraphic(6);
            return Results.Json(new
            {
                link,
                qrDataUrl = $"data:image/png;base64,{Convert.ToBase64String(png)}",
                expiresAt,
                serverId = _identity.ServerId,
                pcName = _identity.PcName
            });
        });
        _app.MapPost("/api/admin/show-window", () => { StudioLauncher.Open(); return Results.Ok(); });
        _app.MapGet("/api/admin/overview", () => Results.Json(new { config = _config.Read(), ip = GetLanAddress(), ports = new[] { _config.Read().Server.HttpPort, _config.Read().Server.HttpsPort, 47802 }, connectedDevices = _sessions.Count, dataDir = _dataDir, running = true, serverVersion = AppVersion }));
        _app.MapGet("/api/admin/action-schemas", () => Results.Text(_schemas.RawJson, "application/json; charset=utf-8"));
        _app.MapGet("/api/admin/config", () => Results.Json(_config.Read(), ConfigService.JsonOptions));
        _app.MapPost("/api/admin/config", async (HttpContext context) =>
        {
            try
            {
                var updated = await JsonSerializer.DeserializeAsync<AppConfig>(context.Request.Body, ConfigService.JsonOptions);
                if (updated is null) return Results.BadRequest();
                if (updated.Devices == null || updated.Devices.Count == 0)
                {
                    updated = updated with { Devices = _config.Read().Devices };
                }

                var prepared = PrepareConfig(updated);
                if (prepared.Errors.Count > 0)
                {
                    return Results.Json(new { ok = false, errors = prepared.Errors }, statusCode: 400);
                }

                _config.Save(prepared.Config);
                var saved = _config.Read();
                var safeConfig = saved with { Devices = [] };
                BroadcastConfig(saved);
                _context.Reevaluate();
                return Results.Json(new { ok = true, warnings = prepared.Warnings, configRevision = saved.Revision });
            }
            catch (Exception ex)
            {
                return Results.Problem(detail: ex.ToString(), statusCode: 500);
            }
        });
        _app.MapGet("/api/admin/telemetry", () => Results.Json(_telemetry.GetMetrics()));
        _app.MapPost("/api/admin/mode/preview", (ModePreviewRequest request) =>
        {
            var cfg = _config.Read();
            var mode = cfg.Modes.FirstOrDefault(item => item.Id == request.ModeId);
            if (mode is null) return Results.BadRequest(new { code = "mode_not_found", message = "El modo no existe." });
            foreach (var session in _sessions.Values)
            {
                _config.UpdateDevice(session.DeviceId, device => device with { ActiveModeId = mode.Id });
                _context.SetManualMode(session.DeviceId, mode.Id);
            }
            return Results.Json(new { ok = true, modeId = mode.Id });
        });
        _app.MapGet("/api/admin/context", () => Results.Json(new
        {
            process = _context.Process,
            trace = ContextTrace.Enabled,
            epoch = _context.Epoch,
            watcher = WatcherReport(),
            devices = _context.AttachedDevices.Select(id => new
            {
                deviceId = id,
                context = _context.SnapshotFor(id)
            })
        }));
        // E1 → E4 in live form: the panel reads this every couple of seconds.
        _app.MapGet("/api/admin/context/live", () => Results.Json(new
        {
            process = _context.Process,
            trace = ContextTrace.Enabled,
            tracePath = Path.Combine(_dataDir, "logs", "context.trace.log"),
            epoch = _context.Epoch,
            serverVersion = AppVersion,
            watcher = WatcherReport(),
            devices = DevicesReport(),
            events = ContextTrace.Recent(30)
        }));
        // Injects a process as if E1 had seen it: separates detection from delivery.
        _app.MapPost("/api/admin/context/simulate", (SimulateContextRequest? request) =>
        {
            if (string.IsNullOrWhiteSpace(request?.Process))
                return Results.BadRequest(new { code = "process_required", message = "Indicá un proceso, por ejemplo code.exe." });
            var process = ContextResolver.Normalize(request.Process);
            var corr = ContextTrace.NextCorr();
            ContextTrace.Write(corr, "E1 hook.event", $"exe={process} source=simulated");
            _context.OnForeground(process, null, corr);
            return Results.Json(new { ok = true, process, epoch = _context.Epoch, devices = DevicesReport() });
        });
        _app.MapPost("/api/admin/context/trace", (ContextTraceRequest? request) =>
        {
            ContextTrace.Enabled = request?.Enabled ?? !ContextTrace.Enabled;
            return Results.Json(new { ok = true, enabled = ContextTrace.Enabled, path = Path.Combine(_dataDir, "logs", "context.trace.log") });
        });
        _app.MapPost("/api/admin/alert/test", (AlertTestRequest? request) =>
        {
            var severity = request?.Severity is "info" or "warn" or "critical" ? request.Severity : "warn";
            BroadcastAlert(
                severity,
                string.IsNullOrWhiteSpace(request?.Text) ? "Alerta de prueba desde Studio" : request.Text!,
                request?.Metric,
                request?.Value,
                "studio_test",
                true);
            return Results.Json(new { ok = true });
        });
        _app.MapPost("/api/admin/media/source", (MediaSourceRequest request) =>
        {
            var source = (request.Source ?? "auto").Trim();
            if (source.Length > 80) return Results.BadRequest(new { code = "invalid_source" });
            var cfg = _config.Read();
            _config.Save(cfg with { Media = new MediaConfig(source) });
            _ = Task.Run(() => _nowPlaying.RefreshAsync());
            return Results.Json(new { ok = true, source });
        });
        _app.MapGet("/api/admin/scripts", () =>
        {
            var scriptsDir = _scripts.ScriptsDirectory;
            var list = Directory.GetFiles(scriptsDir, "*.vbs")
                .Select(f => new { id = Path.GetFileNameWithoutExtension(f), name = Path.GetFileName(f), file = Path.GetFileName(f) })
                .ToList();
            return Results.Json(list);
        });
        _app.MapPost("/api/admin/scripts/sample", () =>
        {
            var sampleFile = Path.Combine(_scripts.ScriptsDirectory, "ejemplo_hola.vbs");
            if (!File.Exists(sampleFile))
            {
                File.WriteAllText(sampleFile, "MsgBox \"¡Hola desde VexaDeck!\", 64, \"VexaDeck Script\"");
            }
            return Results.Ok(new { file = "ejemplo_hola.vbs" });
        });
        _app.MapPost("/api/admin/scripts/test", (ScriptTestRequest req) =>
        {
            if (string.IsNullOrWhiteSpace(req.File)) return Results.BadRequest();
            var ok = _scripts.RunFile(req.File);
            return ok ? Results.Ok() : Results.BadRequest();
        });
        _app.MapPost("/api/admin/system/open-folder", (OpenFolderRequest req) =>
        {
            var targetDir = req.Target switch
            {
                "logs" => Path.Combine(_dataDir, "logs"),
                "scripts" => Path.Combine(_dataDir, "scripts"),
                "icons" => Path.Combine(_dataDir, "icons"),
                _ => _dataDir
            };
            Directory.CreateDirectory(targetDir);
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{targetDir}\"") { UseShellExecute = true });
            return Results.Ok();
        });
        _app.MapPost("/api/admin/pick-file", (PickFileRequest? req) =>
        {
            var kind = req?.Kind?.ToLowerInvariant() ?? "launch";
            var isScript = kind == "script" || kind == "vbs" || kind == "script.run";

            var filter = isScript
                ? "Scripts VBS (*.vbs)|*.vbs|Todos los archivos (*.*)|*.*"
                : "Programas ejecutables (*.exe;*.lnk;*.bat;*.cmd)|*.exe;*.lnk;*.bat;*.cmd|Todos los archivos (*.*)|*.*";

            var title = isScript
                ? "Seleccionar script .vbs"
                : "Seleccionar programa o archivo";

            var initialDir = isScript
                ? _scripts.ScriptsDirectory
                : Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

            string? selectedPath = null;
            string? pickerError = null;
            var thread = new Thread(() =>
            {
                try
                {
                    using var ofd = new OpenFileDialog
                    {
                        Title = title,
                        Filter = filter,
                        CheckFileExists = true,
                        CheckPathExists = true,
                        Multiselect = false,
                        RestoreDirectory = true,
                        AutoUpgradeEnabled = true,
                        InitialDirectory = Directory.Exists(initialDir) ? initialDir : null
                    };

                    var fg = GetForegroundWindow();
                    IWin32Window? owner = fg != IntPtr.Zero ? new WindowWrapper(fg) : null;
                    if (ofd.ShowDialog(owner) == DialogResult.OK)
                    {
                        selectedPath = ofd.FileName;
                    }
                }
                catch (Exception ex)
                {
                    pickerError = ex.Message;
                }
            });
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            thread.Join();

            if (!string.IsNullOrWhiteSpace(pickerError))
            {
                return Results.Json(new { success = false, error = pickerError });
            }

            if (string.IsNullOrWhiteSpace(selectedPath))
            {
                return Results.Json(new { success = false, cancelled = true });
            }

            var fileName = Path.GetFileName(selectedPath);
            var nameWithoutExt = Path.GetFileNameWithoutExtension(selectedPath);

            if (isScript)
            {
                var targetFile = Path.Combine(_scripts.ScriptsDirectory, fileName);
                if (!string.Equals(Path.GetFullPath(selectedPath), Path.GetFullPath(targetFile), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(selectedPath, targetFile, true);
                }

                return Results.Json(new
                {
                    success = true,
                    path = fileName,
                    fileName = fileName,
                    name = nameWithoutExt,
                    fullPath = selectedPath
                });
            }

            return Results.Json(new
            {
                success = true,
                path = selectedPath,
                fileName = fileName,
                name = nameWithoutExt,
                fullPath = selectedPath
            });
        });
        _app.MapGet("/api/admin/config/export", (HttpContext context) =>
        {
            var json = JsonSerializer.Serialize(_config.Read(), ConfigService.JsonOptions);
            // The Studio saves it as vexadeck-config.json; the header makes the
            // download keep that name even when opened from the panel.
            context.Response.Headers.ContentDisposition = "attachment; filename=\"vexadeck-config.json\"";
            return Results.Text(json, "application/json");
        });
        _app.MapGet("/api/admin/startup", () => Results.Json(new
        {
            enabled = StartupService.IsEnabled(),
            path = StartupService.ExecutablePath
        }));
        _app.MapPost("/api/admin/startup", async (HttpContext context) =>
        {
            using var document = await JsonDocument.ParseAsync(context.Request.Body);
            var enabled = document.RootElement.TryGetProperty("enabled", out var flag) && flag.ValueKind == JsonValueKind.True;
            var ok = StartupService.SetEnabled(enabled);
            return Results.Json(new { ok, enabled = StartupService.IsEnabled() });
        });
        _app.MapGet("/api/admin/pairing", () =>
        {
            var code = _pairing.CreateCode();
            var pairingUrl = $"http://{GetLanAddress()}:{_config.Read().Server.HttpPort}/setup?code={Uri.EscapeDataString(code)}";
            using var generator = new QRCodeGenerator();
            using var qr = generator.CreateQrCode(pairingUrl, QRCodeGenerator.ECCLevel.M);
            var png = new PngByteQRCode(qr).GetGraphic(6);
            return Results.Json(new { pairingUrl, code, qrDataUrl = $"data:image/png;base64,{Convert.ToBase64String(png)}", expiresAt = DateTimeOffset.UtcNow.AddMinutes(5) });
        });
        _app.MapGet("/api/admin/devices", () => Results.Json(_config.Read().Devices.Select(device => new
        {
            device.Id,
            device.Name,
            device.CreatedAt,
            device.LastSeen,
            device.Protocol,
            device.Transport,
            connected = _sessions.ContainsKey(device.Id)
        })));
        _app.MapDelete("/api/admin/devices/{id}", (string id) =>
        {
            if (!_config.RevokeDevice(id)) return Results.NotFound();
            if (_sessions.TryRemove(id, out var session)) session.Socket.Abort();
            return Results.Ok();
        });
        _app.MapPost("/api/pair", (HttpContext context, PairRequest request) =>
        {
            if (context.Connection.LocalPort != _config.Read().Server.HttpsPort) return Results.StatusCode(StatusCodes.Status403Forbidden);
            var result = _pairing.Pair(request.Code ?? "", request.DeviceName ?? "");
            return result is null ? Results.BadRequest(new { code = "invalid_pairing_code", message = "El código expiró o ya fue utilizado. Volvé a escanear el QR." }) : Results.Json(result);
        });
        _app.MapGet("/icons/{file}", (string file, HttpContext context) =>
        {
            var path = _iconService.GetIconPathByHash(file);
            if (path is null) return Results.NotFound();
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            var contentType = Path.GetExtension(path).Equals(".svg", StringComparison.OrdinalIgnoreCase)
                ? "image/svg+xml"
                : "image/png";
            return Results.File(path, contentType);
        });
        _app.MapGet("/api/admin/apps", (string? source) =>
        {
            var result = new List<object>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (source is null or "installed" or "all")
            {
                foreach (var app in _apps.GetInstalled())
                {
                    if (!seen.Add($"i:{app.Name}")) continue;
                    result.Add(new { name = app.Name, launch = app.Launch, source = app.Source, aumid = app.Aumid });
                }
            }

            if (source is null or "running" or "all")
            {
                foreach (var process in Process.GetProcesses())
                {
                    try
                    {
                        var path = process.MainModule?.FileName;
                        if (string.IsNullOrWhiteSpace(path)) continue;
                        if (!seen.Add($"r:{path}")) continue;
                        result.Add(new
                        {
                            name = $"{process.ProcessName} — {Path.GetFileName(path)}",
                            launch = path,
                            source = "running",
                            aumid = (string?)null
                        });
                    }
                    catch { }
                    finally { process.Dispose(); }
                }
            }

            return Results.Json(result);
        });
        _app.MapGet("/api/admin/audio-devices", (string? flow) => Results.Json(_audio.GetDevices(flow ?? "output")));
        _app.MapPost("/api/admin/icon", (IconRequest request) =>
        {
            if (string.IsNullOrWhiteSpace(request.Target)) return Results.BadRequest(new { error = "Falta el archivo o app." });
            var result = _iconService.GetIconUrl(request.Target);
            return result?.Url is null
                ? Results.Json(new { success = false, error = result?.Error ?? "No se pudo extraer el ícono." })
                : Results.Json(new { success = true, icon = result.Url, source = request.Target });
        });
        _app.MapPost("/api/admin/icon/upload", async (HttpContext context) =>
        {
            if (!context.Request.HasFormContentType) return Results.BadRequest(new { error = "Falta el archivo." });
            var form = await context.Request.ReadFormAsync();
            var file = form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) return Results.BadRequest(new { error = "El archivo está vacío." });
            if (file.Length > 2 * 1024 * 1024) return Results.BadRequest(new { error = "La imagen supera 2 MB." });
            await using var stream = file.OpenReadStream();
            var result = _iconService.SaveImage(stream, file.FileName);
            return result.Url is null
                ? Results.Json(new { success = false, error = result.Error })
                : Results.Json(new { success = true, icon = result.Url });
        });
        _app.MapGet("/api/admin/processes", () =>
        {
            var list = Process.GetProcesses()
                .Where(p => !string.IsNullOrEmpty(p.ProcessName))
                .Select(p =>
                {
                    try
                    {
                        var path = "";
                        try { path = p.MainModule?.FileName ?? ""; } catch { }
                        var title = "";
                        try { title = p.MainWindowTitle; } catch { }
                        var iconUrl = !string.IsNullOrEmpty(path) ? _iconService.GetOrExtractIcon(path) : null;
                        return new { id = p.Id, name = p.ProcessName.ToLowerInvariant() + ".exe", title, path, icon = iconUrl };
                    }
                    catch
                    {
                        return new { id = p.Id, name = p.ProcessName.ToLowerInvariant() + ".exe", title = "", path = "", icon = (string?)null };
                    }
                })
                .GroupBy(p => p.name)
                .Select(g => g.First())
                .OrderBy(p => p.name)
                .ToList();
            return Results.Json(list);
        });
        _app.MapGet("/media/art", () =>
        {
            var art = _nowPlaying.GetCurrentThumbnail();
            if (art is null || art.Length == 0) return Results.NotFound();
            return Results.File(art, "image/jpeg");
        });
        _app.MapGet("/media/art/{file}", (string file, HttpContext context) =>
        {
            var path = _nowPlaying.GetArtPath(Path.GetFileNameWithoutExtension(file));
            if (path is null) return Results.NotFound();
            context.Response.Headers.CacheControl = "public, max-age=31536000, immutable";
            return Results.File(path, "image/jpeg");
        });
        _app.Map("/ws", HandleWebSocketAsync);
        _app.Map("/ws2", HandleWebSocketV2Async);
        await _app.StartAsync(_stop.Token);
        _certificateWatcher = _certificates.WatchNetworkChangesAsync(_stop.Token);
        _telemetryLoop = RunTelemetryLoopAsync(_stop.Token);
        _audioSessionsLoop = RunAudioSessionsLoopAsync(_stop.Token);

        var host = _identity.Ensure();
        _mdns = new MdnsAdvertiser(host.PcName ?? Environment.MachineName, host.ServerId, _config.Read().Server.HttpPort, NetworkInfo.GetLanAddresses());
        _mdns.Start();
    }

    /// <summary>
    /// Pushes the per-app mixer state once a second while a phone is connected.
    /// Peak levels move constantly, so this is a separate, cheaper loop than the
    /// hardware telemetry one.
    /// </summary>
    private async Task RunAudioSessionsLoopAsync(CancellationToken token)
    {
        var last = "";
        var lastCount = -1;
        while (!token.IsCancellationRequested)
        {
            try
            {
                await Task.Delay(1000, token);
                if (_sessions.IsEmpty) continue;
                var apps = _audio.GetAppSessions();
                if (apps.Count != lastCount)
                {
                    lastCount = apps.Count;
                    var names = string.Join(", ", apps.Select(app => $"{app.Process}{(app.Active ? "*" : "")}"));
                    AppLog.Info($"Mixer: {apps.Count} app(s) con audio: {names}");
                }
                var payload = JsonSerializer.Serialize(new
                {
                    v = 3,
                    t = "audio.sessions",
                    d = new { apps }
                }, ConfigService.JsonOptions);
                if (payload == last) continue;
                last = payload;
                Broadcast(Encoding.UTF8.GetBytes(payload));
            }
            catch (OperationCanceledException) { break; }
            catch (Exception ex) { AppLog.Warn($"Mixer: {ex.Message}"); }
        }
    }

    private async Task RunTelemetryLoopAsync(CancellationToken token)
    {
        var lastMediaPush = DateTimeOffset.MinValue;
        while (!token.IsCancellationRequested)
        {
            try
            {
                var interval = Math.Max(250, _config.Read().Server.TelemetryIntervalMs);
                await Task.Delay(interval, token);
                // E3: nobody watching (no phone, no panel request) means no sensor polling either.
                if (_sessions.IsEmpty) continue;

                var cfg = _config.Read();
                var metrics = _telemetry.GetMetrics();
                var ts = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

                EvaluateAlerts(cfg, metrics);

                var now = DateTimeOffset.UtcNow;
                var pushMedia = (now - lastMediaPush).TotalSeconds >= 5;
                if (pushMedia) lastMediaPush = now;
                var media = pushMedia ? _nowPlaying.CurrentState : null;

                foreach (var session in _sessions.Values)
                {
                    if (session.IsPaused || session.Socket.State != System.Net.WebSockets.WebSocketState.Open) continue;
                    var modeId = session.IsV2 ? _context.SnapshotFor(session.DeviceId)?.ModeId ?? cfg.DefaultModeId : cfg.DefaultModeId;
                    var filtered = session.IsV2 ? FilterMetrics(metrics, cfg, modeId) : metrics;
                    var payload = JsonSerializer.Serialize(new
                    {
                        v = session.IsV2 ? 3 : 1,
                        t = "telemetry",
                        d = new { ts, m = filtered }
                    }, ConfigService.JsonOptions);

                    // The writer queue keeps at most one telemetry frame pending; a
                    // slow phone loses sensor frames but never a context change (J7).
                    SendSession(session, payload, OutboundKind.Telemetry, "telemetry");

                    if (media is not null)
                    {
                        var mediaPayload = JsonSerializer.Serialize(new
                        {
                            v = 3,
                            t = "media.state",
                            d = media
                        }, ConfigService.JsonOptions);
                        SendSession(session, mediaPayload, OutboundKind.Telemetry, "media.state");
                    }
                }
            }
            catch (OperationCanceledException) { break; }
            catch { }
        }
    }

    /// <summary>
    /// v3 clients only receive the metrics used by their active mode. The frozen
    /// PWA keeps receiving the full dictionary so its old widgets keep working.
    /// </summary>
    private static Dictionary<string, object> FilterMetrics(
        Dictionary<string, object> metrics,
        AppConfig config,
        string? activeModeId)
    {
        // The resolver's mode is the one the PC actually switched to; the device
        // record only remembers manual picks and goes stale after an auto switch.
        var mode = config.Modes.FirstOrDefault(item => item.Id == activeModeId)
                   ?? config.Modes.FirstOrDefault(item => item.Id == config.DefaultModeId)
                   ?? config.Modes.FirstOrDefault();
        if (mode is null) return metrics;

        var wanted = new HashSet<string>(mode.TelemetryBar ?? [], StringComparer.OrdinalIgnoreCase);
        foreach (var widget in mode.Home?.Widgets ?? [])
        {
            if (widget.Type != "telemetry") continue;
            foreach (var metric in ParamReader.GetStringList(widget.Config, "metrics"))
            {
                wanted.Add(metric);
            }
        }

        return metrics
            .Where(pair => wanted.Contains(pair.Key))
            .ToDictionary(pair => pair.Key, pair => pair.Value);
    }

    private static string MetricLabel(string metric) => metric switch
    {
        "cpu.load" => "CPU",
        "cpu.temp" => "CPU",
        "gpu.load" => "GPU",
        "gpu.temp" => "GPU",
        "gpu.vram" => "VRAM",
        "ram.used" => "RAM",
        "disk.usage" => "Disco",
        "net.down" => "Red ↓",
        "net.up" => "Red ↑",
        "ping.app" => "Ping",
        "ping.internet" => "Internet",
        _ => metric
    };

    private static string MetricUnit(string metric) =>
        metric.EndsWith(".temp", StringComparison.OrdinalIgnoreCase) ? " °C" :
        metric.EndsWith(".load", StringComparison.OrdinalIgnoreCase) ||
        metric.EndsWith(".used", StringComparison.OrdinalIgnoreCase) ||
        metric.EndsWith(".usage", StringComparison.OrdinalIgnoreCase) ? " %" :
        metric.StartsWith("ping.", StringComparison.OrdinalIgnoreCase) ? " ms" : "";

    private void EvaluateAlerts(AppConfig config, Dictionary<string, object> metrics)
    {
        if (config.Alerts.Count == 0) return;
        var now = DateTimeOffset.UtcNow;

        foreach (var rule in config.Alerts)
        {
            if (!metrics.TryGetValue(rule.Metric, out var raw)) continue;
            var value = raw switch
            {
                double d => d,
                float f => f,
                int i => i,
                long l => l,
                JsonElement e when e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var parsed) => parsed,
                _ => double.TryParse(ParamReader.AsString(raw), System.Globalization.NumberStyles.Any,
                    System.Globalization.CultureInfo.InvariantCulture, out var parsed) ? parsed : double.NaN
            };
            if (double.IsNaN(value)) continue;

            var matches = rule.Op switch
            {
                "<" => value < rule.Value,
                "<=" => value <= rule.Value,
                "==" => Math.Abs(value - rule.Value) < 0.001,
                ">=" => value >= rule.Value,
                _ => value > rule.Value
            };

            if (!matches)
            {
                _alertState.Remove(rule.Id);
                continue;
            }

            if (!_alertState.TryGetValue(rule.Id, out var state))
            {
                _alertState[rule.Id] = (now, null);
                continue;
            }

            if ((now - state.Since).TotalSeconds < Math.Max(0, rule.ForSeconds)) continue;
            if (state.LastFired is { } last && (now - last).TotalSeconds < Math.Max(1, rule.CooldownSec)) continue;

            _alertState[rule.Id] = (state.Since, now);
            var text = $"{MetricLabel(rule.Metric)} {Math.Round(value)}{MetricUnit(rule.Metric)}";
            BroadcastAlert(rule.Severity, text, rule.Metric, Math.Round(value, 1), rule.Id, rule.Banner);
        }
    }

    private void BroadcastAlert(string severity, string text, string? metric, double? value, string alertId, bool banner = true)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(new
        {
            v = 3,
            t = "alert",
            d = new { alertId, severity, metric, text, value, banner }
        }, ConfigService.JsonOptions);
        Broadcast(payload);
    }

    private async Task HandleWebSocketAsync(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        var buffer = new byte[64 * 1024];
        string? deviceId = null;
        while (socket.State == System.Net.WebSockets.WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
        {
            using var message = new MemoryStream();
            System.Net.WebSockets.WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), context.RequestAborted);
                if (result.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) { await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.NormalClosure, null, CancellationToken.None); return; }
                if (message.Length + result.Count > 64 * 1024) { await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.MessageTooBig, "Mensaje excede 64 KB", CancellationToken.None); return; }
                message.Write(buffer, 0, result.Count);
            } while (!result.EndOfMessage);
            try
            {
                using var json = JsonDocument.Parse(message.ToArray());
                var kind = json.RootElement.GetProperty("t").GetString();
                var id = json.RootElement.TryGetProperty("id", out var correlation) ? correlation.GetString() : null;
                object? response = null;
                if (kind == "hello")
                {
                    var data = json.RootElement.GetProperty("d");
                    var token = data.TryGetProperty("token", out var tokenValue) ? tokenValue.GetString() : null;
                    var device = token is null ? null : _config.FindDeviceByToken(token);
                    if (device is null)
                    {
                        await socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(new { v = 1, t = "error", id, d = new { code = "unauthorized", message = "Este dispositivo no está emparejado." } })), System.Net.WebSockets.WebSocketMessageType.Text, true, context.RequestAborted);
                        await socket.CloseAsync(System.Net.WebSockets.WebSocketCloseStatus.PolicyViolation, "Dispositivo no emparejado", CancellationToken.None);
                        return;
                    }
                    deviceId = device.Id;
                    var session = new ClientSession { DeviceId = deviceId, Socket = socket, IsPaused = false };
                    if (_sessions.TryRemove(deviceId, out var previous)) previous.Socket.Abort();
                    _sessions[deviceId] = session;
                    _context.Attach(deviceId, device.ActiveModeId);
                    _config.TouchDevice(deviceId);
                    response = new { v = 1, t = "welcome", id, d = BuildWelcomePayload(deviceId: deviceId, legacy: true) };
                }
                else if (kind == "ping" && deviceId is not null)
                {
                    response = new { v = 1, t = "pong", id, d = json.RootElement.TryGetProperty("d", out var data) ? data : default };
                }
                else if (kind == "profile.pin" && deviceId is not null)
                {
                    var data = json.RootElement.GetProperty("d");
                    var profileId = data.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    _context.Pin(deviceId, profileId);
                }
                else if (kind == "profile.select" && deviceId is not null)
                {
                    var data = json.RootElement.GetProperty("d");
                    var profileId = data.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    if (!string.IsNullOrWhiteSpace(profileId)) _context.SelectBoard(deviceId, profileId);
                }
                else if (kind == "profile.builtIn" && deviceId is not null)
                {
                    var data = json.RootElement.GetProperty("d");
                    var profileId = data.TryGetProperty("profileId", out var p) && p.ValueKind == JsonValueKind.String ? p.GetString() : null;
                    var enabled = data.TryGetProperty("enabled", out var en) && en.ValueKind == JsonValueKind.True;
                    SetBuiltInProfile(profileId, enabled);
                }
                else if (kind == "clipboard.send" && deviceId is not null)
                {
                    var data = json.RootElement.GetProperty("d");
                    var text = data.TryGetProperty("text", out var t) ? t.GetString() : null;
                    var paste = data.TryGetProperty("paste", out var p) && p.GetBoolean();
                    if (!string.IsNullOrEmpty(text))
                    {
                        _clipboard.SetText(text);
                        if (paste)
                        {
                            Thread.Sleep(50);
                            _input.SendHotkey(["ctrl", "v"]);
                        }
                    }
                }
                else if (kind == "clipboard.getHistory" && deviceId is not null)
                {
                    var history = _config.Read().Clipboard.Enabled ? _clipboard.GetHistory() : [];
                    response = new { v = 1, t = "clipboard.history", id, d = new { items = history } };
                }
                else if (kind == "action" && deviceId is not null)
                {
                    var data = json.RootElement.GetProperty("d");
                    var buttonId = data.TryGetProperty("buttonId", out var b) ? b.GetString() ?? "" : "";
                    var val = data.TryGetProperty("value", out var v) ? v : default;
                    var actionError = ExecuteAction(buttonId, val, data);
                    if (actionError is not null)
                    {
                        response = new { v = 1, t = "error", id, d = new { code = "action_failed", message = actionError } };
                    }
                }
                else if (kind == "telemetry.pause" && deviceId is not null)
                {
                    if (_sessions.TryGetValue(deviceId, out var session)) session.IsPaused = true;
                }
                else if (kind == "telemetry.resume" && deviceId is not null)
                {
                    if (_sessions.TryGetValue(deviceId, out var session)) session.IsPaused = false;
                }
                else if (kind == "layout.reorder" && deviceId is not null)
                {
                    var data = json.RootElement.GetProperty("d");
                    var profId = data.TryGetProperty("profileId", out var p) ? p.GetString() : null;
                    var pageId = data.TryGetProperty("pageId", out var pg) ? pg.GetString() : null;
                    if (profId is not null && pageId is not null && data.TryGetProperty("buttons", out var btnsElement))
                    {
                        var cfg = _config.Read();
                        var prof = cfg.Boards.FirstOrDefault(x => x.Id == profId);
                        if (prof is not null)
                        {
                            var page = prof.Pages.FirstOrDefault(x => x.Id == pageId);
                            if (page is not null)
                            {
                                var newButtons = JsonSerializer.Deserialize<List<ButtonConfig>>(btnsElement.GetRawText(), ConfigService.JsonOptions);
                                if (newButtons is not null)
                                {
                                    newButtons = newButtons.Select(NormalizeIncomingIcon).ToList();
                                    var updatedPages = prof.Pages.Select(pgItem => pgItem.Id == pageId ? pgItem with { Buttons = newButtons } : pgItem).ToList();
                                    var updatedBoards = cfg.Boards.Select(pItem => pItem.Id == profId ? pItem with { Pages = updatedPages } : pItem).ToList();
                                    var updatedConfig = cfg with { Boards = updatedBoards };
                                    _config.Save(updatedConfig);
                                    BroadcastConfig(_config.Read());
                                    response = new { v = 1, t = "layout.reordered", id, d = new { ok = true } };
                                }
                            }
                        }
                    }
                }
                else
                {
                    response = new { v = 1, t = "error", id, d = new { code = deviceId is null ? "unauthorized" : "unsupported_message", message = deviceId is null ? "Primero autenticá el dispositivo." : "Mensaje no disponible todavía." } };
                }

                if (response is not null)
                {
                    await socket.SendAsync(new ArraySegment<byte>(JsonSerializer.SerializeToUtf8Bytes(response, ConfigService.JsonOptions)), System.Net.WebSockets.WebSocketMessageType.Text, true, context.RequestAborted);
                }
            }
            catch (JsonException) { }
            catch (KeyNotFoundException) { }
        }
        if (deviceId is not null && _sessions.TryGetValue(deviceId, out var current) && ReferenceEquals(current.Socket, socket))
        {
            _sessions.TryRemove(deviceId, out _);
            _context.Detach(deviceId);
        }
    }

    private object WatcherReport()
    {
        var stats = _foregroundWatcher.Stats;
        return new
        {
            hookInstalled = stats.HookInstalled,
            events = stats.Events,
            lastEventAt = stats.LastEventAt,
            pollFallback = stats.PollFallback,
            lastError = stats.LastError
        };
    }

    private object[] DevicesReport() => _sessions.Values.Select(session => new
    {
        deviceId = session.DeviceId,
        connection = session.ConnId,
        clientVersion = session.ClientVersion,
        caps = session.Caps,
        contextCap = session.ContextCap,
        queue = session.Outbox.Depth,
        droppedTelemetry = session.Outbox.DroppedTelemetry,
        sent = session.Outbox.Sent,
        lastAck = session.LastAck,
        context = _context.SnapshotFor(session.DeviceId)
    }).ToArray();

    private object BuildWelcomePayload(bool inlineIcons = false, string? deviceId = null, bool legacy = false)
    {
        var cfg = _config.Read();
        // La app Android sirve su HTML desde file:///android_asset: las rutas
        // /icons/... apuntarían al paquete local, así que ahí van embebidas.
        if (inlineIcons) cfg = InlineIcons(cfg);
        var host = _identity.Ensure();
        var media = _nowPlaying.CurrentState;
        // The context computed for THIS phone right now, never a stored mode.
        var snapshot = deviceId is null ? null : _context.SnapshotFor(deviceId);
        var activeBoardId = snapshot?.BoardId ?? cfg.DefaultBoardId;
        var activeModeId = snapshot?.ModeId ?? cfg.DefaultModeId;
        if (string.IsNullOrWhiteSpace(activeModeId) || cfg.Modes.All(mode => mode.Id != activeModeId))
        {
            activeModeId = cfg.DefaultModeId;
        }
        return new
        {
            config = legacy ? (object)LegacyConfig(cfg with { Devices = [] }) : cfg with { Devices = [] },
            activeProfileId = activeBoardId,
            activeBoardId,
            activeProcess = snapshot?.Process ?? _context.Process ?? "",
            activeProcessTitle = _foregroundTitle,
            activeModeId,
            context = snapshot is null ? null : ContextPayload(snapshot),
            pinned = snapshot?.Pinned ?? false,
            states = _audio.GetInitialStates(),
            clipboard = cfg.Clipboard.Enabled ? _clipboard.GetHistory().FirstOrDefault()?.Text : null,
            nowPlaying = new
            {
                title = media.Title,
                artist = media.Artist,
                playing = media.IsPlaying,
                artUrl = media.ArtUrl,
                app = media.App
            },
            media,
            serverVersion = AppVersion,
            epoch = _context.Epoch,
            serverId = host.ServerId,
            pcName = host.PcName,
            pcColor = host.PcColor,
            pcIcon = host.PcIcon,
            // Used by the phone to send a wake-on-LAN packet when this PC is off.
            mac = NetworkInfo.GetPrimaryMac(),
            configRevision = cfg.Revision,
            protocol = new[] { 1, 2, 3 },
            caps = new[] { "signed-v2", "multi-pc", "ident", "resync", "usb-adb", "wake", "modes", "widgets", "media", "context" }
        };
    }

    /// <summary>
    /// The frozen PWA reads <c>profiles</c>/<c>defaultProfileId</c>. v3 renamed
    /// them to boards, so v1 payloads carry both keys.
    /// </summary>
    private static JsonObject LegacyConfig(AppConfig config)
    {
        var node = JsonSerializer.SerializeToNode(config, ConfigService.JsonOptions) as JsonObject ?? [];
        if (node["boards"] is { } boards) node["profiles"] = boards.DeepClone();
        node["defaultProfileId"] = config.DefaultBoardId;
        return node;
    }

    private async Task HandleWebSocketV2Async(HttpContext context)
    {
        if (!context.WebSockets.IsWebSocketRequest) { context.Response.StatusCode = 400; return; }
        using var socket = await context.WebSockets.AcceptWebSocketAsync();
        ClientSession? session = null;
        try
        {
            using var first = await ReceiveJsonAsync(socket, context.RequestAborted);
            if (first is null) return;
            var type = first.RootElement.TryGetProperty("t", out var tEl) ? tEl.GetString() : null;

            if (type == "pair2")
            {
                if (!await HandlePair2Async(socket, first.RootElement, context.RequestAborted)) return;
                using var hello = await ReceiveJsonAsync(socket, context.RequestAborted);
                if (hello is null) return;
                var helloType = hello.RootElement.TryGetProperty("t", out var ht) ? ht.GetString() : null;
                if (helloType != "hello2") { await CloseAsync(socket, 4400, "hello2 expected"); return; }
                session = await AuthenticateV2Async(socket, hello.RootElement, context.RequestAborted);
            }
            else if (type == "hello2")
            {
                session = await AuthenticateV2Async(socket, first.RootElement, context.RequestAborted);
            }
            else
            {
                await CloseAsync(socket, 4400, "pair2 or hello2 expected");
                return;
            }

            if (session is null) return;

            if (_sessions.TryRemove(session.DeviceId, out var previousSession)) { try { previousSession.Socket.Abort(); } catch { } }
            _sessions[session.DeviceId] = session;
            session.Writer = Task.Run(() => RunWriterAsync(session, _stop.Token));
            var storedDevice = _config.FindDeviceById(session.DeviceId);
            _context.Attach(session.DeviceId, storedDevice?.ActiveModeId);

            var welcome = JsonSerializer.Serialize(new { v = 2, t = "welcome", id = (string?)null, d = BuildWelcomePayload(inlineIcons: true, deviceId: session.DeviceId) }, ConfigService.JsonOptions);
            // The welcome is frame #1 on the wire: the client verifies the MAC with it.
            SendSession(session, welcome, OutboundKind.Control, "welcome");
            _config.UpdateDevice(session.DeviceId, device => device with { LastSeen = DateTimeOffset.UtcNow, Transport = "lan" });
            AppLog.Info($"Conexión v3: {session.DeviceId} ({session.ClientVersion}) caps=[{string.Join(",", session.Caps)}] conn={session.ConnId}");

            while (socket.State == System.Net.WebSockets.WebSocketState.Open && !context.RequestAborted.IsCancellationRequested)
            {
                using var envelope = await ReceiveJsonAsync(socket, context.RequestAborted);
                if (envelope is null) break;
                if (session.Inbound is null || !session.Inbound.TryUnwrap(envelope.RootElement, out var payload) || payload is null)
                {
                    await CloseAsync(socket, 4401, "invalid signature");
                    break;
                }

                JsonDocument inner;
                try { inner = JsonDocument.Parse(payload); }
                catch (JsonException) { continue; }

                using (inner)
                {
                    var kind = inner.RootElement.TryGetProperty("t", out var k) ? k.GetString() : null;
                    if (kind == "view")
                    {
                        var active = inner.RootElement.TryGetProperty("d", out var viewData) &&
                                     viewData.TryGetProperty("active", out var activeElement) &&
                                     activeElement.ValueKind == JsonValueKind.True;
                        session.IsPaused = !active;
                        continue;
                    }
                    if (kind == "resync")
                    {
                        var resync = JsonSerializer.Serialize(new { v = 2, t = "welcome", id = (string?)null, d = BuildWelcomePayload(inlineIcons: true, deviceId: session.DeviceId) }, ConfigService.JsonOptions);
                        await SendSessionAsync(session, resync, context.RequestAborted);
                        continue;
                    }

                    var response = HandleV2Message(session, inner.RootElement);
                    if (response is not null)
                    {
                        await SendSessionAsync(session, JsonSerializer.Serialize(response, ConfigService.JsonOptions), context.RequestAborted);
                    }
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (System.Net.WebSockets.WebSocketException) { }
        catch (Exception ex) { AppLog.Warn($"ws2: {ex.Message}"); }
        finally
        {
            if (session is not null && _sessions.TryGetValue(session.DeviceId, out var current) && ReferenceEquals(current.Socket, socket))
            {
                _sessions.TryRemove(session.DeviceId, out _);
                _context.Detach(session.DeviceId);
            }
            session?.Outbox.Complete();
        }
    }

    private async Task<bool> HandlePair2Async(System.Net.WebSockets.WebSocket socket, JsonElement root, CancellationToken token)
    {
        if (!root.TryGetProperty("d", out var data)) { await CloseAsync(socket, 4400, "missing pair2 data"); return false; }
        var deviceId = ReadString(data, "deviceId");
        var deviceName = ReadString(data, "deviceName");
        var nonceC = ReadString(data, "nonceC");
        var proof = ReadString(data, "proof");
        var host = _identity.Ensure();

        if (string.IsNullOrWhiteSpace(deviceId) || string.IsNullOrWhiteSpace(deviceName) ||
            string.IsNullOrWhiteSpace(nonceC) || string.IsNullOrWhiteSpace(proof) || deviceName.Length > 64)
        {
            await SendPlainAsync(socket, new { v = 2, t = "pair2err", d = new { code = "invalid_request", message = "Faltan datos de emparejamiento." } }, token);
            await CloseAsync(socket, 4400, "invalid request");
            return false;
        }

        var secret = _pairing.VerifyAndroidPairing(host.ServerId, deviceId, nonceC, proof);
        if (secret is null)
        {
            await SendPlainAsync(socket, new { v = 2, t = "pair2err", d = new { code = "invalid_pairing", message = "El código venció o ya se usó. Generá otro en la PC." } }, token);
            await CloseAsync(socket, 4401, "invalid pairing");
            return false;
        }

        var nonceS = V2.RandomB64(16);
        var deviceKey = V2.Hkdf(V2.FromB64Url(secret), Encoding.UTF8.GetBytes(deviceId),
            $"vexadeck-device-key|{host.ServerId}|{nonceC}|{nonceS}", 32);
        var protectedKey = Dpapi.Protect(V2.B64Url(deviceKey));
        if (protectedKey is null)
        {
            await SendPlainAsync(socket, new { v = 2, t = "pair2err", d = new { code = "key_storage_failed", message = "No se pudo guardar la clave del celular." } }, token);
            await CloseAsync(socket, 1011, "key storage failed");
            return false;
        }

        _config.AddDevice(new DeviceConfig(
            deviceId, deviceName.Trim(), string.Empty, DateTimeOffset.UtcNow, DateTimeOffset.UtcNow,
            protectedKey, 2, "lan", "android"));
        await SendPlainAsync(socket, new { v = 2, t = "pair2ok", d = new { nonceS } }, token);
        AppLog.Info($"Android emparejado: {deviceName.Trim()}");
        return true;
    }

    private async Task<ClientSession?> AuthenticateV2Async(System.Net.WebSockets.WebSocket socket, JsonElement root, CancellationToken token)
    {
        if (!root.TryGetProperty("d", out var data))
        {
            await CloseAsync(socket, 4400, "missing hello2 data");
            return null;
        }
        var deviceId = ReadString(data, "deviceId");
        var nonceC = ReadString(data, "nonceC");
        var clientVersion = ReadString(data, "clientVersion") ?? "";
        var clientBuild = ReadString(data, "build") ?? "";
        var caps = data.TryGetProperty("caps", out var capsElement) && capsElement.ValueKind == JsonValueKind.Array
            ? capsElement.EnumerateArray().Select(item => item.GetString() ?? "").ToList()
            : [];
        var device = string.IsNullOrWhiteSpace(deviceId) ? null : _config.FindDeviceById(deviceId);
        var keyText = device?.DeviceKeyProtected is null ? null : Dpapi.Unprotect(device.DeviceKeyProtected);

        if (device is null || keyText is null || string.IsNullOrWhiteSpace(nonceC))
        {
            await SendPlainAsync(socket, new { v = 2, t = "error", d = new { code = "unauthorized", message = "Este celular no está emparejado con esta PC." } }, token);
            await CloseAsync(socket, 4403, "unauthorized");
            return null;
        }

        var host = _identity.Ensure();
        var deviceKey = V2.FromB64Url(keyText);
        var nonceS = V2.RandomB64(16);
        await SendPlainAsync(socket, new { v = 2, t = "challenge", d = new { serverId = host.ServerId, nonceS } }, token);

        using var auth = await ReceiveJsonAsync(socket, token);
        if (auth is null)
        {
            await CloseAsync(socket, 4401, "auth expected");
            return null;
        }
        var proof = auth.RootElement.TryGetProperty("d", out var authData) ? ReadString(authData, "proof") : null;
        var expected = V2.HmacB64(deviceKey, $"auth|{host.ServerId}|{nonceS}|{nonceC}");
        if (string.IsNullOrWhiteSpace(proof) || !V2.FixedEquals(expected, proof))
        {
            await SendPlainAsync(socket, new { v = 2, t = "error", d = new { code = "unverified", message = "No se pudo verificar esta PC." } }, token);
            await CloseAsync(socket, 4401, "auth failed");
            return null;
        }

        var sessionKey = V2.Hmac(deviceKey, $"sess|{host.ServerId}|{nonceS}|{nonceC}");
        return new ClientSession
        {
            DeviceId = device.Id,
            Socket = socket,
            IsV2 = true,
            ContextCap = caps.Contains("context", StringComparer.OrdinalIgnoreCase),
            Caps = caps,
            ClientVersion = string.IsNullOrWhiteSpace(clientBuild) ? clientVersion : $"{clientVersion} ({clientBuild})",
            Outbound = new SignedChannel(sessionKey, "s2c"),
            Inbound = new SignedChannel(sessionKey, "c2s")
        };
    }

    /// <summary>"chrome.exe" → "Chrome" for the phone widgets.</summary>
    private static string PrettyProcess(string process)
    {
        if (string.IsNullOrWhiteSpace(process)) return "";
        var name = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process[..^4] : process;
        if (name.Length == 0) return process;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    private object? HandleV2Message(ClientSession session, JsonElement root)
    {
        var kind = root.TryGetProperty("t", out var tEl) ? tEl.GetString() : null;
        var id = root.TryGetProperty("id", out var idEl) ? idEl.GetString() : null;
        var hasData = root.TryGetProperty("d", out var data);

        switch (kind)
        {
            case "ping":
                return new { v = 2, t = "pong", id, d = hasData ? data : default };

            case "context.ack":
            {
                var ack = ContextProtocol.ParseAck(root);
                session.LastAck = ack;
                var epochMatch = _context.Ack(session.DeviceId, ack);
                ContextTrace.Write(
                    session.LastContextCorr,
                    "E4 ack",
                    $"device={session.DeviceId} conn={session.ConnId} epoch={ack.Epoch} seq={ack.Seq} applied={ack.Applied.ToString().ToLowerInvariant()} board={ack.BoardId} mode={ack.ModeId} reason={ack.Reason ?? ""} epochMatch={epochMatch.ToString().ToLowerInvariant()}",
                    ack.Applied && epochMatch);
                return null;
            }

            case "mode.set":
            {
                var modeId = hasData ? ReadString(data, "modeId") : null;
                ContextTrace.Write(ContextTrace.NextCorr(), "E2 mode.set", $"device={session.DeviceId} conn={session.ConnId} mode={modeId}");
                var cfg = _config.Read();
                if (string.IsNullOrWhiteSpace(modeId) || cfg.Modes.All(mode => mode.Id != modeId))
                {
                    return new { v = 3, t = "error", id, d = new { code = "mode_not_found", message = "El modo elegido ya no existe." } };
                }
                var snapshot = _context.SetManualMode(session.DeviceId, modeId);
                _config.UpdateDevice(session.DeviceId, device => device with { ActiveModeId = modeId });
                return snapshot is null
                    ? new { v = 3, t = "error", id, d = new { code = "unknown_device", message = "El dispositivo no está conectado." } }
                    : new { v = 3, t = "context.changed", id, d = ContextPayload(snapshot) };
            }

            case "board.pin":
            {
                var boardId = hasData ? ReadString(data, "boardId") : null;
                var snapshot = _context.Pin(session.DeviceId, string.IsNullOrWhiteSpace(boardId) ? null : boardId);
                return snapshot is null
                    ? new { v = 3, t = "error", id, d = new { code = "unknown_board", message = "La botonera elegida ya no existe." } }
                    : new { v = 3, t = "context.changed", id, d = ContextPayload(snapshot) };
            }

            case "media.cmd":
            {
                if (!hasData) return null;
                var command = ReadString(data, "cmd") ?? "";
                double? value = null;
                if (data.TryGetProperty("value", out var valueElement) && valueElement.ValueKind == JsonValueKind.Number)
                {
                    value = valueElement.GetDouble();
                }
                _ = Task.Run(async () =>
                {
                    await _nowPlaying.ExecuteAsync(command, value);
                    await Task.Delay(120);
                    await _nowPlaying.RefreshAsync();
                });
                return null;
            }

            case "profile.pin":
            {
                var profileId = hasData ? ReadString(data, "profileId") : null;
                _context.Pin(session.DeviceId, profileId);
                return null;
            }

            case "profile.select":
            {
                var profileId = hasData ? ReadString(data, "profileId") : null;
                if (!string.IsNullOrWhiteSpace(profileId)) _context.SelectBoard(session.DeviceId, profileId);
                return null;
            }

            case "profile.builtIn":
            {
                if (!hasData) return null;
                var profileId = ReadString(data, "profileId");
                var enabled = data.TryGetProperty("enabled", out var enabledElement) && enabledElement.ValueKind == JsonValueKind.True;
                SetBuiltInProfile(profileId, enabled);
                return null;
            }

            case "clipboard.send":
            {
                if (!hasData) return null;
                var text = ReadString(data, "text");
                var paste = data.TryGetProperty("paste", out var pasteEl) && pasteEl.ValueKind == JsonValueKind.True;
                if (!string.IsNullOrEmpty(text))
                {
                    _clipboard.SetText(text);
                    if (paste)
                    {
                        Thread.Sleep(50);
                        _input.SendHotkey(["ctrl", "v"]);
                    }
                }
                return null;
            }

            case "clipboard.getHistory":
                return new { v = 2, t = "clipboard.history", id, d = new { items = _config.Read().Clipboard.Enabled ? _clipboard.GetHistory() : new List<ClipboardItem>() } };

            case "audio.sessions":
                return new { v = 3, t = "audio.sessions", id, d = new { apps = _audio.GetAppSessions() } };

            case "audio.app":
            {
                if (!hasData) return null;
                var process = ReadString(data, "process");
                if (string.IsNullOrWhiteSpace(process)) return null;
                if (data.TryGetProperty("volume", out var volumeElement) && volumeElement.ValueKind == JsonValueKind.Number)
                {
                    _audio.SetAppVolume(process, (float)volumeElement.GetDouble());
                }
                if (data.TryGetProperty("mute", out var muteElement) &&
                    muteElement.ValueKind is JsonValueKind.True or JsonValueKind.False)
                {
                    _audio.SetAppMute(process, muteElement.ValueKind == JsonValueKind.True);
                }
                return null;
            }

            case "action":
            {
                if (!hasData) return null;
                var buttonId = ReadString(data, "buttonId") ?? "";
                var value = data.TryGetProperty("value", out var valEl) ? valEl : default;
                var error = ExecuteAction(buttonId, value, data);
                if (error is not null)
                {
                    return new { v = 2, t = "error", id, d = new { code = "action_failed", message = error } };
                }
                if (IsPowerAction(buttonId))
                {
                    // The phone shows the PC name in the confirmation dialog.
                    return new { v = 2, t = "action.ok", id, d = new { pcName = _identity.PcName } };
                }
                return null;
            }

            case "layout.reorder":
            {
                if (!hasData) return null;
                var profileId = ReadString(data, "profileId");
                var pageId = ReadString(data, "pageId");
                if (profileId is null || pageId is null || !data.TryGetProperty("buttons", out var buttonsElement)) return null;
                var cfg = _config.Read();
                var profile = cfg.Boards.FirstOrDefault(item => item.Id == profileId);
                var page = profile?.Pages.FirstOrDefault(item => item.Id == pageId);
                if (profile is null || page is null) return null;
                var buttons = JsonSerializer.Deserialize<List<ButtonConfig>>(buttonsElement.GetRawText(), ConfigService.JsonOptions);
                if (buttons is null) return null;
                buttons = buttons.Select(NormalizeIncomingIcon).ToList();
                var pages = profile.Pages.Select(item => item.Id == pageId ? item with { Buttons = buttons } : item).ToList();
                var profiles = cfg.Boards.Select(item => item.Id == profileId ? item with { Pages = pages } : item).ToList();
                _config.Save(cfg with { Boards = profiles });
                BroadcastConfig();
                return new { v = 2, t = "layout.reordered", id, d = new { ok = true } };
            }

            default:
                return new { v = 2, t = "error", id, d = new { code = "unsupported_message", message = "Mensaje no disponible todavía." } };
        }
    }

    /// <summary>Adds or removes one of the optional built-in profiles (Spotify, Gamer).</summary>
    private void SetBuiltInProfile(string? profileId, bool enabled)
    {
        if (string.IsNullOrWhiteSpace(profileId)) return;
        if (!ConfigService.OptionalBoardIds.Contains(profileId)) return;

        var config = _config.Read();
        var disabled = (config.DisabledBoards ?? []).Where(id => id != profileId).ToList();
        if (!enabled) disabled.Add(profileId);

        _config.Save(config with
        {
            Boards = enabled ? config.Boards : config.Boards.Where(profile => profile.Id != profileId).ToList(),
            DisabledBoards = disabled
        });
        BroadcastConfig();
    }

    /// <summary>
    /// Difunde la configuración completa. Los clientes nativos (v2) reciben los
    /// íconos embebidos como data URL; la PWA sigue usando /icons/... y su caché.
    /// </summary>
    private void BroadcastConfig(AppConfig? updated = null)
    {
        var config = updated ?? _config.Read();
        var safe = config with { Devices = [] };
        var plain = Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(new
        {
            v = 1,
            t = "config.updated",
            d = new { config = LegacyConfig(safe), configRevision = config.Revision }
        }, ConfigService.JsonOptions));

        string? withIcons = null;
        foreach (var session in _sessions.Values)
        {
            if (!session.IsV2)
            {
                SendSession(session, plain);
                continue;
            }

            withIcons ??= Encoding.UTF8.GetString(JsonSerializer.SerializeToUtf8Bytes(new
            {
                v = 3,
                t = "config.updated",
                d = new { config = InlineIcons(safe), configRevision = config.Revision }
            }, ConfigService.JsonOptions));
            SendSession(session, withIcons);
        }
    }

    /// <summary>Copia la configuración reemplazando los íconos por data URLs.</summary>
    private AppConfig InlineIcons(AppConfig config) => config with
    {
        Boards = config.Boards.Select(profile => profile with
        {
            Pages = profile.Pages.Select(page => page with
            {
                Buttons = page.Buttons.Select(button => button.Icon is null
                    ? button
                    : button with { Icon = InlineIcon(button.Icon) }).ToList()
            }).ToList()
        }).ToList()
    };

    /// <summary>
    /// Los clientes nativos reciben los íconos embebidos y podrían devolverlos
    /// al reordenar: acá se revierten a /icons/... antes de persistirlos.
    /// </summary>
    private ButtonConfig NormalizeIncomingIcon(ButtonConfig button)
    {
        if (button.Icon is null) return button;
        var normalized = _iconService.NormalizeIconValue(button.Icon.Value);
        if (normalized is not null)
        {
            return normalized == button.Icon.Value ? button : button with { Icon = button.Icon with { Value = normalized } };
        }

        return button.Icon.Kind is "exe" or "image"
            ? button with { Icon = new IconConfig("lucide", _schemas.SuggestedIcon(button.Action?.Kind ?? "") ?? "circle") }
            : button;
    }

    private IconConfig InlineIcon(IconConfig icon)
    {
        if (icon.Kind is not ("exe" or "image")) return icon;
        var value = icon.Value;
        if (string.IsNullOrWhiteSpace(value)) return icon;
        if (value.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return icon;
        if (value.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
            value.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return icon;

        var dataUrl = _iconService.GetDataUrl(value);
        return dataUrl is null ? icon : icon with { Value = dataUrl };
    }

    private bool IsPowerAction(string buttonId)
    {
        if (buttonId.StartsWith("quick_power_", StringComparison.Ordinal)) return true;
        if (string.IsNullOrEmpty(buttonId)) return false;
        var button = _config.Read().Boards
            .SelectMany(profile => profile.Pages)
            .SelectMany(page => page.Buttons)
            .FirstOrDefault(item => item.Id == buttonId);
        return button?.Action?.Kind == "power";
    }

    private static string? ReadString(JsonElement element, string property) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()
            : null;

    private static async Task<JsonDocument?> ReceiveJsonAsync(System.Net.WebSockets.WebSocket socket, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];
        using var message = new MemoryStream();
        System.Net.WebSockets.WebSocketReceiveResult result;
        do
        {
            result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
            if (result.MessageType == System.Net.WebSockets.WebSocketMessageType.Close) return null;
            if (message.Length + result.Count > 64 * 1024) return null;
            message.Write(buffer, 0, result.Count);
        } while (!result.EndOfMessage);

        try { return JsonDocument.Parse(message.ToArray()); }
        catch (JsonException) { return null; }
    }

    private static Task SendPlainAsync(System.Net.WebSockets.WebSocket socket, object payload, CancellationToken token) =>
        socket.SendAsync(
            Encoding.UTF8.GetBytes(JsonSerializer.Serialize(payload, ConfigService.JsonOptions)),
            System.Net.WebSockets.WebSocketMessageType.Text, true, token);

    private static async Task CloseAsync(System.Net.WebSockets.WebSocket socket, int code, string reason)
    {
        try
        {
            if (socket.State == System.Net.WebSockets.WebSocketState.Open ||
                socket.State == System.Net.WebSockets.WebSocketState.CloseReceived)
            {
                await socket.CloseAsync((System.Net.WebSockets.WebSocketCloseStatus)code, reason, CancellationToken.None);
            }
        }
        catch { }
    }

    private sealed record PreparedConfig(AppConfig Config, List<object> Errors, List<string> Warnings);

    private PreparedConfig PrepareConfig(AppConfig updated)
    {
        updated = _config.Migrate(updated);
        var errors = new List<object>();
        var warnings = new List<string>();
        var profiles = new List<BoardConfig>();

        foreach (var profile in updated.Boards)
        {
            foreach (var page in profile.Pages)
            {
                foreach (var button in page.Buttons)
                {
                    var action = button.Action;
                    if (action is null) continue;
                    var validation = _schemas.Validate(action.Kind, action.Params);
                    if (validation.Count == 0) continue;
                    errors.Add(new
                    {
                        profileId = profile.Id,
                        pageId = page.Id,
                        buttonId = button.Id,
                        label = button.Label,
                        errors = validation.Select(error => new { error.Param, error.Code, error.Message })
                    });
                }
            }

            var fixedProfile = GridService.FixOutOfRange(profile);
            warnings.AddRange(fixedProfile.Warnings.Select(warning => $"{profile.Name}: {warning}"));

            var enrichedPages = fixedProfile.Profile.Pages.Select(page => page with
            {
                Buttons = page.Buttons.Select(button =>
                {
                    var resolved = ResolveIcon(button, out var iconUpdated);
                    if (iconUpdated && resolved.Icon?.Kind == "lucide" && button.Action?.Kind == "launch")
                    {
                        warnings.Add($"«{button.Label}»: no se pudo extraer el ícono de la app; se usó el ícono sugerido.");
                    }
                    return resolved;
                }).ToList()
            }).ToList();

            profiles.Add(fixedProfile.Profile with { Pages = enrichedPages });
        }

        // The app map is global and each process may appear only once.
        foreach (var (code, message, process, boardId) in ContextResolver.Validate(updated))
        {
            errors.Add(new { code, message, process, boardId });
        }

        return new(updated with { Boards = profiles }, errors, warnings);
    }

    /// <summary>Igual que <see cref="RunSpotifyCommandAsync"/> pero sin bloquear el WebSocket.</summary>
    private void RunSpotifyCommandInBackground(string command) =>
        _ = Task.Run(async () =>
        {
            try { await RunSpotifyCommandAsync(command, CancellationToken.None); }
            catch (SpotifyException ex) { AppLog.Warn($"Spotify: {ex.Message}"); }
            catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
            {
                AppLog.Warn($"Spotify sin respuesta: {ex.Message}");
            }
        });

    /// <summary>
    /// Comandos de Spotify compartidos por la botonera y el panel. Lanza
    /// <see cref="SpotifyException"/> con un mensaje mostrable al usuario.
    /// </summary>
    private async Task<SpotifyTrackInfo?> RunSpotifyCommandAsync(string command, CancellationToken token)
    {
        switch (command)
        {
            case "next": await _spotify.NextAsync(token); break;
            case "prev":
            case "previous": await _spotify.PreviousAsync(token); break;
            case "playpause":
            case "toggle":
            case "play":
            case "pause": await _spotify.TogglePlaybackAsync(token); break;
            case "nowplaying": return await _spotify.GetCurrentlyPlayingAsync(token);
            default: throw new SpotifyException("Comando de Spotify desconocido.");
        }
        return await _spotify.GetCurrentlyPlayingAsync(token);
    }

    private string? ExecuteAction(string buttonId, JsonElement val, JsonElement rawData = default)
    {
        // 1. Quick utility actions
        if (buttonId == "quick_audio_cycle")
        {
            _audio.CycleDefaultPlaybackDevice();
            return null;
        }
        if (buttonId == "quick_mute_all")
        {
            _audio.ToggleMasterMute();
            _audio.ToggleMicMute();
            return null;
        }
        if (buttonId.StartsWith("quick_power_"))
        {
            var cmd = buttonId["quick_power_".Length..];
            if (cmd == "lock") _power.Lock();
            else if (cmd == "sleep") _power.Sleep();
            else if (cmd == "shutdown") return _power.Shutdown(true);
            else if (cmd == "restart") return _power.Restart(true);
            else if (cmd == "cancel") _power.CancelShutdown();
            return null;
        }

        string kind = "";
        Dictionary<string, object?>? prms = null;

        // 2. Resolve button from config
        if (!string.IsNullOrEmpty(buttonId))
        {
            var cfg = _config.Read();
            var button = cfg.Boards
                .SelectMany(p => p.Pages)
                .SelectMany(p => p.Buttons)
                .FirstOrDefault(b => b.Id == buttonId);

            if (button?.Action is not null)
            {
                kind = button.Action.Kind;
                prms = button.Action.Params;
            }
        }

        // 3. Direct action fallback
        if (string.IsNullOrEmpty(kind) && rawData.ValueKind == JsonValueKind.Object)
        {
            if (rawData.TryGetProperty("kind", out var k) || rawData.TryGetProperty("type", out k))
            {
                kind = k.GetString() ?? "";
            }
            if (rawData.TryGetProperty("params", out var p) || rawData.TryGetProperty("payload", out p))
            {
                if (p.ValueKind == JsonValueKind.Object)
                {
                    prms = JsonSerializer.Deserialize<Dictionary<string, object?>>(p.GetRawText());
                }
            }
            if (prms is null && rawData.TryGetProperty("target", out var tgt))
            {
                prms = new Dictionary<string, object?> { ["target"] = tgt.GetString() ?? "" };
            }
        }

        if (string.IsNullOrEmpty(kind)) return null;
        prms ??= new Dictionary<string, object?>();

        // Normalize aliases from v0.1 configs and direct action payloads.
        var originalKind = kind;
        kind = kind switch
        {
            "audio.mute" => "mute.toggle",
            "mic.mute" => "mute.toggle",
            "audio.deviceCycle" => "audio.device",
            "text" or "type" => "text.type",
            "script" => "script.run",
            "chrome" => "browser",
            "open_url" or "url.open" => "url",
            _ => kind
        };
        if (originalKind == "mic.mute")
        {
            prms["target"] = "mic";
        }
        if (kind == "mute.toggle" && prms.ContainsKey("process") && !prms.ContainsKey("target"))
        {
            prms["target"] = "app";
        }

        try
        {
            switch (kind)
            {
                case "hotkey":
                {
                    if (prms.TryGetValue("keys", out var rawKeys))
                    {
                        var keys = ParseStringList(rawKeys);
                        _input.SendHotkey(keys);
                    }
                    break;
                }

                case "text.type":
                case "type":
                case "text":
                {
                    var text = prms.TryGetValue("text", out var rawText) ? rawText?.ToString() : (prms.TryGetValue("value", out var v) ? v?.ToString() : null);
                    if (!string.IsNullOrEmpty(text))
                    {
                        _input.TypeText(text);
                    }
                    break;
                }

                case "media":
                {
                    var cmd = prms.TryGetValue("cmd", out var rawCmd) ? rawCmd?.ToString() : (prms.TryGetValue("target", out var tgt) ? tgt?.ToString() : null);
                    if (!string.IsNullOrEmpty(cmd))
                    {
                        _media.Execute(cmd);
                        _ = Task.Delay(200).ContinueWith(_ => _nowPlaying.RefreshAsync());
                    }
                    break;
                }

                case "spotify":
                {
                    if (!_spotify.IsLinked)
                    {
                        return "Vinculá tu cuenta de Spotify desde el panel de VexaDeck.";
                    }
                    var command = ParamReader.GetString(prms, "cmd") ?? "playpause";
                    RunSpotifyCommandInBackground(command);
                    break;
                }

                case "volume.master":
                {
                    var volume = GetFloatValue(val, prms, "value", 50f);
                    _audio.SetMasterVolume(volume);
                    break;
                }

                case "volume.app":
                {
                    var process = prms.TryGetValue("process", out var proc) ? proc?.ToString() ?? "" : "";
                    var volume = GetFloatValue(val, prms, "value", 50f);
                    _audio.SetAppVolume(process, volume);
                    break;
                }

                case "mute.toggle":
                {
                    var target = prms.TryGetValue("target", out var t) ? t?.ToString()?.ToLowerInvariant() : "master";
                    var process = prms.TryGetValue("process", out var proc) ? proc?.ToString() ?? "" : "";

                    if (target == "mic") _audio.ToggleMicMute();
                    else if (target == "app") _audio.ToggleAppMute(process);
                    else _audio.ToggleMasterMute();
                    break;
                }

                case "audio.device":
                {
                    var flow = ParamReader.GetString(prms, "flow") ?? "output";
                    var mode = ParamReader.GetString(prms, "mode") ?? "cycle";
                    if (mode.Equals("specific", StringComparison.OrdinalIgnoreCase))
                    {
                        var deviceId = ParamReader.GetString(prms, "deviceId");
                        if (string.IsNullOrWhiteSpace(deviceId)) return "Elegí un dispositivo de audio.";
                        if (!_audio.SetDefaultDevice(flow, deviceId)) return "No se encontró el dispositivo de audio elegido.";
                    }
                    else
                    {
                        var devices = ParamReader.GetStringList(prms, "devices");
                        if (!_audio.CycleDefaultDevice(flow, devices)) return "No hay otros dispositivos de audio disponibles.";
                    }
                    break;
                }

                case "power":
                {
                    var cmd = prms.TryGetValue("cmd", out var c) ? c?.ToString()?.ToLowerInvariant() : "";
                    var confirmed = prms.TryGetValue("confirmed", out var conf) && (conf is true || conf?.ToString()?.Equals("true", StringComparison.OrdinalIgnoreCase) == true);
                    if (cmd == "lock") _power.Lock();
                    else if (cmd == "sleep") _power.Sleep();
                    else if (cmd == "shutdown") return _power.Shutdown(confirmed);
                    else if (cmd == "restart") return _power.Restart(confirmed);
                    else if (cmd == "cancel") _power.CancelShutdown();
                    break;
                }

                case "script.run":
                case "script":
                {
                    var file = prms.TryGetValue("file", out var f) ? f?.ToString() : (prms.TryGetValue("id", out var sid) ? sid?.ToString() : null);
                    if (!string.IsNullOrEmpty(file))
                    {
                        if (!_scripts.ExecuteScript(file))
                        {
                            _scripts.RunFile(file);
                        }
                    }
                    break;
                }

                case "launch":
                {
                    var path = ParamReader.GetString(prms, "path");
                    if (!string.IsNullOrWhiteSpace(path))
                    {
                        var args = ParamReader.GetString(prms, "args") ?? "";
                        if (path.StartsWith("shell:AppsFolder\\", StringComparison.OrdinalIgnoreCase))
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = "explorer.exe",
                                Arguments = path,
                                UseShellExecute = true
                            });
                        }
                        else if (path.Contains('!') && !path.Contains('\\') && !path.Contains('/'))
                        {
                            Process.Start(new ProcessStartInfo
                            {
                                FileName = "explorer.exe",
                                Arguments = $"shell:AppsFolder\\{path}",
                                UseShellExecute = true
                            });
                        }
                        else
                        {
                            Process.Start(new ProcessStartInfo(path, args) { UseShellExecute = true });
                        }
                    }
                    break;
                }

                case "url":
                case "open_url":
                case "url.open":
                {
                    var url = prms.TryGetValue("url", out var u) ? u?.ToString() : (prms.TryGetValue("path", out var p) ? p?.ToString() : (prms.TryGetValue("value", out var v) ? v?.ToString() : null));
                    if (!string.IsNullOrWhiteSpace(url))
                    {
                        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) &&
                            !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                        {
                            url = "https://" + url;
                        }
                        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                    }
                    break;
                }

                case "browser":
                case "chrome":
                {
                    var cmd = prms.TryGetValue("cmd", out var c) ? c?.ToString()?.ToLowerInvariant() : (prms.TryGetValue("action", out var a) ? a?.ToString()?.ToLowerInvariant() : "");
                    switch (cmd)
                    {
                        case "tab.new":
                        case "new_tab":
                            _input.SendHotkey(new[] { "ctrl", "t" });
                            break;
                        case "tab.close":
                        case "close_tab":
                            _input.SendHotkey(new[] { "ctrl", "w" });
                            break;
                        case "tab.reopen":
                        case "reopen_tab":
                            _input.SendHotkey(new[] { "ctrl", "shift", "t" });
                            break;
                        case "tab.next":
                        case "next_tab":
                            _input.SendHotkey(new[] { "ctrl", "pagedown" });
                            break;
                        case "tab.prev":
                        case "prev_tab":
                            _input.SendHotkey(new[] { "ctrl", "pageup" });
                            break;
                        case "page.reload":
                        case "reload":
                            _input.SendHotkey(new[] { "f5" });
                            break;
                        case "page.hard_reload":
                        case "hard_reload":
                            _input.SendHotkey(new[] { "ctrl", "f5" });
                            break;
                        case "devtools":
                        case "inspect":
                            _input.SendHotkey(new[] { "f12" });
                            break;
                        case "bookmark":
                            _input.SendHotkey(new[] { "ctrl", "d" });
                            break;
                        case "history":
                            _input.SendHotkey(new[] { "ctrl", "h" });
                            break;
                        case "downloads":
                            _input.SendHotkey(new[] { "ctrl", "j" });
                            break;
                        case "incognito":
                            _input.SendHotkey(new[] { "ctrl", "shift", "n" });
                            break;
                        case "window.new":
                        case "new_window":
                            _input.SendHotkey(new[] { "ctrl", "n" });
                            break;
                        case "address_bar":
                            _input.SendHotkey(new[] { "ctrl", "l" });
                            break;
                        case "find":
                            _input.SendHotkey(new[] { "ctrl", "f" });
                            break;
                        case "zoom.in":
                            _input.SendHotkey(new[] { "ctrl", "add" });
                            break;
                        case "zoom.out":
                            _input.SendHotkey(new[] { "ctrl", "subtract" });
                            break;
                        case "zoom.reset":
                            _input.SendHotkey(new[] { "ctrl", "0" });
                            break;
                    }
                    break;
                }

                case "folder.open":
                {
                    var pageId = ParamReader.GetString(prms, "pageId");
                    if (string.IsNullOrWhiteSpace(pageId)) return "Elegí una página para abrir.";
                    var profile = _config.Read().Boards.FirstOrDefault(p => p.Pages.Any(pg => pg.Id == pageId));
                    if (profile is null) return "La página elegida ya no existe.";
                    Broadcast(JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        v = 1,
                        t = "page.open",
                        d = new { profileId = profile.Id, pageId }
                    }, ConfigService.JsonOptions));
                    break;
                }

                case "page.next":
                {
                    Broadcast(JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        v = 1,
                        t = "page.cycle",
                        d = new { direction = "next" }
                    }, ConfigService.JsonOptions));
                    break;
                }

                case "page.prev":
                {
                    Broadcast(JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        v = 1,
                        t = "page.cycle",
                        d = new { direction = "prev" }
                    }, ConfigService.JsonOptions));
                    break;
                }

                case "page.goto":
                {
                    var pageId = ParamReader.GetString(prms, "pageId");
                    if (string.IsNullOrWhiteSpace(pageId)) return "Elegí una página para abrir.";
                    var profile = _config.Read().Boards.FirstOrDefault(p => p.Pages.Any(pg => pg.Id == pageId));
                    if (profile is null) return "La página elegida ya no existe.";
                    Broadcast(JsonSerializer.SerializeToUtf8Bytes(new
                    {
                        v = 1,
                        t = "page.open",
                        d = new { profileId = profile.Id, pageId }
                    }, ConfigService.JsonOptions));
                    break;
                }

                case "profile.switch":
                {
                    var profileId = ParamReader.GetString(prms, "profileId");
                    if (string.IsNullOrWhiteSpace(profileId) ||
                        profileId.Equals("auto", StringComparison.OrdinalIgnoreCase))
                    {
                        // "Automático": drop the pin and let the foreground app decide again.
                        _context.PinAll(null);
                        break;
                    }
                    if (
                        !_config.Read().Boards.Any(p => p.Id == profileId))
                    {
                        return "El perfil elegido ya no existe.";
                    }
                    _context.SelectBoardForAll(profileId);
                    break;
                }

                case "profile.next":
                    _context.CycleBoardForAll(1);
                    break;

                case "profile.prev":
                    _context.CycleBoardForAll(-1);
                    break;

                case "profile.pin":
                {
                    var profileId = ParamReader.GetString(prms, "profileId");
                    if (!string.IsNullOrWhiteSpace(profileId) &&
                        !_config.Read().Boards.Any(p => p.Id == profileId))
                    {
                        return "El perfil elegido ya no existe.";
                    }
                    _context.PinAll(string.IsNullOrWhiteSpace(profileId) ? null : profileId);
                    break;
                }

                case "clipboard.copy":
                    _input.SendHotkey(["ctrl", "c"]);
                    break;

                case "clipboard.cut":
                    _input.SendHotkey(["ctrl", "x"]);
                    break;

                case "clipboard.paste":
                    _input.SendHotkey(["ctrl", "v"]);
                    break;

                case "clipboard.paste_plain":
                {
                    if (!_clipboard.TryGetText(out var text) || string.IsNullOrEmpty(text))
                    {
                        return "El portapapeles no tiene texto para pegar.";
                    }
                    if (!_clipboard.TrySetText(text, suppressHistory: true))
                    {
                        return "No se pudo preparar el portapapeles. Otra app lo está usando.";
                    }
                    Thread.Sleep(30);
                    _input.SendHotkey(["ctrl", "v"]);
                    break;
                }

                case "clipboard.snippet":
                {
                    var text = ParamReader.GetString(prms, "text");
                    if (string.IsNullOrEmpty(text)) return "El texto del snippet está vacío.";
                    var restore = ParamReader.GetBool(prms, "restore", true);
                    var pressEnter = ParamReader.GetBool(prms, "pressEnter");
                    var hadPrevious = _clipboard.TryGetText(out var previous);

                    if (!_clipboard.TrySetText(text, suppressHistory: true))
                    {
                        return "No se pudo copiar el snippet. Otra app está usando el portapapeles.";
                    }
                    Thread.Sleep(30);
                    _input.SendHotkey(["ctrl", "v"]);

                    if (restore && hadPrevious && !string.IsNullOrEmpty(previous))
                    {
                        Thread.Sleep(150);
                        _clipboard.TrySetText(previous, suppressHistory: true);
                    }
                    if (pressEnter)
                    {
                        Thread.Sleep(30);
                        _input.SendHotkey(["enter"]);
                    }
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            AppLog.Warn($"Action '{kind}' failed: {ex.Message}");
            return "No se pudo ejecutar la acción.";
        }
        return null;
    }

    private bool AllowIdent(IPAddress? address)
    {
        var key = address?.MapToIPv4().ToString() ?? "unknown";
        var now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        var entry = _identRate.AddOrUpdate(key,
            _ => (now, 1),
            (_, current) => now - current.Window > 60 ? (now, 1) : (current.Window, current.Count + 1));
        return entry.Count <= 120;
    }

    private static List<string> ParseStringList(object raw)
    {
        if (raw is IEnumerable<string> listStr) return listStr.ToList();
        if (raw is JsonElement elem && elem.ValueKind == JsonValueKind.Array)
        {
            var res = new List<string>();
            foreach (var item in elem.EnumerateArray())
            {
                var s = item.GetString();
                if (!string.IsNullOrEmpty(s)) res.Add(s);
            }
            return res;
        }
        return [];
    }

    private static float GetFloatValue(JsonElement val, Dictionary<string, object?> prms, string key, float fallback)
    {
        if (val.ValueKind == JsonValueKind.Number && val.TryGetSingle(out var v)) return v;
        if (prms.TryGetValue(key, out var p) && p is not null)
        {
            if (p is JsonElement je && je.ValueKind == JsonValueKind.Number && je.TryGetSingle(out var f)) return f;
            if (float.TryParse(p.ToString(), out var parsed)) return parsed;
        }
        return fallback;
    }

    private static bool IsPrivateOrLoopback(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily == AddressFamily.InterNetwork)
        {
            var b = address.GetAddressBytes();
            return b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] is >= 16 and <= 31 || b[0] == 169 && b[1] == 254;
        }
        return address.IsIPv6LinkLocal || address.IsIPv6SiteLocal || address.ToString().StartsWith("fc", StringComparison.OrdinalIgnoreCase) || address.ToString().StartsWith("fd", StringComparison.OrdinalIgnoreCase);
    }

    private static string GetLanAddress() => NetworkInterface.GetAllNetworkInterfaces().Where(n => n.OperationalStatus == OperationalStatus.Up).SelectMany(n => n.GetIPProperties().UnicastAddresses).Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a) && IsPrivateOrLoopback(a))?.ToString() ?? "No disponible";
    
    public async Task StopAsync()
    {
        _mdns?.Dispose();
        _mdns = null;
        _stop.Cancel();
        if (_app is not null) await _app.StopAsync();
        if (_certificateWatcher is not null) await _certificateWatcher;
        if (_telemetryLoop is not null) await _telemetryLoop;
        if (_audioSessionsLoop is not null) await _audioSessionsLoop;
    }
    
    public void Dispose()
    {
        DisposeAsync().AsTask().GetAwaiter().GetResult();
    }

    public async ValueTask DisposeAsync()
    {
        _mdns?.Dispose();
        _mdns = null;
        _adb.Shutdown();
        await _spotify.DisposeAsync();
        if (_app is not null) await _app.DisposeAsync();
        _nowPlaying.Dispose();
        _clipboard.Dispose();
        _foregroundWatcher.Dispose();
        _audio.Dispose();
        _telemetry.Dispose();
        _certificates.Dispose();
        _stop.Dispose();
    }
}

internal sealed record PairRequest(string? Code, string? DeviceName);
internal sealed record HostUpdateRequest(string? PcName, string? PcColor, string? PcIcon, bool? UsbEnabled, bool? WolEnabled, int? WolPort);
internal sealed record UsbToggleRequest(bool Enabled);
internal sealed record UsbApproveRequest(string Serial, bool Approved);
internal sealed record SerialRequest(string Serial);
internal sealed record AdbPathRequest(string? Path);
internal sealed record WolTestRequest(string? Mac);
internal sealed record OpenFolderRequest(string? Target);
internal sealed record ScriptTestRequest(string? File);
internal sealed record PickFileRequest(string? Kind);
internal sealed record IconRequest(string? Target);
internal sealed record ModePreviewRequest(string? ModeId);
internal sealed record AlertTestRequest(string? Severity, string? Text, string? Metric, double? Value);
internal sealed record MediaSourceRequest(string? Source);
internal sealed record ContextTraceRequest(bool? Enabled);
internal sealed record SimulateContextRequest(string? Process);
internal sealed record SpotifyClientIdRequest(string? ClientId);
internal sealed record SpotifyCommandRequest(string? Command);
