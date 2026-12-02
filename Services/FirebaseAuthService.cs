using System.Reflection;
using System.Text.Json;
using Firebase.Auth;
using Firebase.Auth.Providers;
using Firebase.Database;
using Firebase.Database.Query;

namespace AplikacjaMobilna.Services;

public record SeniorCloudInfo(string Key, string Username, string DisplayName);
public record SeniorLiveLocation(double Latitude, double Longitude, DateTime UpdatedAtUtc);
public record SeniorWalkSummary(double TotalDistanceKm, int TotalDurationSeconds, DateTime UpdatedAtUtc);

public static class FirebaseAuthService
{
    private const string UidKey = "FirebaseUid";
    private const string RoleKey = "CurrentUserRole";
    private const string UserKeyStorage = "CurrentUserKey";

    private static FirebaseAuthClient? _authClient;
    private static string? _databaseUrl;

    public static string? CurrentUid
    {
        get => Preferences.Default.Get<string?>(UidKey, null);
        private set
        {
            if (string.IsNullOrWhiteSpace(value))
                Preferences.Default.Remove(UidKey);
            else
                Preferences.Default.Set(UidKey, value);
        }
    }

    public static string CurrentRole
    {
        get => Preferences.Default.Get(RoleKey, "Senior");
        set => Preferences.Default.Set(RoleKey, string.IsNullOrWhiteSpace(value) ? "Senior" : value);
    }

    public static string CurrentUserKey
    {
        get
        {
            var stored = Preferences.Default.Get<string?>(UserKeyStorage, null);
            if (!string.IsNullOrWhiteSpace(stored))
                return stored;

            if (!string.IsNullOrWhiteSpace(CurrentUid))
                return SanitizeKey(CurrentUid!);

            return SanitizeKey(LocalDatabaseService.CurrentUsername);
        }
        set => Preferences.Default.Set(UserKeyStorage, SanitizeKey(value));
    }

    private static string ToFirebaseEmail(string login)
    {
        string trimmed = login.Trim();
        return trimmed.Contains('@') ? trimmed : $"{trimmed.ToLowerInvariant()}@aplikacjaseniora.pl";
    }

    private static FirebaseAuthClient GetAuthClient()
    {
        if (_authClient != null)
            return _authClient;

        var config = LoadFirebaseConfig();
        _databaseUrl = config.DatabaseUrl;

        var authConfig = new FirebaseAuthConfig
        {
            ApiKey = config.ApiKey,
            AuthDomain = config.AuthDomain,
            Providers = new FirebaseAuthProvider[]
            {
                new EmailProvider()
            }
        };

        _authClient = new FirebaseAuthClient(authConfig);
        return _authClient;
    }

    private static FirebaseClient? GetDatabaseClient()
    {
        if (string.IsNullOrWhiteSpace(_databaseUrl))
        {
            try
            {
                var config = LoadFirebaseConfig();
                _databaseUrl = config.DatabaseUrl;
            }
            catch
            {
                return null;
            }
        }

        return string.IsNullOrWhiteSpace(_databaseUrl) ? null : new FirebaseClient(_databaseUrl);
    }

    public static string SanitizeKey(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return "admin";

        return raw.Trim().ToLowerInvariant()
            .Replace(".", "_dot_")
            .Replace("#", "_")
            .Replace("$", "_")
            .Replace("[", "_")
            .Replace("]", "_")
            .Replace("/", "_");
    }

    public static async Task<(bool Success, string ErrorMessage)> RegisterUserAsync(string login, string password, string role)
    {
        try
        {
            string cleanLogin = login.Trim();
            string firebaseEmail = ToFirebaseEmail(cleanLogin);

            var client = GetAuthClient();
            var credentials = await client.CreateUserWithEmailAndPasswordAsync(firebaseEmail, password);
            string uid = credentials.User.Uid;
            string userKey = SanitizeKey(uid);

            CurrentUid = uid;
            CurrentRole = role;
            CurrentUserKey = userKey;
            LocalDatabaseService.CurrentUsername = cleanLogin;

            var db = GetDatabaseClient();
            if (db != null)
            {
                await db.Child("Users").Child(uid).PutAsync(new
                {
                    Email = cleanLogin,
                    Login = cleanLogin,
                    Role = role,
                    UserKey = userKey,
                    CreatedAt = DateTime.UtcNow
                });
            }

            return (true, string.Empty);
        }
        catch (FirebaseAuthException ex)
        {
            return (false, MapFirebaseError(ex.Reason));
        }
        catch (Exception ex)
        {
            return (false, $"Błąd rejestracji: {ex.Message}");
        }
    }

