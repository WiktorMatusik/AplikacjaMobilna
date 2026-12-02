using AplikacjaMobilna.Services;

namespace AplikacjaMobilna.Pages;

public partial class LoadingPage : ContentPage
{
    public LoadingPage()
    {
        InitializeComponent();
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();

        await Task.Delay(1500);

        if (!string.IsNullOrEmpty(LocalDatabaseService.CurrentUsername))
        {
            string target = string.Equals(FirebaseAuthService.CurrentRole, "Opiekun", StringComparison.OrdinalIgnoreCase)
                ? $"///{nameof(CaregiverPage)}"
                : $"///{nameof(MainPage)}";

            await Shell.Current.GoToAsync(target);
        }
        else
        {
            await Shell.Current.GoToAsync($"///{nameof(LoginPage)}");
        }
    }
}