using System;
using System.IO;

namespace SlideCAD;

// Decides what the per-user Run entry should hold. Free of the registry so it can be tested alone.
static class StartupPolicy
{
    public static string Command(string exePath) => "\"" + exePath + "\"";

    // Explorer runs an exe opened inside a zip from a temporary copy that is deleted later.
    public static bool IsTemporary(string exePath, string tempFolder) =>
        Path.GetFullPath(exePath).StartsWith(Path.GetFullPath(tempFolder), StringComparison.OrdinalIgnoreCase);

    // Returns the Run value to write, or null to leave the entry as it is.
    // First run registers; later runs only follow the exe when the user kept startup on.
    public static string? Update(string? registered, bool initialized, string exePath, string tempFolder)
    {
        if (IsTemporary(exePath, tempFolder)) return null;
        var command = Command(exePath);
        if (!initialized) return command;
        return registered != null && registered != command ? command : null;
    }
}
