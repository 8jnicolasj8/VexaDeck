using System.Collections.Concurrent;
using System.Diagnostics;
using System.Runtime.InteropServices;
using NAudio.CoreAudioApi;
using NAudio.CoreAudioApi.Interfaces;

namespace VexaDeck.Server.Services;

/// <summary>
/// Windows audio through Core Audio.
///
/// Every COM object is created and used on one dedicated MTA thread. The Core
/// starts on an STA thread (<c>[STAThread]</c>) while the mixer loop and the
/// WebSocket handlers run on thread-pool threads; touching the same devices
/// from both apartments fails with E_NOINTERFACE ("Interfaz no compatible"),
/// which is why the mixer used to come back empty. All public members marshal
/// their work onto that thread instead.
/// </summary>
internal sealed class AudioService : IDisposable
{
    public event Action<string, object>? StateChanged;

    private readonly BlockingCollection<Action> _queue = new(new ConcurrentQueue<Action>());
    private readonly Thread _thread;
    private MMDeviceEnumerator? _enumerator;
    private MMDevice? _defaultPlayback;
    private MMDevice? _defaultCapture;
    private AudioEndpointVolumeNotificationDelegate? _playbackCallback;
    private AudioEndpointVolumeNotificationDelegate? _captureCallback;
    private volatile bool _disposed;

    public AudioService()
    {
        _thread = new Thread(Pump) { IsBackground = true, Name = "VexaDeck audio" };
        _thread.SetApartmentState(ApartmentState.MTA);
        _thread.Start();
        Run(() =>
        {
            _enumerator = new MMDeviceEnumerator();
            AttachDevices();
        });
    }

    private void Pump()
    {
        try
        {
            foreach (var work in _queue.GetConsumingEnumerable())
            {
                try { work(); }
                catch (Exception ex) { AppLog.Warn($"audio: {ex.Message}"); }
            }
        }
        catch (ObjectDisposedException) { }
    }

    /// <summary>Runs <paramref name="action"/> on the audio thread and waits for it.</summary>
    private void Run(Action action)
    {
        if (_disposed) return;
        if (Thread.CurrentThread == _thread)
        {
            action();
            return;
        }

        using var done = new ManualResetEventSlim(false);
        try
        {
            _queue.Add(() =>
            {
                try { action(); }
                finally { done.Set(); }
            });
        }
        catch (InvalidOperationException) { return; }

        done.Wait(TimeSpan.FromSeconds(3));
    }

    private T? Run<T>(Func<T> action)
    {
        T? result = default;
        Run(() => { result = action(); });
        return result;
    }

    private void AttachDevices()
    {
        try
        {
            DetachDevices();
            if (_enumerator is null) return;

            if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia))
            {
                _defaultPlayback = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
                _playbackCallback = data =>
                {
                    StateChanged?.Invoke("audio.muted", data.Muted);
                    StateChanged?.Invoke("audio.masterVolume", (int)Math.Round(data.MasterVolume * 100));
                };
                _defaultPlayback.AudioEndpointVolume.OnVolumeNotification += _playbackCallback;
            }

