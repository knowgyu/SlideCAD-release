using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using Forms = System.Windows.Forms;

namespace SlideCAD;

// FR-50, FR-51: the tray icon is SlideCAD's only UI. Left click toggles; the menu has three items.
sealed partial class App
{
    static readonly Color ActiveBlue = Color.FromArgb(0, 86, 202);

    [DllImport("user32")] static extern bool DestroyIcon(nint hicon);

    Forms.NotifyIcon? tray;     // read by tests/Smoke
    bool on = true;

    partial void StartupMenu(Forms.ContextMenuStrip menu);

    void Tray()
    {
        var onIcon = DrawIcon(active: true);
        var offIcon = DrawIcon(active: false);
        var menu = new Forms.ContextMenuStrip();
        var toggle = menu.Items.Add("끄기");
        tray = new Forms.NotifyIcon { Icon = onIcon, ContextMenuStrip = menu, Visible = true, Text = "SlideCAD" };

        void Toggle()
        {
            on = !on;
            tray.Icon = on ? onIcon : offIcon;
            toggle.Text = on ? "끄기" : "켜기";
            if (on)
            {
                link.Start();
            }
            else
            {
                toolbar.Hide(); overlay.Hide();
                slides.Clear(); documentCache = null; latest = null;
                link.Stop();
            }
        }

        toggle.Click += (_, _) => Toggle();
        tray.MouseClick += (_, e) =>
        {
            if (e.Button == Forms.MouseButtons.Left) Toggle();
        };
        StartupMenu(menu);
        menu.Items.Add("끝내기").Click += (_, _) => Shutdown();

        // Text size or theme changes redraw the numbers.
        Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
        Exit += (_, _) =>
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnPreferenceChanged;
            tray.Dispose();
            menu.Dispose();
            onIcon.Dispose();
            offIcon.Dispose();
            toolbar.Hide(); overlay.Hide();
            link.Dispose();
        };
    }

    void OnPreferenceChanged(object sender, Microsoft.Win32.UserPreferenceChangedEventArgs args) =>
        Dispatcher.InvokeAsync(() =>
        {
            if (on && latest != null) RenderScene(latest);
        });

    // A small dimension mark: blue when on, grey when off.
    static Icon DrawIcon(bool active)
    {
        using var bitmap = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bitmap))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(active ? ActiveBlue : Color.Gray);
            using var pen = new Pen(active ? Color.White : Color.LightGray, 3);
            g.DrawLine(pen, 5, 16, 27, 16);
            g.DrawLine(pen, 6, 7, 6, 25);
            g.DrawLine(pen, 26, 7, 26, 25);
        }
        var handle = bitmap.GetHicon();
        using var icon = Icon.FromHandle(handle);
        try { return (Icon)icon.Clone(); }
        finally { DestroyIcon(handle); }
    }
}
