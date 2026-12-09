using System.Collections.ObjectModel;
using System.Globalization;
using AplikacjaMobilna.Models;
using AplikacjaMobilna.Pages;
using AplikacjaMobilna.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AplikacjaMobilna.PageModels;

public partial class CaregiverPageViewModel : ObservableObject
{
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

    public bool CanShowFallNotifications { get; set; }

    public double CurrentSeniorLatitude { get; private set; }
    public double CurrentSeniorLongitude { get; private set; }

    public event EventHandler<(double Lat, double Lon, string Label)>? SeniorLocationLoaded;

    public CaregiverPageViewModel()
    {
        CaregiverName = string.IsNullOrWhiteSpace(LocalDatabaseService.CurrentUsername)
            ? "Opiekun"
            : LocalDatabaseService.CurrentUsername;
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
                TotalWalkTimeText = "00:00:00";
                TotalWalkDistanceText = "0.00 km";
                LocationStatusText = "Brak przypisanych seniorów. Dodaj seniora poniżej.";
                CoordinatesText = "Brak danych";
                HasSeniorLocation = false;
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
            await Shell.Current.DisplayAlert("Uwaga", "Wpisz e-mail lub login seniora do przypisania.", "OK");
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
                await Shell.Current.DisplayAlert(
                    "Nie znaleziono seniora",
                    "Sprawdź login lub e-mail seniora, połączenie internetowe i konfigurację Firebase.",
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
                await Shell.Current.DisplayAlert(
                    "Nie wysłano prośby",
                    "Nie udało się wysłać prośby. Senior może być już powiązany z tym kontem albo wystąpił problem z połączeniem.",
                    "OK");
                return;
            }

            NewSeniorInput = string.Empty;
            await Shell.Current.DisplayAlert(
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

        bool confirm = await Shell.Current.DisplayAlert(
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
    }

    [RelayCommand]
    private async Task OpenExternalMapAsync()
    {
        if (!HasSeniorLocation || SelectedSenior == null)
        {
            await Shell.Current.DisplayAlert("Brak lokalizacji", "Wybrany senior nie ma jeszcze zapisanej pozycji GPS.", "OK");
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