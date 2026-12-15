using Android.App;
using Android.Content.PM;
using AplikacjaMobilna.Services;

namespace AplikacjaMobilna
{
    [Activity(Theme = "@style/Maui.SplashTheme", MainLauncher = true, LaunchMode = LaunchMode.SingleTop, ConfigurationChanges = ConfigChanges.ScreenSize | ConfigChanges.Orientation | ConfigChanges.UiMode | ConfigChanges.ScreenLayout | ConfigChanges.SmallestScreenSize | ConfigChanges.Density)]
    public class MainActivity : MauiAppCompatActivity
    {
        protected override void OnResume()
        {
            base.OnResume();
            ThemeService.StartAmbientLightMonitoring();
        }

        protected override void OnPause()
        {
            ThemeService.StopAmbientLightMonitoring();
            base.OnPause();
        }
    }
}