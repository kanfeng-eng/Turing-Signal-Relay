namespace TuringSignalRelay;

/// <summary>
/// EngineNext holds a single authoritative match state, advancing it in explicit,
/// deterministic phases. The serialized DTOs, signatures and hashes remain R3-compatible.
/// </summary>
public sealed class RelayMatchEngine
{
    private readonly RelayConfig settings;
    private readonly RelayMap terrain;
    private readonly RelayMapData layout;
    private readonly FullRuleSystem workshop;
    private readonly RelayState frame = new();

    public int Tick => frame.tick;
    public bool Completed => frame.completed;
    public string MapHash => terrain.Hash;
    public RelayConfig Config => settings.Copy();
    public RelayMapData MapData => terrain.Export();

    public RelayMatchEngine(RelayConfig settings, RelayMapData definition)
    {
        ArgumentNullException.ThrowIfNull(settings);
        settings.Validate();
        this.settings = settings.Copy();
        if (this.settings.parameters != null) frame.ruleParameters = this.settings.parameters.Copy();
        terrain = new(definition);
        terrain.Grid.Parameters = frame.ruleParameters;
        layout = terrain.Export();
        foreach (var site in layout.sites.Where(x => x.kind is "depot" or "central-depot"))
            frame.resources.Add(new() { id = site.id, side = site.side, x = site.x, y = site.y });

        SpawnRosters();
        if (this.settings.FullRules())
        {
            workshop = new(layout);
            workshop.Initialize(frame);
        }
        if (this.settings.IsDuel()) frame.duel = new();
        if (this.settings.IsFrontline()) frame.frontline = RelayFrontlineDefinition.Schedule();
    }

    private void SpawnRosters()
    {
        var r = frame.ruleParameters;
        var roles = Enumerable.Repeat(UnitRole.Communicator, r.communicatorCount)
            .Concat(Enumerable.Repeat(UnitRole.Engineer, r.engineerCount))
            .Concat(Enumerable.Repeat(UnitRole.Transporter, r.transporterCount)).ToArray();
        for (int side = 0; side < 2; side++)
        {
            var home = terrain.Headquarters(side);
            for (int i = 0; i < roles.Length; i++)
                frame.units.Add(new() { id = 100 * side + i, side = side, x = home.x, y = home.y, role = roles[i] });
        }
    }

    public RelayState GetSnapshot() => frame.Copy();
    public string StateHash() => RelayStateHash.Compute(settings, MapHash, frame);

    public void Step(RelayCommandBatch red, RelayCommandBatch blue)
    {
        if (Completed) throw new InvalidOperationException("Match already completed.");
        // Both envelopes must pass before touching the frame.
        TickOrders.CheckEnvelope(red, expectedSide: 0, Tick);
        TickOrders.CheckEnvelope(blue, expectedSide: 1, Tick);
        frame.tick++;
        if (workshop != null) (frame.eventFocusUnitId, frame.eventFocusMessageId) = (-1, -1);
        if (frame.frontline != null) FullMessageSystem.ExpireLateDispatches(frame);

        var orders = new TickOrders(terrain, layout, frame, workshop);
        var orderResults = orders.Receive(red, blue);
        var events = new List<string>();
        AdvanceEconomy(events);
        MovementSystem.Step(terrain, frame);
        if (workshop != null) RadioNetwork.Rebuild(frame, layout);
        orders.CompleteDispatchTasks(events);
        AdvanceObjectives(orderResults, events);
        frame.commandResults = orderResults.ToArray();
        frame.events = events.ToArray();

        frame.completed = Tick == settings.durationTicks;
        if (settings.IsDuel()) RelayDuelSystem.Step(frame, layout);
    }

    private void AdvanceEconomy(List<string> events)
    {
        if (workshop == null)
        {
            PlainMessageSystem.Spawn(frame, terrain.Reports(0), settings.seed);
            return;
        }
        workshop.Refresh(frame, settings.seed, events);
        workshop.CompleteTasks(frame, events);
        terrain.SynchronizeBridges(frame.bridges);
    }

    private void AdvanceObjectives(List<RelayCommandResult> orderResults, List<string> events)
    {
        foreach (var m in frame.messages)
        {
            if (m.carrierId < 0) continue;
            var carrier = frame.units.Find(u => u.id == m.carrierId);
            (m.x, m.y) = (carrier.x, carrier.y);
        }
        if (workshop == null) return;
        FullMessageSystem.ProcessNetwork(frame);
        if (frame.frontline != null) RelayFrontlineSystem.Step(frame, events);
        if (Tick == 9000) workshop.FinalizeScores(frame);
        foreach (var accepted in orderResults.Where(x => x.accepted && x.action == "suppress"))
            events.Add("suppress unit=" + accepted.unitId);
    }

