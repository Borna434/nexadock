using System.Collections.ObjectModel;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using NexaDock.Core.Abstractions;
using NexaDock.Core.Models;
using NexaDock.Core.Pulse;
using NexaDock.Core.Usage;
using NexaDock.Core.Widgets;
using NexaDock.UI.Localization;
using NexaDock.UI.Services;

namespace NexaDock.UI.Widgets;

public sealed record UsageBar(string Label, double HeightPercent, string ToolTip, bool IsToday);

public sealed record ModelRow(string Name, string Detail);

/// <summary>One plan limit as the card shows it.</summary>
public sealed record LimitRow(string Label, string Text, double Percent, string Reset);

/// <summary>A service that can be picked in the card.</summary>
public sealed record AiServiceTab(string Id, string Name, bool IsActive);

/// <summary>
/// How much of an AI plan is used: the limits as the service itself reports them and, where its app
/// keeps logs on this PC, tokens per session, day and model. Works with every <see cref="IAiService"/>
/// found on this PC; the card has a tab for each. Only the one shown is read or asked.
/// Without limits the percentage compares the session with the user's own busiest one in 30 days.
/// </summary>
public sealed partial class AiUsageWidget : WidgetViewModel
{
    /// <summary>Do not raise a Pulse for tiny "records" (a quiet first week).</summary>
    public const long MinimumRecordForPulse = 200_000;

    private const string PickedKey = "ai.service";
    private const string PulseId = "ai";

    /// <summary>The service was picked on one bar: the bars on other displays follow.</summary>
    private static event Action<AiUsageWidget>? Picked;

    private readonly IReadOnlyList<IAiService> _services;
    private readonly IKeyValueStore _store;
    private readonly PulseCenter _pulse;
    private readonly DispatcherTimer _refresh;
    private readonly DispatcherTimer _clock;
    private IAiService? _service;
    private AiLimits? _limits;
    private TokenUsageSummary _summary = TokenUsageSummary.Empty(false);
    private bool _loading;
    private bool _loaded;

