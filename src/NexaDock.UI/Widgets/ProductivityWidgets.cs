using System.Collections.ObjectModel;
using System.IO;
using System.Media;
using System.Text.Json;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Productivity;
using NexaDock.Core.Pulse;
using NexaDock.Core.Widgets;
using NexaDock.UI.Localization;
using NexaDock.UI.Services;
using NexaDock.UI.ViewModels;
using MediaColor = System.Windows.Media.Color;

namespace NexaDock.UI.Widgets;

internal static class TimeText
{
    public static string Clock(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}" : $"{t.Minutes:00}:{t.Seconds:00}";

    public static string Precise(TimeSpan t) =>
        t.TotalHours >= 1 ? $"{(int)t.TotalHours}:{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}" : $"{t.Minutes:00}:{t.Seconds:00}.{t.Milliseconds / 10:00}";
}

/// <summary>Pomodoro: focus rounds and breaks, with a Pulse and a sound when a phase ends.</summary>
public sealed partial class FocusWidget : WidgetViewModel
{
    private readonly FocusSession _session = new(TimeProvider.System);
    private readonly PulseCenter _pulse;
    private readonly IAppShell _shell;
    private readonly ISettingsService _settings;
    private readonly DispatcherTimer _timer;

    public FocusWidget(WidgetPlacement placement, PulseCenter pulse, IAppShell shell, ISettingsService settings)
        : base(placement)
    {
        _pulse = pulse;
        _shell = shell;
        _settings = settings;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => Tick();
    }

    public override bool HasCard => true;

    public string PlayGlyph { get; } = WidgetCatalog.Glyph(0xE768);

    public string PauseGlyph { get; } = WidgetCatalog.Glyph(0xE769);

    [ObservableProperty] private string _remainingText = "25:00";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private string _phaseText = string.Empty;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isBreak;
    [ObservableProperty] private string _roundsText = string.Empty;
    [ObservableProperty] private int _focusMinutes = 25;
    [ObservableProperty] private int _breakMinutes = 5;

    public string ToggleGlyph => IsRunning ? PauseGlyph : PlayGlyph;

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ToggleGlyph));

    public override void ApplySettings(DockSettings s)
    {
        _session.FocusLength = TimeSpan.FromMinutes(s.FocusMinutes);
        _session.ShortBreakLength = TimeSpan.FromMinutes(s.ShortBreakMinutes);
        _session.LongBreakLength = TimeSpan.FromMinutes(s.LongBreakMinutes);
        FocusMinutes = s.FocusMinutes;
        BreakMinutes = s.ShortBreakMinutes;
        Refresh();
    }

    private void Tick()
    {
        var finished = _session.Tick();
        if (finished is { } phase)
        {
            var key = phase == FocusPhase.Focus ? "focus.doneFocus" : "focus.doneBreak";
            _pulse.Raise(new PulseAlert("focus", WidgetTypes.Focus, PulseSeverity.Info, key, [], 0xE7C1));
            _shell.Notify(Loc.T("widget.focus.name"), Loc.T(key));
            SystemSounds.Asterisk.Play();
        }

        Refresh();
    }

    private void Refresh()
    {
        RemainingText = TimeText.Clock(_session.Remaining);
        ProgressPercent = _session.Phase == FocusPhase.Idle ? 0 : _session.Progress * 100;
        IsRunning = _session.IsRunning;
        _timer.IsEnabled = IsRunning; // nothing moves while idle or paused
        IsBreak = _session.Phase is FocusPhase.ShortBreak or FocusPhase.LongBreak;
        PhaseText = Loc.T(_session.Phase switch
        {
            FocusPhase.Focus => "focus.phase.focus",
            FocusPhase.ShortBreak => "focus.phase.short",
            FocusPhase.LongBreak => "focus.phase.long",
            _ => "focus.phase.idle",
        });
        RoundsText = Loc.F("focus.rounds", _session.CompletedRounds);
    }

    [RelayCommand]
    private void Toggle()
    {
        if (_session.IsRunning)
        {
            _session.Pause();
        }
        else
        {
            _session.Start();
            _pulse.Clear("focus");
        }

        Refresh();
    }

    [RelayCommand]
    private void Skip()
    {
        _session.Skip();
        Refresh();
    }

    [RelayCommand]
    private void Reset()
    {
        _session.Reset();
        _pulse.Clear("focus");
        Refresh();
    }

    [RelayCommand]
    private void ChangeFocus(string delta) =>
        _settings.Update(s => s with { FocusMinutes = s.FocusMinutes + int.Parse(delta, System.Globalization.CultureInfo.InvariantCulture) });

    [RelayCommand]
    private void ChangeBreak(string delta) =>
        _settings.Update(s => s with { ShortBreakMinutes = s.ShortBreakMinutes + int.Parse(delta, System.Globalization.CultureInfo.InvariantCulture) });

    public override void OnCardOpened() => _pulse.Clear("focus");

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}