    public RelayObservation GetObservation(int side) =>
        TickProjection.ForSide(settings, terrain, layout, frame, workshop, side);
}

internal sealed class TickOrders(RelayMap terrain, RelayMapData layout, RelayState state, FullRuleSystem workshop)
{
    private bool Full => workshop != null;

    internal static void CheckEnvelope(RelayCommandBatch batch, int expectedSide, int tick)
    {
        if (batch == null) return;
        if (batch.protocolVersion != 2 || batch.type != "relay-commands" || batch.side != expectedSide ||
            batch.tick != tick || batch.actions == null || batch.actions.Length > 128 ||
            Array.Exists(batch.actions, x => x == null))
            throw new ArgumentException("Invalid command envelope for side " + expectedSide);
    }

    internal List<RelayCommandResult> Receive(RelayCommandBatch red, RelayCommandBatch blue)
    {
        var results = new List<RelayCommandResult>();
        bool blueStarts = Full && state.tick % 2 == 1;
        Accept(blueStarts ? blue : red, results);
        Accept(blueStarts ? red : blue, results);
        return results;
    }

    private static RelayCommandResult Result(int side, RelayCommand c, string problem) =>
        new() { side = side, unitId = c.unitId, action = c.action, reason = problem ?? "accepted",
            accepted = problem == null };

    private void Accept(RelayCommandBatch batch, List<RelayCommandResult> results)
    {
        if (batch == null) return;
        int side = batch.side;
        if (Full)
        {
            var first = new SortedDictionary<int, RelayCommand>();
            foreach (var c in batch.actions)
                if (!first.TryAdd(c.unitId, c))
                    results.Add(Result(side, c, "duplicate-unit-command"));
            // The historical full engine reports duplicate rows before dispatching
            // the surviving commands in numeric unit order.
            foreach (var c in first.Values)
                results.Add(Result(side, c, ApplyOwned(side, c)));
        }
        else
        {
            var used = new HashSet<int>();
            foreach (var c in batch.actions)
                results.Add(Result(side, c, used.Add(c.unitId) ? ApplyOwned(side, c) : "duplicate-unit-command"));
        }
    }

    private string ApplyOwned(int side, RelayCommand c)
    {
        var u = state.units.Find(x => x.side == side && x.id == c.unitId);
        if (u == null) return "unit-not-owned";
        string rejection = Apply(u, c);
        if (rejection == null && Full) FullRuleSystem.AfterAccepted(u, c.action);
        return rejection;
    }

    private string Apply(RelayUnit u, RelayCommand c)
    {
        if (Full && workshop.TryStart(state, u, c, out string fullReject)) return fullReject;
        if (c.action == "moveTo") return MovementSystem.MoveTo(terrain, u, c.x, c.y);
        if (c.action == "wait")
        {
            if (c.ticks is < 1 or > 9000) return "invalid-wait-duration";
            if (u.task != "wait" || u.taskDuration != c.ticks) MovementSystem.Wait(u, state.tick, c.ticks);
            return null;
        }
        if (!IsDispatch(c.action)) return "unsupported-action";
        if (u.edgeCompleteTick > 0) return "unit-in-transit";
        var error = CanScheduleDispatch(u, c);
        if (error != null) return error;
        if (u.task == c.action && (u.actionMessageId, u.actionTargetUnitId) == (c.messageId, c.targetUnitId))
            return null;
        (u.task, u.taskUntilTick, u.taskDuration) = (c.action, state.tick + 1, 1);
        (u.actionMessageId, u.actionTargetUnitId) = (c.messageId, c.targetUnitId);
        u.path = Array.Empty<RelayCell>();
        u.pathIndex = u.blockedTicks = 0;
        u.waitingSinceTick = -1;
        return null;
    }

    private string CanScheduleDispatch(RelayUnit u, RelayCommand c)
    {
        if (c.action == "loadMsg")
            return Full ? FullMessageSystem.ValidateLoad(state, u, c.messageId, layout)
                : PlainMessageSystem.ValidateLoad(state, u, c.messageId);
        if (c.action == "deliverMsg")
        {
            if (Full) return workshop.ValidateMessageSubmission(state, u);
            if (!AtHome(u)) return "not-at-headquarters";
            return u.messageIds.Count == 0 ? "no-carried-message" : null;
        }

        var receiver = Unit(c.targetUnitId);
        // Keep the frozen start-vs-completion distinction: start checks the SDK/default
        // cargo limit; completion rechecks the match's selected rule parameters.
        if (receiver == null || receiver.id == u.id ||
            (receiver.side, receiver.x, receiver.y) != (u.side, u.x, u.y) ||
            !u.messageIds.Contains(c.messageId) || receiver.messageIds.Count >= PlainMessageSystem.Capacity(receiver) ||
            (Full && receiver.materials + receiver.reservedMaterials > 0)) return "invalid-transfer";
        return null;
    }

