using System;
using System.Collections.Specialized;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using DeskDot.App.Controls;
using DeskDot.App.Services;
using DeskDot.Core.Models;
using DeskDot.Core.Modules;
using DeskDot.Core.Windowing;
using DeskDot.Platform.Input;
using DeskDot.Platform.Windowing;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using WpfButton = System.Windows.Controls.Button;
using WpfButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using WpfComboBox = System.Windows.Controls.ComboBox;
using WpfDataFormats = System.Windows.DataFormats;
using WpfDataObject = System.Windows.DataObject;
using WpfDragDrop = System.Windows.DragDrop;
using WpfDragDropEffects = System.Windows.DragDropEffects;
using WpfDragEventArgs = System.Windows.DragEventArgs;
using WpfOpenFileDialog = Microsoft.Win32.OpenFileDialog;
using WpfPoint = System.Windows.Point;
using WpfScrollBar = System.Windows.Controls.Primitives.ScrollBar;
using WpfTextBoxBase = System.Windows.Controls.Primitives.TextBoxBase;

namespace DeskDot.App.Shell;

public partial class OverlayWindow : Window
{
    private const double CollapsedTopRadius = 10.0;
    private const double CollapsedBottomRadius = 14.0;
    private const double ExpandedTopRadius = 14.0;
    private const double ExpandedBottomRadius = 22.0;

    private readonly OverlayViewModel _viewModel;
    private readonly MonitorService _monitorService;
    private readonly GlobalHotkeyService _hotkeyService;

    private readonly DispatcherTimer _expandIntentTimer;
    private readonly DispatcherTimer _collapseIntentTimer;
    private readonly DispatcherTimer _fullscreenTimer;

    private AppSettings _settings;
    private HwndSource? _hwndSource;
    private uint _taskbarCreatedMessage;
    private bool _hiddenByFullscreen;
    private bool _hasInteractiveFocus;
    private bool _isModalDialogOpen;
    private bool _isDragDropInProgress;
    private WpfPoint? _dragStartPoint;
    private object? _dragCandidate;
    private Storyboard? _activeStoryboard;

    public OverlayWindow(
        OverlayViewModel viewModel,
        MonitorService monitorService,
        GlobalHotkeyService hotkeyService,
        AppSettings initialSettings)
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        _monitorService = monitorService ?? throw new ArgumentNullException(nameof(monitorService));
        _hotkeyService = hotkeyService ?? throw new ArgumentNullException(nameof(hotkeyService));
        _settings = initialSettings ?? throw new ArgumentNullException(nameof(initialSettings));

        DataContext = _viewModel;
        InitializeComponent();

        _expandIntentTimer = new DispatcherTimer(DispatcherPriority.Input);
        _expandIntentTimer.Tick += OnExpandIntentTick;

        _collapseIntentTimer = new DispatcherTimer(DispatcherPriority.Input);
        _collapseIntentTimer.Tick += OnCollapseIntentTick;