/// <summary>One-click countdown with presets.</summary>
public sealed partial class TimerWidget : WidgetViewModel
{
    private readonly Countdown _countdown = new(TimeProvider.System);
    private readonly PulseCenter _pulse;
    private readonly IAppShell _shell;
    private readonly DispatcherTimer _timer;

    public TimerWidget(WidgetPlacement placement, PulseCenter pulse, IAppShell shell)
        : base(placement)
    {
        _pulse = pulse;
        _shell = shell;
        _timer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromMilliseconds(250) };
        _timer.Tick += (_, _) => Tick();
        Refresh();
    }

    public override bool HasCard => true;

    public IReadOnlyList<int> Presets { get; } = [1, 3, 5, 10, 15, 25, 45, 60];

    public string PlayGlyph { get; } = WidgetCatalog.Glyph(0xE768);

    public string PauseGlyph { get; } = WidgetCatalog.Glyph(0xE769);

    [ObservableProperty] private string _remainingText = "05:00";
    [ObservableProperty] private double _progressPercent;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _isFinished;

    public string ToggleGlyph => IsRunning ? PauseGlyph : PlayGlyph;

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ToggleGlyph));

    private void Tick()
    {
        if (_countdown.Tick())
        {
            _pulse.Raise(new PulseAlert("timer", WidgetTypes.Timer, PulseSeverity.Info, "timer.done", [], 0xE916));
            _shell.Notify(Loc.T("widget.timer.name"), Loc.T("timer.done"));
            SystemSounds.Exclamation.Play();
        }

        Refresh();
    }

    private void Refresh()
    {
        RemainingText = TimeText.Clock(_countdown.Remaining);
        ProgressPercent = _countdown.Progress * 100;
        IsRunning = _countdown.IsRunning;
        _timer.IsEnabled = IsRunning; // nothing moves while idle or paused
        IsFinished = _countdown.IsFinished;
    }

    [RelayCommand]
    private void StartPreset(int minutes)
    {
        _countdown.Set(TimeSpan.FromMinutes(minutes));
        _countdown.Start();
        _pulse.Clear("timer");
        Refresh();
    }

    [RelayCommand]
    private void Add(string minutes)
    {
        var add = TimeSpan.FromMinutes(int.Parse(minutes, System.Globalization.CultureInfo.InvariantCulture));
        var running = _countdown.IsRunning;
        _countdown.Set(_countdown.Remaining + add);
        if (running)
        {
            _countdown.Start();
        }

        Refresh();
    }

    [RelayCommand]
    private void Toggle()
    {
        if (_countdown.IsRunning)
        {
            _countdown.Pause();
        }
        else
        {
            _countdown.Start();
            _pulse.Clear("timer");
        }

        Refresh();
    }

    [RelayCommand]
    private void Reset()
    {
        _countdown.Reset();
        _pulse.Clear("timer");
        Refresh();
    }

    public override void OnCardOpened() => _pulse.Clear("timer");

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}

public sealed partial class StopwatchWidget : WidgetViewModel
{
    private readonly LapStopwatch _watch = new(TimeProvider.System);
    private readonly DispatcherTimer _timer;

