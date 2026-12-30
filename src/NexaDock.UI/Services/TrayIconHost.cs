using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Windows.Input;
using System.Windows.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Tray;
using ManagedShell.WindowsTray;
using MsNotifyIcon = ManagedShell.WindowsTray.NotifyIcon;
using MsRect = ManagedShell.Interop.NativeMethods.Rect;

namespace NexaDock.UI.Services;

/// <summary>One notification-area icon of a background app, as shown on the bar.</summary>
public sealed partial class TrayIconItem : ObservableObject
{
    internal TrayIconItem(MsNotifyIcon icon)
    {
        Source = icon;
        Refresh();
    }

    internal MsNotifyIcon Source { get; }

    [ObservableProperty] private ImageSource? _icon;
    [ObservableProperty] private string _title = string.Empty;
    [ObservableProperty] private bool _isPinned;

    /// <summary>Stable key used to remember pinned icons (GUID or path + id).</summary>
    public string Identifier => Source.Identifier;

    internal void Refresh()
    {
        Icon = Source.Icon;
        Title = string.IsNullOrWhiteSpace(Source.Title)
            ? Path.GetFileNameWithoutExtension(Source.Path ?? string.Empty)
            : Source.Title.Trim();
        IsPinned = Source.IsPinned;
    }

    // ---- Mouse forwarding (the app reacts exactly as it would on the Windows taskbar) ----------

    /// <summary>Where the icon is on screen (physical pixels), for apps that position flyouts.</summary>
    public void SetPlacement(int left, int top, int right, int bottom) =>
        Source.Placement = new MsRect(left, top, right, bottom);

    public void MouseEnter() => Source.IconMouseEnter(CursorParam());

    public void MouseLeave() => Source.IconMouseLeave(CursorParam());

    public void MouseMove() => Source.IconMouseMove(CursorParam());

    public void MouseDown(MouseButton button) => Source.IconMouseDown(button, CursorParam(), (int)GetDoubleClickTime());

    /// <summary>The window that owns the icon and gets its clicks.</summary>
    internal IntPtr Window => Source.HWnd;

    /// <summary>A whole click, for opening the app's menu a second time.</summary>
    internal void Click(MouseButton button)
    {
        MouseDown(button);
        MouseUp(button);
    }

    internal static TimeSpan DoubleClickTime => TimeSpan.FromMilliseconds(GetDoubleClickTime());

    public void MouseUp(MouseButton button)
    {
        // The app usually brings a window or menu to the front; it may do so because we received
        // the click (our windows never activate themselves).
        if (Source.HWnd != IntPtr.Zero && GetWindowThreadProcessId(Source.HWnd, out var pid) != 0)
        {
            AllowSetForegroundWindow(pid);
        }

        Source.IconMouseUp(button, CursorParam(), (int)GetDoubleClickTime());
    }

    private static uint CursorParam()
    {
        GetCursorPos(out var p);
        return (uint)((p.Y & 0xFFFF) << 16 | (p.X & 0xFFFF));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern uint GetDoubleClickTime();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint processId);

    [DllImport("user32.dll")]
    private static extern bool AllowSetForegroundWindow(uint processId);
}

/// <summary>A menu an app opened for its icon.</summary>
/// <param name="ClickedAt">Milliseconds since Windows started.</param>
/// <param name="FocusBefore">The window that had the focus before the click; apps take it to open their menu.</param>
/// <param name="Source">The window (bar or card) whose icon was clicked.</param>
public sealed record TrayMenuOpened(
    TrayIconItem Item, MouseButton Button, long ClickedAt, IntPtr FocusBefore, IReadOnlyList<TrayMenuItem> Items, System.Windows.Window? Source);