        _fullscreenTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(1),
        };
        _fullscreenTimer.Tick += OnFullscreenCheckTick;

        _viewModel.ExpandToggleRequested += (_, _) => SetExpanded(!_viewModel.IsExpanded);
        _viewModel.CollapseRequested += (_, _) => SetExpanded(false);
        _viewModel.SelectIcsFileRequested += OnSelectIcsFileRequested;
        _viewModel.SelectShelfFilesRequested += OnSelectShelfFilesRequested;

        AddHandler(Mouse.LostMouseCaptureEvent, new System.Windows.Input.MouseEventHandler(OnMouseCaptureLost), handledEventsToo: true);

        Deactivated += OnWindowDeactivated;
        Closed += OnWindowClosed;

        ApplySettings(_settings, initialSetup: true);
    }

    public event EventHandler? ExplorerTaskbarRecreated;

    public event EventHandler<bool>? ExpandedChanged;

    public event EventHandler<bool>? EffectiveVisibilityChanged;

    public event EventHandler<int>? PowerBroadcastReceived;

    public nint WindowHandle => _hwndSource?.Handle ?? nint.Zero;

    public void ApplySettings(AppSettings settings, bool initialSetup = false)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _viewModel.ApplySettings(settings);

        _expandIntentTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(1, settings.HoverExpandDelayMs));
        _collapseIntentTimer.Interval = TimeSpan.FromMilliseconds(Math.Max(50, settings.HoverCollapseDelayMs));

        if (!_viewModel.IsExpanded)
        {
            NotchSurface.BodyWidth = settings.CollapsedWidth;
            NotchSurface.BodyHeight = settings.CollapsedHeight;
            NotchSurface.TopConcaveRadius = CollapsedTopRadius;
            NotchSurface.BottomCornerRadius = CollapsedBottomRadius;
        }
        else
        {
            NotchSurface.BodyWidth = settings.ExpandedWidth;
            NotchSurface.BodyHeight = settings.ExpandedHeight;
            NotchSurface.TopConcaveRadius = ExpandedTopRadius;
            NotchSurface.BottomCornerRadius = ExpandedBottomRadius;
        }

        UpdateContentClip();
        RepositionOnTargetMonitor();

        if (!initialSetup && _hwndSource is not null)
        {
            RegisterConfiguredHotkey();
            EvaluateFullscreenAndVisibility();
        }
    }

    public bool TryReRegisterHotkey(HotkeyBinding binding, out string statusMessage)
    {
        if (_hwndSource is null)
        {
            statusMessage = "Overlay handle is not initialized yet.";
            _viewModel.UpdateHotkeyStatus(false, statusMessage);
            return false;
        }

        bool registered = _hotkeyService.TryRegister(_hwndSource.Handle, binding, out statusMessage);
        _viewModel.UpdateHotkeyStatus(registered, statusMessage);
        return registered;
    }

    public void RefreshMonitorPlacement()
    {
        RepositionOnTargetMonitor();
        if (_hwndSource is not null)
        {
            OverlayWindowNativeHelper.EnsureTopmost(_hwndSource.Handle);
        }
    }

    public void SetExpanded(bool expand)
    {
        _expandIntentTimer.Stop();
        _collapseIntentTimer.Stop();

        if (!_settings.IsOverlayVisible || _hiddenByFullscreen)
        {
            expand = false;
        }

        if (_viewModel.IsExpanded == expand)
        {
            return;
        }

        _viewModel.IsExpanded = expand;
        if (!expand && _hasInteractiveFocus && _hwndSource is not null)
        {
            Keyboard.ClearFocus();
            OverlayWindowNativeHelper.SetNoActivate(_hwndSource.Handle, noActivate: true);
            _hasInteractiveFocus = false;
        }

        AnimateNotch(expand);
        ExpandedChanged?.Invoke(this, expand);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        nint hwnd = new WindowInteropHelper(this).Handle;
        OverlayWindowNativeHelper.ApplyOverlayExtendedStyles(hwnd);

        _hwndSource = HwndSource.FromHwnd(hwnd);
        if (_hwndSource is not null)
        {
            _taskbarCreatedMessage = OverlayWindowNativeHelper.RegisterWindowMessage("TaskbarCreated");
            _hwndSource.AddHook(WndProc);
        }

        RepositionOnTargetMonitor();
        RegisterConfiguredHotkey();

        _fullscreenTimer.Start();

        Dispatcher.BeginInvoke(EvaluateFullscreenAndVisibility);
    }

    private void RegisterConfiguredHotkey()
    {
        if (_hwndSource is null)
        {
            return;
        }

        bool ok = _hotkeyService.TryRegister(_hwndSource.Handle, _settings.Hotkey, out string message);
        _viewModel.UpdateHotkeyStatus(ok, message);
    }

    private void RepositionOnTargetMonitor()
    {
        DisplayMonitorDescriptor? monitor = _monitorService.SelectTargetMonitor(_settings.TargetMonitorDeviceName);
        if (monitor is null)
        {
            _viewModel.UpdateMonitorStatus("No active display reported");
            return;
        }

        _viewModel.UpdateMonitorStatus(monitor.DisplaySummary);

        OverlayWindowPlacement placement = OverlayPlacementCalculator.Calculate(
            monitor,
            _viewModel.HostCanvasWidth,
            _viewModel.HostCanvasHeight);

        if (_hwndSource is not null)
        {
            OverlayWindowNativeHelper.PositionWindowPhysical(
                _hwndSource.Handle,
                placement.PhysicalX,
                placement.PhysicalY,
                placement.PhysicalWidth,
                placement.PhysicalHeight);
        }
        else
        {
            Left = placement.LogicalLeft;
            Top = placement.LogicalTop;
            Width = placement.LogicalWidth;
            Height = placement.LogicalHeight;
        }
    }

    private void AnimateNotch(bool expand)
    {
        _activeStoryboard?.Stop(this);

        double targetWidth = expand ? _settings.ExpandedWidth : _settings.CollapsedWidth;
        double targetHeight = expand ? _settings.ExpandedHeight : _settings.CollapsedHeight;
        double targetTopRadius = expand ? ExpandedTopRadius : CollapsedTopRadius;
        double targetBottomRadius = expand ? ExpandedBottomRadius : CollapsedBottomRadius;

        TimeSpan duration = TimeSpan.FromMilliseconds(_settings.MorphDurationMs);
        IEasingFunction easing = expand
            ? new CubicEase { EasingMode = EasingMode.EaseOut }
            : new CubicEase { EasingMode = EasingMode.EaseInOut };

        Storyboard storyboard = new();
        Timeline.SetDesiredFrameRate(storyboard, 60);

        AddAnimation(storyboard, NotchSurface, NotchShape.BodyWidthProperty, targetWidth, duration, easing);
        AddAnimation(storyboard, NotchSurface, NotchShape.BodyHeightProperty, targetHeight, duration, easing);
        AddAnimation(storyboard, NotchSurface, NotchShape.TopConcaveRadiusProperty, targetTopRadius, duration, easing);
        AddAnimation(storyboard, NotchSurface, NotchShape.BottomCornerRadiusProperty, targetBottomRadius, duration, easing);

        TimeSpan fadeDuration = TimeSpan.FromMilliseconds(Math.Max(100, _settings.MorphDurationMs * 0.7));
        AddAnimation(storyboard, CollapsedPanel, OpacityProperty, expand ? 0.0 : 1.0, fadeDuration, easing);
        AddAnimation(storyboard, ExpandedPanel, OpacityProperty, expand ? 1.0 : 0.0, fadeDuration, easing);

        CollapsedPanel.Visibility = Visibility.Visible;
        ExpandedPanel.Visibility = Visibility.Visible;
        CollapsedPanel.IsHitTestVisible = !expand;
        ExpandedPanel.IsHitTestVisible = expand;

        if (expand)
        {
            _viewModel.ApplyClockTick(DateTimeOffset.Now);
        }

        storyboard.Completed += (_, _) =>
        {
            if (_viewModel.IsExpanded)
            {
                CollapsedPanel.Visibility = Visibility.Collapsed;
            }
            else
            {
                ExpandedPanel.Visibility = Visibility.Collapsed;
            }
        };

        _activeStoryboard = storyboard;
        storyboard.Begin(this, isControllable: true);
    }

    private static void AddAnimation(
        Storyboard storyboard,
        DependencyObject target,
        DependencyProperty property,
        double toValue,
        TimeSpan duration,
        IEasingFunction easing)
    {
        DoubleAnimation anim = new()
        {
            To = toValue,
            Duration = duration,
            EasingFunction = easing,
        };

        Storyboard.SetTarget(anim, target);
        Storyboard.SetTargetProperty(anim, new PropertyPath(property));
        storyboard.Children.Add(anim);
    }

    private void UpdateContentClip()
    {
        double canvasWidth = NotchContentContainer.ActualWidth > 0
            ? NotchContentContainer.ActualWidth
            : _viewModel.HostCanvasWidth;

        NotchContentContainer.Clip = NotchShape.BuildNotchGeometry(
            canvasWidth,
            NotchSurface.BodyWidth,
            NotchSurface.BodyHeight,
            NotchSurface.TopConcaveRadius,
            NotchSurface.BottomCornerRadius,
            strokeTopEdge: false);
    }

    private void OnNotchGeometryUpdated(object? sender, EventArgs e)
    {
        UpdateContentClip();
    }

    private void OnNotchMouseEnter(object sender, MouseEventArgs e)
    {
        _collapseIntentTimer.Stop();
        if (_viewModel.IsExpanded || !_settings.IsOverlayVisible || _hiddenByFullscreen)
        {
            return;
        }

        if (_settings.HoverExpandDelayMs == 0)
        {
            SetExpanded(true);
            return;
        }

        _expandIntentTimer.Start();
    }

    private void OnNotchMouseLeave(object sender, MouseEventArgs e)
    {
        _expandIntentTimer.Stop();
        if (!_viewModel.IsExpanded || ShouldHoldExpanded())
        {
            return;
        }

        _collapseIntentTimer.Start();
    }

    private void OnMouseCaptureLost(object sender, MouseEventArgs e)
    {
        if (!_viewModel.IsExpanded)
        {
            return;
        }

        Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            if (Keyboard.FocusedElement is WpfTextBoxBase or PasswordBox)
            {
                return;
            }

            if (FindAncestorComboBox(Keyboard.FocusedElement as DependencyObject) is { IsDropDownOpen: true })
            {
                return;
            }

            if (_hasInteractiveFocus && _hwndSource is not null)
            {
                Keyboard.ClearFocus();
                _hasInteractiveFocus = false;
                OverlayWindowNativeHelper.SetNoActivate(_hwndSource.Handle, noActivate: true);
            }

            if (_viewModel.IsExpanded && !NotchHost.IsMouseOver && !ShouldHoldExpanded())
            {
                _collapseIntentTimer.Start();
            }
        });
    }

    private void OnCollapsedPillClick(object sender, MouseButtonEventArgs e)
    {
        if (!_viewModel.IsExpanded)
        {
            SetExpanded(true);
            e.Handled = true;
        }
    }

    private void OnDockScrollMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is ScrollViewer sv)
        {
            sv.ScrollToHorizontalOffset(sv.HorizontalOffset - e.Delta);
            e.Handled = true;
        }
    }

    private async void OnSelectIcsFileRequested(object? sender, EventArgs e)
    {
        _isModalDialogOpen = true;
        _collapseIntentTimer.Stop();

        try
        {
            WpfOpenFileDialog dialog = new()
            {
                Title = "Import iCalendar (.ics)",
                Filter = "iCalendar files (*.ics)|*.ics|All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false,
            };

            if (dialog.ShowDialog(this) == true)
            {
                await _viewModel.ImportIcsFileAsync(dialog.FileName).ConfigureAwait(true);
            }
        }
        finally
        {
            _isModalDialogOpen = false;
        }
    }

    private async void OnSelectShelfFilesRequested(object? sender, EventArgs e)
    {
        _isModalDialogOpen = true;
        _collapseIntentTimer.Stop();

        try
        {
            WpfOpenFileDialog dialog = new()
            {
                Title = "Park File References on Shelf",
                Filter = "All files (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = true,
            };

            if (dialog.ShowDialog(this) == true && dialog.FileNames.Length > 0)
            {
                await _viewModel.AddShelfFilesAsync(dialog.FileNames).ConfigureAwait(true);
            }
        }
        finally
        {
            _isModalDialogOpen = false;
        }
    }

    private void OnDragSourcePreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveChild(e.OriginalSource as DependencyObject))
        {
            _dragStartPoint = null;
            _dragCandidate = null;
            return;
        }

        _dragStartPoint = e.GetPosition(null);
        _dragCandidate = (sender as FrameworkElement)?.DataContext;
    }

    private void OnClipboardDragPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!CanBeginDrag(e) ||
            sender is not DependencyObject dragSource ||
            _dragCandidate is not ClipboardHistoryItemViewModel item)
        {
            return;
        }

        ClearDragCandidate();
        if (!WpfClipboardWriter.TryBuildDataObject(item, out WpfDataObject? dataObject, out string? error) || dataObject is null)
        {
            if (!string.IsNullOrEmpty(error))
            {
                _viewModel.ClipboardModule.StatusMessage = error;
            }

            return;
        }

        ExecuteExternalDragDrop(dragSource, dataObject);
    }

    private void OnShelfItemDragPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (!CanBeginDrag(e) ||
            sender is not DependencyObject dragSource ||
            _dragCandidate is not ShelvedFileViewModel item)
        {
            return;
        }

        ClearDragCandidate();
        if (!File.Exists(item.OriginalPath) && !Directory.Exists(item.OriginalPath))
        {
            item.RefreshFileState();
            _viewModel.ShelfModule.StatusMessage = "Cannot drag out: original file is missing on disk.";
            return;
        }

        StringCollection paths = [item.OriginalPath];
        WpfDataObject dataObject = new();
        dataObject.SetFileDropList(paths);
        ExecuteExternalDragDrop(dragSource, dataObject);
    }

    private void OnShelfDragOver(object sender, WpfDragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(WpfDataFormats.FileDrop)
            ? WpfDragDropEffects.Copy
            : WpfDragDropEffects.None;
        e.Handled = true;
    }

    private async void OnShelfDrop(object sender, WpfDragEventArgs e)
    {
        if (!e.Data.GetDataPresent(WpfDataFormats.FileDrop) ||
            e.Data.GetData(WpfDataFormats.FileDrop) is not string[] droppedPaths)
        {
            return;
        }

        e.Handled = true;
        await _viewModel.AddShelfFilesAsync(droppedPaths).ConfigureAwait(true);
    }

    private bool CanBeginDrag(MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed ||
            _dragStartPoint is not WpfPoint start ||
            _dragCandidate is null)
        {
            return false;
        }

        WpfPoint current = e.GetPosition(null);
        return Math.Abs(current.X - start.X) >= SystemParameters.MinimumHorizontalDragDistance ||
               Math.Abs(current.Y - start.Y) >= SystemParameters.MinimumVerticalDragDistance;
    }

    private void ClearDragCandidate()
    {
        _dragStartPoint = null;
        _dragCandidate = null;
    }

    private void ExecuteExternalDragDrop(DependencyObject dragSource, WpfDataObject dataObject)
    {
        _isDragDropInProgress = true;
        _collapseIntentTimer.Stop();
        try
        {
            WpfDragDrop.DoDragDrop(dragSource, dataObject, WpfDragDropEffects.Copy);
        }
        finally
        {
            _isDragDropInProgress = false;
            if (_viewModel.IsExpanded && !NotchHost.IsMouseOver && !_hasInteractiveFocus && !_isModalDialogOpen)
            {
                _collapseIntentTimer.Start();
            }
        }
    }

    private static DependencyObject? GetVisualOrLogicalParent(DependencyObject node)
    {
        if (node is Visual or System.Windows.Media.Media3D.Visual3D)
        {
            return VisualTreeHelper.GetParent(node);
        }

        return LogicalTreeHelper.GetParent(node);
    }

    private bool ShouldHoldExpanded()
    {
        if (_isModalDialogOpen || _isDragDropInProgress || Mouse.Captured is not null)
        {
            return true;
        }

        if (Keyboard.FocusedElement is WpfTextBoxBase or PasswordBox)
        {
            return _hasInteractiveFocus || IsKeyboardFocusWithin;
        }

        if (FindAncestorComboBox(Keyboard.FocusedElement as DependencyObject) is { IsDropDownOpen: true })
        {
            return true;
        }

        return false;
    }

    private static WpfComboBox? FindAncestorComboBox(DependencyObject? origin)
    {
        DependencyObject? current = origin;
        while (current is not null)
        {
            if (current is WpfComboBox comboBox)
            {
                return comboBox;
            }

            current = GetVisualOrLogicalParent(current);
        }

        return null;
    }

    private static bool IsInteractiveChild(DependencyObject? origin)
    {
        DependencyObject? current = origin;
        while (current is not null)
        {
            if (current is WpfButtonBase or WpfButton or WpfTextBoxBase or PasswordBox or WpfComboBox or WpfScrollBar)
            {
                return true;
            }

            current = GetVisualOrLogicalParent(current);
        }

        return false;
    }

    private void OnExpandIntentTick(object? sender, EventArgs e)
    {
        _expandIntentTimer.Stop();
        if (NotchHost.IsMouseOver && !_viewModel.IsExpanded)
        {
            SetExpanded(true);
        }
    }

    private void OnCollapseIntentTick(object? sender, EventArgs e)
    {
        _collapseIntentTimer.Stop();
        if (!NotchHost.IsMouseOver &&
            !ShouldHoldExpanded() &&
            _viewModel.IsExpanded)
        {
            SetExpanded(false);
        }
    }

    private void OnFullscreenCheckTick(object? sender, EventArgs e)
    {
        EvaluateFullscreenAndVisibility();
    }

    private void EvaluateFullscreenAndVisibility()
    {
        if (!_settings.IsOverlayVisible)
        {
            _hiddenByFullscreen = false;
            if (IsVisible)
            {
                SetExpanded(false);
                Hide();
                EffectiveVisibilityChanged?.Invoke(this, false);
            }

            return;
        }

        bool shouldHideForFullscreen = _settings.AutoHideOnFullscreen && FullscreenDetector.Query().IsFullscreenOrBusy;
        if (shouldHideForFullscreen)
        {
            _hiddenByFullscreen = true;
            if (IsVisible)
            {
                SetExpanded(false);
                Hide();
                EffectiveVisibilityChanged?.Invoke(this, false);
            }

            return;
        }

        _hiddenByFullscreen = false;
        if (!IsVisible)
        {
            Show();
            if (_hwndSource is not null)
            {
                OverlayWindowNativeHelper.ApplyOverlayExtendedStyles(_hwndSource.Handle);
                RepositionOnTargetMonitor();
                OverlayWindowNativeHelper.EnsureTopmost(_hwndSource.Handle);
            }

            EffectiveVisibilityChanged?.Invoke(this, true);
        }
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _viewModel.IsExpanded)
        {
            SetExpanded(false);
            e.Handled = true;
        }
    }

    private void OnWindowDeactivated(object? sender, EventArgs e)
    {
        if (_hasInteractiveFocus && _hwndSource is not null)
        {
            OverlayWindowNativeHelper.SetNoActivate(_hwndSource.Handle, noActivate: true);
            _hasInteractiveFocus = false;
        }

        if (_viewModel.IsExpanded && !NotchHost.IsMouseOver && !_isModalDialogOpen)
        {
            _collapseIntentTimer.Start();
        }
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _expandIntentTimer.Stop();
        _collapseIntentTimer.Stop();
        _fullscreenTimer.Stop();

        if (_hwndSource is not null)
        {
            _hwndSource.RemoveHook(WndProc);
            _hotkeyService.Unregister();
        }
    }

    private nint WndProc(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if (_taskbarCreatedMessage != 0 && (uint)msg == _taskbarCreatedMessage)
        {
            OverlayWindowNativeHelper.EnsureTopmost(hwnd);
            ExplorerTaskbarRecreated?.Invoke(this, EventArgs.Empty);
            return nint.Zero;
        }

        switch (msg)
        {
            case OverlayWindowNativeHelper.WmMouseActivate:
                if (_viewModel.IsExpanded && IsPointerOverTextInput())
                {
                    _hasInteractiveFocus = true;
                    OverlayWindowNativeHelper.SetNoActivate(hwnd, noActivate: false);
                    handled = true;
                    return new nint(OverlayWindowNativeHelper.MaActivate);
                }

                handled = true;
                return new nint(OverlayWindowNativeHelper.MaNoActivate);

            case OverlayWindowNativeHelper.WmHotKey:
                if (wParam.ToInt32() == _hotkeyService.RegisteredId)
                {
                    if (_settings.IsOverlayVisible && !_hiddenByFullscreen)
                    {
                        SetExpanded(!_viewModel.IsExpanded);
                    }

                    handled = true;
                }

                return nint.Zero;

            case OverlayWindowNativeHelper.WmDisplayChange:
            case OverlayWindowNativeHelper.WmDpiChanged:
            case OverlayWindowNativeHelper.WmSettingChange:
                Dispatcher.BeginInvoke(RefreshMonitorPlacement);
                return nint.Zero;

            case OverlayWindowNativeHelper.WmPowerBroadcast:
                int powerEvent = wParam.ToInt32();
                PowerBroadcastReceived?.Invoke(this, powerEvent);
                Dispatcher.BeginInvoke(RefreshMonitorPlacement);
                return nint.Zero;

            default:
                return nint.Zero;
        }
    }

    private static bool IsPointerOverTextInput()
    {
        DependencyObject? current = Mouse.DirectlyOver as DependencyObject;
        if (current is null)
        {
            return false;
        }

        while (current is not null)
        {
            if (current is WpfTextBoxBase or PasswordBox or WpfComboBox)
            {
                return true;
            }

            current = GetVisualOrLogicalParent(current);
        }

        return false;
    }
}
