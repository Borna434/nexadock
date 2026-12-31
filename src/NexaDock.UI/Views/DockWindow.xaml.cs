using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Layout;
using NexaDock.Core.Models;
using NexaDock.Core.Tray;
using NexaDock.UI.Localization;
using NexaDock.UI.Theming;
using NexaDock.UI.ViewModels;
using NexaDock.UI.Widgets;

using NexaDock.UI.Services;

namespace NexaDock.UI.Views;

/// <summary>
/// The bar. View logic only: native integration, placement and data come from injected services.
/// Handles tile clicks (cards), drag-to-reorder, drag-to-edge, context menus, window previews and
/// hiding while a full-screen app is in front.
/// </summary>
public partial class DockWindow : Window
{
    private const double DragThreshold = 6;

    private readonly DockViewModel _viewModel;
    private readonly IBackdropService _backdrop;
    private readonly IDockWindowHost _host;
    private readonly IMonitorProvider _monitors;
    private readonly IDockPositioner _positioner;
    private readonly ISettingsService _settings;
    private readonly IWindowTracker _tracker;
    private readonly ILogger<DockWindow> _logger;
    private readonly NexaDock.UI.Services.TrayIconHost _trayHost;
    private readonly BarTarget _target;
    private readonly IScreenStripCapture _stripCapture;
    private readonly IScreenStripCapture _behindCapture;
    private readonly DispatcherTimer _refractionTimer;
    private System.Windows.Media.Imaging.WriteableBitmap? _refractionBitmap;
    private byte[] _refractionPixels = [];
    private byte[] _refractionShown = [];
    private readonly CardWindow _card;
    private readonly PreviewWindow _preview;
    private readonly DispatcherTimer _hoverTimer;
    private readonly DispatcherTimer _previewHideTimer;
    private readonly DispatcherTimer _contentWatch;

    private IntPtr _hwnd;
    private bool _lastDark;
    private bool? _lastFlush;
    private bool _repositionQueued;
    private bool _fullscreenHidden;
    private double _lastContentWidth;
    private MonitorInfo? _monitor;
    private PixelRect _bounds;

    // Pointer gesture state.
    private Point? _pressPoint;
    private FrameworkElement? _pressTile;
    private WidgetViewModel? _pressWidget;
    private GestureMode _gesture;
    private int _dropIndex = -1;
    private FrameworkElement? _pressApp;

    // Hover preview state.
    private AppItemViewModel? _hoverItem;
    private FrameworkElement? _hoverElement;
    private AppsWidget? _hoverOwner;
    private readonly NexaDock.UI.Services.GlassGuard _glassGuard;
    private readonly IDesktopCapture _desktopCapture;
    private readonly DispatcherTimer _wallpaperDelay;
    private readonly DispatcherTimer _wallpaperRefresh;
    private int _wallpaperGeneration;
    private readonly DispatcherTimer _behindDelay;
    private byte[] _behindPixels = [];

    private enum GestureMode
    {
        None,
        TileDrag,
        AppDrag,
        BarDrag,
    }