/// <summary>
/// Hosts the notification area (icons of background apps such as Discord or Steam) through
/// ManagedShell, the library behind RetroBar. Started when a Tray widget is on the bar, stopped
/// when the last one goes or NexaDock exits; Windows keeps its own copy of every icon all along,
/// so nothing is lost if NexaDock stops or crashes.
/// </summary>
public sealed partial class TrayIconHost : ObservableObject, IDisposable
{
    private const string PinnedKey = "tray.pinned";

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr childAfter, string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(IntPtr hWnd, IntPtr insertAfter, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SendNotifyMessage(IntPtr hWnd, uint message, IntPtr wParam, IntPtr lParam);

    private readonly IKeyValueStore _store;
    private readonly ILogger<TrayIconHost> _logger;
    private readonly ITrayMenuReader _menus;
    private readonly Dictionary<MsNotifyIcon, TrayIconItem> _items = [];
    private readonly string? _ownPath = Environment.ProcessPath;
    private TrayService? _trayService;
    private NotificationArea? _area;
    private int _users;
    private int _loggedCount = -1;

    public TrayIconHost(IKeyValueStore store, ITrayMenuReader menus, ILogger<TrayIconHost> logger)
    {
        _store = store;
        _menus = menus;
        _logger = logger;
    }

    /// <summary>Every visible icon, in the order apps registered them.</summary>
    public ObservableCollection<TrayIconItem> All { get; } = [];

    /// <summary>Icons the user pinned to the bar.</summary>
    public ObservableCollection<TrayIconItem> Pinned { get; } = [];

    [ObservableProperty] private bool _isAvailable;
    [ObservableProperty] private int _hiddenCount;
    [ObservableProperty] private bool _hasIcons;

    public void Attach()
    {
        if (++_users > 1 || _area is not null || _startPending)
        {
            return;
        }

        // Start once the bars have settled: while they register their screen space our tray
        // window briefly steps aside, and icons that apps re-add at that moment would go to
        // Explorer instead of us.
        _startPending = true;
        var timer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(1.5) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            _startPending = false;
            if (_users > 0 && _area is null)
            {
                StartHosting();
            }
        };
        timer.Start();
    }

    private bool _startPending;

    private void StartHosting()
    {

        try
        {
            _trayService = new TrayService();
            _area = new NotificationArea(LoadPinned(), _trayService, new ExplorerTrayService());
            _area.Initialize();
            if (_area.IsFailed)
            {
                _logger.LogWarning("Notification area could not be hosted.");
            }

            _area.TrayIcons.CollectionChanged += OnIconsChanged;
            foreach (var icon in _area.TrayIcons)
            {
                Add(icon);
            }

            IsAvailable = !_area.IsFailed;
            Rebuild();
            _logger.LogInformation("Notification area hosted ({Count} icons).", All.Count);
            _ = AskAgainIfNobodyAnsweredAsync(_area);
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notification area could not be started.");
            IsAvailable = false;
            Stop();
        }
    }

    /// <summary>
    /// Apps add their icon once, when a new taskbar announces itself. If another window was in front
    /// of our tray window at that moment, all icons went there and would stay missing until each app
    /// restarts, so the announcement is repeated.
    /// </summary>
    private async Task AskAgainIfNobodyAnsweredAsync(NotificationArea area)
    {
        for (var attempt = 1; attempt <= 3; attempt++)
        {
            await Task.Delay(TimeSpan.FromSeconds(attempt));
            if (_area != area || area.IsFailed || All.Count > 0)
            {
                return;
            }

            var own = FindOwnTrayWindow();
            if (own == IntPtr.Zero)
            {
                return;
            }

            _logger.LogInformation("No app has added its notification icon; asking again ({Attempt}).", attempt);
            SetWindowPos(own, new IntPtr(-1) /* HWND_TOPMOST */, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 /* size, place and focus unchanged */);
            SendNotifyMessage(new IntPtr(0xFFFF) /* every window */, RegisterWindowMessage("TaskbarCreated"), IntPtr.Zero, IntPtr.Zero);
        }
    }

