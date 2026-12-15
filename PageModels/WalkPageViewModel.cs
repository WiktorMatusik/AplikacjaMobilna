using System.Collections.ObjectModel;
using System.Globalization;
using AplikacjaMobilna.Models;
using AplikacjaMobilna.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AplikacjaMobilna.PageModels;

public partial class CalendarDayItem : ObservableObject
{
    public DateTime Date { get; init; }
    public string DayNumberText => Date.Day.ToString();
    public bool IsCurrentMonth { get; init; }
    public bool HasWalks { get; init; }
    public bool IsToday { get; init; }

    [ObservableProperty] private bool _isSelected;

    public Color BackgroundColor => IsSelected
        ? Color.FromArgb("#0F766E")
        : HasWalks
            ? Color.FromArgb("#CCFBF1")
            : Colors.Transparent;

    public Color TextColor => IsSelected
        ? Colors.White
        : !IsCurrentMonth
            ? Color.FromArgb("#94A3B8")
            : HasWalks
                ? Color.FromArgb("#0F766E")
                : (ThemeService.IsDarkMode ? Colors.White : Color.FromArgb("#1E293B"));

    public Color BorderColor => IsToday
        ? Color.FromArgb("#0F766E")
        : Colors.Transparent;

    partial void OnIsSelectedChanged(bool value)
    {
        OnPropertyChanged(nameof(BackgroundColor));
        OnPropertyChanged(nameof(TextColor));
    }
}

public partial class WalkPageViewModel : ObservableObject, IDisposable
{
    private readonly LocalDatabaseService _dbService = new();
    private static readonly CultureInfo PolishCulture = new("pl-PL");

    // --- Zakładki ---
    [ObservableProperty] private bool _isMapTabVisible = true;
    [ObservableProperty] private bool _isCalendarTabVisible = false;
    [ObservableProperty] private bool _isStatsTabVisible = false;

    [ObservableProperty] private Color _mapTabBgColor = Color.FromArgb("#0F766E");
    [ObservableProperty] private Color _mapTabTextColor = Colors.White;
    [ObservableProperty] private Color _calendarTabBgColor = Colors.Transparent;
    [ObservableProperty] private Color _calendarTabTextColor = Color.FromArgb("#64748B");
    [ObservableProperty] private Color _statsTabBgColor = Colors.Transparent;
    [ObservableProperty] private Color _statsTabTextColor = Color.FromArgb("#64748B");

    // --- Kalendarz i historia spacerów ---
    [ObservableProperty] private DateTime _currentMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [ObservableProperty] private DateTime _selectedDate = DateTime.Today;
    [ObservableProperty] private string _currentMonthTitle = string.Empty;
    [ObservableProperty] private string _selectedDayTitle = string.Empty;
    [ObservableProperty] private string _selectedDaySummaryText = string.Empty;
    [ObservableProperty] private bool _hasNoWalksOnSelectedDay = true;

    public ObservableCollection<CalendarDayItem> CalendarDays { get; } = new();
    public ObservableCollection<WalkRecord> DayWalks { get; } = new();

    // --- Statystyki ---
    [ObservableProperty] private string _selectedPeriod = "Dzień";
    [ObservableProperty] private string _selectedPeriodTitle = "Podsumowanie dzisiaj";
    [ObservableProperty] private string _periodDistanceText = "0.00 km";
    [ObservableProperty] private string _periodDurationText = "0 min 0 sek";
    [ObservableProperty] private string _periodRangeDescription = $"Data: {DateTime.Now:dd.MM.yyyy}";

    [ObservableProperty] private string _todayDistanceText = "0.00 km";
    [ObservableProperty] private string _todayDurationText = "0 min 0 sek";
    [ObservableProperty] private string _weekDistanceText = "0.00 km";
    [ObservableProperty] private string _weekDurationText = "0 min 0 sek";
    [ObservableProperty] private string _monthDistanceText = "0.00 km";
    [ObservableProperty] private string _monthDurationText = "0 min 0 sek";
    [ObservableProperty] private string _yearDistanceText = "0.00 km";
    [ObservableProperty] private string _yearDurationText = "0 min 0 sek";

    [ObservableProperty] private Color _dayBtnBg = Color.FromArgb("#0F766E");
    [ObservableProperty] private Color _dayBtnText = Colors.White;
    [ObservableProperty] private Color _weekBtnBg = Color.FromArgb("#E2E8F0");
    [ObservableProperty] private Color _weekBtnText = Color.FromArgb("#1E293B");
    [ObservableProperty] private Color _monthBtnBg = Color.FromArgb("#E2E8F0");
    [ObservableProperty] private Color _monthBtnText = Color.FromArgb("#1E293B");
    [ObservableProperty] private Color _yearBtnBg = Color.FromArgb("#E2E8F0");
    [ObservableProperty] private Color _yearBtnText = Color.FromArgb("#1E293B");

