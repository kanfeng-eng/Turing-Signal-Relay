namespace TuringSignalRelay.Platform;

public sealed record PreliminaryTeamInput(string TeamId, string TeamName, bool Disqualified);

public sealed record PreliminaryBo2Input(
    string MatchId,
    string TeamAId,
    string TeamBId,
    string Status,
    bool HasScore,
    int? WinnerTeam,
    int TotalAHalfPoints,
    int TotalBHalfPoints);

public sealed record PreliminaryMatchupSummary(
    string PairKey,
    string TeamAId,
    string TeamAName,
    string TeamBId,
    string TeamBName,
    int Bo2HalfPointsA,
    int Bo2HalfPointsB,
    int CompletedBo2,
    int PendingBo2,
    int FailedBo2,
    bool IsDecided,
    bool EarlyStop,
    int? WinnerSide,
    string[] MatchIds);

public sealed record PreliminaryStandingRow(
    int Rank,
    string TeamId,
    string TeamName,
    bool Disqualified,
    int SeriesPlayed,
    int SeriesWins,
    int SeriesDraws,
    int SeriesLosses,
    int SeriesPoints,
    int SbHalfPoints,
    double SbScore,
    int Bo2Played,
    int Bo2Wins,
    int Bo2Draws,
    int Bo2Losses,
    int Bo2NetWins,
    long TotalNetScoreHalfPoints,
    double AvgBo2ScoreDiff,
    string BracketZone);

public sealed record PreliminaryCalculationResult(
    PreliminaryStandingRow[] Standings,
    PreliminaryMatchupSummary[] Matchups);

public static class PreliminaryStandingsCalculator
{
    private const double AvgScoreTolerance = 1e-9;

    private sealed class MutableTeamStats
    {
        public required string TeamId { get; init; }
        public required string TeamName { get; init; }
        public required bool Disqualified { get; init; }
        public int SeriesPlayed { get; set; }
        public int SeriesWins { get; set; }
        public int SeriesDraws { get; set; }
        public int SeriesLosses { get; set; }
        public int SeriesPoints { get; set; }
        public int SbHalfPoints { get; set; }
        public int Bo2Played { get; set; }
        public int Bo2Wins { get; set; }
        public int Bo2Draws { get; set; }
        public int Bo2Losses { get; set; }
        public long TotalNetScoreHalfPoints { get; set; }

        public int Bo2NetWins => Bo2Wins - Bo2Losses;
        public double AvgBo2ScoreDiff => Bo2Played > 0 ? TotalNetScoreHalfPoints / 2.0 / Bo2Played : 0.0;
    }

    private sealed class MutablePair
    {
        public required string PairKey { get; init; }
        public required string TeamAId { get; init; }
        public required string TeamBId { get; init; }
        public int Bo2HalfPointsA { get; set; }
        public int Bo2HalfPointsB { get; set; }
        public int CompletedBo2 { get; set; }
        public int PendingBo2 { get; set; }
        public int FailedBo2 { get; set; }
        public List<string> MatchIds { get; } = [];
    }

    public static string MakePairKey(string teamAId, string teamBId) =>
        string.CompareOrdinal(teamAId, teamBId) <= 0
            ? teamAId + "\u001f" + teamBId
            : teamBId + "\u001f" + teamAId;

