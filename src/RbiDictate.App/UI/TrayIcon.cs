using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using RbiDictate.App.Audio;
using RbiDictate.Core;
using static RbiDictate.App.Native.NativeMethods;

namespace RbiDictate.App.UI;

/// <summary>Notification-area icon and its right-click menu.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly Icon _idleIcon = DrawMicIcon(Color.FromArgb(235, 235, 235), null);
    private readonly Icon _recordingIcon = DrawMicIcon(Color.FromArgb(235, 235, 235), Color.FromArgb(229, 72, 77));
    private readonly Icon _busyIcon = DrawMicIcon(Color.FromArgb(235, 235, 235), Color.FromArgb(245, 165, 36));
    private readonly ToolStripMenuItem _statusItem;
    private readonly ToolStripMenuItem _micMenu;
    private readonly ToolStripMenuItem _cleanupItem;

    /// <summary>Current mic setting (name fragment, empty = default) for the check marks.</summary>
    public Func<string> CurrentMicrophone { get; set; } = () => "";
    public Func<bool> CleanupEnabled { get; set; } = () => true;

    public event Action<string>? MicrophoneSelected;
    public event Action<bool>? CleanupToggled;
    public event Action? ReloadRequested;
    public event Action? TestCleanupRequested;
    public event Action? ExitRequested;

    public TrayIcon()
    {
        _statusItem = new ToolStripMenuItem("Starting…") { Enabled = false };
        _micMenu = new ToolStripMenuItem("Microphone");
        _micMenu.DropDownOpening += (_, _) => PopulateMicMenu();
        _micMenu.DropDownItems.Add("(loading)"); // so the arrow shows before first open

        _cleanupItem = new ToolStripMenuItem("AI cleanup") { CheckOnClick = true };
        _cleanupItem.Click += (_, _) => CleanupToggled?.Invoke(_cleanupItem.Checked);

        var menu = new ContextMenuStrip();
        menu.Opening += (_, _) => _cleanupItem.Checked = CleanupEnabled();
        menu.Items.Add(_statusItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_micMenu);
        menu.Items.Add(_cleanupItem);
        menu.Items.Add("Test AI cleanup", null, (_, _) => TestCleanupRequested?.Invoke());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Edit settings…", null, (_, _) => OpenInNotepad(AppPaths.SettingsFile));
        menu.Items.Add("Reload settings", null, (_, _) => ReloadRequested?.Invoke());
        menu.Items.Add("Open history", null, (_, _) => OpenInNotepad(AppPaths.HistoryFile));
        menu.Items.Add("Open log folder", null, (_, _) => OpenFolder(Path.GetDirectoryName(AppPaths.LogFile)!));
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => ExitRequested?.Invoke());

        _icon = new NotifyIcon
        {
            Icon = _idleIcon,
            Text = "rbi-dictate",
            ContextMenuStrip = menu,
            Visible = true,
        };
    }

    public void SetStatus(string status)
    {
        _statusItem.Text = status;
        var tip = "rbi-dictate — " + status;
        _icon.Text = tip.Length > 127 ? tip[..127] : tip;
    }

    public void SetRecording(bool recording) => _icon.Icon = recording ? _recordingIcon : _idleIcon;

    public void SetBusy(bool busy) => _icon.Icon = busy ? _busyIcon : _idleIcon;

    public void Notify(string title, string text, ToolTipIcon icon = ToolTipIcon.Info)
    {
        // Windows truncates notification text at ~255 characters.
        _icon.ShowBalloonTip(8000, title, text.Length > 255 ? text[..252] + "…" : text, icon);
    }

    private void PopulateMicMenu()
    {
        _micMenu.DropDownItems.Clear();
        var current = CurrentMicrophone();

        var defaultItem = new ToolStripMenuItem("Windows default") { Checked = string.IsNullOrWhiteSpace(current) };
        defaultItem.Click += (_, _) => MicrophoneSelected?.Invoke("");
        _micMenu.DropDownItems.Add(defaultItem);
        _micMenu.DropDownItems.Add(new ToolStripSeparator());

        var selectedIndex = MicRecorder.FindDevice(current);
        var devices = MicRecorder.ListDevices();
        for (var i = 0; i < devices.Count; i++)
        {
            var name = devices[i];
            var item = new ToolStripMenuItem(name) { Checked = i == selectedIndex };
            item.Click += (_, _) => MicrophoneSelected?.Invoke(name);
            _micMenu.DropDownItems.Add(item);
        }

        if (devices.Count == 0)
        {
            _micMenu.DropDownItems.Add(new ToolStripMenuItem("No microphones found") { Enabled = false });
        }
    }

    private static void OpenInNotepad(string path)
    {
        if (!File.Exists(path))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, "");
        }
        Process.Start(new ProcessStartInfo("notepad.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    private static void OpenFolder(string path)
    {
        Directory.CreateDirectory(path);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{path}\"") { UseShellExecute = true });
    }

    /// <summary>Draws a simple microphone glyph, with an optional coloured status dot.</summary>
    private static Icon DrawMicIcon(Color mic, Color? dot)
    {
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var micBrush = new SolidBrush(mic);
            using var pen = new Pen(mic, 2.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };

            // Capsule
            using (var path = new GraphicsPath())
            {
                const float x = 11, y = 3, h = 16, r = 5; // 10 px wide (2r)
                path.AddArc(x, y, 2 * r, 2 * r, 180, 180);
                path.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 0, 180);
                path.CloseFigure();
                g.FillPath(micBrush, path);
            }

            // Cradle and stand
            g.DrawArc(pen, 7, 9, 18, 15, 0, 180);
            g.DrawLine(pen, 16, 24, 16, 28);
            g.DrawLine(pen, 11, 28.5f, 21, 28.5f);

            if (dot is { } d)
            {
                using var dotBrush = new SolidBrush(d);
                using var ring = new Pen(Color.FromArgb(30, 30, 30), 1.5f);
                g.FillEllipse(dotBrush, 19, 17, 12, 12);
                g.DrawEllipse(ring, 19, 17, 12, 12);
            }
        }

        var hIcon = bmp.GetHicon();
        var icon = (Icon)Icon.FromHandle(hIcon).Clone();
        DestroyIcon(hIcon);
        return icon;
    }

    public void Dispose()
    {
        _icon.Visible = false;
        _icon.Dispose();
        _idleIcon.Dispose();
        _recordingIcon.Dispose();
        _busyIcon.Dispose();
    }
}