    public StopwatchWidget(WidgetPlacement placement)
        : base(placement)
    {
        _timer = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(50) };
        _timer.Tick += (_, _) => { if (!QuietMode.IsActive) Refresh(); };
    }

    public override bool HasCard => true;

    public string PlayGlyph { get; } = WidgetCatalog.Glyph(0xE768);

    public string PauseGlyph { get; } = WidgetCatalog.Glyph(0xE769);

    public ObservableCollection<LapRow> Laps { get; } = [];

    [ObservableProperty] private string _elapsedText = "00:00";
    [ObservableProperty] private string _preciseText = "00:00.00";
    [ObservableProperty] private bool _isRunning;

    public string ToggleGlyph => IsRunning ? PauseGlyph : PlayGlyph;

    partial void OnIsRunningChanged(bool value) => OnPropertyChanged(nameof(ToggleGlyph));

    private void Refresh()
    {
        var e = _watch.Elapsed;
        ElapsedText = TimeText.Clock(e);
        PreciseText = TimeText.Precise(e);
        IsRunning = _watch.IsRunning;
        if (!IsRunning)
        {
            _timer.Stop();
        }
    }

    [RelayCommand]
    private void Toggle()
    {
        if (_watch.IsRunning)
        {
            _watch.Pause();
        }
        else
        {
            _watch.Start();
            _timer.Start();
        }

        Refresh();
    }

    [RelayCommand]
    private void Lap()
    {
        if (!_watch.IsRunning)
        {
            return;
        }

        _watch.Lap();
        var laps = _watch.Laps;
        Laps.Insert(0, new LapRow(Loc.F("stopwatch.lap", laps.Count), TimeText.Precise(laps[^1])));
    }

    [RelayCommand]
    private void Reset()
    {
        _watch.Reset();
        Laps.Clear();
        Refresh();
    }

    public override void Dispose()
    {
        _timer.Stop();
        base.Dispose();
    }
}

public sealed record LapRow(string Label, string Time);

public sealed partial class TodoRowViewModel(TodoItem item, Action<TodoRowViewModel> changed, Action<TodoRowViewModel> delete) : ObservableObject
{
    public string Id { get; } = item.Id;

    public string Text { get; } = item.Text;

    public DateTimeOffset Created { get; } = item.Created;

    [ObservableProperty] private bool _done = item.Done;

    partial void OnDoneChanged(bool value) => changed(this);

    [RelayCommand]
    private void Delete() => delete(this);

    public TodoItem ToItem() => new(Id, Text, Done, Created);
}

/// <summary>
/// To-do list stored locally; the tile shows the next open task and a progress ring. Every bar has its
/// own widget, so each reloads when another one saves; otherwise the last to save would drop the rest.
/// </summary>
public sealed partial class TodosWidget : WidgetViewModel
{
    private const string StoreKey = "todos";
    private static event Action<TodosWidget>? Saved;
    private readonly IKeyValueStore _store;

    public TodosWidget(WidgetPlacement placement, IKeyValueStore store)
        : base(placement)
    {
        _store = store;
        Load();
        Saved += OnSaved;
    }

    public override bool HasCard => true;

    public override bool WantsKeyboard => true;

    public ObservableCollection<TodoRowViewModel> Items { get; } = [];

    [ObservableProperty] private string _newText = string.Empty;
    [ObservableProperty] private string _nextText = string.Empty;
    [ObservableProperty] private double _donePercent;
    [ObservableProperty] private string _countText = string.Empty;

    [RelayCommand]
    private void Add()
    {
        var text = NewText.Trim();
        if (text.Length == 0)
        {
            return;
        }

        Items.Add(Row(new TodoItem(Guid.NewGuid().ToString("N"), text.Length > 200 ? text[..200] : text, false, DateTimeOffset.Now)));
        NewText = string.Empty;
        Save();
    }

    [RelayCommand]
    private void ClearCompleted()
    {
        foreach (var done in Items.Where(i => i.Done).ToList())
        {
            Items.Remove(done);
        }

        Save();
    }

    private TodoRowViewModel Row(TodoItem item) => new(item, _ => Save(), r =>
    {
        Items.Remove(r);
        Save();
    });

    private void Load()
    {
        Items.Clear();
        try
        {
            var json = _store.Get(StoreKey);
            var items = string.IsNullOrWhiteSpace(json) ? [] : JsonSerializer.Deserialize<List<TodoItem>>(json) ?? [];
            foreach (var item in items.Where(i => !string.IsNullOrWhiteSpace(i.Text)))
            {
                Items.Add(Row(item));
            }
        }
        catch (JsonException)
        {
            // Unreadable list: start empty rather than crash; the bad value is overwritten on next save.
        }

        Summarize();
    }

    private void Save()
    {
        _store.Set(StoreKey, JsonSerializer.Serialize(Items.Select(i => i.ToItem()).ToList()));
        Summarize();
        Saved?.Invoke(this);
    }

    private void OnSaved(TodosWidget source)
    {
        if (!ReferenceEquals(source, this) && ReferenceEquals(source._store, _store))
        {
            Load();
        }
    }

