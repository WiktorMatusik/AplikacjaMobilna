using AplikacjaMobilna.Pages;
using AplikacjaMobilna.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace AplikacjaMobilna.PageModels;

public partial class MainPageViewModel : ObservableObject, IDisposable
{
    [ObservableProperty]
    private int _batteryLevel;

    [ObservableProperty]
    private string _currentTime = string.Empty;

    [ObservableProperty]
    private string _walkDistance = WalkTrackingService.FormattedDistance;

    [ObservableProperty]
    private bool _isCaregiverConnected = true;

    [ObservableProperty]
    private bool _hasPendingLinkRequest;

    [ObservableProperty]
    private bool _hasLinkRequestError;

    [ObservableProperty]
    private string _pendingLinkRequestText = string.Empty;

    private readonly IDispatcherTimer? _timer;
    private readonly IDispatcherTimer? _linkRequestTimer;
    private CaregiverLinkRequest? _pendingLinkRequest;
    private bool _isRefreshingLinkRequests;
    private bool _isSendingSos;

    public MainPageViewModel()
    {
        UpdateBatteryLevel();
        UpdateCurrentTime();

        WalkTrackingService.DistanceChanged += OnWalkDistanceChanged;

        try
        {
            Battery.Default.BatteryInfoChanged += OnBatteryInfoChanged;
        }
        catch { }

        _timer = Application.Current?.Dispatcher.CreateTimer();
        if (_timer != null)
        {
            _timer.Interval = TimeSpan.FromSeconds(1);
            _timer.Tick += (s, e) =>
            {
                UpdateCurrentTime();
                if (DateTime.Now.Second % 10 == 0) UpdateBatteryLevel();
            };
            _timer.Start();
        }

        if (string.Equals(FirebaseAuthService.CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase))
        {
            _ = RefreshPendingLinkRequestsAsync();
            _linkRequestTimer = Application.Current?.Dispatcher.CreateTimer();
            if (_linkRequestTimer != null)
            {
                _linkRequestTimer.Interval = TimeSpan.FromSeconds(30);
                _linkRequestTimer.Tick += async (_, _) => await RefreshPendingLinkRequestsAsync();
                _linkRequestTimer.Start();
            }
        }
    }

