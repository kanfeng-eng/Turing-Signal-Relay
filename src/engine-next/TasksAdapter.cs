namespace TuringSignalRelay;

/// <summary>
/// EngineNext full-game rule facade. Calendar and stock are separated from
/// command validation and task completion; all interfaces still speak R3 DTOs.
/// </summary>
public sealed class FullRuleSystem
{
    private readonly RelayMapData map;
    private readonly WorkshopStock stock;

    public FullRuleSystem(RelayMapData definition)
    {
        map = definition;
        stock = new(definition);
    }

    public static int NextEventTick(int tick, int duration, RelayRuleParameters parameters, bool fullRules) =>
        WorldSchedule.Next(tick, duration, parameters, fullRules);

    public void Initialize(RelayState s)
    {
        stock.Prepare(s);
        RadioNetwork.Rebuild(s, map);
    }

    public void Refresh(RelayState s, int seed, List<string> events = null)
    {
        WorldSchedule.Weather(s, events);
        stock.Replenish(s);
        if (s.duel != null) return;
        int before = s.messages.Count;
        FullMessageSystem.Spawn(s, map, seed);
        for (int i = before; i < s.messages.Count; i++)
        {
            RelayMessage m = s.messages[i];
            if (m.side != 0 || m.kind == "plain") continue;
            events?.Add(m.kind + " task=" + m.id);
            if (DispatchPolicy.IsSharedContest(m)) s.eventFocusMessageId = m.id;
        }
    }

    public static int MaterialCapacity(RelayUnit u, RelayRuleParameters parameters = null)
    {
        var r = parameters ?? new();
        return u.role switch {
            UnitRole.Engineer => r.engineerMaterials,
            UnitRole.Transporter => r.transporterMaterials,
            _ => 0,
        };
    }

    public bool InHub(int x, int y) => stock.Hub(x, y);

    public bool TryStart(RelayState state, RelayUnit unit, RelayCommand command, out string error)
    {
        error = null;
        if (command.action is not ("setupStation" or "withdrawStation" or "suppress" or "buildBridge"
            or "buildRelay" or "pickup" or "unloadMaterials" or "deliverMaterials" or "transferMaterials"))
            return false;
        if (unit.edgeCompleteTick > 0)
        {
            error = "unit-in-transit";
            return true;
        }
        error = command.action switch {
            "setupStation" or "withdrawStation" or "suppress" => StartSignal(state, unit, command),
            "buildBridge" or "buildRelay" => ReserveProject(state, unit, command),
            _ => ScheduleCargo(state, unit, command),
        };
        return true;
    }

    private static string StartSignal(RelayState s, RelayUnit u, RelayCommand c)
    {
        if (u.role != UnitRole.Communicator) return "requires-communicator";
        switch (c.action)
        {
            case "setupStation":
                if (!u.stationActive && u.task != c.action)
                    Begin(u, c.action, s.tick, s.ruleParameters.stationSetupTicks);
                return null;
            case "withdrawStation":
                u.stationActive = false;
                Begin(u, "idle", s.tick, 0);
                return null;
            default:
                return Suppress(s, u, c.x, c.y);
        }
    }

    private static bool OnMap(int x, int y) => x is >= 0 and < 96 && y is >= 0 and < 96;

    private static string Suppress(RelayState s, RelayUnit u, int x, int y)
    {
        var r = s.ruleParameters;
        if (s.tick < u.suppressReadyTick ||
            !RelayGeometry.Within(u.x, u.y, x, y, r.suppressionRadius) || !OnMap(x, y))
            return "invalid-suppression";
        var mobile = s.units.Where(a => a.side != u.side && a.stationActive && (a.x, a.y) == (x, y)).ToArray();
        var fixedNodes = s.stations.Where(a => a.side != u.side && (a.x, a.y) == (x, y)).ToArray();
        if (mobile.Length + fixedNodes.Length == 0) return "no-enemy-station";
        int through = s.tick + r.suppressionTicks;
        foreach (var a in mobile) a.suppressedUntilTick = Math.Max(a.suppressedUntilTick, through);
        foreach (var a in fixedNodes) a.suppressedUntilTick = Math.Max(a.suppressedUntilTick, through);
        s.eventFocusUnitId = mobile.Length > 0 ? mobile[0].id : u.id;
        u.suppressReadyTick = s.tick + r.suppressionCooldownTicks;
        Begin(u, "idle", s.tick, 0);
        return null;
    }

    private CrossingDefinition BridgeSite(int x, int y) => Array.Find(map.crossings, v =>
        v.kind == CrossingKind.BuiltBridge && ((v.fromX + v.toX) / 2, (v.fromY + v.toY) / 2) == (x, y));

    private static bool Landing(CrossingDefinition road, int x, int y) =>
        (road.fromX, road.fromY) == (x, y) || (road.toX, road.toY) == (x, y);

