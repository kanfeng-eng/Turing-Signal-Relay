using System.Collections.Generic;

namespace TuringSignalRelay
{
    public static class RelayFrontlineSystem
    {
        public static void Step(RelayState state, List<string> events)
        {
            foreach (var objective in state.frontline)
            {
                if (objective.winnerSide >= 0 || state.tick < objective.opensTick || state.tick > objective.closesTick) continue;
                if (state.tick == objective.closesTick)
                {
                    SetProgress(objective, -1, state.tick);
                    objective.redStrength = objective.blueStrength = 0;
                    events.Add("frontline-closed lane=" + objective.lane);
                    continue;
                }
                if (state.tick == objective.opensTick) events.Add("frontline-opened lane=" + objective.lane);
                int red = 0, blue = 0;
                foreach (var unit in state.units)
                {
                    if (!objective.Contains(unit.x, unit.y) || RadioNetwork.Covering(state, unit.side, unit.x, unit.y) == null) continue;
                    if (unit.side == 0) red++; else blue++;
                }
                objective.redStrength = red; objective.blueStrength = blue;
                int leading = red > blue && red >= RelayFrontlineDefinition.MinimumUnits ? 0 :
                    blue > red && blue >= RelayFrontlineDefinition.MinimumUnits ? 1 : -1;
                int previous = objective.progressSide;
                if (leading != previous)
                {
                    SetProgress(objective, leading, state.tick);
                    if (previous >= 0) events.Add("frontline-interrupted lane=" + objective.lane + " side=" + previous);
                }
                if (leading < 0) continue;
                objective.heldTicks = state.tick - objective.holdStartedTick;
                if (objective.heldTicks < RelayFrontlineDefinition.HoldTicks) continue;
                objective.winnerSide = leading;
                objective.capturedTick = state.tick;
                FullMessageSystem.Award(state, leading, "frontline-control", objective.rewardHalfPoints, objective.id);
                events.Add("frontline-captured lane=" + objective.lane + " side=" + leading);
            }
        }

        private static void SetProgress(RelayFrontlineObjective objective, int side, int tick)
        {
            objective.progressSide = side;
            objective.holdStartedTick = side < 0 ? -1 : tick;
            objective.heldTicks = 0;
        }
    }
}
