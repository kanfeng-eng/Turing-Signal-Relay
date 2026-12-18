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

    private static readonly (Regex Pattern, string Message)[] BlockedSourceRules =
        new (string Pattern, string Message)[] {
            (@"\.[Ii][Nn][Cc][Bb][Ii][Nn]\b", "源码包含禁止的编译期汇编文件嵌入指令（.incbin）。"),
            (@"\b__has_include\b|^\s*#\s*embed\b", "源码包含禁止的编译期文件探测指令（__has_include / #embed）。"),
            (@"^\s*#\s*include\s*[<""](?:[^""<>\r\n]*\.\.[/\\]|/)", "源码包含禁止的绝对路径或上级目录穿越头文件引用。"),
            (@"\b(?:__asm__|__asm|asm)\s*(?:volatile\s*)?\(", "源码包含禁止的内联汇编指令。")
        }.Select(rule => (new Regex(rule.Pattern, RegexOptions.CultureInvariant | RegexOptions.Multiline | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1)), rule.Message)).ToArray();

    private static readonly Regex UnsafeMetadataPattern =
        new(@"(\.\.|[\\/]|[\x00-\x1f\x7f]|\$\(|`|\||;|<|>)", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking, TimeSpan.FromSeconds(1));

    public static void ValidateMetadata(string displayName, string version)
    {
        if (UnsafeMetadataPattern.IsMatch(displayName) || UnsafeMetadataPattern.IsMatch(version))
            throw new ArgumentException("AI名称或版本号包含非法路径或注入字符（如 .. / \\ $( ` ; | < >）。");
    }

    public static void ValidateSubmissionSource(string text)
    {
        foreach (var (pattern, message) in BlockedSourceRules)
        {
            if (pattern.IsMatch(text)) throw new ArgumentException(message);
        }
    }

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
