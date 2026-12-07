namespace VexaDeck.Server.Services;

/// <summary>One step of the live context pipeline (E1 → E4), for Studio and the trace file.</summary>
internal sealed record ContextTraceEvent(DateTimeOffset At, string Corr, string Stage, string Text, bool Ok);

/// <summary>
/// Optional context log (--trace-context or Studio → Sistema). One line per
/// step, separate file with size rotation so a normal log stays readable.
/// Every stage shares a correlation id so a missing step shows where the
/// pipeline stopped.
/// </summary>
internal static class ContextTrace
{
    private const int RingCapacity = 80;
    private static readonly object Gate = new();
    private static readonly Queue<ContextTraceEvent> Ring = new();
    private static string _directory = "";
    private static volatile bool _enabled;
    private static long _corr;

    public static bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (value) Write("trace.enabled");
        }
    }

    /// <summary>Next correlation id, shared by E1 → E4 for one window change.</summary>
    public static string NextCorr() => Interlocked.Increment(ref _corr).ToString();

    public static void Init(string dataDir, bool enabled)
    {
        _directory = Path.Combine(dataDir, "logs");
        Directory.CreateDirectory(_directory);
        _enabled = enabled;
        if (enabled) Write("trace.enabled");
    }

    public static void Write(string message) => Write("", "", message);

    public static void Write(string corr, string stage, string text, bool ok = true)
    {
        lock (Gate)
        {
            Ring.Enqueue(new ContextTraceEvent(DateTimeOffset.Now, corr, stage, text, ok));
            while (Ring.Count > RingCapacity) Ring.Dequeue();
        }

        if (!_enabled || string.IsNullOrEmpty(_directory)) return;
        var line = corr.Length > 0 ? $"{stage,-14} corr={corr} {text}" : $"{stage} {text}";
        lock (Gate)
        {
            try
            {
                var path = Path.Combine(_directory, "context.trace.log");
                var info = new FileInfo(path);
                if (info.Exists && info.Length > 2 * 1024 * 1024)
                {
                    File.Copy(path, Path.Combine(_directory, "context.trace.1.log"), true);
                    File.WriteAllText(path, "");
                }
                File.AppendAllText(path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
            }
            catch { }
        }
    }

    /// <summary>Last steps for the live panel, oldest first.</summary>
    public static IReadOnlyList<ContextTraceEvent> Recent(int max = 30)
    {
        lock (Gate)
        {
            return Ring.Reverse().Take(Math.Max(1, max)).Reverse().ToList();
        }
    }
}
