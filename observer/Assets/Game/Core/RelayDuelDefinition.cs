using System;
using System.Collections.Generic;

namespace TuringSignalRelay
{
    // Series-v2 adds a bounded attack/defense game without changing legacy per-game rules.
    public static class RelayDuelDefinition
    {
        public const string FeatureSet = "relay-duel-v2";
        public const string SeriesVersion = "signal-relay-series-2";
        public const int DurationTicks = 1800, HoldTicks = 100;

        public static bool UsesDecisiveGame(string seriesVersion)
        {
            return seriesVersion == SeriesVersion || seriesVersion == RelayFrontlineDefinition.SeriesVersion;
        }

        public static RelayConfig Configuration(RelayConfig original)
        {
            var config = original.Copy();
            config.featureSet = FeatureSet;
            config.durationTicks = DurationTicks;
            config.Validate();
            return config;
        }

        public static RelayMapData Map()
        {
            var rows = new string[96];
            for (int y = 0; y < 96; y++)
            {
                var row = new string('2', 96).ToCharArray();
                if (y >= 32 && y <= 63) for (int x = 32; x <= 63; x++) row[x] = '1';
                rows[y] = new string(row);
            }
            var sites = new List<RelaySite>();
            int id = 0;
            Action<string, int, int> pair = (kind, x, y) => {
                sites.Add(new RelaySite { id = id++, side = 0, kind = kind, x = x, y = y });
                sites.Add(new RelaySite { id = id++, side = 1, kind = kind, x = 95 - x, y = 95 - y });
            };
            pair("headquarters", 37, 37);
            pair("report", 39, 41); pair("report", 41, 39); pair("report", 42, 41);
            pair("depot", 38, 37); pair("depot", 37, 38);
            for (int y = 47; y <= 48; y++) for (int x = 47; x <= 48; x++)
                sites.Add(new RelaySite { id = id++, side = -1, kind = "hub", x = x, y = y });
            sites.Add(new RelaySite { id = id++, side = -1, kind = "central-depot", x = 46, y = 49 });
            sites.Add(new RelaySite { id = id++, side = -1, kind = "central-depot", x = 49, y = 46 });
            var crossings = new List<CrossingDefinition>();
            for (int i = 0; i < 5; i++)
            {
                int x = 34, y = 34 + i * 5;
                var kind = i == 0 ? CrossingKind.RopeBridge : i == 1 ? CrossingKind.Ferry : CrossingKind.BuiltBridge;
                foreach (int side in new[] { 0, 1 })
                {
                    int cx = side == 0 ? x : 95 - x, cy = side == 0 ? y : 95 - y;
                    var row = rows[cy].ToCharArray(); row[cx] = '2'; rows[cy] = new string(row);
                    crossings.Add(new CrossingDefinition { id = crossings.Count, kind = kind, fromX = cx - 1, fromY = cy,
                        toX = cx + 1, toY = cy, enabled = kind != CrossingKind.BuiltBridge });
                }
            }
            return new RelayMapData { mapVersion = "map-v1", width = 96, height = 96, rows = rows, sites = sites.ToArray(), crossings = crossings.ToArray() };
        }
    }

    [Serializable]
    public sealed class RelayDuelState
    {
        public int attackerSide = 0, defenderSide = 1, holdStartedTick = -1, heldTicks, winnerSide = -1;
        public bool attackerPresent, attackerConnected, defenderConnected;
        public RelayDuelState Copy() { return (RelayDuelState)MemberwiseClone(); }
    }
}