    private bool ProjectSite(RelayState s, RelayUnit u, RelayCommand c)
    {
        if (!OnMap(c.x, c.y)) return false;
        if (c.action == "buildBridge")
        {
            var bridge = BridgeSite(c.x, c.y);
            return bridge != null && Landing(bridge, u.x, u.y) && !s.bridges.Exists(x => x.crossingId == bridge.id);
        }
        return (u.x, u.y) == (c.x, c.y) && map.rows[c.y][c.x] is '0' or '1' &&
            !map.sites.Any(x => (x.x, x.y) == (c.x, c.y)) &&
            !map.crossings.Any(x => Landing(x, c.x, c.y)) &&
            !s.stations.Any(x => (x.x, x.y) == (c.x, c.y));
    }

    private string ReserveProject(RelayState s, RelayUnit u, RelayCommand c)
    {
        if (u.role != UnitRole.Engineer) return "requires-engineer";
        if (u.task == c.action && (u.targetX, u.targetY) == (c.x, c.y)) return null;
        var r = s.ruleParameters;
        bool bridge = c.action == "buildBridge";
        int price = bridge ? r.bridgeCost : r.relayCost;
        if (u.materials + u.reservedMaterials < price) return "insufficient-materials";
        if (!ProjectSite(s, u, c)) return "invalid-build-site";
        if (s.units.Exists(a => a.id != u.id && a.task == c.action && (a.targetX, a.targetY) == (c.x, c.y)))
            return "site-already-reserved";
        u.materials += u.reservedMaterials;
        u.reservedMaterials = price;
        u.materials -= price;
        Begin(u, c.action, s.tick, bridge ? r.bridgeBuildTicks : r.relayBuildTicks);
        (u.targetX, u.targetY) = (c.x, c.y);
        return null;
    }

    private static int FreeCargo(RelayUnit a, RelayRuleParameters r) => MaterialCapacity(a, r) - a.materials - a.reservedMaterials;

    private static bool CanTransfer(RelayUnit sender, RelayUnit receiver, RelayRuleParameters r) =>
        receiver != null && sender.id != receiver.id &&
        (sender.x, sender.y, sender.side) == (receiver.x, receiver.y, receiver.side) &&
        sender.materials > 0 && receiver.messageIds.Count == 0 &&
        receiver.materials + receiver.reservedMaterials < MaterialCapacity(receiver, r);

    private string ScheduleCargo(RelayState s, RelayUnit u, RelayCommand c)
    {
        var r = s.ruleParameters;
        string rejection = c.action switch {
            "pickup" when u.messageIds.Count > 0 || u.materials + u.reservedMaterials >= MaterialCapacity(u, r)
                => "material-capacity",
            "pickup" when stock.Pickup(s, u) == null => "no-owned-materials-here",
            "unloadMaterials" when u.materials <= 0 || stock.Unload(s, u) == null => "cannot-unload-materials",
            "deliverMaterials" when u.materials <= 0 || s.tick < r.hubOpenTick || !stock.Hub(u.x, u.y)
                => "cannot-deliver-to-hub",
            "transferMaterials" when !CanTransfer(u, s.units.Find(a => a.id == c.targetUnitId), r)
                => "invalid-material-transfer",
            _ => null,
        };
        if (rejection != null || (u.task == c.action && u.actionTargetUnitId == c.targetUnitId)) return rejection;
        Begin(u, c.action, s.tick, 1);
        u.actionTargetUnitId = c.targetUnitId;
        return null;
    }

    private static void Begin(RelayUnit u, string action, int now, int duration)
    {
        (u.task, u.taskDuration, u.taskUntilTick) = (action, duration, now + duration);
        u.path = Array.Empty<RelayCell>();
        u.pathIndex = u.blockedTicks = 0;
        u.waitingSinceTick = -1;
        u.actionMessageId = u.actionTargetUnitId = -1;
    }

    public static void AfterAccepted(RelayUnit u, string action)
    {
        if (u.reservedMaterials > 0 && u.task is not ("buildBridge" or "buildRelay"))
        {
            u.materials += u.reservedMaterials;
            u.reservedMaterials = 0;
        }
        if (action == "moveTo") u.stationActive = false;
        if (action != "setupStation") (u.decodeMessageId, u.decodeStartedTick) = (-1, -1);
    }

    public void CompleteTasks(RelayState s, List<string> events)
    {
        int preferred = s.tick % 2;
        foreach (var u in s.units.OrderBy(a => a.side != preferred).ThenBy(a => a.id))
        {
            if (u.taskUntilTick > s.tick) continue;
            string action = u.task;
            if (!Complete(s, u, action)) continue;
            u.task = "idle";
            if (action is "buildBridge" or "buildRelay") s.eventFocusUnitId = u.id;
            events.Add(action + " unit=" + u.id + " completed");
        }
    }

