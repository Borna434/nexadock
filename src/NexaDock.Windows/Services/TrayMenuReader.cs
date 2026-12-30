using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Automation;
using Microsoft.Extensions.Logging;
using NexaDock.Core.Tray;

namespace NexaDock.Windows.Services;

/// <summary>
/// Reads the menu a background app opens for its icon, so the bar can show the same commands in its
/// own look. The app's menu is moved off the screen, read and cancelled. Choosing a command opens
/// it once more out of sight and presses that item there, so the app runs its own code and the bar
/// never needs to know what a command does.
///
/// Windows' own menus (class #32768) are read from the menu itself; menus apps draw themselves
/// through UI Automation. A menu that cannot be read completely stays on screen as the app made it.
/// Nothing runs unless an icon was just clicked.
/// </summary>
public sealed class TrayMenuReader : ITrayMenuReader
{
    private static readonly TimeSpan MenuWait = TimeSpan.FromSeconds(1.2);
    private static readonly TimeSpan SubmenuWait = TimeSpan.FromSeconds(1);
    private const string NativeMenuClass = "#32768";
    private const int MaxDepth = 4;
    private const uint KeyDown = 0x0100;
    private const uint KeyUp = 0x0101;
    private const uint CancelMode = 0x001F;

    private readonly ILogger<TrayMenuReader> _logger;
    private readonly SemaphoreSlim _busy = new(1, 1);

    /// <summary>Menus apps draw themselves that could be read, by program and window class.</summary>
    private readonly HashSet<string> _readable = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Programs whose menus close only when they lose the focus.</summary>
    private readonly HashSet<string> _closeByFocus = new(StringComparer.OrdinalIgnoreCase);

    public TrayMenuReader(ILogger<TrayMenuReader> logger) => _logger = logger;

    public Task<IReadOnlyList<TrayMenuItem>?> ReadAsync(IntPtr iconWindow, Action click, bool menusOnly, Action? takeFocus = null) =>
        RunAsync<IReadOnlyList<TrayMenuItem>?>(iconWindow, click, menusOnly, menu =>
        {
            var items = menu.Read();
            var complete = TrayMenus.IsComplete(items);
            if (complete && Close(menu, takeFocus))
            {
                return items;
            }

            _logger.LogDebug("Menu of {App} stays as the app made it: {Reason}.", menu.Owner.Name, complete ? "it does not close" : "not every line can be read");
            menu.PutBack();
            return null;
        }, null);

    /// <summary>
    /// Closes the menu without choosing anything. Some apps' menus (Steam's) ignore every message and
    /// close only when they lose the focus, which the bar's own menu takes a moment later anyway.
    /// </summary>
    private bool Close(OpenMenu menu, Action? takeFocus)
    {
        if (!_closeByFocus.Contains(menu.Owner.Name) && menu.Cancel())
        {
            return true;
        }

        if (takeFocus is null)
        {
            return false;
        }

        takeFocus();
        var closed = menu.WaitUntilClosed(400);
        _ = closed ? _closeByFocus.Add(menu.Owner.Name) : _closeByFocus.Remove(menu.Owner.Name);
        return closed;
    }

    public Task<bool> ChooseAsync(IntPtr iconWindow, Action click, bool menusOnly, IReadOnlyList<TrayMenuStep> path) =>
        RunAsync(iconWindow, click, menusOnly, menu =>
        {
            var open = new List<OpenMenu> { menu };
            bool LeaveToUser()
            {
                open.ForEach(m => m.PutBack());
                return false;
            }

            for (var depth = 0; depth < path.Count; depth++)
            {
                var index = TrayMenus.Find(menu.Read(), path[depth]);
                if (index < 0)
                {
                    return LeaveToUser();
                }

                if (depth == path.Count - 1)
                {
                    return menu.Press(index) || LeaveToUser();
                }

                var before = VisibleWindows();
                if (!menu.Press(index) || WaitForMenu(menu.Owner, before, menusOnly, SubmenuWait) is not { } next)
                {
                    return LeaveToUser();
                }

                open.Add(next);
                menu = next;
            }

            return false;
        }, false);

