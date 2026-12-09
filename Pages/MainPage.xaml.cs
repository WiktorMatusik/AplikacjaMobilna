using AplikacjaMobilna.PageModels;
using AplikacjaMobilna.Services;

namespace AplikacjaMobilna.Pages
{
    public partial class MainPage : ContentPage
    {
        public MainPage()
        {
            InitializeComponent();
            BindingContext = new MainPageViewModel();
        }

        protected override async void OnAppearing()
        {
            base.OnAppearing();
#if ANDROID
            if (!string.Equals(FirebaseAuthService.CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(FirebaseAuthService.CurrentUid))
                return;

            var permission = await Permissions.CheckStatusAsync<Permissions.PostNotifications>();
            if (permission != PermissionStatus.Granted)
                permission = await Permissions.RequestAsync<Permissions.PostNotifications>();

            if (permission != PermissionStatus.Granted)
            {
                await DisplayAlertAsync(
                    "Wymagane powiadomienia",
                    "Aby wykrywanie upadków działało w tle i pokazywało alarm, zezwól aplikacji na powiadomienia.",
                    "OK");
                return;
            }

            if (Android.OS.Build.VERSION.SdkInt >= Android.OS.BuildVersionCodes.Q)
            {
                var activityPermission = await Permissions.CheckStatusAsync<Platforms.Android.ActivityRecognitionPermission>();
                if (activityPermission != PermissionStatus.Granted)
                    activityPermission = await Permissions.RequestAsync<Platforms.Android.ActivityRecognitionPermission>();

                if (activityPermission != PermissionStatus.Granted)
                {
                    await DisplayAlertAsync(
                        "Wymagane uprawnienie",
                        "Android wymaga uprawnienia rozpoznawania aktywności, aby utrzymać czujnik w działającej usłudze zdrowotnej.",
                        "OK");
                    return;
                }
            }

            if (!Preferences.Default.Get("FallMonitoringEnabled", false))
            {
                bool enableMonitoring = await DisplayAlertAsync(
                    "Wykrywanie upadków",
                    "Akcelerometr będzie działać w tle, również po zamknięciu ekranu. Usługa wyświetli stałe powiadomienie i zużywa dodatkową baterię. Wykrywanie może się pomylić i nie zastępuje wezwania pomocy.",
                    "Włącz",
                    "Nie teraz");
                if (!enableMonitoring)
                    return;
            }

            Platforms.Android.FallMonitoringForegroundService.StartMonitoring();
#endif
        }
    }
}
