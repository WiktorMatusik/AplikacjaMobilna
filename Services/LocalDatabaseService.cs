using AplikacjaMobilna.Models;
using SQLite;

namespace AplikacjaMobilna.Services;

public class LocalDatabaseService
{
    private const string DbName = "AplikacjaSeniora.db3";
    private const string CurrentUserKey = "CurrentUsername";
    private static SQLiteAsyncConnection? _database;

    public static string CurrentUsername
    {
        get => Preferences.Default.Get(CurrentUserKey, string.Empty);
        set => Preferences.Default.Set(CurrentUserKey, value ?? string.Empty);
    }

    private static async Task InitAsync()
    {
        if (_database != null)
            return;

        string dbPath = Path.Combine(FileSystem.AppDataDirectory, DbName);
        _database = new SQLiteAsyncConnection(dbPath);
        await _database.CreateTableAsync<User>();
        await _database.CreateTableAsync<WalkEntry>();
        await _database.CreateTableAsync<WalkRecord>();
        await _database.CreateTableAsync<CaregiverSeniorLink>();
    }

    public async Task<bool> RegisterUserAsync(string username, string password, string role = "Senior")
    {
        await InitAsync();
        string cleanUser = username.Trim();

        var existing = await _database!.Table<User>()
            .Where(u => u.Username == cleanUser)
            .FirstOrDefaultAsync();

        if (existing != null)
            return false;

        await _database.InsertAsync(new User
        {
            Username = cleanUser,
            Password = password,
            Role = string.IsNullOrWhiteSpace(role) ? "Senior" : role
        });

        return true;
    }

    public async Task<User?> LoginUserAsync(string username, string password)
    {
        await InitAsync();
        string cleanUser = username.Trim();

        return await _database!.Table<User>()
            .Where(u => u.Username == cleanUser && u.Password == password)
            .FirstOrDefaultAsync();
    }

    public static async Task EnsureLocalUserProfileAsync(string username, string role = "Senior")
    {
        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();

        var existing = await _database!.Table<User>()
            .Where(u => u.Username == cleanUser)
            .FirstOrDefaultAsync();

        if (existing == null)
        {
            await _database.InsertAsync(new User
            {
                Username = cleanUser,
                Password = string.Empty,
                Role = string.IsNullOrWhiteSpace(role) ? "Senior" : role
            });
        }
        else if (!string.IsNullOrWhiteSpace(role) && existing.Role != role)
        {
            existing.Role = role;
            await _database.UpdateAsync(existing);
        }
    }

    public static async Task<(double Latitude, double Longitude)?> GetUserHomeLocationAsync(string username)
    {
        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();

        var user = await _database!.Table<User>()
            .Where(u => u.Username == cleanUser)
            .FirstOrDefaultAsync();

        if (user?.HomeLatitude != null && user.HomeLongitude != null)
        {
            return (user.HomeLatitude.Value, user.HomeLongitude.Value);
        }

        return null;
    }

    public static async Task SaveUserHomeLocationAsync(string username, double latitude, double longitude)
    {
        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();

        var user = await _database!.Table<User>()
            .Where(u => u.Username == cleanUser)
            .FirstOrDefaultAsync();

        if (user == null)
        {
            await _database.InsertAsync(new User
            {
                Username = cleanUser,
                Password = string.Empty,
                Role = "Senior",
                HomeLatitude = latitude,
                HomeLongitude = longitude
            });
        }
        else
        {
            user.HomeLatitude = latitude;
            user.HomeLongitude = longitude;
            await _database.UpdateAsync(user);
        }
    }

    public async Task AddWalkSegmentAsync(string username, double distanceKm)
    {
        if (distanceKm <= 0)
            return;

        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();
        DateTime today = DateTime.Today;

        var entry = await _database!.Table<WalkEntry>()
            .Where(e => e.Username == cleanUser && e.Date == today)
            .FirstOrDefaultAsync();

        if (entry == null)
        {
            await _database.InsertAsync(new WalkEntry
            {
                Username = cleanUser,
                Date = today,
                DistanceKm = distanceKm,
                DurationSeconds = 0
            });
        }
        else
        {
            entry.DistanceKm += distanceKm;
            await _database.UpdateAsync(entry);
        }
    }

