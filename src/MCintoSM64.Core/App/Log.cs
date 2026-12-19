using System.Text;

namespace MCintoSM64.Core.App;

/// <summary>Rotating log file plus an in-memory ring buffer for the Log tab.</summary>
public static class Log
{
    private const int BufferSize = 600;
    private static readonly object Gate = new();
    private static readonly Queue<string> Buffer = new();
    private static StreamWriter? _writer;
    private static string _path = "";

    public static string FilePath => _path;

    public static void Setup(string logDir)
    {
        lock (Gate)
        {
            if (_writer is not null)
            {
                return;
            }

            try
            {
                Directory.CreateDirectory(logDir);
                _path = Path.Combine(logDir, "editor.log");
                RotateIfNeeded(_path, 1_000_000, 3);
                _writer = new StreamWriter(new FileStream(_path, FileMode.Append, FileAccess.Write, FileShare.Read), new UTF8Encoding(false))
                {
                    AutoFlush = true,
                };
                Info($"--- session start ({Environment.OSVersion}, {Environment.Version}) ---");
            }
            catch (Exception)
            {
                _path = "";
            }
        }
    }

    private static void RotateIfNeeded(string path, long maxBytes, int backups)
    {
        if (!File.Exists(path) || new FileInfo(path).Length < maxBytes)
        {
            return;
        }

        for (int i = backups; i >= 1; i--)
        {
            string previous = i == 1 ? path : $"{path}.{i - 1}";
            string next = $"{path}.{i}";
            if (File.Exists(previous))
            {
                File.Move(previous, next, true);
            }
        }
    }

    public static void Info(string message) => Write("INFO", message);

    public static void Warn(string message) => Write("WARN", message);

    public static void Error(string message) => Write("ERROR", message);

    private static void Write(string level, string message)
    {
        string line = $"{DateTime.Now:HH:mm:ss} {level,-7} {message}";
        lock (Gate)
        {
            Buffer.Enqueue(line);
            while (Buffer.Count > BufferSize)
            {
                Buffer.Dequeue();
            }

            try
            {
                _writer?.WriteLine($"{DateTime.Now:HH:mm:ss} {level,-7} {message}");
            }
            catch (Exception)
            {
                // logging must never stop the editor
            }
        }
    }

    public static IReadOnlyList<string> Recent(int count = 200)
    {
        lock (Gate)
        {
            return Buffer.Skip(Math.Max(0, Buffer.Count - count)).ToList();
        }
    }

    public sealed class Timer : IDisposable
    {
        private readonly string _what;
        private readonly System.Diagnostics.Stopwatch _watch = System.Diagnostics.Stopwatch.StartNew();

        public Timer(string what)
        {
            _what = what;
        }

        public void Dispose()
        {
            _watch.Stop();
            Info($"{_what} {_watch.Elapsed.TotalMilliseconds:0} ms");
        }
    }
}