    // --- Bieżący spacer ---
    [ObservableProperty] private string _statusText = WalkTrackingService.CurrentStatus;
    [ObservableProperty] private string _distanceText = WalkTrackingService.FormattedDistance;
    [ObservableProperty] private string _timeText = WalkTrackingService.ElapsedTime.ToString(@"hh\:mm\:ss");
    [ObservableProperty]
    private string _actionButtonText = WalkTrackingService.IsWalking
        ? "⏸ WSTRZYMAJ SPACER"
        : (WalkTrackingService.ElapsedTime > TimeSpan.Zero ? "▶ WZNÓW SPACER" : "▶ ROZPOCZNIJ SPACER");

    public event Action<double, double, bool>? LocationUpdated;
    public event Action? WalkReset;
    public event Action<List<WalkRoutePoint>, string>? RouteHistoryRequested;
    public List<Location> RoutePoints => WalkTrackingService.RoutePoints;

    public WalkPageViewModel()
    {
        WalkTrackingService.DistanceChanged += OnDistanceChanged;
        WalkTrackingService.TimeChanged += OnTimeChanged;
        WalkTrackingService.StatusChanged += OnStatusChanged;
        WalkTrackingService.LocationUpdated += OnServiceLocationUpdated;
        WalkTrackingService.WalkReset += OnServiceWalkReset;

        _ = RefreshStatisticsAsync();
        _ = LoadCalendarAsync();
    }

    private void OnDistanceChanged(double km) =>
        MainThread.BeginInvokeOnMainThread(() => DistanceText = $"{km:F2} km");

    private void OnTimeChanged(TimeSpan time) =>
        MainThread.BeginInvokeOnMainThread(() => TimeText = time.ToString(@"hh\:mm\:ss"));

    private void OnStatusChanged(string status) =>
        MainThread.BeginInvokeOnMainThread(() => StatusText = status);

    private void OnServiceLocationUpdated(double lat, double lon, bool add) =>
        LocationUpdated?.Invoke(lat, lon, add);

    private void OnServiceWalkReset() =>
        MainThread.BeginInvokeOnMainThread(() =>
        {
            WalkReset?.Invoke();
            _ = LoadCalendarAsync();
        });

    [RelayCommand]
    private async Task ToggleWalk()
    {
        if (!WalkTrackingService.IsWalking)
        {
            await WalkTrackingService.StartWalkAsync();
            if (WalkTrackingService.IsWalking)
                ActionButtonText = "⏸ WSTRZYMAJ SPACER";
        }
        else
        {
            await WalkTrackingService.PauseWalkAsync();
            ActionButtonText = "▶ WZNÓW SPACER";
        }
        await LoadCalendarAsync();
    }

    [RelayCommand]
    private async Task ResetWalk()
    {
        bool confirm = await Shell.Current.DisplayAlertAsync(
            "Zakończenie spaceru",
            "Czy zakończyć i wyzerować obecny spacer (dystans i czas pozostaną zapisane w statystykach)?",
            "Tak",
            "Nie");

        if (!confirm)
            return;

        await WalkTrackingService.FinishAndResetWalkAsync();
        ActionButtonText = "▶ ROZPOCZNIJ SPACER";
        await RefreshStatisticsAsync();
        await LoadCalendarAsync();
    }

    [RelayCommand]
    private async Task GoBackAsync()
    {
        if (Shell.Current != null)
            await Shell.Current.GoToAsync("..");
    }

    // --- Zakładki ---

    private void SetActiveTab(string tab)
    {
        Color inactiveText = ThemeService.IsDarkMode ? Color.FromArgb("#CCCCCC") : Color.FromArgb("#64748B");

        IsMapTabVisible = tab == "Map";
        IsCalendarTabVisible = tab == "Calendar";
        IsStatsTabVisible = tab == "Stats";

        MapTabBgColor = tab == "Map" ? Color.FromArgb("#0F766E") : Colors.Transparent;
        MapTabTextColor = tab == "Map" ? Colors.White : inactiveText;

        CalendarTabBgColor = tab == "Calendar" ? Color.FromArgb("#0F766E") : Colors.Transparent;
        CalendarTabTextColor = tab == "Calendar" ? Colors.White : inactiveText;

        StatsTabBgColor = tab == "Stats" ? Color.FromArgb("#0F766E") : Colors.Transparent;
        StatsTabTextColor = tab == "Stats" ? Colors.White : inactiveText;
    }

    [RelayCommand]
    private void ShowMapTab() => SetActiveTab("Map");

    [RelayCommand]
    private async Task ShowCalendarTabAsync()
    {
        await WalkTrackingService.FlushUnsavedDurationAsync();
        SetActiveTab("Calendar");
        await LoadCalendarAsync();
    }

