using System;

namespace TuringSignalRelay
{
    public static class RelayDuelSystem
    {
        public static void Step(RelayState state, RelayMapData map)
        {
            var duel = state.duel;
            if (duel == null) throw new InvalidOperationException("Missing decisive state.");
            duel.attackerPresent = state.units.Exists(unit => unit.side == 0 && unit.x >= 47 && unit.x <= 48 && unit.y >= 47 && unit.y <= 48);
            duel.attackerConnected = Array.Exists(map.sites, site => site.kind == "hub" && RadioNetwork.Covering(state, 0, site.x, site.y) != null);
            duel.defenderConnected = Array.Exists(map.sites, site => site.kind == "hub" && RadioNetwork.Covering(state, 1, site.x, site.y) != null);
            if (duel.attackerPresent && duel.attackerConnected && !duel.defenderConnected)
            {
                if (duel.holdStartedTick < 0) duel.holdStartedTick = state.tick;
                duel.heldTicks = state.tick - duel.holdStartedTick;
                if (duel.heldTicks >= RelayDuelDefinition.HoldTicks) duel.winnerSide = 0;
            }
            else { duel.holdStartedTick = -1; duel.heldTicks = 0; }
            // Completing the 10-second objective on the final tick takes precedence over timeout.
            if (duel.winnerSide < 0 && state.tick >= RelayDuelDefinition.DurationTicks) duel.winnerSide = 1;
            state.completed = duel.winnerSide >= 0;
        }
    }
}