    public static async Task<(bool Success, string Role, string ErrorMessage)> LoginUserAsync(string login, string password)
    {
        try
        {
            string cleanLogin = login.Trim();
            string firebaseEmail = ToFirebaseEmail(cleanLogin);

            var client = GetAuthClient();
            var credentials = await client.SignInWithEmailAndPasswordAsync(firebaseEmail, password);
            string uid = credentials.User.Uid;
            string userKey = SanitizeKey(uid);

            CurrentUid = uid;
            CurrentUserKey = userKey;
            LocalDatabaseService.CurrentUsername = cleanLogin;

            string role = "Senior";
            var db = GetDatabaseClient();
            if (db != null)
            {
                var userProfile = await db.Child("Users").Child(uid).OnceSingleAsync<UserCloudProfile>();
                if (userProfile != null && !string.IsNullOrWhiteSpace(userProfile.Role))
                {
                    role = userProfile.Role;
                }
            }

            CurrentRole = role;
            return (true, role, string.Empty);
        }
        catch (FirebaseAuthException ex)
        {
            return (false, "Senior", MapFirebaseError(ex.Reason));
        }
        catch (Exception ex)
        {
            return (false, "Senior", $"Błąd logowania: {ex.Message}");
        }
    }

    public static async Task<List<SeniorCloudInfo>> GetAllSeniorsAsync()
    {
        var result = new List<SeniorCloudInfo>();
        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return result;

            var users = await db.Child("Users").OnceAsync<UserCloudProfile>();
            foreach (var u in users)
            {
                if (u.Object == null)
                    continue;

                if (string.Equals(u.Object.Role, "Senior", StringComparison.OrdinalIgnoreCase))
                {
                    string key = !string.IsNullOrWhiteSpace(u.Object.UserKey)
                        ? u.Object.UserKey
                        : SanitizeKey(u.Key);
                    string username = !string.IsNullOrWhiteSpace(u.Object.Login)
                        ? u.Object.Login
                        : (!string.IsNullOrWhiteSpace(u.Object.Email) ? u.Object.Email : u.Key);
                    result.Add(new SeniorCloudInfo(key, username, username));
                }
            }
        }
        catch
        {
            // Tryb offline - fallback obsługuje LocalDatabaseService
        }

