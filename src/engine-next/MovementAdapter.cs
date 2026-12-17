namespace TuringSignalRelay;

/// <summary>EngineNext per-tick movement arbitration over the unchanged wire-state types.</summary>
public static class MovementSystem
{
    private static GridPosition Cell(int x, int y) => new(x, y);
    private static RelayCell[] WireRoute(GridPosition[] cells) =>
        cells.Select(c => new RelayCell(c.X, c.Y)).ToArray();
    private static bool InFlight(RelayUnit unit) => unit.edgeCompleteTick > 0;

    public static string MoveTo(RelayMap map, RelayUnit unit, int x, int y)
    {
        if (unit.task == "move" && (unit.targetX, unit.targetY) == (x, y)) return null;
        // A retarget does not teleport or cancel a previously granted movement interval.
        var origin = InFlight(unit) ? Cell(unit.edgeX, unit.edgeY) : Cell(unit.x, unit.y);
        if (!GridPathfinder.TryFind(map.Grid, origin, Cell(x, y), unit.role, unit.side, null, out var route, out _))
            return "unreachable-target";
        unit.task = "move";
        (unit.targetX, unit.targetY) = (x, y);
        ResetRequest(unit, WireRoute(route));
        unit.taskDuration = 0;
        return null;
    }

    public static void Wait(RelayUnit unit, int tick, int duration)
    {
        unit.task = "wait";
        unit.taskDuration = duration;
        unit.taskUntilTick = Math.Max(tick, unit.edgeCompleteTick) + duration;
        ResetRequest(unit, Array.Empty<RelayCell>());
    }

    private static void ResetRequest(RelayUnit unit, RelayCell[] route)
    {
        unit.path = route;
        unit.pathIndex = unit.blockedTicks = 0;
        unit.waitingSinceTick = -1;
        unit.actionMessageId = unit.actionTargetUnitId = -1;
    }

    private static void CompleteArrivals(IEnumerable<RelayUnit> units, int tick)
    {
        foreach (var actor in units)
        {
            if (InFlight(actor) && actor.edgeCompleteTick <= tick)
            {
                (actor.x, actor.y) = (actor.edgeX, actor.edgeY);
                actor.edgeCompleteTick = 0;
                actor.crossingId = -1;
                if (actor.pathIndex < actor.path.Length)
                {
                    RelayCell expected = actor.path[actor.pathIndex];
                    if ((actor.x, actor.y) == (expected.x, expected.y)) actor.pathIndex++;
                }
            }
            if (actor.task == "wait" && tick >= actor.taskUntilTick) actor.task = "idle";
        }
    }

    public static void Step(RelayMap map, RelayState state)
    {
        int now = state.tick;
        CompleteArrivals(state.units, now);
        var grants = new TickReservations(map, state.units);
        // R3 tie order: longest wait, alternating designated side, then numeric unit ID.
        var queue = state.units.Where(a => a.task == "move" && !InFlight(a))
            .OrderBy(a => a.waitingSinceTick < 0 ? now : a.waitingSinceTick)
            .ThenBy(a => a.side != now % 2)
            .ThenBy(a => a.id).ToArray();
        foreach (var actor in queue)
        {
            if ((actor.x, actor.y) == (actor.targetX, actor.targetY))
            {
                actor.task = "idle";
                actor.path = Array.Empty<RelayCell>();
                actor.pathIndex = actor.blockedTicks = 0;
                actor.waitingSinceTick = -1;
                continue;
            }
            if (actor.pathIndex >= actor.path.Length) continue;
            RelayCell next = actor.path[actor.pathIndex];
            var destination = Cell(next.x, next.y);
            var crossing = map.Crossing(actor.x, actor.y, next.x, next.y);
            if (crossing != null)
            {
                if (actor.waitingSinceTick < 0) actor.waitingSinceTick = now;
                if (grants.CrossingGranted(crossing.id) ||
                    (crossing.kind == CrossingKind.Ferry && !RelayMap.FerryOpen(now, state.ruleParameters)))
                    continue; // Crossing queues never accumulate occupied-cell replanning ticks.
            }
            if (grants.OccupiedByOther(destination, actor.id))
            {
                actor.blockedTicks++;
                if (actor.blockedTicks >= state.ruleParameters.replanTicks)
                {
                    if (GridPathfinder.TryFind(map.Grid, Cell(actor.x, actor.y), Cell(actor.targetX, actor.targetY),
                            actor.role, actor.side, grants.BlockedFor(actor.id), out var diversion, out _))
                    {
                        actor.path = WireRoute(diversion);
                        actor.pathIndex = 0;
                        actor.waitingSinceTick = -1;
                    }
                    actor.blockedTicks = 0; // Even a failed detour restarts the blocked counter.
                }
                continue;
            }
            int length = crossing == null
                ? GridPathfinder.EnterTicks(map.Grid.At(destination), actor.role, state.ruleParameters)
                : GridPathfinder.CrossingTicks(crossing.kind, actor.role, state.ruleParameters);
            (actor.edgeX, actor.edgeY) = (destination.X, destination.Y);
            actor.edgeCompleteTick = now + length;
            actor.crossingId = crossing?.id ?? -1;
            actor.blockedTicks = 0;
            actor.waitingSinceTick = -1;
            grants.MarkDestination(actor);
        }
    }

    /// <summary>
    /// Current cells and already granted destinations reserve exclusive cells until the global
    /// arrival step of a later tick. Site cells remain shareable; bridge/ferry grants do not.
    /// Grants are visible to subsequent actors in this same tick.
    /// </summary>
    private sealed class TickReservations
    {
        private readonly RelayMap map;
        private readonly Dictionary<GridPosition, HashSet<int>> occupied = new();
        private readonly HashSet<int> crossings = new();

        public TickReservations(RelayMap map, IEnumerable<RelayUnit> units)
        {
            this.map = map;
            foreach (var unit in units)
            {
                Include(Cell(unit.x, unit.y), unit.id);
                MarkDestination(unit);
            }
        }

        private void Include(GridPosition position, int id)
        {
            if (map.SharedCell(position.X, position.Y)) return;
            if (!occupied.TryGetValue(position, out var owners))
                occupied[position] = owners = new();
            owners.Add(id);
        }

        public void MarkDestination(RelayUnit unit)
        {
            if (!InFlight(unit)) return;
            Include(Cell(unit.edgeX, unit.edgeY), unit.id);
            crossings.Add(unit.crossingId);
        }

        private static bool Other(HashSet<int> owners, int id) =>
            owners.Count > 1 || !owners.Contains(id);

        public bool OccupiedByOther(GridPosition cell, int id) =>
            occupied.TryGetValue(cell, out var owners) && Other(owners, id);

        public bool CrossingGranted(int id) => crossings.Contains(id);

        public HashSet<int> BlockedFor(int id) =>
            occupied.Where(x => Other(x.Value, id)).Select(x => 96 * x.Key.Y + x.Key.X).ToHashSet();
    }
}
