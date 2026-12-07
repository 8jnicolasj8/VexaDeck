namespace VexaDeck.Server.Services;

/// <summary>
/// Optional context log (--trace-context or Studio → Sistema). One line per
/// step, separate file with size rotation so a normal log stays readable.
/// </summary>
internal static class ContextTrace
{
    private static readonly object Gate = new();
    private static string _directory = "";
    private static volatile bool _enabled;

    public static bool Enabled
    {
        get => _enabled;
        set
        {
            _enabled = value;
            if (value) Write("trace.enabled");
        }
    }

    public static void Init(string dataDir, bool enabled)
    {
        _directory = Path.Combine(dataDir, "logs");
        Directory.CreateDirectory(_directory);
        _enabled = enabled;
        if (enabled) Write("trace.enabled");
    }

    public static void Write(string message)
    {
        if (!_enabled || string.IsNullOrEmpty(_directory)) return;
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
                File.AppendAllText(path, $"{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
            catch { }
        }
    }
}
