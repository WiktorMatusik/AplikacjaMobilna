using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using AplikacjaMobilna.Models;
using Firebase.Auth;
using Firebase.Auth.Providers;
using Firebase.Auth.Repository;
using Firebase.Database;
using Firebase.Database.Query;

namespace AplikacjaMobilna.Services;

public record SeniorCloudInfo(string Key, string Username, string DisplayName);
public record CaregiverLinkRequest(string CaregiverKey, string CaregiverUsername, DateTime RequestedAtUtc);
public record SeniorLiveLocation(double Latitude, double Longitude, DateTime UpdatedAtUtc);
public record SeniorWalkSummary(double TotalDistanceKm, int TotalDurationSeconds, DateTime UpdatedAtUtc);
public record SeniorFallAlert(string Username, DateTime CreatedAtUtc, string AlertType = "FALL");

public record SeniorWalkCloudEntry(
    string WalkId,
    DateTime StartTimeUtc,
    DateTime? EndTimeUtc,
    double DistanceKm,
    int DurationSeconds,
    List<WalkRoutePoint> RoutePoints,
    bool IsCompleted);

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

    private static string ToFirebaseAuthIdentifier(string login)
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
            UserRepository = new FileUserRepository("CareLink"),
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

        return string.IsNullOrWhiteSpace(_databaseUrl)
            ? null
            : new FirebaseClient(_databaseUrl, new FirebaseOptions
            {
                AuthTokenAsyncFactory = async () =>
                {
                    var user = GetAuthClient().User
                        ?? throw new InvalidOperationException("Zaloguj się ponownie, aby uzyskać dostęp do Firebase.");
                    return await user.GetIdTokenAsync();
                }
            });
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
            string authIdentifier = ToFirebaseAuthIdentifier(cleanLogin);

            var client = GetAuthClient();
            var credentials = await client.CreateUserWithEmailAndPasswordAsync(authIdentifier, password);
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
                    Login = cleanLogin,
                    Role = role,
                    UserKey = userKey,
                    CreatedAt = DateTime.UtcNow
                });

                if (string.Equals(role, "Senior", StringComparison.OrdinalIgnoreCase))
                    await WriteSeniorLoginIndexAsync(db, uid, userKey, cleanLogin);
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
            string authIdentifier = ToFirebaseAuthIdentifier(cleanLogin);

            var client = GetAuthClient();
            var credentials = await client.SignInWithEmailAndPasswordAsync(authIdentifier, password);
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
                    if (string.Equals(role, "Senior", StringComparison.OrdinalIgnoreCase))
                        await WriteSeniorLoginIndexAsync(db, uid, userKey, userProfile.Login ?? cleanLogin);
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

    public static async Task<(bool Success, SeniorCloudInfo? Senior)> FindSeniorByLoginAsync(string login)
    {
        try
        {
            if (!string.Equals(CurrentRole, "Opiekun", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(CurrentUid))
                return (false, null);

            var db = GetDatabaseClient();
            if (db == null)
                return (false, null);

            string requestedLogin = login.Trim();
            var index = await db.Child("SeniorLoginIndex")
                .Child(GetSeniorLoginIndexKey(requestedLogin))
                .OnceSingleAsync<SeniorLoginIndexDto>();
            if (index == null || string.IsNullOrWhiteSpace(index.UserKey) ||
                string.IsNullOrWhiteSpace(index.Login) ||
                !string.Equals(index.Login, requestedLogin, StringComparison.OrdinalIgnoreCase))
                return (false, null);

            return (true, new SeniorCloudInfo(index.UserKey, index.Login, index.Login));
        }
        catch
        {
            return (false, null);
        }
    }

    public static async Task<bool> RequestCaregiverLinkAsync(string caregiverKey, string seniorKey, string caregiverUsername)
    {
        try
        {
            if (!string.Equals(CurrentRole, "Opiekun", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(CurrentUid))
                return false;

            string safeCaregiver = SanitizeKey(caregiverKey);
            if (safeCaregiver != CurrentUserKey)
                return false;

            var db = GetDatabaseClient();
            if (db == null)
                return false;

            string safeSenior = SanitizeKey(seniorKey);
            if (safeCaregiver == safeSenior)
                return false;

            var existingLink = await db.Child("CareLinks").Child(safeCaregiver).Child(safeSenior)
                .OnceSingleAsync<CareLinkDto>();
            if (existingLink != null)
                return false;

            await db.Child("CareLinkRequests").Child(safeSenior).Child(safeCaregiver).PutAsync(new
            {
                CaregiverKey = safeCaregiver,
                CaregiverUsername = caregiverUsername,
                RequestedAtUtc = DateTime.UtcNow
            });

            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<(bool Success, List<CaregiverLinkRequest> Requests)> GetPendingCaregiverLinkRequestsAsync()
    {
        var result = new List<CaregiverLinkRequest>();
        try
        {
            if (!string.Equals(CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase))
                return (true, result);

            if (string.IsNullOrWhiteSpace(CurrentUid))
                return (false, result);

            var db = GetDatabaseClient();
            if (db == null)
                return (false, result);

            var requests = await db.Child("CareLinkRequests").Child(CurrentUserKey)
                .OnceAsync<CaregiverLinkRequestDto>();

            foreach (var request in requests)
            {
                if (request.Object == null)
                    continue;

                string caregiverKey = string.IsNullOrWhiteSpace(request.Object.CaregiverKey)
                    ? request.Key
                    : request.Object.CaregiverKey;
                result.Add(new CaregiverLinkRequest(
                    caregiverKey,
                    request.Object.CaregiverUsername ?? caregiverKey,
                    request.Object.RequestedAtUtc));
            }

            return (true, result);
        }
        catch
        {
            return (false, result);
        }
    }

    public static async Task<bool> AcceptCaregiverLinkRequestAsync(string caregiverKey)
    {
        try
        {
            if (!string.Equals(CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(CurrentUid))
                return false;

            var db = GetDatabaseClient();
            if (db == null)
                return false;

            string safeCaregiver = SanitizeKey(caregiverKey);
            string safeSenior = CurrentUserKey;
            var request = await db.Child("CareLinkRequests").Child(safeSenior).Child(safeCaregiver)
                .OnceSingleAsync<CaregiverLinkRequestDto>();
            if (request == null)
                return false;

            await db.Child("CareLinks").Child(safeCaregiver).Child(safeSenior).PutAsync(new
            {
                SeniorKey = safeSenior,
                SeniorLogin = LocalDatabaseService.CurrentUsername,
                AssignedAt = DateTime.UtcNow
            });

            await db.Child("CareLinkRequests").Child(safeSenior).Child(safeCaregiver).DeleteAsync();
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<bool> RejectCaregiverLinkRequestAsync(string caregiverKey)
    {
        try
        {
            if (!string.Equals(CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(CurrentUid))
                return false;

            var db = GetDatabaseClient();
            if (db == null)
                return false;

            await db.Child("CareLinkRequests").Child(CurrentUserKey).Child(SanitizeKey(caregiverKey)).DeleteAsync();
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
                    : key;
                result.Add(new SeniorCloudInfo(key, login, login));
            }
        }
        catch
        {
            // Fallback lokalny w CaregiverPageViewModel
        }

        return result;
    }

    public static Task<bool> PublishFallAlertAsync() => PublishAlertInternalAsync("FALL");

    public static Task<bool> PublishSosAlertAsync() => PublishAlertInternalAsync("SOS");

    private static async Task<bool> PublishAlertInternalAsync(string alertType)
    {
        if (!string.Equals(CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(CurrentUid))
            return false;

        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return false;

            await db.Child("FallAlerts").Child(CurrentUserKey).Child(Guid.NewGuid().ToString("N")).PutAsync(new
            {
                CreatedAtUtc = DateTime.UtcNow,
                Username = LocalDatabaseService.CurrentUsername,
                AlertType = alertType
            });
            return true;
        }
        catch
        {
            return false;
        }
    }

    public static async Task<(bool Success, HashSet<string> AlertIds)> GetExistingFallAlertIdsAsync(string seniorKey)
    {
        try
        {
            var db = GetDatabaseClient();
            if (db == null || string.IsNullOrWhiteSpace(CurrentUid))
                return (false, new HashSet<string>(StringComparer.Ordinal));

            var alerts = await db.Child("FallAlerts").Child(SanitizeKey(seniorKey))
                .OnceAsync<FallAlertDto>();
            return (true, alerts.Select(alert => alert.Key).ToHashSet(StringComparer.Ordinal));
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"Loading existing fall alerts failed: {ex}");
            return (false, new HashSet<string>(StringComparer.Ordinal));
        }
    }

    public static IDisposable SubscribeToFallAlerts(
        string seniorKey,
        Action<string, SeniorFallAlert> onAlert,
        Action<Exception> onError)
    {
        if (!string.Equals(CurrentRole, "Opiekun", StringComparison.OrdinalIgnoreCase) ||
            string.IsNullOrWhiteSpace(CurrentUid))
            throw new InvalidOperationException("Zaloguj się jako opiekun, aby nasłuchiwać alertów.");

        var db = GetDatabaseClient()
            ?? throw new InvalidOperationException("Nie można połączyć się z Realtime Database.");
        var query = db.Child("FallAlerts").Child(SanitizeKey(seniorKey));
        return query.AsObservable<FallAlertDto>().Subscribe(
            change =>
            {
                if (change.EventType == Firebase.Database.Streaming.FirebaseEventType.Delete ||
                    change.Object == null)
                    return;

                onAlert(change.Key, new SeniorFallAlert(
                    change.Object.Username ?? "Senior",
                    change.Object.CreatedAtUtc,
                    change.Object.AlertType ?? "FALL"));
            },
            onError);
    }

    private static string GetSeniorLoginIndexKey(string login)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(login.Trim().ToLowerInvariant()));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    private static async Task WriteSeniorLoginIndexAsync(FirebaseClient db, string uid, string userKey, string login)
    {
        await db.Child("SeniorLoginIndex").Child(GetSeniorLoginIndexKey(login)).PutAsync(new
        {
            Uid = uid,
            UserKey = userKey,
            Login = login
        });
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

    public static async Task PublishSeniorWalkRecordAsync(
        string walkSessionId,
        DateTime startTimeLocal,
        DateTime? endTimeLocal,
        double distanceKm,
        int durationSeconds,
        List<WalkRoutePoint> routePoints,
        bool isCompleted)
    {
        try
        {
            if (!string.Equals(CurrentRole, "Senior", StringComparison.OrdinalIgnoreCase) ||
                string.IsNullOrWhiteSpace(CurrentUid) ||
                string.IsNullOrWhiteSpace(walkSessionId))
                return;

            var db = GetDatabaseClient();
            if (db == null)
                return;

            await db.Child("WalkHistory")
                .Child(CurrentUserKey)
                .Child(SanitizeKey(walkSessionId))
                .PutAsync(new WalkHistoryDto
                {
                    StartTimeUtc = startTimeLocal.ToUniversalTime(),
                    EndTimeUtc = endTimeLocal?.ToUniversalTime(),
                    DistanceKm = distanceKm,
                    DurationSeconds = durationSeconds,
                    RoutePoints = routePoints ?? new List<WalkRoutePoint>(),
                    IsCompleted = isCompleted
                });
        }
        catch
        {
            // Ignorujemy błąd chmury w trybie offline
        }
    }

    public static async Task<List<SeniorWalkCloudEntry>> GetSeniorWalkHistoryAsync(string seniorKey)
    {
        var result = new List<SeniorWalkCloudEntry>();
        try
        {
            var db = GetDatabaseClient();
            if (db == null)
                return result;

            string safeSenior = SanitizeKey(seniorKey);
            var items = await db.Child("WalkHistory").Child(safeSenior).OnceAsync<WalkHistoryDto>();
            foreach (var item in items)
            {
                if (item.Object == null)
                    continue;

                result.Add(new SeniorWalkCloudEntry(
                    item.Key,
                    item.Object.StartTimeUtc,
                    item.Object.EndTimeUtc,
                    item.Object.DistanceKm,
                    item.Object.DurationSeconds,
                    item.Object.RoutePoints ?? new List<WalkRoutePoint>(),
                    item.Object.IsCompleted));
            }
        }
        catch
        {
            // Zwracamy pustą listę przy braku sieci lub uprawnień
        }

        return result;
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

    internal static (string ApiKey, string AuthDomain, string DatabaseUrl, string ProjectId) LoadFirebaseConfig()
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

        return (apiKey, authDomain, databaseUrl, projectId);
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
        public string? Login { get; set; }
        public string? Role { get; set; }
        public string? UserKey { get; set; }
    }

    private sealed class SeniorLoginIndexDto
    {
        public string? UserKey { get; set; }
        public string? Login { get; set; }
    }

    private sealed class CareLinkDto
    {
        public string? SeniorKey { get; set; }
        public string? SeniorLogin { get; set; }
    }

    private sealed class CaregiverLinkRequestDto
    {
        public string? CaregiverKey { get; set; }
        public string? CaregiverUsername { get; set; }
        public DateTime RequestedAtUtc { get; set; }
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

    private sealed class WalkHistoryDto
    {
        public DateTime StartTimeUtc { get; set; }
        public DateTime? EndTimeUtc { get; set; }
        public double DistanceKm { get; set; }
        public int DurationSeconds { get; set; }
        public List<WalkRoutePoint>? RoutePoints { get; set; }
        public bool IsCompleted { get; set; }
    }

    private sealed class FallAlertDto
    {
        public string? Username { get; set; }
        public DateTime CreatedAtUtc { get; set; }
        public string? AlertType { get; set; }
    }
}