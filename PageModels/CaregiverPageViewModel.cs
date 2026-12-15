using System.Collections.ObjectModel;
using System.Globalization;
using AplikacjaMobilna.Models;
using AplikacjaMobilna.Pages;
using AplikacjaMobilna.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AplikacjaMobilna.PageModels;

public partial class CaregiverCalendarDayItem : ObservableObject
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

public record SeniorWalkDisplayItem(
    string WalkId,
    DateTime StartTimeLocal,
    DateTime? EndTimeLocal,
    double DistanceKm,
    int DurationSeconds,
    List<WalkRoutePoint> RoutePoints,
    bool IsCompleted)
{
    public string TimeRangeText => EndTimeLocal.HasValue
        ? $"{StartTimeLocal:HH:mm} – {EndTimeLocal.Value:HH:mm}"
        : $"{StartTimeLocal:HH:mm} – w toku";

    public string SummaryText => $"{DistanceKm:F2} km • {FormatDuration(DurationSeconds)}";

    private static string FormatDuration(int seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours} godz. {ts.Minutes} min"
            : $"{ts.Minutes} min {ts.Seconds} sek";
    }
}

public partial class CaregiverPageViewModel : ObservableObject
{
    private static readonly CultureInfo PolishCulture = new("pl-PL");
    private List<SeniorWalkCloudEntry> _allSeniorWalks = new();

    [ObservableProperty]
    private string _caregiverName = "Opiekun";

    [ObservableProperty]
    private ObservableCollection<SeniorItemViewModel> _assignedSeniors = new();

    [ObservableProperty]
    private SeniorItemViewModel? _selectedSenior;

    [ObservableProperty]
    private string _newSeniorInput = string.Empty;

    [ObservableProperty]
    private string _totalWalkTimeText = "00:00:00";

    [ObservableProperty]
    private string _totalWalkDistanceText = "0.00 km";

    [ObservableProperty]
    private string _locationStatusText = "Wybierz seniora, aby sprawdzić lokalizację";

    [ObservableProperty]
    private string _coordinatesText = "Brak odczytu GPS";

    [ObservableProperty]
    private bool _hasSeniorLocation;

    [ObservableProperty]
    private bool _hasAssignedSeniors;

    [ObservableProperty]
    private bool _isBusy;

    [ObservableProperty]
    private string _fallAlertsStatusText = "Alerty wczytują się po załadowaniu listy seniorów.";

    // --- Kalendarz i trasy wybranego seniora ---
    [ObservableProperty]
    private DateTime _currentMonth = new(DateTime.Today.Year, DateTime.Today.Month, 1);

    [ObservableProperty]
    private DateTime _selectedDate = DateTime.Today;

    [ObservableProperty]
    private string _currentMonthTitle = string.Empty;

    [ObservableProperty]
    private string _selectedDayTitle = string.Empty;

    [ObservableProperty]
    private string _selectedDaySummaryText = string.Empty;

    [ObservableProperty]
    private bool _hasNoWalksOnSelectedDay = true;

    public ObservableCollection<CaregiverCalendarDayItem> CalendarDays { get; } = new();
    public ObservableCollection<SeniorWalkDisplayItem> DayWalks { get; } = new();

    public bool CanShowFallNotifications { get; set; }

    public double CurrentSeniorLatitude { get; private set; }
    public double CurrentSeniorLongitude { get; private set; }

    public event EventHandler<(double Lat, double Lon, string Label)>? SeniorLocationLoaded;
    public event Action<List<WalkRoutePoint>, string>? SeniorWalkRouteRequested;

    public CaregiverPageViewModel()
    {
        CaregiverName = string.IsNullOrWhiteSpace(LocalDatabaseService.CurrentUsername)
            ? "Opiekun"
            : LocalDatabaseService.CurrentUsername;
        RebuildCalendarGrid(new HashSet<DateTime>());
    }

    partial void OnSelectedSeniorChanged(SeniorItemViewModel? value)
    {
        _ = RefreshSelectedSeniorDataAsync();
    }

