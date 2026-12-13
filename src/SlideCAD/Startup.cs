using System;
using System.IO;
using System.Windows.Forms;
using Microsoft.Win32;
using SlideCAD.PowerPoint;

namespace SlideCAD;

sealed partial class App
{
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string ValueName = "SlideCAD";

    partial void StartupMenu(ContextMenuStrip menu)
    {
        var item = new ToolStripMenuItem("Windows 시작 시 실행");
        menu.Items.Add(item);
        try
        {
            item.Checked = SyncStartupEntry();
        }
        catch (Exception ex)
        {
            Metrics.Log("StartupError", code: ex.HResult);
        }

        item.Click += (_, _) =>
        {
            try
            {
                SetStartupEntry(!item.Checked);
                item.Checked = !item.Checked;
            }
            catch (Exception ex)
            {
                Metrics.Log("StartupError", code: ex.HResult);
            }
        };
    }

    // Registers on first run and keeps the entry pointing at this exe. Returns whether startup is on.
    static bool SyncStartupEntry()
    {
        string exe = Environment.ProcessPath!;
        string temp = Path.GetTempPath();

        using var prefs = Registry.CurrentUser.CreateSubKey(@"Software\SlideCAD");
        bool initialized = prefs.GetValue("Initialized") != null;
        string? registered;
        using (var run = Registry.CurrentUser.OpenSubKey(RunKey))
            registered = run?.GetValue(ValueName) as string;

        var update = StartupPolicy.Update(registered, initialized, exe, temp);
        if (update != null) WriteStartupEntry(update);
        if (!initialized && !StartupPolicy.IsTemporary(exe, temp)) prefs.SetValue("Initialized", 1);
        return (update ?? registered) != null;
    }

    static void SetStartupEntry(bool on)
    {
        if (on) WriteStartupEntry(StartupPolicy.Command(Environment.ProcessPath!));
        else
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunKey);
            run.DeleteValue(ValueName, false);
        }
    }

    static void WriteStartupEntry(string command)
    {
        using var run = Registry.CurrentUser.CreateSubKey(RunKey);
        run.SetValue(ValueName, command);
    }
}