            if (_enumerator.HasDefaultAudioEndpoint(DataFlow.Capture, Role.Communications))
            {
                _defaultCapture = _enumerator.GetDefaultAudioEndpoint(DataFlow.Capture, Role.Communications);
                _captureCallback = data => StateChanged?.Invoke("mic.muted", data.Muted);
                _defaultCapture.AudioEndpointVolume.OnVolumeNotification += _captureCallback;
            }
        }
        catch { }
    }

    private void DetachDevices()
    {
        if (_defaultPlayback is not null && _playbackCallback is not null)
        {
            try { _defaultPlayback.AudioEndpointVolume.OnVolumeNotification -= _playbackCallback; } catch { }
            _defaultPlayback.Dispose();
            _defaultPlayback = null;
        }

        if (_defaultCapture is not null && _captureCallback is not null)
        {
            try { _defaultCapture.AudioEndpointVolume.OnVolumeNotification -= _captureCallback; } catch { }
            _defaultCapture.Dispose();
            _defaultCapture = null;
        }
    }

    public Dictionary<string, object> GetInitialStates() =>
        Run(() =>
        {
            var states = new Dictionary<string, object>();
            try
            {
                if (_defaultPlayback is not null)
                {
                    states["audio.muted"] = _defaultPlayback.AudioEndpointVolume.Mute;
                    states["audio.masterVolume"] = (int)Math.Round(_defaultPlayback.AudioEndpointVolume.MasterVolumeLevelScalar * 100);
                }
            }
            catch { }

            try
            {
                if (_defaultCapture is not null) states["mic.muted"] = _defaultCapture.AudioEndpointVolume.Mute;
            }
            catch { }

            return states;
        }) ?? new Dictionary<string, object>();

    public void SetMasterVolume(float percent) => Run(() =>
    {
        try
        {
            if (_defaultPlayback is null) return;
            var scalar = Math.Clamp(percent / 100f, 0f, 1f);
            _defaultPlayback.AudioEndpointVolume.MasterVolumeLevelScalar = scalar;
            StateChanged?.Invoke("audio.masterVolume", (int)Math.Round(scalar * 100));
        }
        catch { }
    });

    public bool ToggleMasterMute() => Run(() =>
    {
        try
        {
            if (_defaultPlayback is null) return false;
            var current = _defaultPlayback.AudioEndpointVolume.Mute;
            _defaultPlayback.AudioEndpointVolume.Mute = !current;
            StateChanged?.Invoke("audio.muted", !current);
            return !current;
        }
        catch { }
        return false;
    });

    public bool ToggleMicMute() => Run(() =>
    {
        try
        {
            if (_defaultCapture is null) return false;
            var current = _defaultCapture.AudioEndpointVolume.Mute;
            _defaultCapture.AudioEndpointVolume.Mute = !current;
            StateChanged?.Invoke("mic.muted", !current);
            return !current;
        }
        catch { }
        return false;
    });

    private void EnsureDefaultPlayback()
    {
        try
        {
            if (_enumerator is null) return;
            if (!_enumerator.HasDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia)) return;
            using var current = _enumerator.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
            if (_defaultPlayback is null || !string.Equals(_defaultPlayback.ID, current.ID, StringComparison.Ordinal))
            {
                AttachDevices();
                NotifyStates();
            }
        }
        catch { }
    }

    public void SetAppVolume(string processName, float percent) => Run(() =>
    {
        try
        {
            EnsureDefaultPlayback();
            if (_defaultPlayback is null) return;
            var scalar = Math.Clamp(percent / 100f, 0f, 1f);
            _defaultPlayback.AudioSessionManager.RefreshSessions();
            var sessions = _defaultPlayback.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (MatchesProcess(session, processName)) session.SimpleAudioVolume.Volume = scalar;
            }
        }
        catch { }
    });

    public void SetAppMute(string processName, bool muted) => Run(() =>
    {
        try
        {
            EnsureDefaultPlayback();
            if (_defaultPlayback is null) return;
            _defaultPlayback.AudioSessionManager.RefreshSessions();
            var sessions = _defaultPlayback.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (MatchesProcess(session, processName)) session.SimpleAudioVolume.Mute = muted;
            }
        }
        catch { }
    });

    /// <summary>
    /// Per-application volume sessions, the data EarTrumpet shows: every
    /// process with a live audio session on any active output, its volume,
    /// mute flag and peak level (so the phone can tell who is actually sounding).
    /// </summary>
    public IReadOnlyList<AudioAppSession> GetAppSessions() =>
        Run<IReadOnlyList<AudioAppSession>>(() =>
        {
            var result = new Dictionary<string, AudioAppSession>(StringComparer.OrdinalIgnoreCase);
            try
            {
                EnsureDefaultPlayback();
                if (_defaultPlayback is not null) CollectAppSessions(_defaultPlayback, result);

                // EarTrumpet lists sessions of every output device, not just the
                // default one: Spotify may be playing on the headphones while
                // the default endpoint is the speakers.
                if (_enumerator is not null)
                {
                    foreach (var device in _enumerator.EnumerateAudioEndPoints(DataFlow.Render, DeviceState.Active))
                    {
                        using (device)
                        {
                            if (_defaultPlayback is not null && device.ID == _defaultPlayback.ID) continue;
                            CollectAppSessions(device, result);
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Could not read audio sessions: {ex.Message}");
            }

            return result.Values
                .OrderByDescending(item => item.Active)
                .ThenByDescending(item => item.Peak)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }) ?? Array.Empty<AudioAppSession>();

    private static void CollectAppSessions(MMDevice device, Dictionary<string, AudioAppSession> result)
    {
        try
        {
            device.AudioSessionManager.RefreshSessions();
            var sessions = device.AudioSessionManager.Sessions;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                try
                {
                    if (session.State == AudioSessionState.AudioSessionStateExpired) continue;

                    string process;
                    string name;
                    string title;
                    if (session.IsSystemSoundsSession)
                    {
                        process = "system.sounds";
                        name = "Sonidos del sistema";
                        title = "";
                    }
                    else
                    {
                        var pid = (int)session.GetProcessID;
                        if (pid <= 4) continue; // system / idle sessions

                        try
                        {
                            using var proc = Process.GetProcessById(pid);
                            process = proc.ProcessName.ToLowerInvariant() + ".exe";
                            title = proc.MainWindowTitle ?? "";
                        }
                        catch { continue; }

                        if (process == "audiodg.exe") continue;
                        name = FriendlyName(process);
                    }

                    var volume = 100;
                    var muted = false;
                    var peak = 0;
                    try { volume = (int)Math.Round(session.SimpleAudioVolume.Volume * 100); } catch { }
                    try { muted = session.SimpleAudioVolume.Mute; } catch { }
                    try { peak = (int)Math.Round(session.AudioMeterInformation.MasterPeakValue * 100); } catch { }

                    var entry = new AudioAppSession(
                        process,
                        name,
                        title,
                        volume,
                        muted,
                        peak,
                        session.State == AudioSessionState.AudioSessionStateActive);

                    // One row per process; keep the loudest session (browsers
                    // open one session per tab).
                    if (result.TryGetValue(process, out var existing) && existing.Peak >= entry.Peak) continue;
                    result[process] = entry;
                }
                catch { }
            }
        }
        catch { }
    }

    private static string FriendlyName(string process)
    {
        var name = process.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? process[..^4] : process;
        if (name.Length == 0) return process;
        return char.ToUpperInvariant(name[0]) + name[1..];
    }

    public bool ToggleAppMute(string processName) => Run(() =>
    {
        try
        {
            EnsureDefaultPlayback();
            if (_defaultPlayback is null) return false;
            _defaultPlayback.AudioSessionManager.RefreshSessions();
            var sessions = _defaultPlayback.AudioSessionManager.Sessions;
            var newMute = false;
            for (var i = 0; i < sessions.Count; i++)
            {
                var session = sessions[i];
                if (MatchesProcess(session, processName))
                {
                    newMute = !session.SimpleAudioVolume.Mute;
                    session.SimpleAudioVolume.Mute = newMute;
                }
            }
            return newMute;
        }
        catch { }
        return false;
    });

    public void CycleDefaultPlaybackDevice() => CycleDefaultDevice("output", []);

    public IReadOnlyList<AudioDeviceInfo> GetDevices(string flow) =>
        Run<IReadOnlyList<AudioDeviceInfo>>(() =>
        {
            var dataFlow = IsInput(flow) ? DataFlow.Capture : DataFlow.Render;
            var result = new List<AudioDeviceInfo>();
            try
            {
                if (_enumerator is null) return result;
                var defaultId = IsInput(flow) ? _defaultCapture?.ID : _defaultPlayback?.ID;
                foreach (var device in _enumerator.EnumerateAudioEndPoints(dataFlow, DeviceState.Active))
                {
                    try
                    {
                        result.Add(new AudioDeviceInfo(device.ID, device.FriendlyName, IsInput(flow) ? "input" : "output", device.ID == defaultId));
                    }
                    finally { device.Dispose(); }
                }
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Could not enumerate audio devices: {ex.Message}");
            }
            return result;
        }) ?? Array.Empty<AudioDeviceInfo>();

    public bool SetDefaultDevice(string flow, string deviceId)
    {
        if (string.IsNullOrWhiteSpace(deviceId)) return false;
        return Run(() =>
        {
            var dataFlow = IsInput(flow) ? DataFlow.Capture : DataFlow.Render;
            try
            {
                if (_enumerator is null) return false;
                MMDevice? match = null;
                foreach (var device in _enumerator.EnumerateAudioEndPoints(dataFlow, DeviceState.Active))
                {
                    if (device.ID == deviceId) { match = device; break; }
                }
                if (match is null) return false;

                try { SetDefaultEndpoint(match.ID, Role.Multimedia); SetDefaultEndpoint(match.ID, Role.Communications); }
                finally { match.Dispose(); }

                AttachDevices();
                NotifyStates();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Could not set default audio device: {ex.Message}");
                return false;
            }
        });
    }

    public bool CycleDefaultDevice(string flow, IReadOnlyList<string> pool) =>
        Run(() =>
        {
            var dataFlow = IsInput(flow) ? DataFlow.Capture : DataFlow.Render;
            try
            {
                if (_enumerator is null) return false;
                var devices = _enumerator.EnumerateAudioEndPoints(dataFlow, DeviceState.Active).ToList();
                if (devices.Count <= 1) return false;

                var allowed = pool.Count == 0
                    ? devices
                    : devices.Where(device => pool.Contains(device.ID)).ToList();
                if (allowed.Count == 0) allowed = devices;
                if (allowed.Count <= 1) return false;

                var currentId = IsInput(flow) ? _defaultCapture?.ID : _defaultPlayback?.ID;
                var currentIndex = allowed.FindIndex(device => device.ID == currentId);
                var next = allowed[(currentIndex + 1) % allowed.Count];
                var nextId = next.ID;
                foreach (var device in devices) device.Dispose();

                SetDefaultEndpoint(nextId, Role.Multimedia);
                SetDefaultEndpoint(nextId, Role.Communications);
                AttachDevices();
                NotifyStates();
                return true;
            }
            catch (Exception ex)
            {
                AppLog.Warn($"Could not cycle audio device: {ex.Message}");
                return false;
            }
        });

    private static bool IsInput(string flow) =>
        flow.Equals("input", StringComparison.OrdinalIgnoreCase) ||
        flow.Equals("capture", StringComparison.OrdinalIgnoreCase);

    private void NotifyStates()
    {
        foreach (var (key, value) in GetInitialStates())
        {
            StateChanged?.Invoke(key, value);
        }
    }

    private static bool MatchesProcess(AudioSessionControl session, string target)
    {
        try
        {
            if (target.Equals("system.sounds", StringComparison.OrdinalIgnoreCase))
            {
                return session.IsSystemSoundsSession;
            }
            var pid = (int)session.GetProcessID;
            if (pid != 0)
            {
                using var proc = Process.GetProcessById(pid);
                if (proc.ProcessName.Contains(target, StringComparison.OrdinalIgnoreCase) ||
                    $"{proc.ProcessName}.exe".Equals(target, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
        }
        catch { }
        return false;
    }

    [ComImport]
    [Guid("870c9978-4447-4142-818b-4f0a40f840e6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPolicyConfig
    {
        [PreserveSig] int GetMixFormat(string pszDeviceName, IntPtr ppFormat);
        [PreserveSig] int GetDeviceFormat(string pszDeviceName, int bDefault, IntPtr ppFormat);
        [PreserveSig] int ResetDeviceFormat(string pszDeviceName);
        [PreserveSig] int SetDeviceFormat(string pszDeviceName, IntPtr pEndpointFormat, IntPtr pMixFormat);
        [PreserveSig] int GetProcessingPeriod(string pszDeviceName, int bDefault, IntPtr pmftDefaultPeriod, IntPtr pmftMinimumPeriod);
        [PreserveSig] int SetProcessingPeriod(string pszDeviceName, IntPtr pmftPeriod);
        [PreserveSig] int GetShareMode(string pszDeviceName, IntPtr pMode);
        [PreserveSig] int SetShareMode(string pszDeviceName, IntPtr mode);
        [PreserveSig] int GetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetPropertyValue(string pszDeviceName, bool bFxStore, IntPtr key, IntPtr pv);
        [PreserveSig] int SetDefaultEndpoint(string pszDeviceName, Role role);
        [PreserveSig] int SetEndpointVisibility(string pszDeviceName, int bVisible);
    }

    [ComImport]
    [Guid("870c9978-4447-4142-818b-4f0a40f840e6")]
    private class PolicyConfigClient { }

    private static void SetDefaultEndpoint(string deviceId, Role role)
    {
        try
        {
            var policyConfig = (IPolicyConfig)new PolicyConfigClient();
            policyConfig.SetDefaultEndpoint(deviceId, role);
        }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Run(() =>
        {
            DetachDevices();
            try { _enumerator?.Dispose(); } catch { }
            _enumerator = null;
        });
        _queue.CompleteAdding();
        _thread.Join(TimeSpan.FromSeconds(2));
    }
}

internal sealed record AudioDeviceInfo(string Id, string Name, string Flow, bool IsDefault);

internal sealed record AudioAppSession(
    string Process,
    string Name,
    string Title,
    int Volume,
    bool Muted,
    int Peak,
    bool Active);
