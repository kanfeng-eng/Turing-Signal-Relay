using Microsoft.EntityFrameworkCore;

namespace TuringSignalRelay.Evaluation;

// Call only after authorizing the match, never from an unrestricted match query.
public static class MatchVersionLabels
{
    public static async Task<Dictionary<string, string>> LoadAsync(ContestDb db, IEnumerable<string> submissionIds,
        CancellationToken cancellation = default)
    {
        var ids = submissionIds.Distinct().ToArray();
        if (ids.Length == 0) return new Dictionary<string, string>();
        var rows = await db.Submissions.AsNoTracking().Where(x => ids.Contains(x.Id))
            .Select(x => new { x.Id, x.DisplayName, x.Version }).ToListAsync(cancellation);
        return rows.ToDictionary(x => x.Id, x => Label(x.DisplayName, x.Version));
    }

    public static string Get(IReadOnlyDictionary<string, string> labels, string id) =>
        labels.TryGetValue(id, out var label) ? label : "历史版本未记录";

    private static string Label(string name, string version) =>
        string.IsNullOrWhiteSpace(version)
            ? string.IsNullOrWhiteSpace(name) ? "历史版本未记录" : name + "（版本号未记录）"
            : string.IsNullOrWhiteSpace(name) ? "版本 " + version : name + " · " + version;
}