    public async Task AddWalkDurationAsync(string username, int durationSeconds)
    {
        if (durationSeconds <= 0)
            return;

        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();
        DateTime today = DateTime.Today;

        var entry = await _database!.Table<WalkEntry>()
            .Where(e => e.Username == cleanUser && e.Date == today)
            .FirstOrDefaultAsync();

        if (entry == null)
        {
            await _database.InsertAsync(new WalkEntry
            {
                Username = cleanUser,
                Date = today,
                DistanceKm = 0,
                DurationSeconds = durationSeconds
            });
        }
        else
        {
            entry.DurationSeconds += durationSeconds;
            await _database.UpdateAsync(entry);
        }
    }

    public async Task<(double DistanceKm, int DurationSeconds)> GetWalkStatsAsync(string username, string period)
    {
        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();
        DateTime today = DateTime.Today;

        DateTime fromDate = period switch
        {
            "Dzień" => today,
            "Tydzień" => today.AddDays(-6),
            "Miesiąc" => new DateTime(today.Year, today.Month, 1),
            "Rok" => new DateTime(today.Year, 1, 1),
            _ => today
        };

        var entries = await _database!.Table<WalkEntry>()
            .Where(e => e.Username == cleanUser && e.Date >= fromDate && e.Date <= today)
            .ToListAsync();

        double totalKm = entries.Sum(e => e.DistanceKm);
        int totalSec = entries.Sum(e => e.DurationSeconds);

        return (totalKm, totalSec);
    }

    public Task<(double DistanceKm, int DurationSeconds)> GetWalkStatsForPeriodAsync(string username, string period)
        => GetWalkStatsAsync(username, period);

    // --- Historia pojedynczych spacerów i trasy ---

    public async Task<int> StartOrUpdateWalkRecordAsync(
        int? existingId,
        string username,
        DateTime startTime,
        double distanceKm,
        int durationSeconds,
        List<WalkRoutePoint> routePoints,
        bool isCompleted,
        DateTime? endTime = null)
    {
        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();

        if (existingId.HasValue && existingId.Value > 0)
        {
            var existing = await _database!.Table<WalkRecord>()
                .Where(r => r.Id == existingId.Value)
                .FirstOrDefaultAsync();

            if (existing != null)
            {
                existing.DistanceKm = distanceKm;
                existing.DurationSeconds = durationSeconds;
                existing.RoutePoints = routePoints;
                existing.IsCompleted = isCompleted;
                if (endTime.HasValue)
                    existing.EndTime = endTime.Value;

                await _database.UpdateAsync(existing);
                return existing.Id;
            }
        }

        var record = new WalkRecord
        {
            Username = cleanUser,
            WalkDate = startTime.Date,
            StartTime = startTime,
            EndTime = endTime,
            DistanceKm = distanceKm,
            DurationSeconds = durationSeconds,
            RoutePoints = routePoints,
            IsCompleted = isCompleted
        };

        await _database.InsertAsync(record);
        return record.Id;
    }

    public async Task<List<WalkRecord>> GetWalkRecordsForDateAsync(string username, DateTime date)
    {
        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();
        DateTime dayStart = date.Date;
        DateTime dayEnd = dayStart.AddDays(1);

        var rows = await _database!.Table<WalkRecord>()
            .Where(r => r.Username == cleanUser && r.WalkDate >= dayStart && r.WalkDate < dayEnd)
            .ToListAsync();

        return rows.OrderByDescending(r => r.StartTime).ToList();
    }

