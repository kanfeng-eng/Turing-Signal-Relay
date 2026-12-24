using System.Security.Claims;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class MatchPrivacy
{
    public const string SnapshotProtector = "relay-private-snapshot-v2";

    public static bool IsSelfTest(ContestMatch m) =>
        m.Kind == ContestMatch.SelfTestKind && m.TeamAId.Length > 0 && m.TeamAId == m.TeamBId;

    public static bool CanView(ClaimsPrincipal user, string? team, ContestMatch m) =>
        user.Identity?.IsAuthenticated == true &&
        (user.IsInRole("Judge") || (team is { Length: > 0 } && (team == m.TeamAId || team == m.TeamBId)));

    public static bool CanReadFull(ClaimsPrincipal user, string? team, ContestMatch m) =>
        CanView(user, team, m) && (user.IsInRole("Judge") || IsSelfTest(m));

    public static bool ValidGame(ContestMatch m, int game) =>
        game is 1 or 2 || (game == 3 && m.DecisiveAttackerTeam is 0 or 1 &&
            TuringSignalRelay.RelayDuelDefinition.UsesDecisiveGame(m.SeriesRulesVersion));

    public static int? OwnSide(ContestMatch m, string? team, int game)
    {
        if (!ValidGame(m, game) || IsSelfTest(m) || team is not { Length: > 0 } ||
            (team != m.TeamAId && team != m.TeamBId)) return null;
        int seat = team == m.TeamAId ? 0 : 1;
        return game switch { 1 => seat, 2 => 1 - seat, _ => seat == m.DecisiveAttackerTeam ? 0 : 1 };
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