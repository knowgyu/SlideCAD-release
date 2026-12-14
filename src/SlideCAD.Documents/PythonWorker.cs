using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;
using SlideCAD.Core;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("SlideCAD.PowerPoint.Tests")]
namespace SlideCAD.Documents;

// Calls run on the single background reader, never on the PowerPoint STA.
public sealed class PythonWorker(Action<string, int, double, int> log) : IDisposable
{
    internal const string Boot = "import sys\nif sys.version_info < (3,8): print('{\"error\":\"version\"}',flush=True);sys.exit()\nexec(sys.stdin.read(int(input())))";
    const int Limit = 2 * 1024 * 1024;
    Process? child;
    SafeFileHandle? job;
    string? exe;
    int starts, failures;
    bool disposed;
    readonly object gate = new();
    public int Code { get; private set; }
    internal Process? Child => child;

    public SavedValues? Read(string path, int slide, CancellationToken cancel, bool network = false)
    {
        var timer = Stopwatch.StartNew();
        Code = 0;
        try
        {
            if (cancel.IsCancellationRequested) return null;
            if (child == null || child.HasExited)
            {
                Stop();
                // Python ends itself after ten idle minutes; that restart is free. Only starts and
                // reads that fail count, and a good read clears them, so a long day keeps working.
                if (failures >= 3) { Code = 6; return null; }
                exe ??= PythonLocator.Find();
                if (exe == null) { Code = 1; return null; }
                starts++;
                try
                {
                    using var deadline = new CancellationTokenSource(15000);
                    Start(exe, deadline.Token).WaitAsync(deadline.Token).GetAwaiter().GetResult();
                }
                finally { log("PyStart", 0, timer.Elapsed.TotalMilliseconds, starts); }
                timer.Restart();
                if (Code != 0) { failures++; Stop(); return null; }
            }
            if (cancel.IsCancellationRequested) return null;
            using var request = new CancellationTokenSource(network ? 10000 : 5000);
            var json = JsonSerializer.Serialize(new { path, slide });
            var response = Exchange(child!, json, request.Token).WaitAsync(request.Token).GetAwaiter().GetResult();
            var values = Parse(response);
            failures = 0;
            if (values == null) Code = 5;
            return cancel.IsCancellationRequested ? null : values;
        }
        catch (Exception e)
        {
            Code = e is OperationCanceledException ? 3 : 4;
            failures++;
            exe = null;
            Stop();
            return null;
        }
        finally { log("PyRead", 0, timer.Elapsed.TotalMilliseconds, Code); }
    }

    async Task Start(string file, CancellationToken token)
    {
        var directory = Directory.CreateDirectory(Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "SlideCAD"));
        var info = new ProcessStartInfo(file)
        {
            WorkingDirectory = directory.FullName, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardInputEncoding = new UTF8Encoding(false), StandardOutputEncoding = Encoding.UTF8
        };
        if (Path.GetFileName(file).Equals("py.exe", StringComparison.OrdinalIgnoreCase)) info.ArgumentList.Add("-3");
        foreach (var arg in new[] { "-I", "-X", "utf8", "-c", Boot }) info.ArgumentList.Add(arg);
        Process p;
        lock (gate)
        {
            ObjectDisposedException.ThrowIf(disposed, this);
            job = CreateJobObject(0, null);
            var limits = new JobLimits { Flags = 0x2000 }; // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
            if (job.IsInvalid || !SetInformationJobObject(job, 9, ref limits, Marshal.SizeOf<JobLimits>()))
                throw new IOException();
            p = child = Process.Start(info)!;
            if (!AssignProcessToJobObject(job, p.Handle))
            {
                p.Kill(entireProcessTree: true);
                throw new IOException();
            }
            p.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        _ = p.StandardError.BaseStream.CopyToAsync(Stream.Null);
        using var resource = new StreamReader(typeof(PythonWorker).Assembly.GetManifestResourceStream("SlideCAD.Documents.read_usage.py")!);
        string body = resource.ReadToEnd().Replace("\r", "").TrimEnd('\n') + "\n";
        p.StandardInput.NewLine = "\n";
        var ready = await Exchange(p, body.Length + "\n" + body, token).ConfigureAwait(false);
        if (ready == "{\"error\":\"version\"}") Code = 2;
        else if (ready != "ready") throw new InvalidDataException();
    }