    public override void Dispose()
    {
        Saved -= OnSaved;
        base.Dispose();
    }

    private void Summarize()
    {
        var total = Items.Count;
        var done = Items.Count(i => i.Done);
        DonePercent = total == 0 ? 0 : 100.0 * done / total;
        NextText = Items.FirstOrDefault(i => !i.Done)?.Text ?? (total == 0 ? Loc.T("todos.empty") : Loc.T("todos.allDone"));
        CountText = total == 0 ? string.Empty : $"{done}/{total}";
    }

    public override void ApplySettings(DockSettings settings) => Summarize();
}

/// <summary>One picture pasted into a note; the thumbnail is decoded small and only when shown.</summary>
public sealed class NoteImageRow
{
    private ImageSource? _thumbnail;
    private bool _loaded;

    public NoteImageRow(string fileName, string path)
    {
        FileName = fileName;
        Path = path;
    }

    public string FileName { get; }

    public string Path { get; }

    public ImageSource? Thumbnail
    {
        get
        {
            if (!_loaded)
            {
                _loaded = true;
                try
                {
                    var image = new BitmapImage();
                    image.BeginInit();
                    image.CacheOption = BitmapCacheOption.OnLoad;
                    image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                    image.DecodePixelHeight = 144;
                    image.UriSource = new Uri(Path);
                    image.EndInit();
                    image.Freeze();
                    _thumbnail = image;
                }
                catch (Exception ex) when (ex is IOException or NotSupportedException or UnauthorizedAccessException or ArgumentException)
                {
                    _thumbnail = null;
                }
            }

            return _thumbnail;
        }
    }
}

/// <summary>One sticky note in the Notes card: a coloured tab with text and pictures.</summary>
public sealed partial class NoteTab : ObservableObject
{
    public static readonly MediaColor[] Palette =
    [
        MediaColor.FromRgb(0xFF, 0xD1, 0x66), // yellow
        MediaColor.FromRgb(0xFF, 0x8F, 0xAB), // pink
        MediaColor.FromRgb(0x6E, 0xC1, 0xFF), // blue
        MediaColor.FromRgb(0x7B, 0xE0, 0xA0), // green
        MediaColor.FromRgb(0xB6, 0x9C, 0xFF), // violet
        MediaColor.FromRgb(0xFF, 0xA5, 0x52), // orange
    ];

    private static readonly System.Windows.Media.Brush[] Solid = Palette.Select(c => Frozen(new SolidColorBrush(c))).ToArray();
    private static readonly System.Windows.Media.Brush[] Soft = Palette.Select(c => Frozen(new SolidColorBrush(MediaColor.FromArgb(0x38, c.R, c.G, c.B)))).ToArray();

    private readonly Action _changed;

    public NoteTab(StickyNote note, string folder, Action changed)
    {
        Id = note.Id;
        _color = Math.Clamp(note.Color, 0, Palette.Length - 1);
        _text = note.Text;
        _changed = changed;
        foreach (var name in note.Images)
        {
            var path = System.IO.Path.Combine(folder, name);
            if (File.Exists(path))
            {
                Images.Add(new NoteImageRow(name, path));
            }
        }

        Images.CollectionChanged += (_, _) =>
        {
            OnPropertyChanged(nameof(HasImages));
            OnPropertyChanged(nameof(Title));
        };
    }

    public string Id { get; }

    public ObservableCollection<NoteImageRow> Images { get; } = [];

    public bool HasImages => Images.Count > 0;

    [ObservableProperty] private string _text;
    [ObservableProperty] private int _color;
    [ObservableProperty] private bool _isActive;

    public Brush Brush => Solid[Color];

    public Brush SoftBrush => Soft[Color];

    /// <summary>The tab label: first line, or a picture mark, or "Empty note".</summary>
    public string Title => ToNote().Title ?? (HasImages ? Loc.T("notes.picture") : Loc.T("notes.empty"));

    partial void OnTextChanged(string value)
    {
        OnPropertyChanged(nameof(Title));
        _changed();
    }

    partial void OnColorChanged(int value)
    {
        OnPropertyChanged(nameof(Brush));
        OnPropertyChanged(nameof(SoftBrush));
        _changed();
    }

    /// <summary>Re-reads the label after a language change.</summary>
    public void RefreshTitle() => OnPropertyChanged(nameof(Title));