    private bool Complete(RelayState s, RelayUnit u, string action)
    {
        var r = s.ruleParameters;
        switch (action)
        {
            case "setupStation": u.stationActive = true; break;
            case "buildBridge":
                var site = BridgeSite(u.targetX, u.targetY);
                s.bridges.Add(new() { crossingId = site.id, side = u.side, completedTick = s.tick });
                if (s.bridges.Count(x => x.side == u.side) <= r.bridgeScoreLimit)
                    FullMessageSystem.Award(s, u.side, "bridge-construction", r.bridgeHalfPoints);
                u.reservedMaterials = 0;
                break;
            case "buildRelay":
                s.stations.Add(new() { id = u.side * 10000 + u.targetY * 96 + u.targetX,
                    side = u.side, x = u.targetX, y = u.targetY });
                if (s.stations.Count(x => x.side == u.side) <= r.relayScoreLimit)
                    FullMessageSystem.Award(s, u.side, "relay-construction", r.relayHalfPoints);
                u.reservedMaterials = 0;
                break;
            case "pickup":
                var source = stock.Pickup(s, u);
                if (source != null && u.messageIds.Count == 0)
                {
                    int loaded = Math.Min(source.amount, FreeCargo(u, r));
                    u.materials += loaded;
                    source.amount -= loaded;
                }
                break;
            case "unloadMaterials":
                var warehouse = stock.Unload(s, u);
                if (warehouse != null)
                {
                    int sent = warehouse.kind == "headquarters" ? u.materials :
                        Math.Min(u.materials, r.depotCapacity - warehouse.amount);
                    warehouse.amount += sent;
                    u.materials -= sent;
                }
                break;
            case "deliverMaterials":
                if (s.tick >= r.hubOpenTick && stock.Hub(u.x, u.y))
                {
                    s.hubMaterials[u.side] += u.materials;
                    u.materials = 0;
                }
                break;
            case "transferMaterials":
                var target = s.units.Find(a => a.id == u.actionTargetUnitId);
                if (CanTransfer(u, target, r))
                {
                    int sent = Math.Min(u.materials, FreeCargo(target, r));
                    target.materials += sent;
                    u.materials -= sent;
                }
                break;
            default: return false;
        }
        return true;
    }

    private RelayRadioNode FriendlyStation(RelayState s, RelayUnit u) =>
        s.nodes.Find(n => n.active && (n.side, n.x, n.y) == (u.side, u.x, u.y));

    public string ValidateMessageSubmission(RelayState s, RelayUnit u)
    {
        if (u.messageIds.Count == 0) return "no-carried-message";
        bool home = map.sites.Any(x => x.kind == "headquarters" && (x.side, x.x, x.y) == (u.side, u.x, u.y));
        if (!home && FriendlyStation(s, u) == null) return "not-at-friendly-station";
        if (home && u.messageIds.Exists(id => s.messages.Exists(m => m.id == id && m.kind == "secret" && !m.decoded)))
            return "requires-decoding";
        return null;
    }

    public string SubmitMessages(RelayState s, RelayUnit u)
    {
        string reject = ValidateMessageSubmission(s, u);
        if (reject != null) return reject;
        var office = FriendlyStation(s, u);
        if (office == null) return null;
        foreach (int id in u.messageIds.ToArray())
        {
            var m = s.messages.Find(x => x.id == id);
            if (office.connectedToHome && (m.kind != "secret" || m.decoded))
                FullMessageSystem.Deliver(s, m);
            else
            {
                (m.carrierId, m.stationId, m.x, m.y) = (-1, office.id, office.x, office.y);
                u.messageIds.Remove(id);
            }
        }
        return null;
    }

    public void FinalizeScores(RelayState s)
    {
        var r = s.ruleParameters;
        for (int side = 0; side < 2; side++)
        {
            // Each checked condition is appended independently, in this order for each side.
            if (s.units.Count(u => u.side == side && stock.Hub(u.x, u.y)) >= r.hubUnits)
                FullMessageSystem.Award(s, side, "hub-personnel", r.hubConditionHalfPoints);
            if (map.sites.Any(c => c.kind == "hub" && RadioNetwork.Covering(s, side, c.x, c.y) != null))
                FullMessageSystem.Award(s, side, "hub-network", r.hubConditionHalfPoints);
            if (s.hubMaterials[side] >= r.hubMaterials)
                FullMessageSystem.Award(s, side, "hub-materials", r.hubConditionHalfPoints);
            int remaining = 0;
            foreach (var unit in s.units.Where(u => u.side == side)) remaining += unit.materials + unit.reservedMaterials;
            foreach (var stores in s.resources.Where(x => x.side == side && x.kind == "headquarters")) remaining += stores.amount;
            if (remaining > 0)
                FullMessageSystem.Award(s, side, "material-remainder", Math.Min(r.remainderLimit, remaining) * r.remainderHalfPoints);
        }
    }

    public RelayCell[] ResourceCells(RelayResource resource) => stock.VisibleFrom(resource);
}
