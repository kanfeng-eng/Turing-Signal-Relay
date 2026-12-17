#nullable enable
namespace TuringSignalRelay.Evaluation;

// R3 public paths stay the same. Only a running R4 attempt may additionally provide
// its authorized live snapshot from the private staging area; never expose other staged files.
public static class EvaluationAttemptPaths
{
    public static bool HasSafeId(string id) =>
        id.Length is > 0 and <= 80 && id.All(c => char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_');

    public static string Relative(string id, int attempt)
    {
        if (!HasSafeId(id) || attempt is < 1 or > 2) throw new InvalidDataException("Invalid evaluation attempt.");
        return $"matches/{id}/attempt-{attempt}";
    }

    public static string Stage(ContestPaths paths, string id, int attempt)
    {
        _ = Relative(id, attempt);
        return paths.File("evaluation-staging", id, $"attempt-{attempt}");
    }

    public static string SnapshotReadPath(ContestPaths paths, ContestMatch match, int game)
    {
        if (game is < 1 or > 3) throw new ArgumentOutOfRangeException(nameof(game));
        string snapshot = paths.File(match.ResultDirectory, $"game-{game}", "snapshot.json");
        if (match.Status == "running" && HasSafeId(match.Id) && match.Attempts is >= 1 and <= 2 &&
            match.ResultDirectory.Replace('\\','/') == Relative(match.Id, match.Attempts) && !File.Exists(snapshot))
            return Path.Combine(Stage(paths, match.Id, match.Attempts), $"game-{game}", "snapshot.json");
        return snapshot;
    }
}