    public StickyNote ToNote() => new(Id, Color, Text, Images.Select(i => i.FileName).ToList());

    private static System.Windows.Media.Brush Frozen(SolidColorBrush b)
    {
        b.Freeze();
        return b;
    }
}

/// <summary>
/// The sticky notes, shared by every bar (one per monitor shows the same notes): several coloured
/// notes with pasted screenshots, saved locally as you type.
/// </summary>
public sealed partial class NoteBookModel : ObservableObject
{
    private const string LegacyKey = "notes";
    private const string StoreKey = "notes.book";
    private const long MaxImageBytes = 25 * 1024 * 1024;
    private readonly IKeyValueStore _store;
    private readonly string _folder;
    private readonly DispatcherTimer _save;
    private readonly DispatcherTimer _disarm;
    private bool _unsaved;

    public NoteBookModel(IKeyValueStore store, AppDataLocation data)
    {
        _store = store;
        _folder = System.IO.Path.Combine(data.Directory, "notes");
        _save = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
        _save.Tick += (_, _) => SaveNow();
        _disarm = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _disarm.Tick += (_, _) =>
        {
            _disarm.Stop();
            IsDeleteArmed = false;
        };

        _forget = new DispatcherTimer { Interval = TimeSpan.FromSeconds(8) };
        _forget.Tick += (_, _) => ForgetRemovedImage();

        var state = NoteBook.Load(_store.Get(StoreKey), _store.Get(LegacyKey));
        foreach (var note in state.Notes)
        {
            Notes.Add(new NoteTab(note, _folder, Changed));
        }

        Select(Notes.First(n => n.Id == state.ActiveId));
        _save.Stop(); // showing the notes is not a change: nothing to write until the user edits one
        _unsaved = false;
        Notes.CollectionChanged += (_, _) => OnPropertyChanged(nameof(CountText));
    }

    public ObservableCollection<NoteTab> Notes { get; } = [];

    public IReadOnlyList<int> Colors { get; } = Enumerable.Range(0, NoteTab.Palette.Length).ToList();

    [ObservableProperty] private NoteTab _active = null!;
    [ObservableProperty] private string _preview = string.Empty;
    [ObservableProperty] private bool _isDeleteArmed;

    /// <summary>A picture was just deleted: the card offers to bring it back for a few seconds.</summary>
    [ObservableProperty] private bool _canRestoreImage;

    private readonly DispatcherTimer _forget;
    private (NoteTab Note, NoteImageRow Image, int Index)? _removed;

    /// <summary>"+2" on the tile when there are more notes than the one shown.</summary>
    public string CountText => Notes.Count > 1 ? $"+{Notes.Count - 1}" : string.Empty;

    public bool CanAdd => Notes.Count < NoteBook.MaxNotes;

    [RelayCommand]
    private void Select(NoteTab? note)
    {
        if (note is null)
        {
            return;
        }

        foreach (var n in Notes)
        {
            n.IsActive = ReferenceEquals(n, note);
        }

        Active = note;
        IsDeleteArmed = false;
        Changed();
    }

    [RelayCommand]
    private void Add()
    {
        if (!CanAdd)
        {
            return;
        }

        var note = new NoteTab(StickyNote.Create(NoteBook.NextColor(Notes.Select(n => n.ToNote()))), _folder, Changed);
        Notes.Add(note);
        Select(note);
        OnPropertyChanged(nameof(CanAdd));
    }

    /// <summary>First click arms, the second (within 3 s) deletes; an empty note goes at once.</summary>
    [RelayCommand]
    private void Delete()
    {
        var note = Active;
        var blank = string.IsNullOrWhiteSpace(note.Text) && !note.HasImages;
        if (!blank && !IsDeleteArmed)
        {
            IsDeleteArmed = true;
            _disarm.Stop();
            _disarm.Start();
            return;
        }

        _disarm.Stop();
        IsDeleteArmed = false;
        foreach (var image in note.Images.ToList())
        {
            TryDelete(image.Path);
        }

        var index = Notes.IndexOf(note);
        Notes.Remove(note);
        if (Notes.Count == 0)
        {
            Notes.Add(new NoteTab(StickyNote.Create(), _folder, Changed));
        }

        Select(Notes[Math.Clamp(index - 1, 0, Notes.Count - 1)]);
        OnPropertyChanged(nameof(CanAdd));
    }

