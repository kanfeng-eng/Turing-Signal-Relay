using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TuringSignalRelay;

internal static class DuelChecks
{
    internal static void Run(RelayConfig normal, RelayMapData normalMap, string output)
    {
        int count = 0;
        void Check(bool value, string name) { if (!value) throw new Exception("DUEL_CHECK_FAILED " + name); count++; }
        var config = RelayDuelDefinition.Configuration(normal);
        var map = RelayDuelDefinition.Map();
        var definition = new RelayMap(map);
        Check(definition.Headquarters(0).x == 37 && definition.Headquarters(1).x == 58, "compact symmetrical map");
        RelayRecording Run(bool redMoves, bool blueMoves)
        {
            var engine = new RelayMatchEngine(config, map);
            var record = new RelayRecording { config = config, map = map, mapHash = engine.MapHash, initialStateHash = engine.StateHash() };
            var frames = new List<RelayRecordedTick>();
            while (!engine.Completed)
            {
                RelayCommandBatch Commands(int side, bool active)
                {
                    if (!active) return null;
                    var actions = new List<RelayCommand>();
                    foreach (var unit in engine.GetObservation(side).units)
                    {
                        if (unit.id % 100 > 1) continue;
                        int x = unit.id % 100 == 0 ? 42 : 47, y = x;
                        if (side == 1) { x = 95 - x; y = 95 - y; }
                        actions.Add(unit.x == x && unit.y == y ? new RelayCommand { unitId = unit.id, action = "setupStation" } :
                            new RelayCommand { unitId = unit.id, action = "moveTo", x = x, y = y });
                    }
                    return new RelayCommandBatch { protocolVersion = 2, type = "relay-commands", tick = engine.Tick, side = side, actions = actions.ToArray() };
                }
                var red = Commands(0, redMoves); var blue = Commands(1, blueMoves);
                engine.Step(red, blue);
                var batches = new List<RelayCommandBatch>(); if (red != null) batches.Add(red); if (blue != null) batches.Add(blue);
                frames.Add(new RelayRecordedTick { tick = engine.Tick, batches = batches.ToArray(), stateHash = engine.StateHash() });
            }
            record.frames = frames.ToArray();
            return record;
        }
        var idle = Run(false, false); var idleEngine = RelayReplay.Verify(idle);
        Check(idle.frames.Length == 1800 && idleEngine.GetSnapshot().duel.winnerSide == 1, "idle always ends with defense win");
        var attack = Run(true, false); var attackEngine = RelayReplay.Verify(attack);
        Check(attack.frames.Length < 1800 && attackEngine.GetSnapshot().duel.winnerSide == 0, "real movement and chain can win early");
        var both = Run(true, true); var bothEngine = RelayReplay.Verify(both);
        Check(both.frames.Length == 1800 && bothEngine.GetSnapshot().duel.winnerSide == 1, "identical active strategies cannot draw");
        Directory.CreateDirectory(output);
        Program.Write(Path.Combine(output, "duel-attack.replay.json"), attack);
        Program.Write(Path.Combine(output, "duel-defense.replay.json"), both);

        RelayState Ready(int tick)
        {
            var state = new RelayState { tick = tick, duel = new RelayDuelState { holdStartedTick = 1700 } };
            state.units.Add(new RelayUnit { side = 0, x = 47, y = 47 });
            state.nodes.Add(new RelayRadioNode { side = 0, x = 47, y = 47, active = true, connectedToHome = true, radius = 9 });
            return state;
        }
        var before = Ready(1799); RelayDuelSystem.Step(before, map);
        Check(!before.completed && before.duel.heldTicks == 99, "99 ticks not enough");
        var exact = Ready(1800); RelayDuelSystem.Step(exact, map);
        Check(exact.completed && exact.duel.winnerSide == 0, "objective on deadline wins before timeout");
        var contested = Ready(1750); contested.nodes.Add(new RelayRadioNode { side = 1, x = 47, y = 47, radius = 9, active = true, connectedToHome = true });
        RelayDuelSystem.Step(contested, map);
        Check(contested.duel.holdStartedTick == -1 && contested.duel.heldTicks == 0, "defense connection resets progress");
        contested.nodes.RemoveAt(1); contested.tick++; RelayDuelSystem.Step(contested, map);
        Check(contested.duel.holdStartedTick == 1751 && contested.duel.heldTicks == 0, "reconnection requires new full hold");
        var nobody = Ready(1800); nobody.units.Clear(); RelayDuelSystem.Step(nobody, map);
        Check(nobody.duel.winnerSide == 1, "network alone cannot win");
        var cut = Ready(1750); cut.nodes.Clear(); RelayDuelSystem.Step(cut, map);
        Check(cut.duel.holdStartedTick == -1, "attacker link loss resets progress");

        RelayGameOutcome Normal(int side) => new RelayGameOutcome { teamBySide = new[] { side, 1 - side }, result = new RelayResult {
            config = normal, mapHash = new RelayMap(normalMap).Hash, finalSnapshot = new RelayState { completed = true } } };
        var first = Normal(0); var second = Normal(1);
        Check(RelaySeries.Aggregate(first, second).status == "needs-decisive-stage", "normal tie does not publish a draw");
        RelayGameOutcome Duel(RelayMatchEngine engine, int team) => new RelayGameOutcome { teamBySide = new[] { team, 1 - team }, result = RelayScenario.Result(engine) };
        foreach (int team in new[] { 0, 1 })
        {
            var won = RelaySeries.Aggregate(first, second, team, Duel(attackEngine, team));
            Check(won.status == "completed" && won.winnerTeam == team && won.decision == "decisive-attack", "attacking team mapping");
            var held = RelaySeries.Aggregate(first, second, team, Duel(bothEngine, team));
            Check(held.status == "completed" && held.winnerTeam == 1 - team && held.decision == "decisive-defense", "defending team mapping");
        }
        Check(RelaySeries.Aggregate(first, second, decisiveRequired: false).decision == "draw", "legacy results retain original rules");
        var failed = Duel(attackEngine, 0); failed.forfeit = true; failed.faultSide = 0;
        Check(RelaySeries.Aggregate(first, second, 0, failed).winnerTeam == 1, "decisive participant fault loses");
        failed.faultSide = 2;
        Check(RelaySeries.Aggregate(first, second, 0, failed).status == "both-forfeit", "both faults are not awarded a win");
        var truncated = new RelayRecording { config = attack.config, map = attack.map, mapHash = attack.mapHash, initialStateHash = attack.initialStateHash,
            frames = new ArraySegment<RelayRecordedTick>(attack.frames, 0, attack.frames.Length - 1).ToArray() };
        bool rejected = false; try { RelayReplay.Verify(truncated); } catch (ArgumentException) { rejected = true; }
        Check(rejected, "truncated decisive replay rejected");
        Console.WriteLine("DUEL_CHECKS_PASSED cases=" + count + " attackTicks=" + attack.frames.Length + " defenseTicks=" + both.frames.Length);
    }
}
