using AplikacjaMobilna.Services;

namespace AplikacjaMobilna.Pages;

public partial class LoginPage : ContentPage
{
    public LoginPage()
    {
        InitializeComponent();
    }

    private async void OnLoginClicked(object? sender, EventArgs e)
    {
        string email = UsernameEntry.Text?.Trim() ?? string.Empty;
        string password = PasswordEntry.Text ?? string.Empty;

        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(password))
        {
            await DisplayAlert("Uwaga", "Wpisz adres e-mail (lub login) oraz hasło.", "OK");
            return;
        }

        // Konto awaryjne offline
        if (email == "admin" && password == "admin")
        {
            LocalDatabaseService.CurrentUsername = "admin";
            FirebaseAuthService.CurrentRole = "Senior";
            FirebaseAuthService.CurrentUserKey = "admin";
            await LocalDatabaseService.EnsureLocalUserProfileAsync("admin", "Senior");
            await Shell.Current.GoToAsync($"///{nameof(MainPage)}");
            return;
        }

        LoginButton.IsEnabled = false;
        try
        {
            var result = await FirebaseAuthService.LoginUserAsync(email, password);
            if (!result.Success)
            {
                await DisplayAlert("Błąd logowania", result.ErrorMessage, "OK");
                return;
            }

            await LocalDatabaseService.EnsureLocalUserProfileAsync(email, result.Role);

            if (string.Equals(result.Role, "Opiekun", StringComparison.OrdinalIgnoreCase))
            {
                await Shell.Current.GoToAsync($"///{nameof(CaregiverPage)}");
            }
            else
            {
                await Shell.Current.GoToAsync($"///{nameof(MainPage)}");
            }
        }
        finally
        {
            LoginButton.IsEnabled = true;
        }
    }

    private async void OnGoToRegisterClicked(object? sender, EventArgs e)
    {
        await Shell.Current.GoToAsync(nameof(RegisterPage));
    }
}