    private static IntPtr FindOwnTrayWindow()
    {
        var window = IntPtr.Zero;
        while ((window = FindWindowEx(IntPtr.Zero, window, "Shell_TrayWnd", null)) != IntPtr.Zero)
        {
            if (GetWindowThreadProcessId(window, out var process) != 0 && process == (uint)Environment.ProcessId)
            {
                return window;
            }
        }

        return IntPtr.Zero;
    }

    public void Detach()
    {
        if (_users > 0 && --_users == 0)
        {
            Stop();
        }
    }

    /// <summary>Lets apps that ask where the tray is (to place a flyout) find the bar.</summary>
    public void SetHostBounds(int left, int top, int right, int bottom, bool top_edge)
    {
        _area?.SetTrayHostSizeData(new TrayHostSizeData
        {
            edge = top_edge ? ManagedShell.Interop.NativeMethods.ABEdge.ABE_TOP : ManagedShell.Interop.NativeMethods.ABEdge.ABE_BOTTOM,
            rc = new MsRect(left, top, right, bottom),
        });
    }

    // ---- The apps' menus -----------------------------------------------------------------------

    /// <summary>Raised when an app opened a menu for its icon and the bar is to show it.</summary>
    public event EventHandler<TrayMenuOpened>? MenuOpened;

    /// <summary>Passes the release of a mouse button on; a menu the app opens is shown by the bar.</summary>
    public async Task ReleaseAsync(TrayIconItem item, MouseButton button, System.Windows.Window? source)
    {
        var focus = GetForegroundWindow();
        var clicked = Environment.TickCount64;
        var items = await _menus.ReadAsync(item.Window, () => item.MouseUp(button), menusOnly: button == MouseButton.Left,
            takeFocus: source is null ? null : () => source.Dispatcher.Invoke(() =>
                Views.DockWindow.ForceForeground(new System.Windows.Interop.WindowInteropHelper(source).Handle)));
        if (items is not null)
        {
            MenuOpened?.Invoke(this, new TrayMenuOpened(item, button, clicked, focus, items, source));
        }
    }

    /// <summary>Runs a command of an app's menu, or opens the app's own menu if a part of it could not be read.</summary>
    public async Task ChooseAsync(TrayMenuOpened menu, IReadOnlyList<TrayMenuStep>? path)
    {
        // A second left click right after the first would reach the app as a double click.
        var wait = TrayIconItem.DoubleClickTime.TotalMilliseconds + 50 - (Environment.TickCount64 - menu.ClickedAt);
        if (menu.Button == MouseButton.Left && wait > 0)
        {
            await Task.Delay((int)wait);
        }

        if (path is null)
        {
            menu.Item.Click(menu.Button);
        }
        else if (!await _menus.ChooseAsync(menu.Item.Window, () => menu.Item.Click(menu.Button), menu.Button == MouseButton.Left, path))
        {
            _logger.LogInformation("A command of a background app could not be run from the bar; its own menu was opened.");
        }
    }

    public void TogglePin(TrayIconItem item)
    {
        if (item.Source.IsPinned)
        {
            item.Source.Unpin();
        }
        else
        {
            item.Source.Pin();
        }

        if (_area is not null)
        {
            _store.Set(PinnedKey, JsonSerializer.Serialize(_area.PinnedNotifyIcons ?? []));
        }

        item.Refresh();
        Rebuild();
    }

