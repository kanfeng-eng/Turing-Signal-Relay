using TuringSignalRelay.Contest;
using System.Security.Claims;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class MatchPrivacy
{
    public const string SnapshotProtector = "relay-private-snapshot-v2";

    public static bool IsSelfTest(ContestMatch m) =>
        m.Kind == ContestMatch.SelfTestKind && m.TeamAId.Length > 0 && m.TeamAId == m.TeamBId;

    public static bool IsOfficialPublicSpectatable(ContestMatch m) =>
        m.Kind == "official" && m.Status != "disqualified" && m.Status != "cancelled";

    public static bool CanSpectateOfficial(ClaimsPrincipal user, ContestMatch m, bool publicEnabled) =>
        publicEnabled && user.Identity?.IsAuthenticated == true && IsOfficialPublicSpectatable(m);

    public static bool CanView(ClaimsPrincipal user, string? team, ContestMatch m, bool allowPublicOfficial = false)
    {
        if (user.Identity?.IsAuthenticated != true) return false;
        if (user.IsInRole("Judge")) return true;
        if (PlaygroundKinds.IsMysteryBox(m.Kind))
            return team is { Length: > 0 } && team == m.TeamAId;
        if (allowPublicOfficial && IsOfficialPublicSpectatable(m)) return true;
        return team is { Length: > 0 } && (team == m.TeamAId || team == m.TeamBId);
    }

    public static bool CanAccessReplayOrLogs(ClaimsPrincipal user, ContestMatch m) =>
        !PlaygroundKinds.IsMysteryBox(m.Kind) || user.IsInRole("Judge");

    public static bool CanReadFull(ClaimsPrincipal user, string? team, ContestMatch m) =>
        CanView(user, team, m) && (user.IsInRole("Judge") || IsSelfTest(m));

    public static bool ValidGame(ContestMatch m, int game) =>
        RoundSeats.Valid(m, game);

    public static int? OwnSide(ContestMatch m, string? team, int game)
    {
        if (!ValidGame(m, game) || IsSelfTest(m) || team is not { Length: > 0 } ||
            (team != m.TeamAId && team != m.TeamBId)) return null;
        int seat = team == m.TeamAId ? 0 : 1;
        return seat == RoundSeats.RedSeat(m, game) ? 0 : 1;
    }

    // Allowlist for competitors: never sends snapshots, commands, source hashes or free-form diagnostics.
    public static object ScoreSummary(TuringSignalRelay.RelaySeriesResult result)
    {
        static object? Game(TuringSignalRelay.RelayGameOutcome? item) => item == null ? null : new
        {
            item.teamBySide, item.forfeit, item.faultSide,
            tick = item.result?.finalSnapshot?.tick,
            scoreHalfPoints = item.result?.finalSnapshot?.scoreHalfPoints
        };
        return new { result.status, result.decision, result.seriesRulesVersion, result.winnerTeam,
            result.decisiveAttackerTeam, result.totalScoreHalfPoints, result.bestGameScoreHalfPoints,
            result.urgentDeliveredCounts, result.frontlineCaptures,
            games = result.games?.Select(Game).ToArray(), decisiveGame = Game(result.decisiveGame) };
    }
}