    [RelayCommand]
    private async Task ShowStatsTabAsync()
    {
        await WalkTrackingService.FlushUnsavedDurationAsync();
        SetActiveTab("Stats");
        await RefreshStatisticsAsync();
    }

    // --- Kalendarz ---

    [RelayCommand]
    private async Task PreviousMonthAsync()
    {
        CurrentMonth = CurrentMonth.AddMonths(-1);
        await LoadCalendarAsync();
    }

    [RelayCommand]
    private async Task NextMonthAsync()
    {
        CurrentMonth = CurrentMonth.AddMonths(1);
        await LoadCalendarAsync();
    }

    [RelayCommand]
    private async Task SelectDayAsync(CalendarDayItem? dayItem)
    {
        if (dayItem == null)
            return;

        SelectedDate = dayItem.Date.Date;

        if (dayItem.Date.Year != CurrentMonth.Year || dayItem.Date.Month != CurrentMonth.Month)
        {
            CurrentMonth = new DateTime(dayItem.Date.Year, dayItem.Date.Month, 1);
            await LoadCalendarAsync();
            return;
        }

        foreach (var item in CalendarDays)
            item.IsSelected = item.Date.Date == SelectedDate;

        await LoadWalksForSelectedDateAsync();
    }

    [RelayCommand]
    private async Task ShowWalkRouteAsync(WalkRecord? walk)
    {
        if (walk == null)
            return;

        var points = walk.RoutePoints;
        if (points.Count == 0)
        {
            await Shell.Current.DisplayAlertAsync(
                "Brak zapisanej trasy",
                "Dla tego spaceru nie zapisano punktów GPS (np. brak sygnału lub zbyt krótki dystans).",
                "OK");
            return;
        }

        string title = $"Spacer {walk.WalkDate:dd.MM.yyyy} ({walk.TimeRangeText}) • {walk.DistanceKm:F2} km";
        SetActiveTab("Map");
        RouteHistoryRequested?.Invoke(points, title);
    }

