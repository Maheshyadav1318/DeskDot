using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using DeskDot.Platform.Windowing;

namespace DeskDot.App.Tray;

public sealed class TrayIconService : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly ToolStripMenuItem _showHideItem;
    private readonly ToolStripMenuItem _pauseMonitoringItem;
    private readonly ToolStripMenuItem _settingsItem;
    private readonly ToolStripMenuItem _startWithWindowsItem;
    private readonly ToolStripMenuItem _quitItem;
    private readonly Icon _generatedIcon;
    private readonly nint _hIcon;
    private bool _disposed;

    public TrayIconService()
    {
        (_generatedIcon, _hIcon) = CreateDeskDotIcon();

        _showHideItem = new ToolStripMenuItem("Hide DeskDot");
        _showHideItem.Click += (_, _) => ToggleVisibilityRequested?.Invoke(this, EventArgs.Empty);

        _pauseMonitoringItem = new ToolStripMenuItem("Pause monitoring");
        _pauseMonitoringItem.Click += (_, _) => TogglePauseMonitoringRequested?.Invoke(this, EventArgs.Empty);

        _settingsItem = new ToolStripMenuItem("Settings");
        _settingsItem.Click += (_, _) => OpenSettingsRequested?.Invoke(this, EventArgs.Empty);

        _startWithWindowsItem = new ToolStripMenuItem("Start with Windows");
        _startWithWindowsItem.Click += (_, _) => ToggleStartWithWindowsRequested?.Invoke(this, EventArgs.Empty);

        _quitItem = new ToolStripMenuItem("Quit");
        _quitItem.Click += (_, _) => QuitRequested?.Invoke(this, EventArgs.Empty);

        ContextMenuStrip menu = new();
        menu.Items.Add(_showHideItem);
        menu.Items.Add(_pauseMonitoringItem);
        menu.Items.Add(_settingsItem);
        menu.Items.Add(_startWithWindowsItem);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(_quitItem);

        _notifyIcon = new NotifyIcon
        {
            Text = "DeskDot",
            Icon = _generatedIcon,
            ContextMenuStrip = menu,
            Visible = true,
        };

        _notifyIcon.MouseClick += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
            {
                PrimaryActionRequested?.Invoke(this, EventArgs.Empty);
            }
        };
    }

    public event EventHandler? PrimaryActionRequested;

    public event EventHandler? ToggleVisibilityRequested;

    public event EventHandler? TogglePauseMonitoringRequested;

    public event EventHandler? OpenSettingsRequested;

    public event EventHandler? ToggleStartWithWindowsRequested;

    public event EventHandler? QuitRequested;

    public void UpdateState(bool isOverlayVisible, bool isMonitoringPaused, bool startWithWindows)
    {
        if (_disposed)
        {
            return;
        }

        _showHideItem.Text = isOverlayVisible ? "Hide DeskDot" : "Show DeskDot";
        _pauseMonitoringItem.Checked = isMonitoringPaused;
        _startWithWindowsItem.Checked = startWithWindows;
        _notifyIcon.Text = isMonitoringPaused ? "DeskDot (Monitoring paused)" : "DeskDot";
    }

    public void RecoverAfterExplorerRestart()
    {
        if (_disposed)
        {
            return;
        }

        _notifyIcon.Visible = false;
        _notifyIcon.Visible = true;
    }

    private static (Icon Icon, nint HIcon) CreateDeskDotIcon()
    {
        using Bitmap bitmap = new(32, 32);
        using Graphics g = Graphics.FromImage(bitmap);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Color.Transparent);

        using GraphicsPath pillPath = CreateRoundedRectangle(new RectangleF(2, 6, 28, 20), 9);
        using SolidBrush fillBrush = new(Color.FromArgb(255, 13, 17, 23));
        using Pen borderPen = new(Color.FromArgb(255, 56, 189, 248), 2.0f);
        g.FillPath(fillBrush, pillPath);
        g.DrawPath(borderPen, pillPath);

        using SolidBrush dotBrush = new(Color.FromArgb(255, 56, 189, 248));
        g.FillEllipse(dotBrush, 9, 12, 8, 8);

        using SolidBrush barBrush = new(Color.FromArgb(230, 248, 250, 252));
        g.FillRectangle(barBrush, 19, 14, 6, 4);

        nint hIcon = bitmap.GetHicon();
        Icon icon = Icon.FromHandle(hIcon);
        return (icon, hIcon);
    }

    private static GraphicsPath CreateRoundedRectangle(RectangleF rect, float radius)
    {
        float diameter = radius * 2.0f;
        GraphicsPath path = new();
        path.AddArc(rect.X, rect.Y, diameter, diameter, 180, 90);
        path.AddArc(rect.Right - diameter, rect.Y, diameter, diameter, 270, 90);
        path.AddArc(rect.Right - diameter, rect.Bottom - diameter, diameter, diameter, 0, 90);
        path.AddArc(rect.X, rect.Bottom - diameter, diameter, diameter, 90, 90);
        path.CloseFigure();
        return path;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.ContextMenuStrip?.Dispose();
        _notifyIcon.Dispose();
        _generatedIcon.Dispose();
        OverlayWindowNativeHelper.DestroyNativeIcon(_hIcon);
    }
}
