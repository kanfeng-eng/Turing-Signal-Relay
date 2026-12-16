using System;

namespace TuringSignalRelay
{
    [Serializable]
    public sealed class RelayGameOutcome
    {
        public int[] teamBySide;
        public RelayResult result;
        public bool forfeit;
        // 0/1 indicates a side, 2 indicates both sides failed.
        public int faultSide = -1;
    }

    [Serializable]
    public sealed class RelaySeriesResult
    {
        public string type = "relay-series-result";
        public string status, decision;
        public string seriesRulesVersion = "signal-relay-series-1";
        public int decisiveAttackerTeam;
        public int winnerTeam = -1;
        public int[] totalScoreHalfPoints = new int[2], bestGameScoreHalfPoints = new int[2], urgentDeliveredCounts = new int[2];
        public int[] frontlineCaptures;
        public RelayGameOutcome[] games;
        public RelayGameOutcome decisiveGame;
    }

    public static class RelaySeries
    {
        public static RelaySeriesResult Aggregate(RelayGameOutcome first, RelayGameOutcome second, int decisiveAttackerTeam = 0,
            RelayGameOutcome decisive = null, bool decisiveRequired = true)
        {
            if (decisiveAttackerTeam < 0 || decisiveAttackerTeam > 1) throw new ArgumentOutOfRangeException("decisiveAttackerTeam");
            var games = new[] { first, second };
            foreach (var game in games)
                if (game == null || game.result == null || game.result.config == null || game.result.mapHash == null || game.result.finalSnapshot == null ||
                    game.result.finalSnapshot.scoreHalfPoints == null || game.result.finalSnapshot.scoreHalfPoints.Length != 2 || game.teamBySide == null || game.teamBySide.Length != 2 ||
                    game.teamBySide[0] < 0 || game.teamBySide[0] > 1 || game.teamBySide[1] != 1 - game.teamBySide[0] ||
                    (game.forfeit && (game.faultSide < 0 || game.faultSide > 2)) || (!game.forfeit && !game.result.finalSnapshot.completed))
                    throw new ArgumentException("Invalid paired game result.");
            if (first.teamBySide[0] != second.teamBySide[1] || first.result.config.seed != second.result.config.seed ||
                first.result.mapHash != second.result.mapHash || first.result.config.rulesHash != second.result.config.rulesHash ||
                first.result.config.protocolVersion != second.result.config.protocolVersion || first.result.config.durationTicks != second.result.config.durationTicks ||
                first.result.config.featureSet != second.result.config.featureSet || first.result.config.supplementalRulesHash != second.result.config.supplementalRulesHash ||
                ParametersHash(first.result.config) != ParametersHash(second.result.config))
                throw new ArgumentException("Games must share configuration and swap teams.");
            bool frontline = first.result.config.IsFrontline();
            if (frontline && !decisiveRequired) throw new ArgumentException("Frontline series require a decisive game when tied.");
            var series = new RelaySeriesResult { games = games, status = "completed", decision = "draw", decisiveAttackerTeam = decisiveAttackerTeam,
                seriesRulesVersion = frontline ? RelayFrontlineDefinition.SeriesVersion : decisiveRequired ? RelayDuelDefinition.SeriesVersion : "signal-relay-series-1",
                frontlineCaptures = frontline ? new int[2] : null };
            bool[] failed = new bool[2];
            foreach (var game in games)
            {
                for (int side = 0; side < 2; side++)
                {
                    int team = game.teamBySide[side], score = game.result.finalSnapshot.scoreHalfPoints[side];
                    series.totalScoreHalfPoints[team] += score;
                    series.bestGameScoreHalfPoints[team] = Math.Max(series.bestGameScoreHalfPoints[team], score);
                    foreach (var entry in game.result.finalSnapshot.ledger)
                    {
                        if (entry.side != side) continue;
                        if (frontline && entry.reason == "frontline-control") series.frontlineCaptures[team]++;
                        if (entry.reason == "urgent-delivery" || entry.reason == "assault-delivery") series.urgentDeliveredCounts[team]++;
                    }
                    if (game.forfeit && (game.faultSide == 2 || game.faultSide == side)) failed[team] = true;
                }
            }
            if (failed[0] || failed[1])
            {
                series.status = failed[0] && failed[1] ? "both-forfeit" : "forfeit";
                series.decision = "participant-fault";
                series.winnerTeam = failed[0] && failed[1] ? -1 : failed[0] ? 1 : 0;
                return series;
            }
            int comparison = series.totalScoreHalfPoints[0].CompareTo(series.totalScoreHalfPoints[1]);
            if (comparison != 0) series.decision = "total-score";
            else
            {
                comparison = series.bestGameScoreHalfPoints[0].CompareTo(series.bestGameScoreHalfPoints[1]);
                if (comparison != 0) series.decision = "best-game-score";
                else
                {
                    var objectives = frontline ? series.frontlineCaptures : series.urgentDeliveredCounts;
                    comparison = objectives[0].CompareTo(objectives[1]);
                    if (comparison != 0) series.decision = frontline ? "frontline-captures" : "urgent-deliveries";
                }
            }
            series.winnerTeam = comparison == 0 ? -1 : comparison > 0 ? 0 : 1;
            if (comparison == 0 && decisiveRequired)
            {
                if (decisive == null)
                {
                    series.status = "needs-decisive-stage"; series.decision = "awaiting-decisive";
                    return series;
                }
                ValidateDecisive(first, decisive, decisiveAttackerTeam);
                series.decisiveGame = decisive;
                if (decisive.forfeit)
                {
                    series.status = decisive.faultSide == 2 ? "both-forfeit" : "forfeit";
                    series.decision = "participant-fault";
                    series.winnerTeam = decisive.faultSide == 2 ? -1 : decisive.teamBySide[1 - decisive.faultSide];
                }
                else
                {
                    series.winnerTeam = decisive.teamBySide[decisive.result.finalSnapshot.duel.winnerSide];
                    series.decision = decisive.result.finalSnapshot.duel.winnerSide == 0 ? "decisive-attack" : "decisive-defense";
                }
            }
            else if (decisive != null) throw new ArgumentException("A decisive game is only valid after a complete normal tie.");
            return series;
        }

