using System;
using System.Collections.Generic;
using System.Linq;
using TuringSignalRelay;

internal static class FrontlineChecks
{
    internal static void Run(RelayConfig classic, RelayMapData map, string output)
    {
        int checks = 0;
        void Check(bool value, string name)
        {
            if (!value) throw new Exception("FRONTLINE_CHECK_FAILED " + name);
            checks++;
        }

        var config = RelayFrontlineDefinition.Configuration(classic);
        var schedule = RelayFrontlineDefinition.Schedule();
        Check(schedule.Length == 12 && schedule.Sum(zone => zone.rewardHalfPoints) == 1740 &&
            schedule.GroupBy(zone => zone.opensTick).Count() == 8, "eight windows and finite objective points");
        Check(schedule.All(zone => zone.closesTick < config.durationTicks &&
            schedule.Any(other => other.opensTick == zone.opensTick && other.rewardHalfPoints == zone.rewardHalfPoints &&
                other.minX == 95 - zone.maxX && other.maxX == 95 - zone.minX && other.minY == 95 - zone.maxY)),
            "mirrored regions and scoring");
        var center = schedule[0];
        var state = new RelayState { frontline = new[] { center } };
        state.units.AddRange(new[] { Unit(0, 46, 47), Unit(1, 46, 48), Unit(100, 49, 47), Unit(101, 53, 48) });
        state.nodes.AddRange(new[] { Node(0, 46, 47), Node(1, 49, 47) });
        var events = new List<string>();
        void Step(int tick) { state.tick = tick; RelayFrontlineSystem.Step(state, events); }
        int start = center.opensTick, hold = RelayFrontlineDefinition.HoldTicks;
        Step(start - 1);
        Check(center.progressSide == -1 && state.ledger.Count == 0, "closed territory cannot score");
        Step(start);
        Check(center.progressSide == 0 && center.heldTicks == 0 && center.redStrength == 2 && center.blueStrength == 1,
            "two connected units beat one and begin holding");
        Step(start + hold - 1);
        Check(center.winnerSide == -1 && center.heldTicks == hold - 1, "full hold required");
        state.units[3].x = 49;
        Step(start + hold);
        Check(center.winnerSide == -1 && center.heldTicks == 0 && center.progressSide == -1, "equal numbers stop capture at deadline");
        state.units[3].x = 53;
        Step(start + hold + 1);
        Check(center.progressSide == 0 && center.heldTicks == 0, "interrupted side starts over");
        state.units[3].x = 49;
        state.nodes[0].active = false;
        Step(start + hold + 2);
        Check(center.progressSide == 1 && center.redStrength == 0 && center.blueStrength == 2,
            "suppressed link lets opponent seize the initiative");
        Step(start + 2 * hold + 2);
        Check(center.winnerSide == 1 && state.scoreHalfPoints.SequenceEqual(new[] { 0, center.rewardHalfPoints }) &&
            state.ledger.Single().messageId == center.id, "one exclusive reward goes to controller");
        state.nodes[0].active = true; state.nodes[1].connectedToHome = false;
        Step(start + 2 * hold + 3);
        Check(state.ledger.Count == 1 && center.winnerSide == 1, "captured wave cannot be farmed repeatedly");
        var closing = RelayFrontlineDefinition.Schedule()[0];
        state.frontline = new[] { closing };
        Step(closing.closesTick - hold);
        Step(closing.closesTick);
        Check(closing.winnerSide == -1 && closing.heldTicks == 0 && state.ledger.Count == 1, "closing tick cannot award expired objective");
        Check(events.Any(e => e.StartsWith("frontline-interrupted", StringComparison.Ordinal)), "contestation is recorded");

        var engine = new RelayMatchEngine(config, map);
        var frames = new List<RelayRecordedTick>();
        string startHash = engine.StateHash();
        while (!engine.Completed)
        {
            engine.Step(null, null);
            frames.Add(new RelayRecordedTick { tick = engine.Tick, stateHash = engine.StateHash() });
        }
        var final = engine.GetSnapshot();
        Check(final.scoreHalfPoints.SequenceEqual(new[] { 0, 0 }), "idle no longer scores passive dispatches");
        Check(final.messages.TrueForAll(m => m.kind != "urgent" && m.kind != "assault"), "competitive objectives replace duplicated public rewards");
        Check(final.messages.Find(m => m.kind == "plain").expired, "private dispatch expires after late window");
        var classicEngine = new RelayMatchEngine(classic, map);
        while (!classicEngine.Completed) classicEngine.Step(null, null);
        var previous = classicEngine.GetSnapshot().scoreHalfPoints;
        Check(previous[0] > 0 && previous[0] == previous[1], "legacy passive scores remain reproducible");
        var publicState = engine.GetObservation(0).frontline;
        publicState[0].winnerSide = 0;
        Check(engine.GetSnapshot().frontline[0].winnerSide == -1, "observation is a copy of public objective state");
        var replay = new RelayRecording { config = config, map = map, mapHash = engine.MapHash,
            initialStateHash = startHash, frames = frames.ToArray() };
        Check(RelayReplay.Verify(replay).StateHash() == engine.StateHash(), "complete deterministic frontline replay");

        var messageState = new RelayState { frontline = schedule, tick = 1100 };
        var carrier = Unit(0, 8, 8);
        carrier.messageIds.Add(1);
        messageState.units.Add(carrier);
        var message = new RelayMessage { id = 1, side = 0, createdTick = 200, deadlineTicks = 600, carrierId = 0 };
        messageState.messages.Add(message);
        FullMessageSystem.ExpireLateDispatches(messageState);
        Check(!message.expired && carrier.messageIds.Count == 1, "last grace tick is deliverable");
        messageState.tick++;
        FullMessageSystem.ExpireLateDispatches(messageState);
        Check(message.expired && carrier.messageIds.Count == 0 && !FullMessageSystem.Deliver(messageState, message), "expired cargo removed before delivery");

        RelayGameOutcome Game(int side, int red, int blue, int capturedSide) => new RelayGameOutcome {
            teamBySide = new[] { side, 1 - side }, result = new RelayResult { config = config, mapHash = engine.MapHash,
                finalSnapshot = new RelayState { completed = true, scoreHalfPoints = new[] { red, blue },
                    ledger = new List<RelayScoreEntry> { new RelayScoreEntry { side = capturedSide, reason = "frontline-control" } } } } };
        var series = RelaySeries.Aggregate(Game(0, 300, 200, 0), Game(1, 300, 200, 1));
        Check(series.seriesRulesVersion == RelayFrontlineDefinition.SeriesVersion && series.decision == "frontline-captures" &&
            series.winnerTeam == 0 && series.frontlineCaptures.SequenceEqual(new[] { 2, 0 }), "capture tiebreak follows the team across sides");
        Check(RelaySeries.Aggregate(Game(0, 300, 200, 0), Game(1, 300, 200, 0)).status == "needs-decisive-stage", "exact ties still trigger attack and defense");
        System.IO.Directory.CreateDirectory(output);
        Program.Write(System.IO.Path.Combine(output, "frontline-idle.replay.json"), replay);
        Console.WriteLine("FRONTLINE_CHECKS_PASSED cases=" + checks + " classicIdleHalf=" + previous[0] + " newIdleHalf=" + final.scoreHalfPoints[0]);
    }

    private static RelayUnit Unit(int id, int x, int y) => new RelayUnit { id = id, side = id / 100, x = x, y = y };
    private static RelayRadioNode Node(int side, int x, int y) => new RelayRadioNode {
        id = side, side = side, x = x, y = y, radius = 8, active = true, connectedToHome = true };
}
