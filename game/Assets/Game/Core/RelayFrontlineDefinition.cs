using System;
using System.Collections.Generic;

namespace TuringSignalRelay
{
    public static class RelayFrontlineDefinition
    {
        public const string FeatureSet = "relay-frontline-v3";
        public const string SeriesVersion = "signal-relay-series-3";
        public const int FirstTick = 1800, PeriodTicks = 900, WindowTicks = 750, WaveCount = 8;
        public const int MinimumUnits = 2, HoldTicks = 80;
        public const int CenterHalfPoints = 180, FlankHalfPoints = 120, FinalCenterHalfPoints = 240;

        public static RelayConfig Configuration(RelayConfig original)
        {
            var config = original.Copy();
            config.featureSet = FeatureSet;
            config.Validate();
            return config;
        }

        public static RelayFrontlineObjective[] Schedule()
        {
            var objectives = new List<RelayFrontlineObjective>();
            for (int wave = 0; wave < WaveCount; wave++)
            {
                int start = FirstTick + wave * PeriodTicks;
                void Add(string lane, int minX, int maxX, int reward)
                {
                    objectives.Add(new RelayFrontlineObjective { id = 500 + objectives.Count, lane = lane,
                        minX = minX, maxX = maxX, minY = 45, maxY = 50, opensTick = start,
                        closesTick = start + WindowTicks, rewardHalfPoints = reward });
                }
                if (wave % 2 == 0) Add("center", 45, 50, wave == 6 ? FinalCenterHalfPoints : CenterHalfPoints);
                else { Add("west", 35, 39, FlankHalfPoints); Add("east", 56, 60, FlankHalfPoints); }
            }
            return objectives.ToArray();
        }
    }

    [Serializable]
    public sealed class RelayFrontlineObjective
    {
        public int id, minX, maxX, minY, maxY, opensTick, closesTick, rewardHalfPoints;
        public string lane;
        public int redStrength, blueStrength;
        public int progressSide = -1, holdStartedTick = -1, heldTicks;
        public int winnerSide = -1, capturedTick = -1;

        public bool Contains(int x, int y) { return x >= minX && x <= maxX && y >= minY && y <= maxY; }
        public bool InWindow(int tick) { return tick >= opensTick && tick < closesTick; }
        public RelayFrontlineObjective Copy() { return (RelayFrontlineObjective)MemberwiseClone(); }
    }
}