        return result;
    }

    public static async Task<bool> AssignSeniorToCaregiverAsync(string caregiverKey, string seniorKey, string seniorLogin)
    {
        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return false;

            string safeCaregiver = SanitizeKey(caregiverKey);
            string safeSenior = SanitizeKey(seniorKey);

            await db.Child("CareLinks").Child(safeCaregiver).Child(safeSenior).PutAsync(new
            {
                SeniorKey = safeSenior,
                SeniorLogin = seniorLogin,
                SeniorEmail = seniorLogin,
                AssignedAt = DateTime.UtcNow
            });

            await db.Child("SeniorCaregivers").Child(safeSenior).Child(safeCaregiver).PutAsync(new
            {
                CaregiverKey = safeCaregiver,
                AssignedAt = DateTime.UtcNow
            });

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> RemoveSeniorFromCaregiverAsync(string caregiverKey, string seniorKey)
    {
        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return false;

            string safeCaregiver = SanitizeKey(caregiverKey);
            string safeSenior = SanitizeKey(seniorKey);

            await db.Child("CareLinks").Child(safeCaregiver).Child(safeSenior).DeleteAsync();
            await db.Child("SeniorCaregivers").Child(safeSenior).Child(safeCaregiver).DeleteAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<List<SeniorCloudInfo>> GetAssignedSeniorsAsync(string caregiverKey)
    {
        var result = new List<SeniorCloudInfo>();
        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return result;

            string safeCaregiver = SanitizeKey(caregiverKey);
            var links = await db.Child("CareLinks").Child(safeCaregiver).OnceAsync<CareLinkDto>();
            foreach (var item in links)
            {
                if (item.Object == null)
                    continue;

                string key = !string.IsNullOrWhiteSpace(item.Object.SeniorKey) ? item.Object.SeniorKey : item.Key;
                string login = !string.IsNullOrWhiteSpace(item.Object.SeniorLogin)
                    ? item.Object.SeniorLogin
                    : (!string.IsNullOrWhiteSpace(item.Object.SeniorEmail) ? item.Object.SeniorEmail : key);
                result.Add(new SeniorCloudInfo(key, login, login));
            }
        }
        catch
        {
            // Fallback lokalny w CaregiverPageViewModel
        }

        return result;
    }

    public static async Task PublishSeniorLocationAsync(double latitude, double longitude)
    {
        try
        {
            if (!string.Equals(CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase))
                return;

            var db = GetDatabaseClient();
            if (db == null)
                return;

            await db.Child("LiveLocations").Child(CurrentUserKey).PutAsync(new
            {
                Latitude = latitude,
                Longitude = longitude,
                Username = LocalDatabaseService.CurrentUsername,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }
        catch
        {
            // Nie przerywamy pracy GPS przy braku sieci
        }
    }

    public static async Task<SeniorLiveLocation?> GetSeniorLocationAsync(string seniorKey)
    {
        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return null;

            string safeSenior = SanitizeKey(seniorKey);
            var loc = await db.Child("LiveLocations").Child(safeSenior).OnceSingleAsync<LiveLocationDto>();
            if (loc == null || (Math.Abs(loc.Latitude) < 0.00001 && Math.Abs(loc.Longitude) < 0.00001))
                return null;

            return new SeniorLiveLocation(loc.Latitude, loc.Longitude, loc.UpdatedAtUtc);
        }
        catch
        {
            return null;
        }
    }

    public static async Task PublishSeniorWalkSummaryAsync(double totalDistanceKm, int totalDurationSeconds)
    {
        try
        {
            if (!string.Equals(CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase))
                return;

            var db = GetDatabaseClient();
            if (db == null)
                return;

            await db.Child("WalkSummaries").Child(CurrentUserKey).PutAsync(new
            {
                TotalDistanceKm = totalDistanceKm,
                TotalDurationSeconds = totalDurationSeconds,
                Username = LocalDatabaseService.CurrentUsername,
                UpdatedAtUtc = DateTime.UtcNow
            });
        }
        catch
        {
            // Ignorujemy błąd chmury w trybie offline
        }
    }

    public static async Task<SeniorWalkSummary?> GetSeniorWalkSummaryAsync(string seniorKey)
    {
        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return null;

            string safeSenior = SanitizeKey(seniorKey);
            var summary = await db.Child("WalkSummaries").Child(safeSenior).OnceSingleAsync<WalkSummaryDto>();
            if (summary == null)
                return null;

            return new SeniorWalkSummary(summary.TotalDistanceKm, summary.TotalDurationSeconds, summary.UpdatedAtUtc);
        }
        catch
        {
            return null;
        }
    }

    public static void Logout()
    {
        try
        {
            _authClient?.SignOut();
        }
        catch { }

        CurrentUid = null;
        CurrentRole = "Senior";
        Preferences.Default.Remove(UserKeyStorage);
        LocalDatabaseService.CurrentUsername = string.Empty;
    }

    private static (string ApiKey, string AuthDomain, string DatabaseUrl) LoadFirebaseConfig()
    {
        var assembly = Assembly.GetExecutingAssembly();
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith("google-services.json", StringComparison.OrdinalIgnoreCase))
            ?? throw new InvalidOperationException("Nie znaleziono pliku google-services.json w zasobach aplikacji.");

        using var stream = assembly.GetManifestResourceStream(resourceName)!;
        using var doc = JsonDocument.Parse(stream);
        var root = doc.RootElement;

        var projectInfo = root.GetProperty("project_info");
        string projectId = projectInfo.GetProperty("project_id").GetString() ?? string.Empty;
        string databaseUrl = projectInfo.TryGetProperty("firebase_url", out var urlProp)
            ? urlProp.GetString() ?? $"https://{projectId}-default-rtdb.firebaseio.com"
            : $"https://{projectId}-default-rtdb.firebaseio.com";

        var client = root.GetProperty("client")[0];
        string apiKey = client.GetProperty("api_key")[0].GetProperty("current_key").GetString() ?? string.Empty;
        string authDomain = $"{projectId}.firebaseapp.com";

        return (apiKey, authDomain, databaseUrl);
    }

    private static string MapFirebaseError(AuthErrorReason reason) => reason switch
    {
        AuthErrorReason.InvalidEmailAddress => "Nieprawidłowy format loginu.",
        AuthErrorReason.WrongPassword => "Nieprawidłowe hasło.",
        AuthErrorReason.UserNotFound => "Nie znaleziono konta o podanym loginie.",
        AuthErrorReason.EmailExists => "Konto o tym loginie już istnieje.",
        AuthErrorReason.WeakPassword => "Hasło jest za słabe (min. 6 znaków).",
        AuthErrorReason.TooManyAttemptsTryLater => "Zbyt wiele prób. Spróbuj ponownie później.",
        _ => $"Błąd logowania ({reason})."
    };

    private sealed class UserCloudProfile
    {
        public string? Email { get; set; }
        public string? Login { get; set; }
        public string? Role { get; set; }
        public string? UserKey { get; set; }
    }

    private sealed class CareLinkDto
    {
        public string? SeniorKey { get; set; }
        public string? SeniorLogin { get; set; }
        public string? SeniorEmail { get; set; }
    }

    private sealed class LiveLocationDto
    {
        public double Latitude { get; set; }
        public double Longitude { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }

    private sealed class WalkSummaryDto
    {
        public double TotalDistanceKm { get; set; }
        public int TotalDurationSeconds { get; set; }
        public DateTime UpdatedAtUtc { get; set; }
    }
}