    [RelayCommand]
    public async Task LoadSeniorsAsync()
    {
        if (IsBusy)
            return;

        IsBusy = true;
        try
        {
            string caregiverKey = FirebaseAuthService.CurrentUserKey;
            string caregiverUsername = string.IsNullOrWhiteSpace(LocalDatabaseService.CurrentUsername)
                ? "admin"
                : LocalDatabaseService.CurrentUsername;

            var merged = new Dictionary<string, SeniorItemViewModel>(StringComparer.OrdinalIgnoreCase);

            var cloudLinks = await FirebaseAuthService.GetAssignedSeniorsAsync(caregiverKey);
            foreach (var item in cloudLinks)
            {
                merged[item.Key] = new SeniorItemViewModel(item.Key, item.Username, item.DisplayName);
                await LocalDatabaseService.AssignSeniorLocalAsync(caregiverUsername, item.Username, item.DisplayName);
            }

            string? previousKey = SelectedSenior?.Key;
            AssignedSeniors.Clear();
            foreach (var s in merged.Values)
            {
                AssignedSeniors.Add(s);
            }

            HasAssignedSeniors = AssignedSeniors.Count > 0;

            if (HasAssignedSeniors)
            {
                SelectedSenior = AssignedSeniors.FirstOrDefault(s => s.Key == previousKey)
                                 ?? AssignedSeniors[0];
                await RefreshSelectedSeniorDataAsync();
            }
            else
            {
                SelectedSenior = null;
                _allSeniorWalks = new List<SeniorWalkCloudEntry>();
                TotalWalkTimeText = "00:00:00";
                TotalWalkDistanceText = "0.00 km";
                LocationStatusText = "Brak przypisanych seniorów. Dodaj seniora poniżej.";
                CoordinatesText = "Brak danych";
                HasSeniorLocation = false;
                RebuildCalendarGrid(new HashSet<DateTime>());
                UpdateDayWalksList();
            }

            UpdateFallAlertBackgroundService();
        }
        finally
        {
            IsBusy = false;
        }
    }

    private void UpdateFallAlertBackgroundService()
    {
        if (!string.Equals(FirebaseAuthService.CurrentRole, "Opiekun", StringComparison.OrdinalIgnoreCase))
        {
            StopFallAlertMonitoring();
            FallAlertsStatusText = "Zaloguj się jako opiekun, aby nasłuchiwać alertów.";
            return;
        }

        if (!HasAssignedSeniors)
        {
            StopFallAlertMonitoring();
            FallAlertsStatusText = "Brak seniorów do monitorowania alertów.";
            return;
        }

#if ANDROID
        Platforms.Android.CaregiverAlertForegroundService.StartMonitoring();
        FallAlertsStatusText = CanShowFallNotifications
            ? "Nasłuch alertów działa w tle (również na pulpicie)."
            : "Nasłuch działa w tle, ale brak zgody na powiadomienia systemowe.";
#else
        FallAlertsStatusText = "Nasłuch w tle obsługiwany jest na Androidzie.";
#endif
    }

    public void StopFallAlertMonitoring()
    {
#if ANDROID
        Platforms.Android.CaregiverAlertForegroundService.StopMonitoring();
#endif
        FallAlertsStatusText = "Nasłuch alertów nieaktywny.";
    }

    [RelayCommand]
    private async Task AssignSeniorAsync()
    {
        string query = NewSeniorInput?.Trim() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(query))
        {
            await Shell.Current.DisplayAlertAsync("Uwaga", "Wpisz login seniora do przypisania.", "OK");
            return;
        }