    public AiUsageWidget(WidgetPlacement placement, IEnumerable<IAiService> services, IKeyValueStore store, PulseCenter pulse)
        : base(placement)
    {
        _services = services.ToList();
        _store = store;
        _pulse = pulse;
        _refresh = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(30) };
        _refresh.Tick += async (_, _) => { if (!QuietMode.IsActive) await LoadAsync(); };
        _clock = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(20) };
        _clock.Tick += (_, _) => { if (!QuietMode.IsActive) Present(); };
        Picked += OnPicked;
    }

    public override bool HasCard => true;

    public ObservableCollection<AiServiceTab> Services { get; } = [];

    public ObservableCollection<LimitRow> Limits { get; } = [];

    [ObservableProperty] private bool _hasSeveralServices;
    [ObservableProperty] private string _serviceTitle = string.Empty;
    [ObservableProperty] private string _noteText = string.Empty;
    [ObservableProperty] private bool _hasHistory;

    public ObservableCollection<UsageBar> Days { get; } = [];

    public ObservableCollection<ModelRow> Models { get; } = [];

    [ObservableProperty] private string _headline = "AI";
    [ObservableProperty] private string _subline = string.Empty;
    [ObservableProperty] private double _windowProgress;
    [ObservableProperty] private double _recordShare;
    [ObservableProperty] private bool _hasSession;
    [ObservableProperty] private bool _hasRecord;
    [ObservableProperty] private string _sessionTokens = "–";
    [ObservableProperty] private string _sessionMessages = string.Empty;
    [ObservableProperty] private string _sessionTimes = string.Empty;
    [ObservableProperty] private string _sessionCache = string.Empty;
    [ObservableProperty] private string _recordText = string.Empty;
    [ObservableProperty] private string _todayText = string.Empty;
    [ObservableProperty] private string _weekText = string.Empty;
    [ObservableProperty] private string _statusText = string.Empty;

    [ObservableProperty] private bool _hasLimits;
    [ObservableProperty] private double _ringValue;

    public override async void Start()
    {
        Present();
        _refresh.Start();
        _clock.Start();
        await LoadAsync();
    }

    public override async void OnCardOpened() => await LoadAsync();

    public override void OnLanguageChanged() => Present();

    public override async void OnGameEnded()
    {
        Present(); // the session may have reset meanwhile
        if (DateTime.UtcNow - _loadedAt > _refresh.Interval)
        {
            await LoadAsync(); // not on every quick Alt+Tab: it reads 30 days of logs
        }
    }

    [RelayCommand]
    private Task Refresh() => LoadAsync();

    private DateTime _loadedAt;

    private async Task LoadAsync()
    {
        if (_loading)
        {
            return;
        }

        _loading = true;
        _loadedAt = DateTime.UtcNow;
        try
        {
            IAiService? service;
            do
            {
                var picked = _store.Get(PickedKey);
                List<IAiService> found;
                (service, found) = await Task.Run(() => (AiServices.Choose(_services, picked), _services.Where(s => s.IsFound).ToList()));
                ShowServices(found, service);

                var limits = service?.GetLimitsAsync();
                var summary = await Task.Run(() => // 30 days of messages: too much for the UI thread
                {
                    var logs = service?.History is { LogsFound: true } h ? h : null;
                    return TokenUsageCalculator.Summarize(logs?.ReadRecent() ?? [], DateTimeOffset.UtcNow, TimeZoneInfo.Local, logs is not null);
                });
                var read = limits is null ? null : await limits;
                if (_store.Get(PickedKey) != picked)
                {
                    continue; // another service was picked meanwhile: show that one, not this
                }

                (_service, _limits, _summary, _loaded) = (service, read, summary, true);
                break;
            }
            while (true);

            Present();
            UpdatePulse();
        }
        finally
        {
            _loading = false;
        }
    }

    [RelayCommand]
    private async Task Pick(AiServiceTab? tab)
    {
        if (tab is null || tab.IsActive)
        {
            return;
        }

        _store.Set(PickedKey, tab.Id);
        Picked?.Invoke(this);
        await ShowPickedAsync();
    }

    private async void OnPicked(AiUsageWidget source)
    {
        if (!ReferenceEquals(source, this) && ReferenceEquals(source._store, _store))
        {
            await ShowPickedAsync();
        }
    }

    /// <summary>Answers the click at once: the tab moves and the old service's numbers go before the new ones are read.</summary>
    private async Task ShowPickedAsync()
    {
        _pulse.Clear(PulseId);
        _service = AiServices.Choose(_services, _store.Get(PickedKey));
        (_limits, _summary, _loaded) = (null, TokenUsageSummary.Empty(false), false);
        ShowServices(_services.Where(s => s.IsFound).ToList(), _service);
        Present();
        await LoadAsync();
    }

    private void ShowServices(IReadOnlyList<IAiService> found, IAiService? active)
    {
        var tabs = found.Select(s => new AiServiceTab(s.Id, s.Name, s.Id == active?.Id)).ToList();
        if (!tabs.SequenceEqual(Services))
        {
            Services.Clear();
            tabs.ForEach(Services.Add);
        }

        HasSeveralServices = tabs.Count > 1;
    }

    private void Present()
    {
        var culture = Loc.Instance.Culture;
        var s = _summary;
        var now = DateTimeOffset.UtcNow;

        Headline = _service?.Name ?? Loc.T("ai.title");
        ServiceTitle = _service is null ? Loc.T("ai.title") : _limits?.Plan is { } plan ? $"{_service.Name} · {PlanName(plan)}" : _service.Name;
        HasHistory = s.LastSevenDays.Count > 0;
        PresentHistory(s, now, culture);
        PresentLimits(now);

        var nothing = !HasLimits && !HasHistory;
        if (nothing)
        {
            Subline = Loc.T(!_loaded ? "ai.reading" : _service is null ? "ai.nothing" : "ai.noNumbers");
        }

        StatusText = !nothing || !_loaded ? string.Empty
            : _service is null ? Loc.T("ai.nothingDetail")
            : Loc.T($"ai.connect.{_service.Id}");
        NoteText = _service is null || nothing ? string.Empty
            : _limits is { IsLive: false } old
                ? Loc.F("ai.asOf", old.AsOf.ToLocalTime().ToString("g", culture)) + " " + Loc.T($"ai.note.{_service.Id}")
                : Loc.T($"ai.note.{_service.Id}");
    }

    private void PresentHistory(TokenUsageSummary s, DateTimeOffset now, System.Globalization.CultureInfo culture)
    {
        Days.Clear();
        Models.Clear();
        var block = s.ActiveBlock is { } b && b.End > now ? b : null;
        HasSession = block is not null;
        WindowProgress = 0;
        HasRecord = false;
        if (!HasHistory)
        {
            return;
        }

        if (block is not null)
        {
            var left = block.End - now;
            WindowProgress = Math.Clamp((now - block.Start) / (block.End - block.Start) * 100, 0, 100);
            Headline = TokenUsageCalculator.Compact(block.Tokens, culture);
            Subline = Loc.F("claude.resetsIn", Duration(left));
            SessionTokens = TokenUsageCalculator.Compact(block.Tokens, culture);
            SessionMessages = Loc.F("claude.messages", block.Messages);
            SessionTimes = Loc.F("claude.window",
                block.Start.ToLocalTime().ToString("t", culture),
                block.End.ToLocalTime().ToString("t", culture),
                Duration(left));
            SessionCache = Loc.F("claude.cacheReads", TokenUsageCalculator.Compact(block.CacheReadTokens, culture));
        }
        else
        {
            Subline = s.TodayTokens > 0
                ? Loc.F("claude.todayShort", TokenUsageCalculator.Compact(s.TodayTokens, culture))
                : Loc.T("claude.noSession");
        }

        HasRecord = s.ActiveShareOfRecord is not null;
        RecordShare = s.ActiveShareOfRecord ?? 0;
        RecordText = HasRecord ? Loc.F("claude.ofRecord", RecordShare, TokenUsageCalculator.Compact(s.LargestBlockTokens, culture)) : string.Empty;
        TodayText = Loc.F("claude.today", TokenUsageCalculator.Compact(s.TodayTokens, culture), s.TodayMessages);
        WeekText = Loc.F("claude.week", TokenUsageCalculator.Compact(s.WeekTokens, culture));

        var max = Math.Max(1, s.LastSevenDays.Select(d => d.Tokens).DefaultIfEmpty(0).Max());
        var today = DateOnly.FromDateTime(DateTime.Now);
        foreach (var d in s.LastSevenDays)
        {
            Days.Add(new UsageBar(
                d.Day.ToDateTime(TimeOnly.MinValue).ToString("ddd", culture),
                Math.Max(d.Tokens > 0 ? 4 : 0, 100.0 * d.Tokens / max),
                $"{d.Day.ToDateTime(TimeOnly.MinValue).ToString("d", culture)}: {TokenUsageCalculator.Compact(d.Tokens, culture)} · {Loc.F("claude.messages", d.Messages)}",
                d.Day == today));
        }

        foreach (var m in s.Models.Take(4))
        {
            Models.Add(new ModelRow(m.Model, $"{TokenUsageCalculator.Compact(m.Tokens, culture)} · {Loc.F("claude.messages", m.Messages)}"));
        }
    }

    /// <summary>With the plan limits known, the bar shows them instead of token counts.</summary>
    private void PresentLimits(DateTimeOffset now)
    {
        var limits = _limits?.Limits.Select(l => l.At(now)).ToList() ?? [];
        var rows = limits.Select(l => new LimitRow(Label(l.Window), Pct(l.Limit), l.Limit.Percent, Reset(l, now))).ToList();
        if (!rows.SequenceEqual(Limits))
        {
            Limits.Clear();
            rows.ForEach(Limits.Add);
        }

        HasLimits = limits.Count > 0;
        RingValue = HasLimits ? limits[0].Limit.Percent : WindowProgress;
        if (HasLimits)
        {
            Headline = Short(limits[0]);
            Subline = limits.Count > 1 ? Short(limits[1]) : _service?.Name ?? string.Empty;
        }
    }

    /// <summary>"5-hour limit", "Weekly limit"…</summary>
    private static string Label(TimeSpan? window) => window switch
    {
        { TotalHours: >= 1 and < 24 } w => Loc.F("ai.hoursLimit", (int)Math.Round(w.TotalHours)),
        { TotalDays: >= 6 and <= 8 } => Loc.T("ai.weekLimit"),
        { TotalDays: >= 27 and <= 32 } => Loc.T("ai.monthLimit"),
        _ => Loc.T("ai.planLimit"),
    };

    /// <summary>"5h 20%", "week 43%"…</summary>
    private static string Short(AiLimit limit) => limit.Window switch
    {
        { TotalHours: >= 1 and < 24 } w => Loc.F("ai.barHours", (int)Math.Round(w.TotalHours), Pct(limit.Limit)),
        { TotalDays: >= 6 and <= 8 } => Loc.F("ai.barWeek", Pct(limit.Limit)),
        { TotalDays: >= 27 and <= 32 } => Loc.F("ai.barMonth", Pct(limit.Limit)),
        _ => Loc.F("ai.barPlan", Pct(limit.Limit)),
    };

    /// <summary>"individual_pro" → "Individual pro".</summary>
    private static string PlanName(string plan)
    {
        var name = plan.Replace('_', ' ').Trim();
        return name.Length == 0 ? plan : char.ToUpperInvariant(name[0]) + name[1..];
    }

    private static string Pct(PlanLimit limit) => limit.Shown.ToString(Loc.Instance.Culture) + "%";

    private static string Reset(AiLimit limit, DateTimeOffset now)
    {
        if (limit.Limit.ResetsAt is not { } at)
        {
            return string.Empty;
        }

        var local = at.ToLocalTime();
        var culture = Loc.Instance.Culture;
        return at - now > TimeSpan.FromDays(7) ? Loc.F("claude.resetsAt", local.ToString("d", culture))
            : at - now > TimeSpan.FromHours(24) ? Loc.F("claude.resetsAt", local.ToString("ddd ", culture) + local.ToString("t", culture))
            : Loc.F("claude.resetsAtIn", local.ToString("t", culture), Duration(at - now));
    }

    private void UpdatePulse()
    {
        var now = DateTimeOffset.UtcNow;

        // With the real plan limit known, warn only about that: the same number the service shows.
        if (_limits is { } limits)
        {
            var first = limits.Limits[0].At(now);
            if (first.Limit.NeedsPulse)
            {
                var pct = first.Limit.Shown.ToString(System.Globalization.CultureInfo.InvariantCulture);
                string[] what = [_service!.Name, Label(first.Window), pct];
                _pulse.Raise(first.Limit.ResetsAt is { } at
                    ? new PulseAlert(PulseId, WidgetTypes.Claude, PulseSeverity.Info, "pulse.aiLimit", [.. what, Duration(at - now)], 0xE945)
                    : new PulseAlert(PulseId, WidgetTypes.Claude, PulseSeverity.Info, "pulse.aiLimitNoReset", what, 0xE945));
            }
            else
            {
                _pulse.Clear(PulseId);
            }

            return;
        }

        // Without a sign-in there is no plan limit; fall back to the user's own busiest session.
        var s = _summary;
        if (s.ActiveBlock is { } b && s.ActiveShareOfRecord is >= 90 && s.LargestBlockTokens >= MinimumRecordForPulse)
        {
            _pulse.Raise(new PulseAlert(PulseId, WidgetTypes.Claude, PulseSeverity.Info, "pulse.aiSession",
                [_service!.Name, s.ActiveShareOfRecord.Value.ToString("0", System.Globalization.CultureInfo.InvariantCulture), Duration(b.End - DateTimeOffset.UtcNow)],
                0xE945));
        }
        else
        {
            _pulse.Clear(PulseId);
        }
    }

    private static string Duration(TimeSpan t)
    {
        if (t < TimeSpan.Zero)
        {
            t = TimeSpan.Zero;
        }

        return t.TotalHours >= 1 ? Loc.F("common.hoursMinutes", (int)t.TotalHours, t.Minutes) : Loc.F("common.minutes", Math.Max(1, (int)Math.Ceiling(t.TotalMinutes)));
    }

    public override void Dispose()
    {
        Picked -= OnPicked;
        _refresh.Stop();
        _clock.Stop();
        base.Dispose();
    }
}
