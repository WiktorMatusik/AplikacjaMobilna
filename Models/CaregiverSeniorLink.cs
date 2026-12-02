using SQLite;

namespace AplikacjaMobilna.Models;

public class CaregiverSeniorLink
{
    [PrimaryKey, AutoIncrement]
    public int Id { get; set; }

    [Indexed]
    public string CaregiverUsername { get; set; } = string.Empty;

    [Indexed]
    public string SeniorUsername { get; set; } = string.Empty;

    public string SeniorDisplayName { get; set; } = string.Empty;

    public DateTime AssignedAt { get; set; } = DateTime.UtcNow;
}