    private void OnWalkDistanceChanged(double newDistanceKm)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            WalkDistance = $"{newDistanceKm:F2} km";
        });
    }

    private void OnBatteryInfoChanged(object? sender, BatteryInfoChangedEventArgs e)
    {
        MainThread.BeginInvokeOnMainThread(() =>
        {
            if (e.ChargeLevel >= 0)
                BatteryLevel = (int)Math.Round(e.ChargeLevel * 100);
        });
    }

    private void UpdateCurrentTime()
    {
        CurrentTime = DateTime.Now.ToString("HH:mm:ss");
    }

    private void UpdateBatteryLevel()
    {
        try
        {
            double level = Battery.Default.ChargeLevel;
            BatteryLevel = level >= 0 ? (int)Math.Round(level * 100) : 100;
        }
        catch
        {
            BatteryLevel = 100;
        }
    }

    [RelayCommand]
    private async Task TriggerSosAsync()
    {
        if (_isSendingSos)
            return;

        bool confirm = await Shell.Current.DisplayAlertAsync(
            "Wezwanie SOS",
            "Czy na pewno chcesz wysłać pilne wezwanie SOS do opiekuna?",
            "Wyślij SOS",
            "Anuluj");

        if (!confirm)
            return;

        _isSendingSos = true;
        try
        {
            bool sent = await FirebaseAuthService.PublishSosAlertAsync();
            if (sent)
            {
                await Shell.Current.DisplayAlertAsync(
                    "Wezwanie SOS wysłane",
                    "Sygnał SOS został zapisany. Opiekun zobaczy go, gdy jego aplikacja będzie połączona i otwarta.",
                    "OK");
            }
            else
            {
                await Shell.Current.DisplayAlertAsync(
                    "Nie udało się wysłać SOS",
                    "Nie można połączyć się z Firebase lub konto nie jest zalogowane jako Senior. Skontaktuj się bezpośrednio z opiekunem, jeśli potrzebujesz pomocy.",
                    "OK");
            }
        }
        finally
        {
            _isSendingSos = false;
        }
    }

    private async Task RefreshPendingLinkRequestsAsync()
    {
        if (_isRefreshingLinkRequests)
            return;

        _isRefreshingLinkRequests = true;
        try
        {
            var result = await FirebaseAuthService.GetPendingCaregiverLinkRequestsAsync();
            HasLinkRequestError = !result.Success;
            if (!result.Success)
            {
                HasPendingLinkRequest = false;
                PendingLinkRequestText = string.Empty;
                _pendingLinkRequest = null;
                return;
            }

            _pendingLinkRequest = result.Requests.FirstOrDefault();
            HasPendingLinkRequest = _pendingLinkRequest != null;
            PendingLinkRequestText = _pendingLinkRequest == null
                ? string.Empty
                : result.Requests.Count == 1
                    ? $"{_pendingLinkRequest.CaregiverUsername} prosi o dostęp do Twojej lokalizacji i statystyk spacerów."
                    : $"{_pendingLinkRequest.CaregiverUsername} i inni opiekunowie proszą o powiązanie ({result.Requests.Count} oczekujących).";
        }
        finally
        {
            _isRefreshingLinkRequests = false;
        }
    }

    [RelayCommand]
    private async Task AcceptPendingLinkRequestAsync()
    {
        if (_pendingLinkRequest == null)
            return;

        bool accepted = await FirebaseAuthService.AcceptCaregiverLinkRequestAsync(_pendingLinkRequest.CaregiverKey);
        if (!accepted)
        {
            await Shell.Current.DisplayAlert("Błąd", "Nie udało się zaakceptować prośby. Sprawdź połączenie i spróbuj ponownie.", "OK");
            return;
        }

        await Shell.Current.DisplayAlert("Powiązanie zaakceptowane", "Opiekun może teraz zobaczyć udostępniane dane.", "OK");
        await RefreshPendingLinkRequestsAsync();
    }

    [RelayCommand]
    private async Task RejectPendingLinkRequestAsync()
    {
        if (_pendingLinkRequest == null)
            return;

        bool rejected = await FirebaseAuthService.RejectCaregiverLinkRequestAsync(_pendingLinkRequest.CaregiverKey);
        if (!rejected)
        {
            await Shell.Current.DisplayAlert("Błąd", "Nie udało się odrzucić prośby. Sprawdź połączenie i spróbuj ponownie.", "OK");
            return;
        }

        await Shell.Current.DisplayAlert("Prośba odrzucona", "Powiązanie nie zostało utworzone.", "OK");
        await RefreshPendingLinkRequestsAsync();
    }

    [RelayCommand]
    private async Task OpenCompassAsync()
    {
        await Shell.Current.GoToAsync(nameof(CompassPage));
    }

    [RelayCommand]
    private async Task OpenWalkAsync()
    {
        await Shell.Current.GoToAsync(nameof(WalkPage));
    }

    [RelayCommand]
    private async Task CallCaregiverAsync()
    {
        await Shell.Current.DisplayAlertAsync("Telefon", "Łączenie z opiekunem...", "OK");
    }

    [RelayCommand]
    private async Task OpenMenuAsync()
    {
        await Shell.Current.GoToAsync(nameof(MenuPage));
    }

    public void Dispose()
    {
        _timer?.Stop();
        _linkRequestTimer?.Stop();
        WalkTrackingService.DistanceChanged -= OnWalkDistanceChanged;
        try
        {
            Battery.Default.BatteryInfoChanged -= OnBatteryInfoChanged;
        }
        catch { }
    }
}