    private async Task<T> RunAsync<T>(IntPtr iconWindow, Action click, bool menusOnly, Func<OpenMenu, T> use, T none)
    {
        if (!await _busy.WaitAsync(0))
        {
            click();
            return none;
        }

        try
        {
            var owner = Owner.Of(iconWindow);
            var before = VisibleWindows();
            click();
            if (owner is null)
            {
                return none;
            }

            return await Task.Run(() =>
            {
                OpenMenu? menu = null;
                try
                {
                    menu = WaitForMenu(owner, before, menusOnly, MenuWait);
                    return menu is null ? none : use(menu);
                }
                catch (Exception ex)
                {
                    // Another program's menu can close or fail at any point; it must never stay out of sight.
                    _logger.LogDebug(ex, "Menu of {App} could not be read.", owner.Name);
                    menu?.PutBack();
                    return none;
                }
            });
        }
        finally
        {
            _busy.Release();
        }
    }

    // ---- Finding the menu ------------------------------------------------------------------------

    private OpenMenu? WaitForMenu(Owner owner, HashSet<IntPtr> before, bool menusOnly, TimeSpan wait)
    {
        var watch = Stopwatch.StartNew();
        var ignored = new HashSet<IntPtr>(before);
        while (watch.Elapsed < wait)
        {
            foreach (var window in VisibleWindows())
            {
                if (ignored.Contains(window))
                {
                    continue;
                }

                if (!owner.Owns(window))
                {
                    ignored.Add(window);
                    if (_logger.IsEnabled(LogLevel.Debug))
                    {
                        _logger.LogDebug("While waiting for {App}: other window {Class}.", owner.Name, ClassName(window));
                    }

                    continue;
                }

                var name = ClassName(window);
                if (name == NativeMenuClass)
                {
                    var native = new NativeMenu(window, owner);
                    native.MoveAway();
                    _logger.LogDebug("Menu of {App} opened after {Ms} ms.", owner.Name, watch.ElapsedMilliseconds);
                    return native;
                }

                ignored.Add(window);
                if (menusOnly || !LooksLikeMenu(window))
                {
                    _logger.LogDebug("While waiting for {App}: its window {Class} is no menu.", owner.Name, name);
                    continue;
                }

                // Read before: out of sight at once. The first time it stays until it has been read.
                var key = owner.Name + "|" + name;
                var drawn = new DrawnMenu(window, owner);
                if (_readable.Contains(key))
                {
                    drawn.MoveAway();
                }

                bool ok;
                try
                {
                    ok = drawn.WaitUntilReadable();
                }
                catch (Exception ex) when (ex is ElementNotAvailableException or COMException or InvalidOperationException or TimeoutException)
                {
                    ok = false; // closed again, or not answering
                }

                _ = ok ? _readable.Add(key) : _readable.Remove(key);
                _logger.LogDebug("Menu of {App} ({Class}) opened after {Ms} ms, readable: {Readable}.", owner.Name, name, watch.ElapsedMilliseconds, ok);
                if (ok)
                {
                    drawn.MoveAway();
                    return drawn;
                }

                drawn.PutBack();
                if (_logger.IsEnabled(LogLevel.Debug) && IsWindowVisible(window))
                {
                    _logger.LogDebug("It is made of: {Parts}.", drawn.Describe());
                }

            }

            Thread.Sleep(1);
        }

        return null;
    }

    private static bool LooksLikeMenu(IntPtr window)
    {
        const long caption = 0x00C00000;
        const long floating = 0x00000088; // WS_EX_TOOLWINDOW | WS_EX_TOPMOST: Steam's menus have a caption style nobody sees
        GetWindowRect(window, out var r);
        return ((GetWindowLongPtr(window, -16) & caption) != caption || (GetWindowLongPtr(window, -20) & floating) == floating)
            && r.Right - r.Left is > 60 and < 900 && r.Bottom - r.Top is > 20 and < 1400;
    }

    private static HashSet<IntPtr> VisibleWindows()
    {
        var windows = new HashSet<IntPtr>();
        EnumWindows((h, _) =>
        {
            if (IsWindowVisible(h) && !IsIconic(h))
            {
                windows.Add(h);
            }

            return true;
        }, IntPtr.Zero);
        return windows;
    }

    /// <summary>The program an icon belongs to. Its helpers in the same folder count too (Steam draws its menus in one).</summary>
    private sealed class Owner
    {
        private readonly uint _process;
        private readonly string? _folder;
        private readonly Dictionary<uint, bool> _known = [];

