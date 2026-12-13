using System.IO;

namespace SlideCAD.PowerPoint;

// NFR-41: timing log with no document content. One line: time, kind, shape count, ms, HRESULT.
// %LOCALAPPDATA%\SlideCAD\logs\0.log, rotated to 1.log and 2.log at about 1 MB.
public static class Metrics
{
    const long MaxBytes = 1_000_000;
    const int KeptFiles = 3;
    static readonly string Folder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SlideCAD", "logs");
    static readonly object Gate = new();

    public static void Log(string kind, int count = 0, double ms = 0, int code = 0)
    {
        var line = FormattableString.Invariant($"{DateTime.Now:O} {kind} {count} {ms:F3} {code:X8}\n");
        lock (Gate)
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var current = FileAt(0);
                if (File.Exists(current) && new FileInfo(current).Length + line.Length > MaxBytes)
                    Rotate();
                File.AppendAllText(current, line);
            }
            // Logging must never take SlideCAD down.
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    static string FileAt(int index) => Path.Combine(Folder, index + ".log");

    static void Rotate()
    {
        for (int i = KeptFiles - 2; i >= 0; i--)
            if (File.Exists(FileAt(i))) File.Move(FileAt(i), FileAt(i + 1), true);
    }
}