    public async Task<HashSet<DateTime>> GetWalkDatesInMonthAsync(string username, int year, int month)
    {
        await InitAsync();
        string cleanUser = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();
        DateTime monthStart = new(year, month, 1);
        DateTime monthEnd = monthStart.AddMonths(1);

        var rows = await _database!.Table<WalkRecord>()
            .Where(r => r.Username == cleanUser && r.WalkDate >= monthStart && r.WalkDate < monthEnd)
            .ToListAsync();

        return rows
            .Where(r => r.DistanceKm > 0 || r.DurationSeconds > 0 || r.RoutePoints.Count > 0)
            .Select(r => r.WalkDate.Date)
            .ToHashSet();
    }

    public static async Task<List<User>> GetLocalSeniorsAsync()
    {
        await InitAsync();
        return await _database!.Table<User>()
            .Where(u => u.Role == "Senior")
            .ToListAsync();
    }

    public static async Task AssignSeniorLocalAsync(string caregiverUsername, string seniorUsername, string? displayName = null)
    {
        await InitAsync();
        string cg = caregiverUsername.Trim();
        string sn = seniorUsername.Trim();

        var existing = await _database!.Table<CaregiverSeniorLink>()
            .Where(l => l.CaregiverUsername == cg && l.SeniorUsername == sn)
            .FirstOrDefaultAsync();

        if (existing == null)
        {
            await _database.InsertAsync(new CaregiverSeniorLink
            {
                CaregiverUsername = cg,
                SeniorUsername = sn,
                SeniorDisplayName = string.IsNullOrWhiteSpace(displayName) ? sn : displayName.Trim(),
                AssignedAt = DateTime.UtcNow
            });
        }
    }

    public static async Task RemoveSeniorLocalAsync(string caregiverUsername, string seniorUsername)
    {
        await InitAsync();
        string cg = caregiverUsername.Trim();
        string sn = seniorUsername.Trim();

        var existing = await _database!.Table<CaregiverSeniorLink>()
            .Where(l => l.CaregiverUsername == cg && l.SeniorUsername == sn)
            .FirstOrDefaultAsync();

        if (existing != null)
        {
            await _database.DeleteAsync(existing);
        }
    }

    public static async Task<List<CaregiverSeniorLink>> GetAssignedSeniorsLocalAsync(string caregiverUsername)
    {
        await InitAsync();
        string cg = caregiverUsername.Trim();
        return await _database!.Table<CaregiverSeniorLink>()
            .Where(l => l.CaregiverUsername == cg)
            .ToListAsync();
    }

    public static async Task<(double TotalDistanceKm, int TotalDurationSeconds)> GetTotalWalkSummaryForUserAsync(string username)
    {
        await InitAsync();
        string user = string.IsNullOrWhiteSpace(username) ? "admin" : username.Trim();
        var entries = await _database!.Table<WalkEntry>()
            .Where(e => e.Username == user)
            .ToListAsync();

        double totalKm = entries.Sum(e => e.DistanceKm);
        int totalSec = entries.Sum(e => e.DurationSeconds);
        return (totalKm, totalSec);
    }

    public static void SaveLocalLiveLocation(string seniorKey, double lat, double lon)
    {
        string key = FirebaseAuthService.SanitizeKey(seniorKey);
        Preferences.Default.Set($"LiveLat_{key}", lat);
        Preferences.Default.Set($"LiveLon_{key}", lon);
        Preferences.Default.Set($"LiveTime_{key}", DateTime.UtcNow.Ticks);
    }

    public static SeniorLiveLocation? GetLocalLiveLocation(string seniorKey)
    {
        string key = FirebaseAuthService.SanitizeKey(seniorKey);
        long ticks = Preferences.Default.Get($"LiveTime_{key}", 0L);
        if (ticks <= 0)
            return null;

        double lat = Preferences.Default.Get($"LiveLat_{key}", 0.0);
        double lon = Preferences.Default.Get($"LiveLon_{key}", 0.0);
        return new SeniorLiveLocation(lat, lon, new DateTime(ticks, DateTimeKind.Utc));
    }
}