        private Owner(uint process, string? path)
        {
            _process = process;
            _folder = path is null || path.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), StringComparison.OrdinalIgnoreCase)
                ? null
                : Path.GetDirectoryName(path) + Path.DirectorySeparatorChar;
            Name = path is null ? "?" : Path.GetFileNameWithoutExtension(path);
        }

        public string Name { get; }

        public static Owner? Of(IntPtr window) =>
            window != IntPtr.Zero && GetWindowThreadProcessId(window, out var process) != 0 ? new Owner(process, PathOf(process)) : null;

        public bool Owns(IntPtr window)
        {
            if (GetWindowThreadProcessId(window, out var process) == 0)
            {
                return false;
            }

            if (!_known.TryGetValue(process, out var ours))
            {
                ours = process == _process
                    || (_folder is not null && PathOf(process)?.StartsWith(_folder, StringComparison.OrdinalIgnoreCase) == true);
                _known[process] = ours;
            }

            return ours;
        }

        private static string? PathOf(uint process)
        {
            var handle = OpenProcess(0x1000, false, process); // PROCESS_QUERY_LIMITED_INFORMATION
            if (handle == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                var path = new StringBuilder(1024);
                var length = path.Capacity;
                return QueryFullProcessImageName(handle, 0, path, ref length) ? path.ToString() : null;
            }
            finally
            {
                CloseHandle(handle);
            }
        }
    }

    // ---- An open menu ----------------------------------------------------------------------------

    private abstract class OpenMenu
    {
        private readonly Rect _place;
        private bool _away;

        protected OpenMenu(IntPtr window, Owner owner)
        {
            Window = window;
            Owner = owner;
            GetWindowRect(window, out _place);
        }

        public Owner Owner { get; }

        protected IntPtr Window { get; }

        public abstract IReadOnlyList<TrayMenuItem> Read();

        /// <summary>Does what a click on the item does: runs it, or opens its submenu.</summary>
        public abstract bool Press(int index);

        /// <summary>Closes the menu without choosing anything; false if it is still open.</summary>
        public abstract bool Cancel();

        public void MoveAway()
        {
            _away = true;
            Move(-32000, -32000);
        }

        public void PutBack()
        {
            if (_away)
            {
                _away = false;
                Move(_place.Left, _place.Top);
            }
        }

        public bool WaitUntilClosed(int milliseconds)
        {
            var watch = Stopwatch.StartNew();
            while (IsWindow(Window) && IsWindowVisible(Window))
            {
                if (watch.ElapsedMilliseconds > milliseconds)
                {
                    return false;
                }

                Thread.Sleep(5);
            }

            return true;
        }

        private void Move(int x, int y) =>
            SetWindowPos(Window, IntPtr.Zero, x, y, 0, 0, 0x0001 | 0x0004 | 0x0010 | 0x4000); // NOSIZE, NOZORDER, NOACTIVATE, ASYNCWINDOWPOS
    }

    /// <summary>A menu made with the Windows menu functions.</summary>
    private sealed class NativeMenu(IntPtr window, Owner owner) : OpenMenu(window, owner)
    {
        private IReadOnlyList<TrayMenuItem>? _items;
        private IntPtr _menu;

        public override IReadOnlyList<TrayMenuItem> Read() => _items ??= ReadItems();

        private List<TrayMenuItem> ReadItems()
        {
            const uint getMenu = 0x01E1; // MN_GETHMENU
            if (SendMessageTimeout(Window, getMenu, IntPtr.Zero, IntPtr.Zero, 0x2, 300, out _menu) == IntPtr.Zero || _menu == IntPtr.Zero)
            {
                return [];
            }

            var items = Read(_menu, 0);

            // Items the app paints itself carry no text in the menu, but often a name for screen readers.
            if (items.Any(i => !i.IsSeparator && i.Text.Length == 0))
            {
                var names = Children(AutomationElement.FromHandle(Window));
                if (names.Count == items.Count)
                {
                    items = items.Select((item, i) => item.IsSeparator || item.Text.Length > 0 ? item : Named(item, names[i].Current.Name)).ToList();
                }
            }

            return items;
        }

        private static TrayMenuItem Named(TrayMenuItem item, string name)
        {
            var (text, shortcut) = TrayMenus.Split(name);
            return item with { Text = text, Shortcut = shortcut };
        }

        private static List<TrayMenuItem> Read(IntPtr menu, int depth)
        {
            var items = new List<TrayMenuItem>();
            var count = GetMenuItemCount(menu);
            var text = Marshal.AllocHGlobal(1024 * 2);
            try
            {
                for (var i = 0; i < count; i++)
                {
                    Marshal.WriteInt16(text, 0);
                    var info = new MENUITEMINFO
                    {
                        cbSize = (uint)Marshal.SizeOf<MENUITEMINFO>(),
                        fMask = 0x1 | 0x4 | 0x40 | 0x100, // STATE, SUBMENU, STRING, FTYPE
                        dwTypeData = text,
                        cch = 1023,
                    };
                    if (!GetMenuItemInfo(menu, (uint)i, true, ref info))
                    {
                        return [];
                    }

                    if ((info.fType & 0x800) != 0) // MFT_SEPARATOR
                    {
                        items.Add(TrayMenuItem.Separator);
                        continue;
                    }

                    var (name, shortcut) = TrayMenus.Split(Marshal.PtrToStringUni(text) ?? string.Empty);
                    var children = info.hSubMenu != IntPtr.Zero && depth < MaxDepth ? Read(info.hSubMenu, depth + 1) : null;
                    var childrenOk = children is null || TrayMenus.IsComplete(children);
                    items.Add(new TrayMenuItem(
                        name,
                        shortcut,
                        IsEnabled: (info.fState & 0x3) == 0,
                        IsChecked: (info.fState & 0x8) != 0,
                        IsDefault: (info.fState & 0x1000) != 0,
                        Children: childrenOk ? children : null,
                        ChildrenUnread: info.hSubMenu != IntPtr.Zero && (children is null || !childrenOk)));
                }
            }
            finally
            {
                Marshal.FreeHGlobal(text);
            }

            return items;
        }

        /// <summary>Selects the item and, once the menu itself shows that very item as selected, presses Enter in it.</summary>
        public override bool Press(int index)
        {
            const uint selectItem = 0x01E5; // MN_SELECTITEM
            SendMessageTimeout(Window, selectItem, index, IntPtr.Zero, 0x2, 300, out _);
            if (!IsSelected(index))
            {
                // The keyboard way: Down moves from line to line.
                for (var i = 0; i <= GetMenuItemCount(_menu) && !IsSelected(index); i++)
                {
                    PostMessage(Window, KeyDown, 0x28, IntPtr.Zero);
                    Thread.Sleep(10);
                }
            }

            return IsSelected(index) && PostMessage(Window, KeyDown, 0x0D, IntPtr.Zero);
        }

        private bool IsSelected(int index)
        {
            var state = GetMenuState(_menu, (uint)index, 0x400); // MF_BYPOSITION
            return state != uint.MaxValue && (state & 0x80) != 0; // MF_HILITE
        }

        public override bool Cancel()
        {
            var info = new GUITHREADINFO { cbSize = (uint)Marshal.SizeOf<GUITHREADINFO>() };
            var thread = GetWindowThreadProcessId(Window, out _);
            if (GetGUIThreadInfo(thread, ref info) && info.hwndMenuOwner != IntPtr.Zero)
            {
                PostMessage(info.hwndMenuOwner, CancelMode, IntPtr.Zero, IntPtr.Zero);
                if (WaitUntilClosed(200))
                {
                    return true;
                }
            }

            PostMessage(Window, KeyDown, 0x1B, IntPtr.Zero); // Escape, read by the menu's own loop
            return WaitUntilClosed(200);
        }
    }

    /// <summary>A menu the app draws itself; its lines are known from what it tells screen readers.</summary>
    private sealed class DrawnMenu(IntPtr window, Owner owner) : OpenMenu(window, owner)
    {
        private List<AutomationElement> _elements = [];
        private List<TrayMenuItem> _items = [];

        public override IReadOnlyList<TrayMenuItem> Read() => _items;

        public bool WaitUntilReadable()
        {
            var watch = Stopwatch.StartNew();
            var last = -1;
            do
            {
                _elements = Children(AutomationElement.FromHandle(Window));
                _items = _elements.Select(ToItem).ToList();

                // The app may still be adding lines: two reads have to agree.
                var count = _items.Count;
                if (TrayMenus.IsComplete(_items) && count == last)
                {
                    _items = _items.Take(TrayMenus.CountOnce(_items)).ToList();
                    return true;
                }

                last = count;
                Thread.Sleep(20);
            }
            while (watch.ElapsedMilliseconds < 600 && IsWindowVisible(Window));

            return false;
        }

        /// <summary>The kinds of elements in it, for the log; never their texts.</summary>
        public string Describe() =>
            string.Join(", ", AutomationElement.FromHandle(Window).FindAll(TreeScope.Descendants, Condition.TrueCondition)
                .Cast<AutomationElement>().Take(60)
                .GroupBy(e => $"{e.Current.ControlType.ProgrammaticName} {e.Current.ClassName}{(e.Current.Name.Length > 0 ? " named" : "")}{(e.TryGetCurrentPattern(InvokePattern.Pattern, out _) ? " invoke" : "")}")
                .Select(g => $"{g.Count()}x {g.Key}"));

        private static TrayMenuItem ToItem(AutomationElement element)
        {
            var info = element.Current;
            if (info.ControlType == ControlType.Separator)
            {
                return TrayMenuItem.Separator;
            }

            var isChecked = element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)
                && ((TogglePattern)toggle).Current.ToggleState == ToggleState.On;
            var opens = element.TryGetCurrentPattern(ExpandCollapsePattern.Pattern, out var expand)
                && ((ExpandCollapsePattern)expand).Current.ExpandCollapseState != ExpandCollapseState.LeafNode;
            return new TrayMenuItem(info.Name.Trim(), info.AcceleratorKey, IsEnabled: info.IsEnabled, IsChecked: isChecked, ChildrenUnread: opens);
        }

        public override bool Press(int index)
        {
            var element = _elements[index];
            if (element.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke))
            {
                ((InvokePattern)invoke).Invoke();
            }
            else if (element.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle))
            {
                ((TogglePattern)toggle).Toggle();
            }
            else
            {
                return false;
            }

            return true;
        }

        public override bool Cancel()
        {
            PostMessage(Window, CancelMode, IntPtr.Zero, IntPtr.Zero);
            if (WaitUntilClosed(150))
            {
                return true;
            }

            PostMessage(Window, KeyDown, 0x1B, IntPtr.Zero); // Escape
            PostMessage(Window, KeyUp, 0x1B, IntPtr.Zero);
            return WaitUntilClosed(200);
        }
    }

    private static List<AutomationElement> Children(AutomationElement window) =>
        window.FindAll(TreeScope.Descendants, new OrCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.MenuItem),
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Separator)))
            .Cast<AutomationElement>().ToList();

    private static string ClassName(IntPtr window)
    {
        var name = new StringBuilder(128);
        GetClassName(window, name, name.Capacity);
        return name.ToString();
    }

    // ---- Windows ---------------------------------------------------------------------------------

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr parameter);

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MENUITEMINFO
    {
        public uint cbSize;
        public uint fMask;
        public uint fType;
        public uint fState;
        public uint wID;
        public IntPtr hSubMenu;
        public IntPtr hbmpChecked;
        public IntPtr hbmpUnchecked;
        public IntPtr dwItemData;
        public IntPtr dwTypeData;
        public uint cch;
        public IntPtr hbmpItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct GUITHREADINFO
    {
        public uint cbSize;
        public uint flags;
        public IntPtr hwndActive;
        public IntPtr hwndFocus;
        public IntPtr hwndCapture;
        public IntPtr hwndMenuOwner;
        public IntPtr hwndMoveSize;
        public IntPtr hwndCaret;
        public Rect rcCaret;
    }

    [DllImport("user32.dll")]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr parameter);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsIconic(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool IsWindow(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int length);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(IntPtr window, out Rect rect);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern long GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll", EntryPoint = "SendMessageTimeoutW")]
    private static extern IntPtr SendMessageTimeout(IntPtr window, uint message, IntPtr w, IntPtr l, uint flags, uint milliseconds, out IntPtr result);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);

    [DllImport("user32.dll")]
    private static extern bool GetGUIThreadInfo(uint thread, ref GUITHREADINFO info);

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr menu);

    [DllImport("user32.dll", EntryPoint = "GetMenuItemInfoW")]
    private static extern bool GetMenuItemInfo(IntPtr menu, uint item, bool byPosition, ref MENUITEMINFO info);

    [DllImport("user32.dll")]
    private static extern uint GetMenuState(IntPtr menu, uint item, uint flags);

    [DllImport("kernel32.dll")]
    private static extern IntPtr OpenProcess(uint access, bool inherit, uint process);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder path, ref int length);
}