    public async Task LoadCalendarAsync()
    {
        string user = LocalDatabaseService.CurrentUsername ?? "admin";
        string monthLabel = CurrentMonth.ToString("MMMM yyyy", PolishCulture);
        CurrentMonthTitle = char.ToUpper(monthLabel[0]) + monthLabel[1..];

        HashSet<DateTime> activeDates = await _dbService.GetWalkDatesInMonthAsync(user, CurrentMonth.Year, CurrentMonth.Month);

        DateTime firstOfMonth = new(CurrentMonth.Year, CurrentMonth.Month, 1);
        int daysInMonth = DateTime.DaysInMonth(CurrentMonth.Year, CurrentMonth.Month);

        // Poniedziałek = 0 ... Niedziela = 6
        int leadingEmptyDays = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        DateTime gridStart = firstOfMonth.AddDays(-leadingEmptyDays);

        // Zawsze 42 komórki (6 tygodni x 7 dni) dla równej siatki
        var newDays = new List<CalendarDayItem>(42);
        for (int i = 0; i < 42; i++)
        {
            DateTime d = gridStart.AddDays(i).Date;
            bool inMonth = d.Month == CurrentMonth.Month && d.Year == CurrentMonth.Year;

            newDays.Add(new CalendarDayItem
            {
                Date = d,
                IsCurrentMonth = inMonth,
                HasWalks = activeDates.Contains(d),
                IsToday = d == DateTime.Today,
                IsSelected = d == SelectedDate.Date
            });
        }

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            CalendarDays.Clear();
            foreach (var item in newDays)
                CalendarDays.Add(item);
        });

        await LoadWalksForSelectedDateAsync();
    }

    private async Task LoadWalksForSelectedDateAsync()
    {
        string user = LocalDatabaseService.CurrentUsername ?? "admin";
        var walks = await _dbService.GetWalkRecordsForDateAsync(user, SelectedDate);

        string dayName = SelectedDate.ToString("dddd", PolishCulture);
        dayName = char.ToUpper(dayName[0]) + dayName[1..];

        await MainThread.InvokeOnMainThreadAsync(() =>
        {
            SelectedDayTitle = $"Spacery: {dayName}, {SelectedDate:dd.MM.yyyy}";
            HasNoWalksOnSelectedDay = walks.Count == 0;

            if (walks.Count == 0)
            {
                SelectedDaySummaryText = "Brak zarejestrowanych spacerów w tym dniu";
            }
            else
            {
                double totalKm = walks.Sum(w => w.DistanceKm);
                int totalSec = walks.Sum(w => w.DurationSeconds);
                SelectedDaySummaryText = $"Liczba spacerów: {walks.Count} • Razem: {totalKm:F2} km ({FormatDurationPolish(totalSec)})";
            }

            DayWalks.Clear();
            foreach (var w in walks)
                DayWalks.Add(w);
        });
    }

    // --- Statystyki ---

    [RelayCommand]
    private async Task SelectPeriodAsync(string period)
    {
        SelectedPeriod = period;
        UpdatePeriodButtonsVisual();
        await RefreshStatisticsAsync();
    }

    private void UpdatePeriodButtonsVisual()
    {
        Color activeBg = Color.FromArgb("#0F766E");
        Color inactiveBg = ThemeService.IsDarkMode ? Color.FromArgb("#262626") : Color.FromArgb("#E2E8F0");
        Color inactiveText = ThemeService.IsDarkMode ? Colors.White : Color.FromArgb("#1E293B");

        DayBtnBg = SelectedPeriod == "Dzień" ? activeBg : inactiveBg;
        DayBtnText = SelectedPeriod == "Dzień" ? Colors.White : inactiveText;
        WeekBtnBg = SelectedPeriod == "Tydzień" ? activeBg : inactiveBg;
        WeekBtnText = SelectedPeriod == "Tydzień" ? Colors.White : inactiveText;
        MonthBtnBg = SelectedPeriod == "Miesiąc" ? activeBg : inactiveBg;
        MonthBtnText = SelectedPeriod == "Miesiąc" ? Colors.White : inactiveText;
        YearBtnBg = SelectedPeriod == "Rok" ? activeBg : inactiveBg;
        YearBtnText = SelectedPeriod == "Rok" ? Colors.White : inactiveText;
    }

    private static string FormatDurationPolish(TimeSpan duration)
    {
        int totalHours = (int)duration.TotalHours;
        return totalHours > 0
            ? $"{totalHours} godz. {duration.Minutes} min"
            : $"{duration.Minutes} min {duration.Seconds} sek";
    }

    private static string FormatDurationPolish(int durationSeconds)
    {
        return FormatDurationPolish(TimeSpan.FromSeconds(durationSeconds));
    }

    public async Task RefreshStatisticsAsync()
    {
        string user = LocalDatabaseService.CurrentUsername ?? "admin";

        var dayStats = await _dbService.GetWalkStatsForPeriodAsync(user, "Dzień");
        var weekStats = await _dbService.GetWalkStatsForPeriodAsync(user, "Tydzień");
        var monthStats = await _dbService.GetWalkStatsForPeriodAsync(user, "Miesiąc");
        var yearStats = await _dbService.GetWalkStatsForPeriodAsync(user, "Rok");

        TodayDistanceText = $"{dayStats.DistanceKm:F2} km";
        TodayDurationText = FormatDurationPolish(dayStats.DurationSeconds);
        WeekDistanceText = $"{weekStats.DistanceKm:F2} km";
        WeekDurationText = FormatDurationPolish(weekStats.DurationSeconds);
        MonthDistanceText = $"{monthStats.DistanceKm:F2} km";
        MonthDurationText = FormatDurationPolish(monthStats.DurationSeconds);
        YearDistanceText = $"{yearStats.DistanceKm:F2} km";
        YearDurationText = FormatDurationPolish(yearStats.DurationSeconds);

        DateTime now = DateTime.Now;
        switch (SelectedPeriod)
        {
            case "Dzień":
                SelectedPeriodTitle = "Podsumowanie dzisiaj";
                PeriodDistanceText = TodayDistanceText;
                PeriodDurationText = TodayDurationText;
                PeriodRangeDescription = $"Dzień: {now:dd.MM.yyyy}";
                break;
            case "Tydzień":
                SelectedPeriodTitle = "Podsumowanie tygodnia";
                PeriodDistanceText = WeekDistanceText;
                PeriodDurationText = WeekDurationText;
                PeriodRangeDescription = "Od poniedziałku do dzisiaj";
                break;
            case "Miesiąc":
                SelectedPeriodTitle = "Podsumowanie miesiąca";
                PeriodDistanceText = MonthDistanceText;
                PeriodDurationText = MonthDurationText;
                string m = now.ToString("MMMM yyyy", PolishCulture);
                PeriodRangeDescription = $"Miesiąc: {char.ToUpper(m[0]) + m[1..]}";
                break;
            case "Rok":
                SelectedPeriodTitle = "Podsumowanie roku";
                PeriodDistanceText = YearDistanceText;
                PeriodDurationText = YearDurationText;
                PeriodRangeDescription = $"Rok: {now:yyyy}";
                break;
        }
    }

    public void Dispose()
    {
        WalkTrackingService.DistanceChanged -= OnDistanceChanged;
        WalkTrackingService.TimeChanged -= OnTimeChanged;
        WalkTrackingService.StatusChanged -= OnStatusChanged;
        WalkTrackingService.LocationUpdated -= OnServiceLocationUpdated;
        WalkTrackingService.WalkReset -= OnServiceWalkReset;
    }
}