    public DockWindow(
        DockViewModel viewModel,
        IBackdropService backdrop,
        IDockWindowHost host,
        IMonitorProvider monitors,
        IDockPositioner positioner,
        ISettingsService settings,
        IWindowTracker tracker,
        IThumbnailService thumbnails,
        NexaDock.UI.Services.TrayIconHost trayHost,
        BarTarget target,
        IScreenStripCapture stripCapture,
        IScreenStripCapture behindCapture,
        NexaDock.UI.Services.GlassGuard glassGuard,
        IDesktopCapture desktopCapture,
        ILogger<DockWindow> logger)
    {
        _glassGuard = glassGuard;
        _desktopCapture = desktopCapture;
        _wallpaperDelay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(600) };
        _wallpaperDelay.Tick += (_, _) =>
        {
            _wallpaperDelay.Stop();
            RefreshWallpaper();
        };
        _wallpaperRefresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMinutes(5) };
        _wallpaperRefresh.Tick += (_, _) => QueueWallpaper(); // slideshow wallpapers change without telling anyone
        _behindDelay = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(350) };
        _behindDelay.Tick += (_, _) =>
        {
            _behindDelay.Stop();
            LookBehind();
        };
        _stripCapture = stripCapture;
        _behindCapture = behindCapture;
        _refractionTimer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(100) };
        _refractionTimer.Tick += (_, _) => UpdateRefraction();
        _target = target;
        _trayHost = trayHost;
        _viewModel = viewModel;
        _backdrop = backdrop;
        _host = host;
        _monitors = monitors;
        _positioner = positioner;
        _settings = settings;
        _tracker = tracker;
        _logger = logger;

        // Must be decided before the HWND exists: layered windows cannot use the DWM system backdrop.
        var kind = backdrop.PreferredKind;
        AllowsTransparency = kind == BackdropKind.TranslucentFallback;
        _viewModel.SetBackdrop(kind);

        InitializeComponent();
        AllowDrop = true; // drag a shortcut from the desktop onto the bar to pin it

        // Screen readers and Voice Access "click" a tile through its automation peer.
        AddHandler(NexaDock.UI.Controls.AccessibleTile.InvokedEvent, new RoutedEventHandler((_, e) =>
        {
            if (e.OriginalSource is NexaDock.UI.Controls.AccessibleTile { DataContext: WidgetViewModel widget } tile)
            {
                OnTileClicked(widget, tile);
            }
        }));
        DataContext = _viewModel;

        _card = new CardWindow(backdrop, host, kind);
        _preview = new PreviewWindow(backdrop, host, thumbnails, kind);

        _hoverTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(480) };
        _hoverTimer.Tick += (_, _) =>
        {
            _hoverTimer.Stop();
            ShowPreview();
        };
        _previewHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(320) };
        _previewHideTimer.Tick += (_, _) =>
        {
            _previewHideTimer.Stop();
            HidePreview();
        };
        _contentWatch = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(700) };
        _contentWatch.Tick += (_, _) => { if (!QuietMode.IsActive) WatchContentWidth(); };

        _preview.PointerEntered += (_, _) => _previewHideTimer.Stop();
        _preview.PointerLeft += (_, _) => SchedulePreviewHide();
        _preview.WindowChosen += (_, _) => HidePreview();

        ApplyTheme();
        _viewModel.AppearanceChanged += (_, _) => ApplyTheme();
        _viewModel.LayoutInvalidated += (_, _) => QueueReposition();
        _host.PlacementInvalidated += OnPlacementInvalidated;
        _trayHost.MenuOpened += OnTrayMenuOpened;
        _tracker.Changed += OnWindowsChanged;
        _tracker.ForegroundMoved += OnWindowsChanged;
        WidgetViewModel.CardRequested += OnCardRequested;
        Loaded += (_, _) => Dispatcher.BeginInvoke(UpdateFullscreenState, DispatcherPriority.Background);
        DpiChanged += (_, _) => QueueReposition();
        IsVisibleChanged += (_, _) =>
        {
            UpdateRefractionTimer();
            if (IsVisible)
            {
                QueueReposition();
            }
            else
            {
                _card.CloseCard();
                HidePreview();
            }
        };
    }

    public IntPtr Handle => _hwnd;

    /// <summary>The settings as this bar sees them (an extra bar may have its own edge and size).</summary>
    private DockSettings Current => NexaDock.Core.Layout.BarStyles.Effective(_settings.Current, _target.Display);

    /// <summary>The main bar, or the extra bar of one secondary display.</summary>
    public BarTarget Target => _target;

    private void OnPlacementInvalidated(object? sender, EventArgs e) => Reposition();

    private void OnWindowsChanged(object? sender, EventArgs e)
    {
        UpdateFullscreenState();
        QueueLookBehind();
    }

    /// <summary>True while the user chose "Hide bar" (full-screen logic will not bring it back).</summary>
    public bool UserHidden { get; set; }

    public PixelRect Bounds => _bounds;

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        _hwnd = new WindowInteropHelper(this).Handle;

        if (_viewModel.Backdrop == BackdropKind.NativeAcrylic)
        {
            if (HwndSource.FromHwnd(_hwnd)?.CompositionTarget is { } target)
            {
                target.BackgroundColor = Colors.Transparent;
            }

            _lastDark = _viewModel.Brushes?.IsDark ?? true;
            if (!_backdrop.TryApply(_hwnd, new BackdropOptions(_lastDark, Steady: true)))
            {
                _logger.LogWarning("Native backdrop unavailable at runtime; using painted surface.");
                _viewModel.SetBackdrop(BackdropKind.TranslucentFallback);
                Background = _viewModel.Brushes?.Tint ?? Brushes.Black;
            }
            else
            {
                _glassGuard.Watch(this, _hwnd, () => _lastDark);
            }
        }

        _host.Attach(_hwnd, isMainBar: true);
        if (_viewModel.Backdrop == BackdropKind.TranslucentFallback)
        {
            Microsoft.Win32.SystemEvents.UserPreferenceChanged += OnUserPreferenceChanged;
            _wallpaperRefresh.Start();
        }

        ApplyTheme(); // corner shape needs the window handle
        _viewModel.Start();
        _contentWatch.Start();
        Reposition();
        Dispatcher.BeginInvoke(AttachOverflowWatcher, DispatcherPriority.Loaded);
        Dispatcher.BeginInvoke(() =>
        {
            _logger.LogInformation(
                "Bar ready: {Widgets} widgets, {Tiles} tiles, content {Width:0} DIP, host {HW:0}x{HH:0}, window {WW:0}x{WH:0}.",
                _viewModel.Widgets.Count, AllTiles().Count, WidgetHost.DesiredSize.Width,
                WidgetHost.ActualWidth, WidgetHost.ActualHeight, ActualWidth, ActualHeight);
            foreach (var t in AllTiles().Take(3))
            {
                var p = t.TranslatePoint(new Point(0, 0), this);
                _logger.LogDebug("Tile {Type} at {X:0},{Y:0} size {W:0}x{H:0} visible={V} opacity={O}",
                    t.DataContext?.GetType().Name, p.X, p.Y, t.ActualWidth, t.ActualHeight, t.IsVisible, t.Opacity);
            }
        }, DispatcherPriority.ContextIdle);
    }

    protected override void OnClosed(EventArgs e)
    {
        _refractionTimer.Stop();
        _wallpaperDelay.Stop();
        _wallpaperRefresh.Stop();
        _behindDelay.Stop();
        Microsoft.Win32.SystemEvents.UserPreferenceChanged -= OnUserPreferenceChanged;
        (_stripCapture as IDisposable)?.Dispose();
        (_behindCapture as IDisposable)?.Dispose();
        _host.PlacementInvalidated -= OnPlacementInvalidated;
        _trayHost.MenuOpened -= OnTrayMenuOpened;
        _tracker.Changed -= OnWindowsChanged;
        _tracker.ForegroundMoved -= OnWindowsChanged;
        WidgetViewModel.CardRequested -= OnCardRequested;
        _contentWatch.Stop();
        if (!_target.IsMain)
        {
            _viewModel.Dispose(); // an extra bar's widgets go with it
        }

        QuietMode.Forget(this);
        _glassGuard.Forget(_hwnd);
        _host.RemoveAppBar(_hwnd);
        _card.Close();
        _preview.Close();
        base.OnClosed(e);
    }

    // ---- Theme & placement ---------------------------------------------------------------------

    private void ApplyTheme()
    {
        if (_viewModel.Brushes is null || _viewModel.CardBrushes is null)
        {
            return;
        }

        ThemeResources.Apply(Resources, _viewModel.Brushes, _viewModel.Metrics, _viewModel.Spacing);
        ThemeResources.Apply(_card.Resources, _viewModel.CardBrushes, _viewModel.Metrics, _viewModel.Spacing);
        ThemeResources.Apply(_preview.Resources, _viewModel.CardBrushes, _viewModel.Metrics, _viewModel.Spacing);
        _card.ApplyChrome(_viewModel.IsDarkTheme, _viewModel.ReducedMotion);
        var light = _viewModel.Brushes.LightColor;
        var dark = _viewModel.Brushes.IsDark;
        PointerLightInner.Color = GlassBrushes.WithAlpha(light, dark ? 0.07 : 0.22);
        PointerLightOuter.Color = GlassBrushes.WithAlpha(light, 0);
        ClipPointerLight();
        _preview.ApplyChrome(_viewModel.IsDarkTheme);

        if (_hwnd != IntPtr.Zero && _viewModel.Backdrop == BackdropKind.NativeAcrylic && _lastFlush != _viewModel.IsFlush)
        {
            _lastFlush = _viewModel.IsFlush;
            _backdrop.SetRoundedCorners(_hwnd, !_viewModel.IsFlush);
        }

        if (_hwnd != IntPtr.Zero && _viewModel.Backdrop == BackdropKind.NativeAcrylic && _lastDark != dark)
        {
            _lastDark = dark;
            _backdrop.SetDarkMode(_hwnd, _lastDark);
        }
    }

    /// <summary>Computes and applies the bar bounds for the configured monitor and edge.</summary>
    public void Reposition()
    {
        _repositionQueued = false;
        if (_hwnd == IntPtr.Zero || _gesture == GestureMode.BarDrag)
        {
            return;
        }

        var settings = Current;
        var monitors = _monitors.GetMonitors();
        var monitor = _target.IsMain
            ? MonitorSelector.Select(monitors, settings.MonitorDeviceName)
            : monitors.FirstOrDefault(m => string.Equals(m.DeviceName, _target.Display, StringComparison.OrdinalIgnoreCase));
        if (monitor is null)
        {
            _logger.LogWarning("No monitor for this bar; keeping current position.");
            return;
        }

        _monitor = monitor;
        _viewModel.SetDpiScale(monitor.DpiScale);
        var contentWidth = MeasureContentWidth();
        _lastContentWidth = contentWidth;

        var options = new PlacementOptions(_viewModel.ShadowPadding, UseMonitorBounds: settings.ReplaceTaskbar);
        _bounds = _positioner.Calculate(monitor, settings, contentWidth, options);
        _host.SetBounds(_hwnd, _bounds);
        if (_target.IsMain)
        {
            _trayHost.SetHostBounds(_bounds.X, _bounds.Y, _bounds.X + _bounds.Width, _bounds.Y + _bounds.Height, settings.Edge == DockEdge.Top);
        }

        if (settings.ReplaceTaskbar)
        {
            _host.SetAppBar(_hwnd, settings.Edge, DockPositionCalculator.ReservedStrip(monitor, settings));
        }
        else
        {
            _host.RemoveAppBar(_hwnd);
        }

        var top = settings.Edge == DockEdge.Top;
        ConfigureRefraction(settings, top);
        QueueWallpaper();
        QueueLookBehind();
        Resources["DockToolTipPlacement"] = top ? PlacementMode.Bottom : PlacementMode.Top;
        Resources["DockToolTipOffset"] = top ? 8.0 : -8.0;
        UpdateFullscreenState();
    }

    private double MeasureContentWidth()
    {
        WidgetHost.Measure(new Size(double.PositiveInfinity, _viewModel.Metrics.Height));
        var pad = _viewModel.ContentPadding;
        return Math.Ceiling(WidgetHost.DesiredSize.Width + pad.Left + pad.Right + 2);
    }

    /// <summary>In compact mode the bar follows its content (apps opening, track titles changing).</summary>
    private void WatchContentWidth()
    {
        if (_settings.Current.FullWidth || _gesture != GestureMode.None || !IsVisible)
        {
            return;
        }

        if (Math.Abs(MeasureContentWidth() - _lastContentWidth) > 1)
        {
            Reposition();
        }
    }

    private void QueueReposition()
    {
        if (_repositionQueued)
        {
            return;
        }

        _repositionQueued = true;
        Dispatcher.BeginInvoke(Reposition, DispatcherPriority.Background);
    }

    private bool _showing;

    /// <summary>
    /// Shows the bar, or keeps it hidden behind a full-screen app. Use this instead of Show(): a
    /// Hide() while Show() is still running leaves Windows showing the window while WPF considers it
    /// hidden, and a bar started during a game then stayed on top of it.
    /// </summary>
    public void ShowBar()
    {
        if (_showing)
        {
            return;
        }

        _showing = true;
        try
        {
            Show();
        }
        finally
        {
            _showing = false;
        }

        UpdateFullscreenState();
    }

    private void UpdateFullscreenState()
    {
        if (_monitor is null || UserHidden || _showing || !IsLoaded)
        {
            return;
        }

        var hide = _settings.Current.HideInFullscreen && _tracker.IsCoveredByFullscreen(_monitor);
        QuietMode.Report(this, hide); // before Show, so the bar never appears with an old clock
        if (hide && IsVisible)
        {
            _fullscreenHidden = true;
            _logger.LogInformation("Bar hidden: an app is full screen.");
            Hide();
        }
        else if (!hide && _fullscreenHidden)
        {
            _fullscreenHidden = false;
            _logger.LogInformation("Bar shown again: full screen ended.");
            ShowBar();
        }
    }

    // ---- Pointer gestures ----------------------------------------------------------------------

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        HidePreview();
        _pressPoint = e.GetPosition(this);
        _pressTile = FindTile(e.OriginalSource as DependencyObject);
        _pressWidget = _pressTile?.DataContext as WidgetViewModel;
        _pressApp = _pressWidget is AppsWidget && FindAppItem(e.OriginalSource as DependencyObject) is { DataContext: AppItemViewModel { IsPinned: true } } app
            ? app
            : null;
        _pressedButton = FindAncestor(e.OriginalSource as DependencyObject, fe => fe is System.Windows.Controls.Primitives.ButtonBase);
        _gesture = GestureMode.None;
        _logger.LogDebug("Press at {X:0},{Y:0} on {Target} (source {Source}).",
            _pressPoint.Value.X, _pressPoint.Value.Y, _pressWidget?.GetType().Name ?? "background", e.OriginalSource?.GetType().Name);

        if (_card.Current is { } open && open != _pressWidget && !IsWithin(e.OriginalSource as DependencyObject, OverflowButton))
        {
            _card.CloseCard();
        }
    }

    protected override void OnPreviewMouseMove(MouseEventArgs e)
    {
        base.OnPreviewMouseMove(e);
        MovePointerLight(e);

        if (e.LeftButton != MouseButtonState.Pressed || _pressPoint is null)
        {
            TrackHover(e.OriginalSource as DependencyObject);
            return;
        }

        var pos = e.GetPosition(this);
        var delta = pos - _pressPoint.Value;

        if (_gesture == GestureMode.None)
        {
            var onTile = _pressWidget is not null && _pressWidget is not SpacerWidget;
            if (_pressApp is not null && Math.Abs(delta.X) > DragThreshold)
            {
                // A pinned app drags within the pinned apps; the rest of the apps tile stays put.
                _gesture = GestureMode.AppDrag;
                _card.CloseCard();
                HidePreview();
                CaptureMouse();
            }
            else if (onTile && Math.Abs(delta.X) > DragThreshold)
            {
                _gesture = GestureMode.TileDrag;
                _card.CloseCard();
                CaptureMouse();
            }
            else if (!onTile && _target.IsMain && (Math.Abs(delta.Y) > DragThreshold * 2 || Math.Abs(delta.X) > DragThreshold * 2))
            {
                _logger.LogDebug("Bar drag started (pressed on {Target}).", _pressWidget?.GetType().Name ?? "background");
                _gesture = GestureMode.BarDrag;
                _card.CloseCard();
                CaptureMouse();
                Opacity = 0.85;
            }
        }

        switch (_gesture)
        {
            case GestureMode.TileDrag:
                DragTile(delta.X);
                break;
            case GestureMode.AppDrag:
                DragApp(delta.X);
                break;
            case GestureMode.BarDrag:
                DragBar();
                break;
        }
    }

    protected override void OnPreviewMouseLeftButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        var gesture = _gesture;
        _gesture = GestureMode.None;
        if (IsMouseCaptured)
        {
            ReleaseMouseCapture();
        }

        switch (gesture)
        {
            case GestureMode.TileDrag:
                EndTileDrag();
                e.Handled = true;
                break;

            case GestureMode.AppDrag:
                EndAppDrag();
                e.Handled = true;
                break;

            case GestureMode.BarDrag:
                EndBarDrag();
                e.Handled = true;
                break;

            default:
                var tile = FindTile(e.OriginalSource as DependencyObject);
                if (tile is not null && tile == _pressTile && _pressWidget is not null && !IsInsideButton(e.OriginalSource as DependencyObject, tile))
                {
                    OnTileClicked(_pressWidget, tile);
                }

                break;
        }

        _pressPoint = null;
        _pressTile = null;
        _pressWidget = null;
        _pressApp = null;
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        if (_gesture == GestureMode.TileDrag)
        {
            ResetTileTransforms();
        }
        else if (_gesture == GestureMode.AppDrag)
        {
            ResetAppTransforms();
        }
        else if (_gesture == GestureMode.BarDrag)
        {
            Opacity = 1;
            Reposition();
        }

        _gesture = GestureMode.None;
    }

    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e)
    {
        base.OnPreviewMouseWheel(e);
        if (FindTile(e.OriginalSource as DependencyObject)?.DataContext is WidgetViewModel { HandlesWheel: true } widget)
        {
            widget.OnWheel(e.Delta);
            e.Handled = true;
        }
    }

    private void OnOverflowClick(object sender, RoutedEventArgs e)
    {
        _logger.LogDebug("Overflow clicked; {Count} hidden, card open: {Open}.", _viewModel.Overflow.Hidden.Count, _card.Current?.TypeId);
        if (_card.Current == _viewModel.Overflow)
        {
            _card.CloseCard();
            return;
        }

        HidePreview();
        _card.Open(_viewModel.Overflow, ScreenRect(OverflowButton), _bounds, Current.Edge, _monitor?.Bounds ?? _bounds, _monitor?.DpiScale ?? 1);
    }

    /// <summary>Hooks the tile panel's overflow report once the item panel exists.</summary>
    private void AttachOverflowWatcher()
    {
        if (FindChild<Controls.BarPanel>(WidgetHost) is not { } panel)
        {
            Dispatcher.BeginInvoke(AttachOverflowWatcher, DispatcherPriority.Loaded);
            return;
        }

        void Sync()
        {
            _viewModel.SetOverflow(panel.HiddenItems.OfType<WidgetViewModel>());
            if (!_viewModel.HasOverflow && _card.Current == _viewModel.Overflow)
            {
                _card.CloseCard();
            }
        }

        panel.OverflowChanged += (_, _) => Sync();
        Sync(); // the first layout pass may already have hidden tiles before we subscribed
    }

    private static T? FindChild<T>(DependencyObject root)
        where T : DependencyObject
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T match)
            {
                return match;
            }

            if (FindChild<T>(child) is { } nested)
            {
                return nested;
            }
        }

        return null;
    }

    private static bool IsWithin(DependencyObject? d, DependencyObject container)
    {
        while (d is not null)
        {
            if (d == container)
            {
                return true;
            }

            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }

        return false;
    }

    /// <summary>The button last pressed on the bar: a card a button asks for opens above it.</summary>
    private FrameworkElement? _pressedButton;

    private void OnCardRequested(object? sender, EventArgs e)
    {
        if (sender is not WidgetViewModel widget || !_viewModel.Widgets.Contains(widget))
        {
            return;
        }

        var tile = AllTiles().FirstOrDefault(t => t.DataContext == widget);
        if (tile is null)
        {
            return;
        }

        var anchor = _pressedButton is not null && IsDescendant(_pressedButton, tile) ? _pressedButton : tile;
        _card.Open(widget, ScreenRect(anchor), _bounds, Current.Edge, _monitor?.Bounds ?? _bounds, _monitor?.DpiScale ?? 1);
    }

    private static bool IsDescendant(DependencyObject d, DependencyObject container)
    {
        DependencyObject? current = d;
        while (current is not null)
        {
            if (current == container)
            {
                return true;
            }

            current = current is Visual ? VisualTreeHelper.GetParent(current) : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }

    private void OnTileClicked(WidgetViewModel widget, FrameworkElement tile)
    {
        _viewModel.Pulse.Acknowledge(widget.TypeId);
        if (!widget.HasCard)
        {
            widget.OnClick();
            return;
        }

        if (_card.Current == widget)
        {
            _card.CloseCard();
            return;
        }

        _card.Open(widget, ScreenRect(tile), _bounds, Current.Edge, _monitor?.Bounds ?? _bounds, _monitor?.DpiScale ?? 1);
    }

    private void DragTile(double dx)
    {
        if (_pressTile is null)
        {
            return;
        }

        _pressTile.RenderTransform = new TranslateTransform(dx, 0);
        Panel.SetZIndex(ContainerOf(_pressTile), 10);
        _pressTile.Opacity = 0.9;

        // Where would the tile land? Compare the dragged tile's centre with the others' centres.
        var tiles = AllTiles();
        var dragged = tiles.IndexOf(_pressTile);
        var centre = _pressTile.TranslatePoint(new Point(_pressTile.ActualWidth / 2, 0), WidgetHost).X;
        var target = 0;
        for (var i = 0; i < tiles.Count; i++)
        {
            if (i == dragged)
            {
                continue;
            }

            var other = tiles[i];
            // TranslatePoint includes the preview shift applied below; remove it to get the resting centre.
            var shiftX = (other.RenderTransform as TranslateTransform)?.X ?? 0;
            var otherCentre = other.TranslatePoint(new Point(other.ActualWidth / 2, 0), WidgetHost).X - shiftX;
            if (centre > otherCentre)
            {
                target++;
            }
        }

        _dropIndex = target;

        // Slide the neighbours out of the way to preview the drop.
        var shift = _pressTile.ActualWidth + _viewModel.Spacing;
        for (var i = 0; i < tiles.Count; i++)
        {
            if (i == dragged)
            {
                continue;
            }

            var offset = 0.0;
            if (dragged < target && i > dragged && i <= target)
            {
                offset = -shift;
            }
            else if (dragged > target && i >= target && i < dragged)
            {
                offset = shift;
            }

            tiles[i].RenderTransform = new TranslateTransform(offset, 0);
        }
    }

    private void EndTileDrag()
    {
        var widget = _pressWidget;
        var index = _dropIndex;
        ResetTileTransforms();
        if (widget is not null && index >= 0)
        {
            _viewModel.MoveWidget(widget, index);
        }
    }

    private void ResetTileTransforms()
    {
        foreach (var t in AllTiles())
        {
            t.RenderTransform = Transform.Identity;
            t.Opacity = 1;
            Panel.SetZIndex(ContainerOf(t), 0);
        }

        _dropIndex = -1;
    }

    /// <summary>The pinned app buttons of the apps tile <paramref name="app"/> belongs to, in order.</summary>
    private static List<FrameworkElement> PinnedAppElements(FrameworkElement app)
    {
        var list = new List<FrameworkElement>();
        if (FindAncestor(app, fe => fe is ItemsControl) is not ItemsControl items)
        {
            return list;
        }

        foreach (var data in items.Items)
        {
            if (data is not AppItemViewModel { IsPinned: true }
                || items.ItemContainerGenerator.ContainerFromItem(data) is not DependencyObject container)
            {
                continue;
            }

            if (FindDescendant(container, fe => fe.Tag as string == "AppItem") is { } element)
            {
                list.Add(element);
            }
        }

        return list;
    }

    private static FrameworkElement? FindDescendant(DependencyObject root, Func<FrameworkElement, bool> match)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is FrameworkElement fe && match(fe))
            {
                return fe;
            }

            if (FindDescendant(child, match) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    private void DragApp(double dx)
    {
        if (_pressApp is null)
        {
            return;
        }

        var apps = PinnedAppElements(_pressApp);
        var dragged = apps.IndexOf(_pressApp);
        if (dragged < 0)
        {
            return;
        }

        // Stay within the pinned apps.
        var first = apps[0].TranslatePoint(default, _pressApp).X - ((apps[0].RenderTransform as TranslateTransform)?.X ?? 0);
        var last = apps[^1].TranslatePoint(default, _pressApp).X - ((apps[^1].RenderTransform as TranslateTransform)?.X ?? 0);
        var self = (_pressApp.RenderTransform as TranslateTransform)?.X ?? 0;
        dx = Math.Clamp(dx, first + self, last + self);

        _pressApp.RenderTransform = new TranslateTransform(dx, 0);
        Panel.SetZIndex(ContainerOfApp(_pressApp), 10);
        _pressApp.Opacity = 0.85;

        var width = _pressApp.ActualWidth;
        var target = Math.Clamp(dragged + (int)Math.Round(dx / Math.Max(1, width)), 0, apps.Count - 1);
        _dropIndex = target;

        for (var i = 0; i < apps.Count; i++)
        {
            if (i == dragged)
            {
                continue;
            }

            var offset = 0.0;
            if (dragged < target && i > dragged && i <= target)
            {
                offset = -width;
            }
            else if (dragged > target && i >= target && i < dragged)
            {
                offset = width;
            }

            apps[i].RenderTransform = new TranslateTransform(offset, 0);
        }
    }

    private static UIElement ContainerOfApp(FrameworkElement app) =>
        FindAncestor(VisualTreeHelper.GetParent(app), fe => fe is ContentPresenter) ?? app;

    private void EndAppDrag()
    {
        var item = _pressApp?.DataContext as AppItemViewModel;
        var apps = _pressWidget as AppsWidget;
        var index = _dropIndex;
        ResetAppTransforms();
        if (item is not null && apps is not null && index >= 0)
        {
            _logger.LogInformation("Pinned app {Name} moved to position {Index}.", item.Name, index);
            apps.MovePinned(item, index);
        }
    }

    private void ResetAppTransforms()
    {
        if (_pressApp is not null)
        {
            foreach (var a in PinnedAppElements(_pressApp))
            {
                a.RenderTransform = Transform.Identity;
                a.Opacity = 1;
                Panel.SetZIndex(ContainerOfApp(a), 0);
            }

            _pressApp.RenderTransform = Transform.Identity;
            _pressApp.Opacity = 1;
        }

        _dropIndex = -1;
    }

    private void DragBar()
    {
        var p = _host.GetPointer();
        var w = _bounds.Width;
        var h = _bounds.Height;
        var monitor = MonitorSelector.FromPoint(_monitors.GetMonitors(), p.X, p.Y);
        var x = monitor is null ? p.X - w / 2 : Math.Clamp(p.X - w / 2, monitor.Bounds.X, Math.Max(monitor.Bounds.X, monitor.Bounds.Right - w));
        _host.SetBounds(_hwnd, new PixelRect(x, p.Y - h / 2, w, h));
    }

    private void EndBarDrag()
    {
        Opacity = 1;
        var p = _host.GetPointer();
        var monitors = _monitors.GetMonitors();
        var monitor = MonitorSelector.FromPoint(monitors, p.X, p.Y);
        if (monitor is null)
        {
            Reposition();
            return;
        }

        var edge = p.Y < monitor.Bounds.Y + monitor.Bounds.Height / 2 ? DockEdge.Top : DockEdge.Bottom;
        var before = _settings.Current;
        if (!_target.IsMain)
        {
            // An extra bar stays on its display; dragging it only picks its edge there.
            if (string.Equals(monitor.DeviceName, _target.Display, StringComparison.OrdinalIgnoreCase))
            {
                var display = _target.Display!;
                _settings.Update(s => NexaDock.Core.Layout.BarStyles.WithEdge(s, display, edge == s.Edge ? null : edge));
            }

            if (_settings.Current.Equals(before))
            {
                Reposition();
            }

            return;
        }

        string? device = monitor.IsPrimary ? null : monitor.DeviceName;
        _settings.Update(s => s with { Edge = edge, MonitorDeviceName = device });
        if (_settings.Current.Equals(before))
        {
            Reposition(); // same place: snap back
        }
    }

    // ---- Drop to pin ---------------------------------------------------------------------------

    /// <summary>The apps widget a drop at <paramref name="source"/> pins to: the one under it, else this bar's.</summary>
    private AppsWidget? DropTarget(DependencyObject? source) =>
        FindTile(source)?.DataContext as AppsWidget ?? _viewModel.Widgets.OfType<AppsWidget>().FirstOrDefault();

    protected override void OnPreviewDragOver(DragEventArgs e)
    {
        base.OnPreviewDragOver(e);
        if (ShellDrop.HasContent(e.Data) && DropTarget(e.OriginalSource as DependencyObject) is not null)
        {
            e.Effects = DragDropEffects.Link;
            e.Handled = true;
        }
    }

    protected override void OnPreviewDragEnter(DragEventArgs e)
    {
        base.OnPreviewDragEnter(e);
        OnPreviewDragOver(e);
    }

    protected override void OnPreviewDrop(DragEventArgs e)
    {
        base.OnPreviewDrop(e);
        var source = e.OriginalSource as DependencyObject;
        if (!ShellDrop.HasContent(e.Data) || DropTarget(source) is not { } apps)
        {
            return;
        }

        var drops = ShellDrop.Read(e.Data, out var raw);
        var before = FindAppItem(source)?.DataContext as AppItemViewModel;
        var pinned = drops.Count == 0 ? 0 : apps.PinTargets(drops, before);
        _logger.LogInformation("Drop on the bar: {Pinned} pinned of {Count} ({Raw}).", pinned, drops.Count, raw);
        e.Effects = DragDropEffects.Link;
        e.Handled = true;
    }

    // ---- Context menus -------------------------------------------------------------------------

    protected override void OnPreviewMouseRightButtonUp(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseRightButtonUp(e);
        if (FindAncestor(e.OriginalSource as DependencyObject, fe => fe is Controls.TrayIconButton) is not null)
        {
            return; // the app opens its own menu
        }

        e.Handled = true;
        HidePreview();
        _card.CloseCard();

        var source = e.OriginalSource as DependencyObject;
        var menu = GlassMenu.Create(_viewModel.CardBrushes);

        if (FindAppItem(source) is { } appElement && appElement.DataContext is AppItemViewModel app
            && FindTile(source)?.DataContext is AppsWidget apps)
        {
            foreach (var item in apps.GetItemMenu(app))
            {
                menu.Items.Add(Item(item.Header, item.Execute, item.IsEnabled, item.Glyph));
            }

            menu.Items.Add(new Separator());
        }
        else if (FindTile(source)?.DataContext is WidgetViewModel widget)
        {
            foreach (var item in widget.GetMenuItems())
            {
                menu.Items.Add(Item(item.Header, item.Execute, item.IsEnabled, item.Glyph));
            }

            menu.Items.Add(Item(Loc.F("menu.remove", Loc.T($"widget.{widget.TypeId}.name")), () => _viewModel.RemoveWidget(widget), glyph: MenuGlyphs.Remove));
            menu.Items.Add(new Separator());
        }

        // Profiles: pick one manually, or let triggers switch automatically.
        var profiles = new MenuItem { Header = Loc.T("menu.profile"), Icon = MenuGlyphs.Profile };
        foreach (var p in _viewModel.Profiles)
        {
            var id = p.Id;
            var item = Item(p.Name, () => _viewModel.SelectProfile(id));
            item.IsCheckable = true;
            item.IsChecked = p.Id == _viewModel.ActiveProfileId;
            profiles.Items.Add(item);
        }

        profiles.Items.Add(new Separator());
        var auto = Item(Loc.T("menu.autoSwitch"), () => _viewModel.SetAutoSwitch(!_settings.Current.AutoSwitchProfiles));
        auto.IsCheckable = true;
        auto.IsChecked = _settings.Current.AutoSwitchProfiles;
        profiles.Items.Add(auto);
        if (_target.IsMain)
        {
            menu.Items.Add(profiles);
        }

        menu.Items.Add(Item(Loc.T("menu.pinApp"), () => _viewModel.PinAppCommand.Execute(null), glyph: MenuGlyphs.Pin));
        menu.Items.Add(Item(Loc.T("menu.search"), () => _viewModel.OpenLauncherCommand.Execute(null), glyph: MenuGlyphs.Search));
        menu.Items.Add(Item(Loc.T("menu.settings"), () => _viewModel.OpenSettingsCommand.Execute(null), glyph: MenuGlyphs.Settings));
        menu.Items.Add(Item(Loc.T("menu.taskManager"), OpenTaskManager, glyph: MenuGlyphs.TaskManager));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item(Loc.T("menu.exit"), () => _viewModel.ExitCommand.Execute(null), glyph: MenuGlyphs.Exit));

        OpenMenu(menu);
    }

    /// <summary>
    /// The bar never takes focus (WS_EX_NOACTIVATE). A WPF menu closes as soon as it loses mouse
    /// capture, and Windows drops capture whenever the foreground moves to another thread: giving
    /// focus to the open menu therefore closed it again a moment later. So the bar takes the
    /// foreground first (the right-click allows it) and the menu opens afterwards, on a thread that
    /// already has it. When the menu closes without anything else taking focus, the window that
    /// had it before gets it back.
    /// </summary>
    /// <param name="previous">The window to give the focus back to, if not the one that has it now.</param>
    /// <param name="afterChoice">Awaited before that.</param>
    private void OpenMenu(ContextMenu menu, IntPtr? previous = null, Func<Task>? afterChoice = null)
    {
        var back = previous ?? GetForegroundWindow();
        ForceForeground(_hwnd);

        void OnClosed(object? sender, RoutedEventArgs e)
        {
            menu.Closed -= OnClosed;
            Dispatcher.BeginInvoke(async () =>
            {
                if (afterChoice is not null)
                {
                    await afterChoice(); // the app may bring a window to the front first
                }

                if (GetForegroundWindow() == _hwnd && back != IntPtr.Zero && back != _hwnd && IsWindow(back))
                {
                    SetForegroundWindow(back);
                }
            }, DispatcherPriority.ApplicationIdle);
        }

        menu.Closed += OnClosed;
        menu.PlacementTarget = this;
        menu.Placement = PlacementMode.MousePoint;
        menu.IsOpen = true;
    }

    /// <summary>Shows the menu a background app opened for its icon, with the app's own texts.</summary>
    private void OnTrayMenuOpened(object? sender, TrayMenuOpened e)
    {
        if (e.Source != this && e.Source != _card)
        {
            return; // clicked on another display's bar
        }

        Task? running = null;
        var menu = GlassMenu.Create(_viewModel.CardBrushes);
        GlassMenu.Fill(menu, e.Items, path => running = _trayHost.ChooseAsync(e, path));
        OpenMenu(menu, e.FocusBefore, async () =>
        {
            if (running is not null)
            {
                await running;
                await Task.Delay(300);
            }
        });
    }

    /// <summary>
    /// SetForegroundWindow is refused at times (foreground lock). Joining the input of the thread
    /// that has the foreground for the call lets it through.
    /// </summary>
    internal static void ForceForeground(IntPtr hwnd)
    {
        if (SetForegroundWindow(hwnd) && GetForegroundWindow() == hwnd)
        {
            return;
        }

        var foreground = GetForegroundWindow();
        var theirs = GetWindowThreadProcessId(foreground, out _);
        var ours = GetCurrentThreadId();
        var attached = theirs != 0 && theirs != ours && AttachThreadInput(ours, theirs, true);
        try
        {
            BringWindowToTop(hwnd);
            SetForegroundWindow(hwnd);
        }
        finally
        {
            if (attached)
            {
                AttachThreadInput(ours, theirs, false);
            }
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool SetForegroundWindow(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool BringWindowToTop(IntPtr hwnd);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool AttachThreadInput(uint idAttach, uint idAttachTo, bool attach);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr hwnd);

    /// <summary>Opens Windows Task Manager, as the taskbar's own menu does.</summary>
    private static void OpenTaskManager()
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("taskmgr.exe") { UseShellExecute = true });
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // Cancelled UAC prompt or Task Manager disabled by policy: nothing to do.
        }
    }

    private static MenuItem Item(string header, Action action, bool enabled = true, string? glyph = null)
    {
        var item = new MenuItem { Header = header, IsEnabled = enabled, Icon = glyph };
        item.Click += (_, _) => action();
        return item;
    }

    // ---- Window previews -------------------------------------------------------------------------

    private void TrackHover(DependencyObject? source)
    {
        var element = FindAppItem(source);
        var item = element?.DataContext as AppItemViewModel;
        if (item == _hoverItem)
        {
            if (item is not null)
            {
                _previewHideTimer.Stop();
            }

            return;
        }

        _hoverItem = item;
        _hoverElement = element;
        _hoverOwner = element is null ? null : FindTile(element)?.DataContext as AppsWidget;
        _hoverTimer.Stop();

        if (item is null)
        {
            SchedulePreviewHide();
            return;
        }

        _previewHideTimer.Stop();
        if (_preview.IsVisible)
        {
            ShowPreview(); // already previewing: switch instantly
        }
        else if (item.IsRunning)
        {
            _hoverTimer.Start();
        }
    }

    // ---- Painted glass ------------------------------------------------------------------------------

    /// <summary>Downscale before blurring: cheaper, and the stretch back up adds its own softness.</summary>
    private const int WallpaperScale = 4;

    private void OnUserPreferenceChanged(object? sender, Microsoft.Win32.UserPreferenceChangedEventArgs e)
    {
        if (e.Category is Microsoft.Win32.UserPreferenceCategory.Desktop or Microsoft.Win32.UserPreferenceCategory.General)
        {
            Dispatcher.BeginInvoke(QueueWallpaper);
        }
    }

    /// <summary>Waits for the bar to settle (moves come in bursts) before painting the wallpaper behind it.</summary>
    private void QueueWallpaper()
    {
        if (_viewModel.Backdrop != BackdropKind.TranslucentFallback || _hwnd == IntPtr.Zero)
        {
            return;
        }

        _wallpaperDelay.Stop();
        _wallpaperDelay.Start();
    }

    /// <summary>
    /// Without DWM blur the bar is a flat tint. Painting the wallpaper behind it, blurred, under that
    /// tint brings back most of the frosted look. Capture and blur run off the UI thread.
    /// </summary>
    private void RefreshWallpaper()
    {
        if (_viewModel.Backdrop != BackdropKind.TranslucentFallback || _monitor is null || !IsVisible || Root.ActualWidth <= 0)
        {
            return;
        }

        var glass = Root.TransformToAncestor(this).TransformBounds(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight));
        var scale = _monitor.DpiScale > 0 ? _monitor.DpiScale : 1;
        var region = new PixelRect(
            _bounds.X + (int)Math.Round(glass.X * scale),
            _bounds.Y + (int)Math.Round(glass.Y * scale),
            Math.Max(1, (int)Math.Round(glass.Width * scale)),
            Math.Max(1, (int)Math.Round(glass.Height * scale)));
        var generation = ++_wallpaperGeneration;
        var capture = _desktopCapture;

        _ = Task.Run(() =>
        {
            DesktopSample? sample = null;
            IReadOnlyList<NexaDock.Core.Theming.Rgb> behind = [];
            try
            {
                sample = capture.Capture(region, WallpaperScale);
                if (sample is not null)
                {
                    behind = NexaDock.Core.Theming.GlassContrast.Pieces(sample.Bgra, sample.Width, sample.Height);
                    var radius = Math.Max(2, sample.Height / 3);
                    NexaDock.Core.Theming.BoxBlur.Apply(sample.Bgra, sample.Width, sample.Height, radius);
                }
            }
            catch (Exception ex)
            {
                _logger.LogDebug(ex, "Wallpaper capture failed.");
            }

            Dispatcher.BeginInvoke(() =>
            {
                if (generation != _wallpaperGeneration)
                {
                    return; // the bar moved again meanwhile
                }

                if (sample is null)
                {
                    Wallpaper.Visibility = Visibility.Collapsed;
                    return;
                }

                var bitmap = System.Windows.Media.Imaging.BitmapSource.Create(
                    sample.Width, sample.Height, 96, 96, PixelFormats.Bgr32, null, sample.Bgra, sample.Width * 4);
                bitmap.Freeze();
                WallpaperBrush.ImageSource = bitmap;
                Wallpaper.Visibility = Visibility.Visible;
                _viewModel.SetBehind(behind); // painted glass shows the wallpaper, whatever window is there
            }, DispatcherPriority.Background);
        });
    }

    // ---- Readable text ------------------------------------------------------------------------------

    /// <summary>Middle of the row that is read, in DIPs from the top: below the edge light, above every tile.</summary>
    private const double BareGlass = 3.5;

    /// <summary>Waits until windows have settled, so the text does not change colour while one is dragged past.</summary>
    private void QueueLookBehind()
    {
        if (_viewModel.Backdrop == BackdropKind.NativeAcrylic && _hwnd != IntPtr.Zero)
        {
            _behindDelay.Stop();
            _behindDelay.Start();
        }
    }

    /// <summary>
    /// Reads one row of the bar's own bare glass from the screen, works out what shines through it and
    /// lets text and icons adapt. Windows cannot leave the bar out of a capture, but its tint is known.
    /// Only the average colours are kept, in memory.
    /// </summary>
    private void LookBehind()
    {
        if (!IsVisible || QuietMode.IsActive || _bounds.Width <= 0 || _bounds.Height <= 0 || IsMouseOver || _gesture == GestureMode.BarDrag)
        {
            return;
        }

        var size = _bounds.Width * 4;
        if (_behindPixels.Length != size)
        {
            _behindPixels = new byte[size];
        }

        var row = new PixelRect(_bounds.X, _bounds.Y + (int)(BareGlass * (_monitor?.DpiScale ?? 1)), _bounds.Width, 1);
        if (_behindCapture.Capture(row, _behindPixels))
        {
            _viewModel.SetShown(NexaDock.Core.Theming.GlassContrast.Pieces(_behindPixels, row.Width, row.Height), BareGlass / _viewModel.Metrics.Height);
        }
    }

    // ---- Liquid refraction --------------------------------------------------------------------------

    private const int RefractionSourcePixels = 16;

    /// <summary>Shows the rim on the inner edge (top for a bottom bar) and runs it only while useful.</summary>
    private void ConfigureRefraction(DockSettings settings, bool topEdge)
    {
        var on = settings.LiquidRefraction && _viewModel.Backdrop == BackdropKind.NativeAcrylic;
        RefractionRim.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        RefractionRim.VerticalAlignment = topEdge ? VerticalAlignment.Bottom : VerticalAlignment.Top;
        RefractionMask.StartPoint = topEdge ? new Point(0, 1) : new Point(0, 0);
        RefractionMask.EndPoint = topEdge ? new Point(0, 0) : new Point(0, 1);
        UpdateRefractionTimer();
    }

    private void UpdateRefractionTimer()
    {
        var run = RefractionRim.Visibility == Visibility.Visible && IsVisible && !_fullscreenHidden && _bounds.Width > 0;
        if (run && !_refractionTimer.IsEnabled)
        {
            _refractionTimer.Start();
        }
        else if (!run && _refractionTimer.IsEnabled)
        {
            _refractionTimer.Stop();
        }
    }

    /// <summary>
    /// Copies the strip of screen just beyond the bar's inner edge (never the bar itself) and shows
    /// it mirrored in the rim, squeezed from 16 px into 12: the bend of light at a curved edge.
    /// </summary>
    private void UpdateRefraction()
    {
        if (!IsVisible || _fullscreenHidden || _monitor is null)
        {
            UpdateRefractionTimer();
            return;
        }

        // Tooltips and window previews open just above the bar while the pointer is on it:
        // keep the last strip instead of bending our own popups into the rim.
        if (IsMouseOver)
        {
            return;
        }

        var glass = Root.TransformToAncestor(this).TransformBounds(new Rect(0, 0, Root.ActualWidth, Root.ActualHeight));
        var scale = _monitor.DpiScale > 0 ? _monitor.DpiScale : 1;
        var x = _bounds.X + (int)Math.Round(glass.X * scale);
        var width = Math.Max(1, (int)Math.Round(glass.Width * scale));
        var topEdge = Current.Edge == DockEdge.Top;
        var y = topEdge
            ? _bounds.Y + (int)Math.Round(glass.Bottom * scale)
            : _bounds.Y + (int)Math.Round(glass.Y * scale) - RefractionSourcePixels;
        var region = new PixelRect(x, y, width, RefractionSourcePixels);

        // Nothing beyond the screen edge to bend (e.g. a bar at the very top).
        var screen = _monitor.Bounds;
        if (region.Y < screen.Y || region.Bottom > screen.Bottom)
        {
            return;
        }

        var size = width * RefractionSourcePixels * 4;
        if (_refractionPixels.Length != size)
        {
            _refractionPixels = new byte[size];
            _refractionShown = new byte[size];
            _refractionBitmap = new System.Windows.Media.Imaging.WriteableBitmap(width, RefractionSourcePixels, 96, 96, PixelFormats.Bgr32, null);
            RefractionBrush.ImageSource = _refractionBitmap;
        }

        // Only touch the bitmap when the strip changed: an unchanged screen costs no re-render.
        if (_stripCapture.Capture(region, _refractionPixels) && !_refractionPixels.AsSpan().SequenceEqual(_refractionShown))
        {
            // Blurred, so the rim reads as light bending in the glass, not a pasted strip of screen.
            _refractionBlurred = SoftStrip(_refractionPixels, width, RefractionSourcePixels, _refractionBlurred);
            _refractionBitmap!.WritePixels(new Int32Rect(0, 0, width, RefractionSourcePixels), _refractionBlurred, width * 4, 0);
            (_refractionShown, _refractionPixels) = (_refractionPixels, _refractionShown);
        }
    }

    private byte[] _refractionBlurred = [];

    /// <summary>
    /// A wide horizontal box blur, and every row pulled towards the strip's average colour, so
    /// what lies above the bar becomes a soft glow of its colours instead of a sharp mirror image.
    /// </summary>
    private static byte[] SoftStrip(byte[] src, int width, int height, byte[] dst)
    {
        if (dst.Length != src.Length)
        {
            dst = new byte[src.Length];
        }

        const int Radius = 24;
        Span<long> avg = stackalloc long[3];
        Span<long> sum = stackalloc long[3];
        for (var i = 0; i < src.Length; i += 4)
        {
            avg[0] += src[i]; avg[1] += src[i + 1]; avg[2] += src[i + 2];
        }

        var count = Math.Max(1, src.Length / 4);
        for (var c = 0; c < 3; c++) avg[c] /= count;

        for (var y = 0; y < height; y++)
        {
            var row = y * width * 4;
            sum.Clear();
            var n = 0;
            for (var x = -Radius; x < width + Radius; x++)
            {
                var add = x + Radius;
                if (add < width)
                {
                    var p = row + add * 4;
                    sum[0] += src[p]; sum[1] += src[p + 1]; sum[2] += src[p + 2];
                    n++;
                }

                var drop = x - Radius - 1;
                if (drop >= 0)
                {
                    var p = row + drop * 4;
                    sum[0] -= src[p]; sum[1] -= src[p + 1]; sum[2] -= src[p + 2];
                    n--;
                }

                if (x >= 0 && x < width && n > 0)
                {
                    var o = row + x * 4;
                    for (var c = 0; c < 3; c++)
                    {
                        dst[o + c] = (byte)((sum[c] / n + avg[c]) / 2);
                    }

                    dst[o + 3] = 255;
                }
            }
        }

        return dst;
    }

    // ---- Pointer light ------------------------------------------------------------------------------

    /// <summary>A soft light that follows the pointer along the glass, like a reflection.</summary>
    private void MovePointerLight(MouseEventArgs e)
    {
        var width = Root.ActualWidth;
        if (width <= 0)
        {
            return;
        }

        PointerLightShift.X = Math.Clamp(e.GetPosition(Root).X, 0, width) - PointerLight.Width / 2;
        if (PointerLight.Opacity < 1 && !_pointerLightShown)
        {
            _pointerLightShown = true;
            FadePointerLight(1);
        }
    }

    private void OnPointerLightHostSizeChanged(object sender, SizeChangedEventArgs e) => ClipPointerLight();

    /// <summary>Keeps the light inside the bar, also at its rounded corners.</summary>
    private void ClipPointerLight()
    {
        var radius = _viewModel.CornerRadius.TopLeft;
        var clip = new RectangleGeometry(new Rect(PointerLightHost.RenderSize), radius, radius);
        clip.Freeze();
        PointerLightHost.Clip = clip;
    }

    private bool _pointerLightShown;

    private void FadePointerLight(double to)
    {
        if (_viewModel.ReducedMotion)
        {
            PointerLight.BeginAnimation(OpacityProperty, null);
            PointerLight.Opacity = to;
            return;
        }

        PointerLight.BeginAnimation(OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(to, TimeSpan.FromMilliseconds(to > 0 ? 160 : 320))
        {
            EasingFunction = new System.Windows.Media.Animation.CubicEase { EasingMode = System.Windows.Media.Animation.EasingMode.EaseOut },
        });
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        _pointerLightShown = false;
        FadePointerLight(0);
        _hoverTimer.Stop();
        _hoverItem = null;
        SchedulePreviewHide();
    }

    private void ShowPreview()
    {
        if (_hoverItem is not { IsRunning: true } item || _hoverElement is null || _hoverOwner is null || _card.Current is not null)
        {
            HidePreview();
            return;
        }

        _preview.ShowFor(item, _hoverOwner, ScreenRect(_hoverElement), _bounds, Current.Edge, _monitor?.Bounds ?? _bounds, _monitor?.DpiScale ?? 1);
    }

    private void SchedulePreviewHide()
    {
        if (_preview.IsVisible)
        {
            _previewHideTimer.Stop();
            _previewHideTimer.Start();
        }
    }

    private void HidePreview()
    {
        _hoverTimer.Stop();
        _previewHideTimer.Stop();
        _preview.HidePreview();
    }

    // ---- Visual-tree helpers ---------------------------------------------------------------------

    private PixelRect ScreenRect(FrameworkElement element)
    {
        var scale = _monitor?.DpiScale ?? 1;
        var topLeft = element.PointToScreen(new Point(0, 0));
        return new PixelRect((int)topLeft.X, (int)topLeft.Y, (int)Math.Round(element.ActualWidth * scale), (int)Math.Round(element.ActualHeight * scale));
    }

    private static FrameworkElement? FindTile(DependencyObject? d) => FindAncestor(d, fe => fe.Tag as string == "TileHost");

    private static FrameworkElement? FindAppItem(DependencyObject? d) => FindAncestor(d, fe => fe.Tag as string == "AppItem");

    private static FrameworkElement? FindAncestor(DependencyObject? d, Func<FrameworkElement, bool> match)
    {
        while (d is not null)
        {
            if (d is FrameworkElement fe && match(fe))
            {
                return fe;
            }

            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }

        return null;
    }

    private static bool IsInsideButton(DependencyObject? d, FrameworkElement stopAt)
    {
        while (d is not null && d != stopAt)
        {
            if (d is ButtonBase)
            {
                return true;
            }

            d = d is Visual ? VisualTreeHelper.GetParent(d) : LogicalTreeHelper.GetParent(d);
        }

        return false;
    }

    private List<FrameworkElement> AllTiles()
    {
        var list = new List<FrameworkElement>();
        for (var i = 0; i < WidgetHost.Items.Count; i++)
        {
            if (WidgetHost.ItemContainerGenerator.ContainerFromIndex(i) is ContentPresenter cp
                && VisualTreeHelper.GetChildrenCount(cp) > 0
                && VisualTreeHelper.GetChild(cp, 0) is FrameworkElement tile)
            {
                list.Add(tile);
            }
        }

        return list;
    }

    private static UIElement ContainerOf(FrameworkElement tile) =>
        VisualTreeHelper.GetParent(tile) as UIElement ?? tile;
}
