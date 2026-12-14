namespace SlideCAD.Documents;

public static class PythonLocator
{
    // PATH first, then where installers put Python without adding it to PATH: the per-user or
    // all-users launcher, PEP 514 registry entries and the usual install folders. The version
    // is checked when the worker starts (3.8 or later).
    public static string? Find()
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified);
        var onPath = Choose(from name in new[] { "py.exe", "python.exe" }
                            from folder in folders
                            let file = Path.Combine(folder, name)
                            where File.Exists(file)
                            select file);
        return onPath ?? FindInstalled();
    }

    public static string? FindInstalled() => Choose(Installed().Where(File.Exists));

    static IEnumerable<string> Installed()
    {
        string Folder(Environment.SpecialFolder f) => Environment.GetFolderPath(f);
        var local = Folder(Environment.SpecialFolder.LocalApplicationData);
        var home = Folder(Environment.SpecialFolder.UserProfile);
        yield return Path.Combine(local, @"Programs\Python\Launcher\py.exe");
        yield return Path.Combine(Folder(Environment.SpecialFolder.Windows), "py.exe");
        foreach (var file in Registered()) yield return file;
        foreach (var root in new[] { Path.Combine(local, @"Programs\Python"), Folder(Environment.SpecialFolder.ProgramFiles) })
        {
            string[] found;
            try { found = Directory.Exists(root) ? Directory.GetDirectories(root, "Python3*") : []; }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { found = []; }
            // Newest first: Python313 before Python38.
            foreach (var dir in found.OrderByDescending(d => d.Length).ThenByDescending(d => d, StringComparer.OrdinalIgnoreCase))
                yield return Path.Combine(dir, "python.exe");
        }
        foreach (var name in new[] { "anaconda3", "miniconda3" })
            yield return Path.Combine(home, name, "python.exe");
    }

    // PEP 514: HKCU and HKLM, Software\Python\PythonCore\<version>\InstallPath.
    static IEnumerable<string> Registered()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        var found = new List<string>();
        foreach (var hive in new[] { Microsoft.Win32.RegistryHive.CurrentUser, Microsoft.Win32.RegistryHive.LocalMachine })
            foreach (var view in new[] { Microsoft.Win32.RegistryView.Registry64, Microsoft.Win32.RegistryView.Registry32 })
            {
                try
                {
                    using var root = Microsoft.Win32.RegistryKey.OpenBaseKey(hive, view);
                    using var core = root.OpenSubKey(@"Software\Python\PythonCore");
                    if (core == null) continue;
                    foreach (var version in core.GetSubKeyNames().OrderByDescending(v => v.Length).ThenByDescending(v => v))
                    {
                        using var install = core.OpenSubKey(version + @"\InstallPath");
                        if (install?.GetValue("ExecutablePath") is string exe) found.Add(exe);
                        else if (install?.GetValue(null) is string dir) found.Add(Path.Combine(dir, "python.exe"));
                    }
                }
                catch (Exception e) when (e is System.Security.SecurityException or UnauthorizedAccessException or IOException) { }
            }
        foreach (var file in found) yield return file;
    }

    public static string? Choose(IEnumerable<string> files) => files.Where(Path.IsPathFullyQualified)
        .Select(Path.GetFullPath)
        .Where(p => !p.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        .Where(p => Path.GetFileName(p).ToLowerInvariant() is "py.exe" or "python.exe")
        .OrderByDescending(p => Path.GetFileName(p).Equals("py.exe", StringComparison.OrdinalIgnoreCase))
        .FirstOrDefault();
}