    private RelayUnit Unit(int id) => state.units.Find(x => x.id == id);

    private bool AtHome(RelayUnit u)
    {
        var home = terrain.Headquarters(u.side);
        return (u.x, u.y) == (home.x, home.y);
    }

    private static bool IsDispatch(string task) => task is "loadMsg" or "deliverMsg" or "transferMsg";

    internal void CompleteDispatchTasks(List<string> events)
    {
        foreach (var u in state.units)
        {
            string action = u.task;
            if (!IsDispatch(action) || u.taskUntilTick > state.tick) continue;
            string error;
            if (action == "loadMsg")
                error = Full ? FullMessageSystem.Load(state, u, u.actionMessageId, layout)
                    : PlainMessageSystem.Load(state, u, u.actionMessageId);
            else if (action == "transferMsg")
            {
                var receiver = Unit(u.actionTargetUnitId);
                error = Full && receiver != null && receiver.materials + receiver.reservedMaterials > 0
                    ? "message-capacity" : PlainMessageSystem.Transfer(state, u, receiver, u.actionMessageId);
            }
            else if (Full) error = workshop.SubmitMessages(state, u);
            else if (AtHome(u))
            {
                PlainMessageSystem.Deliver(state, u);
                error = null;
            }
            else error = "not-at-headquarters";
            events.Add(action + " unit=" + u.id + " " + (error ?? "completed"));
            u.task = "idle";
            (u.actionMessageId, u.actionTargetUnitId) = (-1, -1);
        }
    }
}

internal static class TickProjection
{
    internal static RelayObservation ForSide(RelayConfig rules, RelayMap map, RelayMapData layout,
        RelayState state, FullRuleSystem workshop, int side)
    {
        if (side is < 0 or > 1) throw new ArgumentOutOfRangeException(nameof(side));
        bool full = workshop != null;

        bool Visible(int x, int y) => VisibilitySystem.Visible(map, state, side, x, y);
        bool StoreVisible(RelayResource r) => full
            ? workshop.ResourceCells(r).Any(c => Visible(c.x, c.y)) : Visible(r.x, r.y);
        bool BridgeVisible(RelayBuiltBridge b)
        {
            var cross = Array.Find(layout.crossings, c => c.id == b.crossingId);
            return Visible((cross.fromX + cross.toX) / 2, (cross.fromY + cross.toY) / 2);
        }

        var own = state.units.Where(u => u.side == side).Select(u => u.Copy()).ToArray();
        if (full)
            foreach (var u in own)
                (u.path, u.pathIndex) = (Array.Empty<RelayCell>(), 0);
        var enemy = state.units.Where(u => u.side != side && Visible(u.x, u.y)).Select(u => new RelayUnit {
            id = u.id, side = u.side, x = u.x, y = u.y, role = u.role, stationActive = u.stationActive,
            task = u.stationActive && state.tick < u.suppressedUntilTick ? "suppressed-station" : "observed",
        }).ToArray();
        return new RelayObservation {
            tick = state.tick, side = side, completed = state.completed,
            duel = state.duel?.Copy(), frontline = state.frontline?.Select(x => x.Copy()).ToArray(),
            rulesVersion = rules.rulesVersion, featureSet = rules.featureSet, mapHash = map.Hash,
            scoreHalfPoints = (int[])state.scoreHalfPoints.Clone(), units = own, visibleEnemies = enemy,
            messages = state.messages.Where(m => m.side == side).Select(m => m.Copy()).ToArray(),
            resources = state.resources.Where(s => s.side == side || StoreVisible(s)).Select(s => s.Copy()).ToArray(),
            nodes = state.nodes.Where(n => n.side == side).Select(n => n.Copy()).ToArray(),
            links = state.links.Where(l => state.nodes.Exists(n => n.id == l.from && n.side == side)).Select(l => l.Copy()).ToArray(),
            stations = state.stations.Where(n => n.side == side || Visible(n.x, n.y)).Select(n =>
                n.side == side ? n.Copy() : new RelayFixedStation { id = n.id, side = n.side, x = n.x, y = n.y }).ToArray(),
            bridges = state.bridges.Where(b => b.side == side || BridgeVisible(b)).Select(b => b.Copy()).ToArray(),
            hubMaterials = full ? [side == 0 ? state.hubMaterials[0] : -1, side == 1 ? state.hubMaterials[1] : -1] : new int[2],
            weather = state.weather,
        };
    }
}