    static async Task<string> Exchange(Process p, string message, CancellationToken token)
    {
        // Body already ends with a newline. An extra line would be an empty request.
        await p.StandardInput.WriteAsync((message.TrimEnd('\n') + "\n").AsMemory(), token).ConfigureAwait(false);
        await p.StandardInput.FlushAsync(token).ConfigureAwait(false);
        var stream = p.StandardOutput.BaseStream;
        var buffer = new byte[8192];
        using var response = new MemoryStream();
        while (true)
        {
            int n = await stream.ReadAsync(buffer, token).ConfigureAwait(false);
            if (n == 0) throw new EndOfStreamException();
            int end = Array.IndexOf(buffer, (byte)10, 0, n);
            if (response.Length + (end < 0 ? n : end) > Limit || end >= 0 && end != n-1)
                throw new InvalidDataException();
            response.Write(buffer, 0, end < 0 ? n : end);
            if (end >= 0) return new UTF8Encoding(false, true).GetString(response.GetBuffer(), 0, (int)response.Length).TrimEnd('\r');
        }
    }

    internal static SavedValues? Parse(string line)
    {
        if (Encoding.UTF8.GetByteCount(line) > Limit) throw new InvalidDataException();
        using var json = JsonDocument.Parse(line);
        var root = json.RootElement;
        if (root.GetProperty("v").GetInt32() != 1) throw new InvalidDataException();
        if (root.TryGetProperty("error", out var error))
        {
            if (error.GetString() is "notzip" or "io" or "toolarge") return null;
            throw new InvalidDataException();
        }
        static int Count(JsonProperty p) => p.Value.GetInt32() is > 0 and var n ? n : throw new InvalidDataException();
        static Usage Section(JsonElement data)
        {
            var u = new Usage();
            foreach (var p in data.GetProperty("fonts").EnumerateObject())
            {
                if (p.Name.Length is 0 or > 128 || u.Fonts.Count >= 512) throw new InvalidDataException();
                u.Fonts[p.Name] = checked(u.Fonts.GetValueOrDefault(p.Name) + Count(p));
            }
            foreach (var p in data.GetProperty("sizes").EnumerateObject())
            {
                double size = double.Parse(p.Name, CultureInfo.InvariantCulture);
                if (size is not (>= 1 and <= 4000) || u.Sizes.Count >= 4096) throw new InvalidDataException();
                u.Sizes.Add(size, Count(p));
            }
            foreach (var target in Enum.GetValues<ColorTarget>())
                foreach (var p in data.GetProperty("colors").GetProperty(target.ToString()).EnumerateObject())
                {
                    if (u.Sizes.Count + u.Colors.Count >= 4096) throw new InvalidDataException();
                    u.Colors.Add((target, ColorText.TryParseHex(p.Name) ?? throw new InvalidDataException()), Count(p));
                }
            return u;
        }
        var slide = root.GetProperty("slide");
        Dictionary<int, Usage>? slides = null;
        if (root.TryGetProperty("slides", out var all))
        {
            slides = new();
            foreach (var p in all.EnumerateObject())
            {
                if (slides.Count >= 4096 || !int.TryParse(p.Name, NumberStyles.None, CultureInfo.InvariantCulture, out int id) || id <= 0)
                    throw new InvalidDataException();
                slides[id] = Section(p.Value);
            }
        }
        return new(Section(root.GetProperty("document")), slide.ValueKind == JsonValueKind.Null ? null : Section(slide), slides);
    }

    void Stop()
    {
        lock (gate)
        {
            job?.Dispose();
            child?.Dispose();
            child = null;
            job = null;
        }
    }

    public void Dispose()
    {
        lock (gate) { disposed = true; Stop(); }
    }

    // JOBOBJECT_EXTENDED_LIMIT_INFORMATION, only LimitFlags is set.
    [StructLayout(LayoutKind.Explicit, Size = 144)]
    struct JobLimits { [FieldOffset(16)] public uint Flags; }
    [DllImport("kernel32", CharSet = CharSet.Unicode)] static extern SafeFileHandle CreateJobObject(nint attributes, string? name);
    [DllImport("kernel32")] static extern bool SetInformationJobObject(SafeFileHandle job, int kind, ref JobLimits limits, int size);
    [DllImport("kernel32")] static extern bool AssignProcessToJobObject(SafeFileHandle job, nint process);
}