    private void OnIconsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var icon in _items.Keys.ToList())
            {
                Remove(icon);
            }

            foreach (var icon in _area?.TrayIcons ?? [])
            {
                Add(icon);
            }
        }
        else
        {
            foreach (MsNotifyIcon icon in e.OldItems ?? Array.Empty<MsNotifyIcon>())
            {
                Remove(icon);
            }

            foreach (MsNotifyIcon icon in e.NewItems ?? Array.Empty<MsNotifyIcon>())
            {
                Add(icon);
            }
        }

        Rebuild();
    }

    private void Add(MsNotifyIcon icon)
    {
        if (_items.ContainsKey(icon))
        {
            return;
        }

        _items[icon] = new TrayIconItem(icon);
        icon.PropertyChanged += OnIconPropertyChanged;
    }

    private void Remove(MsNotifyIcon icon)
    {
        icon.PropertyChanged -= OnIconPropertyChanged;
        _items.Remove(icon);
    }

    private void OnIconPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (sender is MsNotifyIcon icon && _items.TryGetValue(icon, out var item))
        {
            item.Refresh();
            if (e.PropertyName is nameof(MsNotifyIcon.IsHidden) or nameof(MsNotifyIcon.IsPinned) or nameof(MsNotifyIcon.PinOrder))
            {
                Rebuild();
            }
        }
    }

    /// <summary>
    /// Windows' own volume, network and battery icons: the bar has its own controls for these
    /// (the system group), so showing them here too would put them on the bar twice.
    /// </summary>
    private static readonly HashSet<string> DuplicateSystemIcons = new(StringComparer.OrdinalIgnoreCase)
    {
        NotificationArea.VOLUME_GUID,
        NotificationArea.NETWORK_GUID,
        NotificationArea.POWER_GUID,
    };

    /// <summary>Our own tray icon, Windows icons the bar already covers and icons apps asked to hide are left out.</summary>
    private bool IsShown(MsNotifyIcon icon) =>
        !icon.IsHidden
        && !DuplicateSystemIcons.Contains(icon.Identifier ?? string.Empty)
        && !(_ownPath is not null && string.Equals(icon.Path, _ownPath, StringComparison.OrdinalIgnoreCase));

    private void Rebuild()
    {
        var order = _area?.TrayIcons.ToList() ?? [];
        var visible = order.Where(i => _items.ContainsKey(i) && IsShown(i)).Select(i => _items[i]).ToList();
        Sync(All, visible);
        Sync(Pinned, visible.Where(i => i.Source.IsPinned).OrderBy(i => i.Source.PinOrder).ToList());
        HiddenCount = visible.Count - Pinned.Count;
        HasIcons = visible.Count > 0;
        if (visible.Count != _loggedCount)
        {
            _loggedCount = visible.Count;
            _logger.LogInformation("Notification icons: {Count} shown, {Pinned} pinned to the bar.", visible.Count, Pinned.Count);
        }
    }

    private static void Sync(ObservableCollection<TrayIconItem> target, IReadOnlyList<TrayIconItem> wanted)
    {
        for (var i = target.Count - 1; i >= 0; i--)
        {
            if (!wanted.Contains(target[i]))
            {
                target.RemoveAt(i);
            }
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            var current = target.IndexOf(wanted[i]);
            if (current < 0)
            {
                target.Insert(i, wanted[i]);
            }
            else if (current != i)
            {
                target.Move(current, i);
            }
        }
    }

    private string[] LoadPinned()
    {
        try
        {
            var json = _store.Get(PinnedKey);
            return json is null ? NotificationArea.DEFAULT_PINNED : JsonSerializer.Deserialize<string[]>(json) ?? [];
        }
        catch (JsonException)
        {
            return NotificationArea.DEFAULT_PINNED;
        }
    }

    private void Stop()
    {
        if (_area is not null)
        {
            _area.TrayIcons.CollectionChanged -= OnIconsChanged;
        }

        foreach (var icon in _items.Keys.ToList())
        {
            Remove(icon);
        }

        All.Clear();
        Pinned.Clear();
        HiddenCount = 0;
        HasIcons = false;

        try
        {
            _area?.Dispose();
            _trayService?.Dispose();
        }
        catch (Exception ex)
        {
            _logger.LogWarning(ex, "Notification area did not stop cleanly.");
        }

        _area = null;
        _trayService = null;
        IsAvailable = false;
    }

    public void Dispose()
    {
        _users = 0;
        Stop();
    }
}
