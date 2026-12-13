namespace SlideCAD.Documents;

public static class PythonLocator
{
    public static string? Find()
    {
        var folders = (Environment.GetEnvironmentVariable("PATH") ?? "").Split(';')
            .Select(p => p.Trim('"')).Where(Path.IsPathFullyQualified);
        return Choose(from name in new[] { "py.exe", "python.exe" }
                      from folder in folders
                      let file = Path.Combine(folder, name)
                      where File.Exists(file)
                      select file);
    }

    public static string? Choose(IEnumerable<string> files) => files.Where(Path.IsPathFullyQualified)
        .Select(Path.GetFullPath)
        .Where(p => !p.Contains(@"\WindowsApps\", StringComparison.OrdinalIgnoreCase))
        .Where(p => Path.GetFileName(p).ToLowerInvariant() is "py.exe" or "python.exe")
        .OrderByDescending(p => Path.GetFileName(p).Equals("py.exe", StringComparison.OrdinalIgnoreCase))
        .FirstOrDefault();
}