    public static PreliminaryCalculationResult Calculate(
        IReadOnlyCollection<PreliminaryTeamInput> teams,
        IReadOnlyCollection<PreliminaryBo2Input> matches,
        IReadOnlySet<string>? excludedTeamIds = null)
    {
        var excluded = new HashSet<string>(StringComparer.Ordinal);
        if (excludedTeamIds != null)
        {
            foreach (var id in excludedTeamIds)
            {
                if (!string.IsNullOrWhiteSpace(id)) excluded.Add(id.Trim());
            }
        }
        foreach (var team in teams)
        {
            if (team.Disqualified && !string.IsNullOrEmpty(team.TeamId))
                excluded.Add(team.TeamId);
        }

        var teamMap = new Dictionary<string, MutableTeamStats>(StringComparer.Ordinal);
        foreach (var team in teams)
        {
            if (string.IsNullOrEmpty(team.TeamId) || excluded.Contains(team.TeamId)) continue;
            teamMap[team.TeamId] = new MutableTeamStats
            {
                TeamId = team.TeamId,
                TeamName = string.IsNullOrWhiteSpace(team.TeamName) ? team.TeamId : team.TeamName,
                Disqualified = false
            };
        }

        MutableTeamStats EnsureTeam(string id)
        {
            if (!teamMap.TryGetValue(id, out var stats))
            {
                stats = new MutableTeamStats
                {
                    TeamId = id,
                    TeamName = id,
                    Disqualified = false
                };
                teamMap[id] = stats;
            }
            return stats;
        }

        var pairs = new Dictionary<string, MutablePair>(StringComparer.Ordinal);

        foreach (var match in matches)
        {
            if (match.Status is "cancelled" or "disqualified") continue;
            if (string.IsNullOrEmpty(match.TeamAId) || string.IsNullOrEmpty(match.TeamBId)) continue;
            if (match.TeamAId == match.TeamBId) continue;
            if (excluded.Contains(match.TeamAId) || excluded.Contains(match.TeamBId)) continue;

            var firstId = string.CompareOrdinal(match.TeamAId, match.TeamBId) <= 0 ? match.TeamAId : match.TeamBId;
            var secondId = string.CompareOrdinal(match.TeamAId, match.TeamBId) <= 0 ? match.TeamBId : match.TeamAId;
            bool swapped = match.TeamAId != firstId;

            var firstStats = EnsureTeam(firstId);
            var secondStats = EnsureTeam(secondId);

            string pairKey = firstId + "\u001f" + secondId;
            if (!pairs.TryGetValue(pairKey, out var pair))
            {
                pair = new MutablePair
                {
                    PairKey = pairKey,
                    TeamAId = firstId,
                    TeamBId = secondId
                };
                pairs[pairKey] = pair;
            }
            pair.MatchIds.Add(match.MatchId);

            if (match.Status == "completed" && match.HasScore)
            {
                pair.CompletedBo2++;
                int firstScore = swapped ? match.TotalBHalfPoints : match.TotalAHalfPoints;
                int secondScore = swapped ? match.TotalAHalfPoints : match.TotalBHalfPoints;
                long diffFirst = (long)firstScore - secondScore;

                firstStats.Bo2Played++;
                secondStats.Bo2Played++;
                firstStats.TotalNetScoreHalfPoints += diffFirst;
                secondStats.TotalNetScoreHalfPoints -= diffFirst;

                int? normalizedWinner = match.WinnerTeam switch
                {
                    0 => swapped ? 1 : 0,
                    1 => swapped ? 0 : 1,
                    _ => null
                };

                if (normalizedWinner == 0)
                {
                    pair.Bo2HalfPointsA += 2;
                    firstStats.Bo2Wins++;
                    secondStats.Bo2Losses++;
                }
                else if (normalizedWinner == 1)
                {
                    pair.Bo2HalfPointsB += 2;
                    secondStats.Bo2Wins++;
                    firstStats.Bo2Losses++;
                }
                else
                {
                    pair.Bo2HalfPointsA += 1;
                    pair.Bo2HalfPointsB += 1;
                    firstStats.Bo2Draws++;
                    secondStats.Bo2Draws++;
                }
            }
            else if (match.Status == "failed")
            {
                pair.FailedBo2++;
            }
            else
            {
                pair.PendingBo2++;
            }
        }

        var matchups = new List<PreliminaryMatchupSummary>(pairs.Count);
        var decidedH2H = new Dictionary<string, int?>(StringComparer.Ordinal);
        var decidedPairs = new List<(MutableTeamStats A, MutableTeamStats B, int? WinnerSide)>();

        foreach (var pair in pairs.Values)
        {
            var statsA = teamMap[pair.TeamAId];
            var statsB = teamMap[pair.TeamBId];

            bool earlyStop = pair.Bo2HalfPointsA >= 4 || pair.Bo2HalfPointsB >= 4;
            bool isDecided = earlyStop || pair.CompletedBo2 >= 3;

            int? winnerSide = null;
            if (isDecided)
            {
                if (pair.Bo2HalfPointsA > pair.Bo2HalfPointsB) winnerSide = 0;
                else if (pair.Bo2HalfPointsB > pair.Bo2HalfPointsA) winnerSide = 1;

                statsA.SeriesPlayed++;
                statsB.SeriesPlayed++;
                if (winnerSide == 0)
                {
                    statsA.SeriesWins++;
                    statsA.SeriesPoints += 3;
                    statsB.SeriesLosses++;
                }
                else if (winnerSide == 1)
                {
                    statsB.SeriesWins++;
                    statsB.SeriesPoints += 3;
                    statsA.SeriesLosses++;
                }
                else
                {
                    statsA.SeriesDraws++;
                    statsB.SeriesDraws++;
                    statsA.SeriesPoints += 1;
                    statsB.SeriesPoints += 1;
                }

                decidedH2H[pair.PairKey] = winnerSide;
                decidedPairs.Add((statsA, statsB, winnerSide));
            }

            matchups.Add(new PreliminaryMatchupSummary(
                pair.PairKey,
                statsA.TeamId,
                statsA.TeamName,
                statsB.TeamId,
                statsB.TeamName,
                pair.Bo2HalfPointsA,
                pair.Bo2HalfPointsB,
                pair.CompletedBo2,
                pair.PendingBo2,
                pair.FailedBo2,
                isDecided,
                earlyStop && pair.CompletedBo2 <= 2,
                winnerSide,
                pair.MatchIds.ToArray()));
        }

        // Sonneborn-Berger: win adds full opponent series points; draw adds half opponent series points.
        foreach (var (a, b, winnerSide) in decidedPairs)
        {
            if (winnerSide == 0)
            {
                a.SbHalfPoints += b.SeriesPoints * 2;
            }
            else if (winnerSide == 1)
            {
                b.SbHalfPoints += a.SeriesPoints * 2;
            }
            else
            {
                a.SbHalfPoints += b.SeriesPoints;
                b.SbHalfPoints += a.SeriesPoints;
            }
        }

        var ordered = new List<MutableTeamStats>(teamMap.Count);
        foreach (var group in teamMap.Values
            .GroupBy(t => t.SeriesPoints)
            .OrderByDescending(g => g.Key))
        {
            var bucket = group.ToList();
            if (bucket.Count == 2)
            {
                var x = bucket[0];
                var y = bucket[1];
                string key = MakePairKey(x.TeamId, y.TeamId);
                if (decidedH2H.TryGetValue(key, out var h2hWinner) && h2hWinner.HasValue)
                {
                    bool firstIsX = string.CompareOrdinal(x.TeamId, y.TeamId) <= 0;
                    bool xWon = (firstIsX && h2hWinner == 0) || (!firstIsX && h2hWinner == 1);
                    ordered.Add(xWon ? x : y);
                    ordered.Add(xWon ? y : x);
                    continue;
                }
            }

            bucket.Sort(CompareWithinPointsGroup);
            ordered.AddRange(bucket);
        }

        var standings = new PreliminaryStandingRow[ordered.Count];
        for (int i = 0; i < ordered.Count; i++)
        {
            var s = ordered[i];
            int rank = i + 1;
            string zone = rank <= 4 ? "winner" : rank <= 8 ? "loser" : "none";
            standings[i] = new PreliminaryStandingRow(
                rank,
                s.TeamId,
                s.TeamName,
                s.Disqualified,
                s.SeriesPlayed,
                s.SeriesWins,
                s.SeriesDraws,
                s.SeriesLosses,
                s.SeriesPoints,
                s.SbHalfPoints,
                s.SbHalfPoints / 2.0,
                s.Bo2Played,
                s.Bo2Wins,
                s.Bo2Draws,
                s.Bo2Losses,
                s.Bo2NetWins,
                s.TotalNetScoreHalfPoints,
                s.AvgBo2ScoreDiff,
                zone);
        }

        var sortedMatchups = matchups
            .OrderByDescending(m => m.PendingBo2 > 0 && !m.IsDecided)
            .ThenByDescending(m => m.IsDecided)
            .ThenBy(m => m.TeamAName, StringComparer.Ordinal)
            .ThenBy(m => m.TeamBName, StringComparer.Ordinal)
            .ToArray();

        return new PreliminaryCalculationResult(standings, sortedMatchups);
    }

    private static int CompareWithinPointsGroup(MutableTeamStats left, MutableTeamStats right)
    {
        int sb = right.SbHalfPoints.CompareTo(left.SbHalfPoints);
        if (sb != 0) return sb;

        int netWins = right.Bo2NetWins.CompareTo(left.Bo2NetWins);
        if (netWins != 0) return netWins;

        double diff = right.AvgBo2ScoreDiff - left.AvgBo2ScoreDiff;
        if (Math.Abs(diff) > AvgScoreTolerance) return diff > 0 ? 1 : -1;

        int bo2Wins = right.Bo2Wins.CompareTo(left.Bo2Wins);
        if (bo2Wins != 0) return bo2Wins;

        int name = string.CompareOrdinal(left.TeamName, right.TeamName);
        if (name != 0) return name;

        return string.CompareOrdinal(left.TeamId, right.TeamId);
    }
}
