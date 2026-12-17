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
            .Select(x => new { x.Id, x.DisplayName, x.Version, x.Note }).ToListAsync(cancellation);
        return rows.ToDictionary(x => x.Id, x => Label(x.Id, x.DisplayName, x.Version, x.Note));
    }

    public static string Get(IReadOnlyDictionary<string, string> labels, string id) =>
        labels.TryGetValue(id, out var label) ? label : "历史版本未记录";

    private static string Label(string id, string name, string version, string note)
    {
        if (!string.IsNullOrWhiteSpace(version))
            return string.IsNullOrWhiteSpace(name) ? "版本 " + version : name + " · " + version;
        if (!string.IsNullOrWhiteSpace(name))
            return name + "（版本号未记录）";
        string shortId = id.Length >= 8 ? id[..8] : id;
        string trimmedNote = (note ?? "").Trim();
        if (trimmedNote.Length > 0)
        {
            if (trimmedNote.Length > 20) trimmedNote = trimmedNote[..20] + "…";
            return $"{trimmedNote} (#{shortId})";
        }
        return $"单文件提交 #{shortId}";
    }
}
