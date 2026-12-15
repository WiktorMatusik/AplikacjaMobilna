using System.Text.Json;
using SQLite;

namespace AplikacjaMobilna.Models;

public record WalkRoutePoint(double Lat, double Lon, DateTime Timestamp);

public class WalkRecord
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed]
    public string Username { get; set; } = string.Empty;

    [Indexed]
    public DateTime WalkDate { get; set; }

    public DateTime StartTime { get; set; }
    public DateTime? EndTime { get; set; }
    public double DistanceKm { get; set; }
    public int DurationSeconds { get; set; }
    public string RouteJson { get; set; } = "[]";
    public bool IsCompleted { get; set; }

    [Ignore]
    public List<WalkRoutePoint> RoutePoints
    {
        get
        {
            if (string.IsNullOrWhiteSpace(RouteJson))
                return new List<WalkRoutePoint>();

            try
            {
                return JsonSerializer.Deserialize<List<WalkRoutePoint>>(RouteJson) ?? new List<WalkRoutePoint>();
            }
            catch
            {
                return new List<WalkRoutePoint>();
            }
        }
        set => RouteJson = JsonSerializer.Serialize(value ?? new List<WalkRoutePoint>());
    }

    [Ignore]
    public string TimeRangeText => EndTime.HasValue
        ? $"{StartTime:HH:mm} – {EndTime.Value:HH:mm}"
        : $"{StartTime:HH:mm} – w toku";

    [Ignore]
    public string SummaryText => $"{DistanceKm:F2} km • {FormatDuration(DurationSeconds)}";

    private static string FormatDuration(int seconds)
    {
        var ts = TimeSpan.FromSeconds(Math.Max(0, seconds));
        return ts.TotalHours >= 1
            ? $"{(int)ts.TotalHours} godz. {ts.Minutes} min"
            : $"{ts.Minutes} min {ts.Seconds} sek";
    }
}