        IsBusy = true;
        try
        {
            string caregiverKey = FirebaseAuthService.CurrentUserKey;
            string caregiverUsername = string.IsNullOrWhiteSpace(LocalDatabaseService.CurrentUsername)
                ? "admin"
                : LocalDatabaseService.CurrentUsername;

            var lookup = await FirebaseAuthService.FindSeniorByLoginAsync(query);
            if (!lookup.Success)
            {
                await Shell.Current.DisplayAlertAsync(
                    "Nie znaleziono seniora",
                    "Sprawdź login seniora, połączenie internetowe i konfigurację Firebase.",
                    "OK");
                return;
            }

            var matchedCloud = lookup.Senior!;
            bool requestSent = await FirebaseAuthService.RequestCaregiverLinkAsync(
                caregiverKey,
                matchedCloud.Key,
                caregiverUsername);

            if (!requestSent)
            {
                await Shell.Current.DisplayAlertAsync(
                    "Nie wysłano prośby",
                    "Nie udało się wysłać prośby. Senior może być już powiązany z tym kontem albo wystąpił problem z połączeniem.",
                    "OK");
                return;
            }

            NewSeniorInput = string.Empty;
            await Shell.Current.DisplayAlertAsync(
                "Prośba wysłana",
                $"Użytkownik {matchedCloud.Username} otrzyma prośbę o powiązanie. Dostęp zostanie przyznany dopiero po jej zaakceptowaniu.",
                "OK");
        }
        finally
        {
            IsBusy = false;
        }
    }

    [RelayCommand]
    private async Task RemoveSelectedSeniorAsync()
    {
        if (SelectedSenior == null)
            return;

        bool confirm = await Shell.Current.DisplayAlertAsync(
            "Odłącz seniora",
            $"Czy na pewno chcesz odłączyć seniora {SelectedSenior.DisplayName}?",
            "Tak, odłącz",
            "Anuluj");

        if (!confirm)
            return;

        string caregiverKey = FirebaseAuthService.CurrentUserKey;
        string caregiverUsername = string.IsNullOrWhiteSpace(LocalDatabaseService.CurrentUsername)
            ? "admin"
            : LocalDatabaseService.CurrentUsername;

        await FirebaseAuthService.RemoveSeniorFromCaregiverAsync(caregiverKey, SelectedSenior.Key);
        await LocalDatabaseService.RemoveSeniorLocalAsync(caregiverUsername, SelectedSenior.Username);
        await LoadSeniorsAsync();
    }

    [RelayCommand]
    public async Task RefreshSelectedSeniorDataAsync()
    {
        if (SelectedSenior == null)
            return;

        // 1. Łączny czas i dystans spacerów seniora
        var cloudWalk = await FirebaseAuthService.GetSeniorWalkSummaryAsync(SelectedSenior.Key);
        var localWalk = await LocalDatabaseService.GetTotalWalkSummaryForUserAsync(SelectedSenior.Username);

        int totalSeconds = cloudWalk != null && cloudWalk.TotalDurationSeconds > 0
            ? cloudWalk.TotalDurationSeconds
            : localWalk.TotalDurationSeconds;

        double totalKm = cloudWalk != null && cloudWalk.TotalDistanceKm > 0
            ? cloudWalk.TotalDistanceKm
            : localWalk.TotalDistanceKm;

        var span = TimeSpan.FromSeconds(totalSeconds);
        int totalHours = (int)span.TotalHours;
        TotalWalkTimeText = $"{totalHours:D2}:{span.Minutes:D2}:{span.Seconds:D2}";
        TotalWalkDistanceText = $"{totalKm.ToString("0.00", CultureInfo.CurrentCulture)} km";

        // 2. Lokalizacja seniora
        var loc = await FirebaseAuthService.GetSeniorLocationAsync(SelectedSenior.Key)
                  ?? LocalDatabaseService.GetLocalLiveLocation(SelectedSenior.Key);

        if (loc != null)
        {
            CurrentSeniorLatitude = loc.Latitude;
            CurrentSeniorLongitude = loc.Longitude;
            HasSeniorLocation = true;

            var localTime = loc.UpdatedAtUtc.ToLocalTime();
            LocationStatusText = $"Ostatni odczyt: {localTime:dd.MM.yyyy HH:mm}";
            CoordinatesText = string.Format(
                CultureInfo.InvariantCulture,
                "{0:F5}, {1:F5}",
                loc.Latitude,
                loc.Longitude);

            SeniorLocationLoaded?.Invoke(this, (loc.Latitude, loc.Longitude, SelectedSenior.DisplayName));
        }
        else
        {
            HasSeniorLocation = false;
            LocationStatusText = "Senior nie udostępnił jeszcze lokalizacji GPS";
            CoordinatesText = "Brak współrzędnych";
        }

        // 3. Kalendarz i historia spacerów seniora z chmury
        _allSeniorWalks = await FirebaseAuthService.GetSeniorWalkHistoryAsync(SelectedSenior.Key);
        RefreshSeniorCalendar();
    }

    // --- Kalendarz i trasy seniora ---

    [RelayCommand]
    private void PreviousMonth()
    {
        CurrentMonth = CurrentMonth.AddMonths(-1);
        RefreshSeniorCalendar();
    }

    [RelayCommand]
    private void NextMonth()
    {
        CurrentMonth = CurrentMonth.AddMonths(1);
        RefreshSeniorCalendar();
    }

    [RelayCommand]
    private void SelectCalendarDay(CaregiverCalendarDayItem? dayItem)
    {
        if (dayItem == null)
            return;

        SelectedDate = dayItem.Date.Date;

        if (dayItem.Date.Year != CurrentMonth.Year || dayItem.Date.Month != CurrentMonth.Month)
        {
            CurrentMonth = new DateTime(dayItem.Date.Year, dayItem.Date.Month, 1);
            RefreshSeniorCalendar();
            return;
        }

        foreach (var item in CalendarDays)
            item.IsSelected = item.Date.Date == SelectedDate;

        UpdateDayWalksList();
    }

    [RelayCommand]
    private async Task ShowSeniorWalkRouteAsync(SeniorWalkDisplayItem? walk)
    {
        if (walk == null || SelectedSenior == null)
            return;

        if (walk.RoutePoints == null || walk.RoutePoints.Count == 0)
        {
            await Shell.Current.DisplayAlertAsync(
                "Brak zapisanej trasy",
                "Dla tego spaceru nie zapisano punktów GPS.",
                "OK");
            return;
        }

        string label = $"{SelectedSenior.DisplayName} • {walk.StartTimeLocal:dd.MM.yyyy} ({walk.TimeRangeText}) • {walk.DistanceKm:F2} km";
        SeniorWalkRouteRequested?.Invoke(walk.RoutePoints, label);
    }

    private void RefreshSeniorCalendar()
    {
        var activeDates = _allSeniorWalks
            .Where(w => w.DistanceKm > 0 || w.DurationSeconds > 0 || (w.RoutePoints != null && w.RoutePoints.Count > 0))
            .Select(w => w.StartTimeUtc.ToLocalTime().Date)
            .ToHashSet();

        RebuildCalendarGrid(activeDates);
        UpdateDayWalksList();
    }

    private void RebuildCalendarGrid(HashSet<DateTime> activeDates)
    {
        string monthLabel = CurrentMonth.ToString("MMMM yyyy", PolishCulture);
        CurrentMonthTitle = char.ToUpper(monthLabel[0]) + monthLabel[1..];

        DateTime firstOfMonth = new(CurrentMonth.Year, CurrentMonth.Month, 1);
        int leadingEmptyDays = ((int)firstOfMonth.DayOfWeek + 6) % 7;
        DateTime gridStart = firstOfMonth.AddDays(-leadingEmptyDays);

        var items = new List<CaregiverCalendarDayItem>(42);
        for (int i = 0; i < 42; i++)
        {
            DateTime d = gridStart.AddDays(i).Date;
            items.Add(new CaregiverCalendarDayItem
            {
                Date = d,
                IsCurrentMonth = d.Month == CurrentMonth.Month && d.Year == CurrentMonth.Year,
                HasWalks = activeDates.Contains(d),
                IsToday = d == DateTime.Today,
                IsSelected = d == SelectedDate.Date
            });
        }

        CalendarDays.Clear();
        foreach (var item in items)
            CalendarDays.Add(item);
    }

    private void UpdateDayWalksList()
    {
        string dayName = SelectedDate.ToString("dddd", PolishCulture);
        dayName = char.ToUpper(dayName[0]) + dayName[1..];
        SelectedDayTitle = $"Spacery: {dayName}, {SelectedDate:dd.MM.yyyy}";

        if (SelectedSenior == null)
        {
            HasNoWalksOnSelectedDay = true;
            SelectedDaySummaryText = "Wybierz przypisanego seniora";
            DayWalks.Clear();
            return;
        }

        var dayItems = _allSeniorWalks
            .Where(w => w.StartTimeUtc.ToLocalTime().Date == SelectedDate.Date)
            .OrderByDescending(w => w.StartTimeUtc)
            .Select(w => new SeniorWalkDisplayItem(
                w.WalkId,
                w.StartTimeUtc.ToLocalTime(),
                w.EndTimeUtc?.ToLocalTime(),
                w.DistanceKm,
                w.DurationSeconds,
                w.RoutePoints ?? new List<WalkRoutePoint>(),
                w.IsCompleted))
            .ToList();

        HasNoWalksOnSelectedDay = dayItems.Count == 0;

        if (dayItems.Count == 0)
        {
            SelectedDaySummaryText = "Brak zarejestrowanych spacerów w tym dniu";
        }
        else
        {
            double totalKm = dayItems.Sum(x => x.DistanceKm);
            int totalSec = dayItems.Sum(x => x.DurationSeconds);
            var ts = TimeSpan.FromSeconds(totalSec);
            string durText = ts.TotalHours >= 1
                ? $"{(int)ts.TotalHours} godz. {ts.Minutes} min"
                : $"{ts.Minutes} min {ts.Seconds} sek";

            SelectedDaySummaryText = $"Liczba spacerów: {dayItems.Count} • Razem: {totalKm:F2} km ({durText})";
        }

        DayWalks.Clear();
        foreach (var item in dayItems)
            DayWalks.Add(item);
    }

    [RelayCommand]
    private async Task OpenExternalMapAsync()
    {
        if (!HasSeniorLocation || SelectedSenior == null)
        {
            await Shell.Current.DisplayAlertAsync("Brak lokalizacji", "Wybrany senior nie ma jeszcze zapisanej pozycji GPS.", "OK");
            return;
        }

        var location = new Location(CurrentSeniorLatitude, CurrentSeniorLongitude);
        var options = new MapLaunchOptions { Name = $"Senior: {SelectedSenior.DisplayName}" };
        await Map.Default.OpenAsync(location, options);
    }

    [RelayCommand]
    private async Task OpenMenuAsync()
    {
        await Shell.Current.GoToAsync(nameof(MenuPage));
    }
}

public record SeniorItemViewModel(string Key, string Username, string DisplayName)
{
    public override string ToString() => DisplayName;
}