    [RelayCommand]
    private void SetColor(int color) => Active.Color = color;

    /// <summary>Saves a pasted picture (PNG bytes) into the open note.</summary>
    [RelayCommand]
    private void PasteImage(byte[]? png)
    {
        if (png is null || png.Length == 0 || png.Length > MaxImageBytes)
        {
            return;
        }

        try
        {
            Directory.CreateDirectory(_folder);
            var name = $"{Guid.NewGuid():N}.png";
            var path = System.IO.Path.Combine(_folder, name);
            File.WriteAllBytes(path, png);
            Active.Images.Add(new NoteImageRow(name, path));
            Changed();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Disk full or the folder is locked: the paste is skipped.
        }
    }

    /// <summary>Takes a picture out at once; its file goes only when it can no longer be brought back.</summary>
    [RelayCommand]
    private void RemoveImage(NoteImageRow? image)
    {
        var note = Active;
        var index = image is null ? -1 : note.Images.IndexOf(image);
        if (index < 0)
        {
            return;
        }

        ForgetRemovedImage();
        note.Images.RemoveAt(index);
        _removed = (note, image!, index);
        CanRestoreImage = true;
        _forget.Start();
        Changed();
    }

    [RelayCommand]
    private void RestoreImage()
    {
        if (_removed is not { } r)
        {
            return;
        }

        _forget.Stop();
        _removed = null;
        CanRestoreImage = false;
        if (Notes.Contains(r.Note))
        {
            r.Note.Images.Insert(Math.Min(r.Index, r.Note.Images.Count), r.Image);
            Select(r.Note);
        }
        else
        {
            TryDelete(r.Image.Path); // the whole note was deleted meanwhile
        }
    }

    private void ForgetRemovedImage()
    {
        _forget.Stop();
        CanRestoreImage = false;
        if (_removed is { } r)
        {
            _removed = null;
            TryDelete(r.Image.Path);
        }
    }

    [RelayCommand]
    private static void OpenImage(NoteImageRow? image)
    {
        if (image is null || !File.Exists(image.Path))
        {
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(image.Path) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            // No app is registered for PNG files.
        }
    }

    private void Changed()
    {
        if (Active is null)
        {
            return;
        }

        UpdatePreview();
        _unsaved = true;
        _save.Stop();
        _save.Start();
    }

    private void UpdatePreview() => Preview = Active?.Title ?? Loc.T("notes.empty");

    private void SaveNow()
    {
        _save.Stop();
        if (Active is null)
        {
            return;
        }

        _store.Set(StoreKey, NoteBook.Save(new NoteBookState(Notes.Select(n => n.ToNote()).ToList(), Active.Id)));
        _store.Set(LegacyKey, Notes[0].Text); // older versions (and a downgrade) still see the first note
        _unsaved = false;
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still open in a viewer: it stays behind, harmless.
        }
    }

    /// <summary>Re-reads labels after a language change.</summary>
    public void Refresh()
    {
        foreach (var n in Notes)
        {
            n.RefreshTitle();
        }

        UpdatePreview();
    }

    /// <summary>Writes a waiting change. Without one the stored notes stay as they are: a restored backup may be newer.</summary>
    public void Flush()
    {
        IsDeleteArmed = false;
        if (_unsaved)
        {
            SaveNow();
        }

        ForgetRemovedImage(); // after saving, so a stored note never points at a deleted file
    }
}

/// <summary>The Notes tile and card; every bar shows the one shared <see cref="NoteBookModel"/>.</summary>
public sealed class NotesWidget : WidgetViewModel
{
    public NotesWidget(WidgetPlacement placement, NoteBookModel book)
        : base(placement)
    {
        Book = book;
        Book.PropertyChanged += OnBookChanged;
    }

    public NoteBookModel Book { get; }

    public override bool HasCard => true;

    public override bool WantsKeyboard => true;

    public override bool FocusTextOnOpen => true;

    public override string? AccessibleStatus => Book.Preview;

    private void OnBookChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(NoteBookModel.Preview))
        {
            OnPropertyChanged(nameof(AccessibleStatus));
        }
    }

    public override void ApplySettings(DockSettings settings) => Book.Refresh();

    public override void OnCardClosed() => Book.Flush();

    public override void Dispose()
    {
        Book.PropertyChanged -= OnBookChanged;
        Book.Flush();
        base.Dispose();
    }
}
