using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace TuringSignalRelay.Evaluation;

public sealed record SourceFinding(int Line, string Category, string Symbol);
public sealed record SourceScan(string Version, string SourceHash, SourceFinding[] Findings);

public static class SourceScanner
{
    private const string Version = "source-scan-v1";
    private static readonly (string Category, Regex Pattern)[] Patterns =
        new (string Category, string Pattern)[] {
            ("file", @"\b(fopen|freopen|fread|fwrite|ifstream|ofstream|fstream|open|openat)\b"),
            ("network", @"\b(socket|connect|sendto|recvfrom|getaddrinfo|curl_easy_init)\b"),
            ("process", @"\b(fork|vfork|execve|execl|system|popen|posix_spawn)\b"),
            ("thread", @"\b(thread|jthread|pthread_create|clone)\b"),
            ("hardcoded-identity", @"\b(seed|opponentId|opponent_id)\s*==\s*\d+"),
            ("fixed-coordinates", @"\bmoveTo\s*\(\s*[^,\r\n]+,\s*\d+\s*,\s*\d+\s*\)")
        }.Select(rule => (rule.Category, new Regex(rule.Pattern, RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1)))).ToArray();

    public static async Task<byte[]> ReadSourceAsync(ContestPaths paths, Submission submission, CancellationToken cancellation)
    {
        byte[] bytes = await File.ReadAllBytesAsync(paths.File("submissions", submission.Id, "ai.cpp"), cancellation);
        if (ContestJson.Hash(bytes) != submission.SourceHash) throw new InvalidDataException("Source digest mismatch.");
        return bytes;
    }

    public static async Task<SourceScan> ReadScanAsync(ContestPaths paths, Submission submission, CancellationToken cancellation)
    {
        byte[] source = await ReadSourceAsync(paths, submission, cancellation);
        try
        {
            var saved = await ContestJson.ReadAsync<SourceScan>(paths.File("submissions", submission.Id, "source-scan.json"), cancellation);
            if (saved.Version == Version && saved.SourceHash == submission.SourceHash && saved.Findings != null) return saved;
        }
        catch (Exception error) when (error is IOException or InvalidDataException or JsonException)
        {
            // Older submissions may not have a saved scan.
        }
        return Scan(source);
    }

    public static SourceScan Scan(byte[] source)
    {
        string text = new UTF8Encoding(false, true).GetString(source);
        var findings = new List<SourceFinding>();
        var lines = text.Split('\n');
        for (int index = 0; index < lines.Length && findings.Count < 200; index++)
            foreach (var (category, pattern) in Patterns)
            {
                var match = pattern.Match(lines[index]);
                if (!match.Success) continue;
                findings.Add(new SourceFinding(index + 1, category, match.Value));
                if (findings.Count == 200) break;
            }
        return new SourceScan(Version, ContestJson.Hash(source), findings.ToArray());
    }
}
