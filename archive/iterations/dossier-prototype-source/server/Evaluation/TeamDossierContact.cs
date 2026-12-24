#nullable enable
namespace TuringSignalRelay.Evaluation;

public sealed class TeamDossierContact
{
    public string TeamId { get; set; } = "";
    public string? ProtectedEmail { get; set; }
    public int? GitHubPrNumber { get; set; }
    public bool AllowPublishedName { get; set; }
    public bool AllowEmailDelivery { get; set; }
    public DateTime UpdatedUtc { get; set; }
    public DateTime ExpiresUtc { get; set; }
    public string ConsentVersion { get; set; } = "";
}