        private static void ValidateDecisive(RelayGameOutcome normal, RelayGameOutcome decisive, int attackingTeam)
        {
            if (decisive.result == null || decisive.result.config == null || !decisive.result.config.IsDuel() ||
                decisive.result.finalSnapshot == null || decisive.teamBySide == null || decisive.teamBySide.Length != 2 ||
                decisive.teamBySide[0] != attackingTeam || decisive.teamBySide[1] != 1 - attackingTeam ||
                decisive.result.config.seed != normal.result.config.seed || ParametersHash(decisive.result.config) != ParametersHash(normal.result.config) ||
                decisive.result.config.rulesHash != normal.result.config.rulesHash ||
                decisive.result.mapHash != new RelayMap(RelayDuelDefinition.Map()).Hash)
                throw new ArgumentException("Invalid decisive game configuration, map or team mapping.");
            decisive.result.config.Validate();
            var state = decisive.result.finalSnapshot;
            if (decisive.forfeit)
            {
                if (decisive.faultSide < 0 || decisive.faultSide > 2) throw new ArgumentException("Invalid decisive fault.");
            }
            else if (!state.completed || state.duel == null || state.duel.winnerSide < 0 || state.duel.winnerSide > 1 ||
                state.tick < 1 || state.tick > RelayDuelDefinition.DurationTicks ||
                (state.duel.winnerSide == 0 && (!state.duel.attackerPresent || !state.duel.attackerConnected || state.duel.defenderConnected || state.duel.heldTicks < RelayDuelDefinition.HoldTicks)) ||
                (state.duel.winnerSide == 1 && state.tick != RelayDuelDefinition.DurationTicks))
                throw new ArgumentException("Decisive game has no valid objective result.");
        }

        private static string ParametersHash(RelayConfig config)
        {
            return string.IsNullOrEmpty(config.parametersHash) ? RelayStateHash.DefaultParametersHash : config.parametersHash;
        }
    }
}
