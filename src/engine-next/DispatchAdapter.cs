namespace TuringSignalRelay;

/// <summary>Deterministic schedule and shared operations for the historical and full dispatch modes.</summary>
internal static class DispatchPolicy
{
    internal static int Slot(int tick, int first, int spacing, int count)
    {
        if (tick < first) return -1;
        var delta = tick - first;
        var slot = delta / spacing;
        return delta % spacing == 0 && slot < count ? slot : -1;
    }

    internal static int Choice(int seed, int slot, uint channel, int count)
    {
        uint stream = unchecked((uint)seed ^ ((uint)(slot + 1) * 0x9e3779b9u) ^ channel);
        stream ^= stream << 13;
        stream ^= stream >> 17;
        stream ^= stream << 5;
        return (int)(stream % (uint)count);
    }

    internal static void AddPair(RelayState s, string kind, int id, int lifespan,
        int x, int y, bool shared)
    {
        // Physical counterpart positions mirror the original map origin. Shared
        // objectives use exactly the same position and correlation key.
        s.messages.Add(New(s.tick, id, 0, kind, lifespan, x, y, shared ? id : -1));
        s.messages.Add(New(s.tick, id + 1, 1, kind, lifespan, shared ? x : 95 - x,
            shared ? y : 95 - y, shared ? id : -1));
    }

    private static RelayMessage New(int now, int id, int side, string kind, int lifespan,
        int x, int y, int shared) => new()
    {
        id = id, side = side, kind = kind, createdTick = now, deadlineTicks = lifespan,
        x = x, y = y, sharedTaskId = shared,
    };

    internal static void FirstThenIncreasing(List<RelayMessage> candidates, RelayMessage requested,
        bool requestedIsInList)
    {
        candidates.Sort((a, b) => a.id.CompareTo(b.id));
        if (requestedIsInList) candidates.Remove(requested);
        candidates.Insert(0, requested);
    }

    internal static void PlaceInCargo(RelayUnit u, IEnumerable<RelayMessage> messages,
        int limit, bool refreshCarrierLocation)
    {
        foreach (var message in messages)
        {
            if (u.messageIds.Count == limit) break;
            message.carrierId = u.id;
            if (refreshCarrierLocation)
            {
                message.stationId = -1;
                (message.x, message.y) = (u.x, u.y);
            }
            u.messageIds.Add(message.id);
        }
        u.messageIds.Sort();
    }

    internal static bool Waiting(RelayMessage message) => message.deliveredTick < 0 && !message.expired;

    internal static void Release(RelayState s, RelayMessage m)
    {
        foreach (var unit in s.units) unit.messageIds.Remove(m.id);
        m.carrierId = m.stationId = -1;
    }

    internal static bool IsSharedContest(RelayMessage m) => m.kind is "urgent" or "assault";
    internal static bool HasFixedDeadline(RelayMessage m) => IsSharedContest(m) || m.kind == "broadcast";
}

/// <summary>Legacy plain-report compatibility. In particular it has no v3 expiry policy.</summary>
public static class PlainMessageSystem
{
    public static void Spawn(RelayState s, RelaySite[] reports, int seed)
    {
        if (s.tick >= 9000) return;
        var r = s.ruleParameters;
        int n = DispatchPolicy.Slot(s.tick, r.plainFirstTick, r.plainPeriodTicks, int.MaxValue);
        if (n < 0) return;
        var homeReport = reports[DispatchPolicy.Choice(seed, n, 0, reports.Length)];
        DispatchPolicy.AddPair(s, "plain", n * 2, r.plainDeadlineTicks, homeReport.x, homeReport.y, false);
    }

    public static int Capacity(RelayUnit unit, RelayRuleParameters parameters = null)
    {
        var r = parameters ?? new();
        return unit.role switch {
            UnitRole.Communicator => r.communicatorReports,
            UnitRole.Transporter => r.transporterReports,
            _ => 0,
        };
    }

    private static bool FloorCargo(RelayUnit u, RelayMessage m) =>
        m.side == u.side && m.carrierId == -1 && m.deliveredTick < 0 &&
        (m.x, m.y) == (u.x, u.y);

    public static string ValidateLoad(RelayState s, RelayUnit u, int messageId)
    {
        if (u.messageIds.Count >= Capacity(u, s.ruleParameters)) return "message-capacity";
        var m = s.messages.Find(x => x.id == messageId);
        return m != null && FloorCargo(u, m) ? null : "message-unavailable";
    }

    public static string Load(RelayState s, RelayUnit u, int messageId)
    {
        var error = ValidateLoad(s, u, messageId);
        if (error != null) return error;
        var requested = s.messages.Find(m => m.id == messageId);
        var available = s.messages.Where(m => FloorCargo(u, m)).ToList();
        DispatchPolicy.FirstThenIncreasing(available, requested, requestedIsInList: true);
        DispatchPolicy.PlaceInCargo(u, available, Capacity(u, s.ruleParameters), refreshCarrierLocation: false);
        return null;
    }

    public static string Transfer(RelayState s, RelayUnit sender, RelayUnit target, int messageId)
    {
        bool allowed = target != null && (sender.x, sender.y, sender.side) == (target.x, target.y, target.side)
            && sender.id != target.id && sender.messageIds.Contains(messageId)
            && target.messageIds.Count < Capacity(target, s.ruleParameters);
        if (!allowed) return "invalid-transfer";
        sender.messageIds.Remove(messageId);
        target.messageIds.Add(messageId);
        target.messageIds.Sort();
        s.messages.Find(m => m.id == messageId).carrierId = target.id;
        return null;
    }

    public static int PlainHalfPoints(int ageTicks) => ageTicks switch {
        < 0 => throw new ArgumentOutOfRangeException(nameof(ageTicks)),
        <= 600 => 30,
        <= 900 => 20,
        _ => 10,
    };

    public static void Deliver(RelayState s, RelayUnit u)
    {
        foreach (int id in u.messageIds)
        {
            var m = s.messages.Find(x => x.id == id);
            if (m == null || m.side != u.side || m.carrierId != u.id || m.deliveredTick >= 0)
                throw new InvalidOperationException("Inconsistent carried message.");
            int age = s.tick - m.createdTick;
            int points = PlainHalfPoints(age);
            // (Deliberately historical ledger shape, including the model's default base points.)
            s.ledger.Add(new() { tick = s.tick, side = u.side, messageId = id,
                ageTicks = age, awardedHalfPoints = points });
            s.scoreHalfPoints[u.side] += points;
            m.deliveredTick = s.tick;
            m.carrierId = -1;
            (m.x, m.y) = (u.x, u.y);
        }
        u.messageIds.Clear();
    }
}

/// <summary>Full dispatch mode: cargo, network, decoding, score order and two expiry windows.</summary>
public static class FullMessageSystem
{
    public static void Spawn(RelayState s, RelayMapData map, int seed)
    {
        var reports = map.sites.Where(site => site.kind == "report" && site.side == 0).ToArray();
        var r = s.ruleParameters;
        PlainMessageSystem.Spawn(s, reports, seed);
        bool classic = s.frontline == null;
        int slot;
        if (classic && (slot = DispatchPolicy.Slot(s.tick, r.urgentFirstTick, r.urgentPeriodTicks, r.urgentCount)) >= 0)
            DispatchPolicy.AddPair(s, "urgent", 100 + 2 * slot, r.urgentDeadlineTicks, 47, 47, true);
        if ((slot = DispatchPolicy.Slot(s.tick, r.secretFirstTick, r.secretPeriodTicks, r.secretCount)) >= 0)
        {
            var source = reports[DispatchPolicy.Choice(seed, slot, 23, 3)];
            DispatchPolicy.AddPair(s, "secret", 200 + 2 * slot, r.secretDeadlineTicks, source.x, source.y, false);
        }
        if ((slot = DispatchPolicy.Slot(s.tick, r.broadcastFirstTick, r.broadcastPeriodTicks, r.broadcastCount)) >= 0)
        {
            int first = DispatchPolicy.Choice(seed, slot, 71, 3);
            int next = (first + 1 + DispatchPolicy.Choice(seed, slot, 97, 3) % 2) % 3;
            int id = 300 + 2 * slot;
            var a = reports[first];
            var b = reports[next];
            DispatchPolicy.AddPair(s, "broadcast", id, r.broadcastDeadlineTicks, a.x, a.y, false);
            foreach (var m in s.messages.Where(m => m.id == id || m.id == id + 1))
                (m.secondX, m.secondY) = m.side == 0 ? (b.x, b.y) : (95 - b.x, 95 - b.y);
        }
        if (classic && s.tick == r.assaultTick)
            DispatchPolicy.AddPair(s, "assault", 400, r.urgentDeadlineTicks, 47, 47, true);
    }

    public static void Award(RelayState s, int side, string reason, int halfPoints,
        int messageId = -1, int age = 0, int baseHalf = 0)
    {
        s.scoreHalfPoints[side] += halfPoints;
        s.ledger.Add(new() { tick = s.tick, side = side, reason = reason, messageId = messageId,
            ageTicks = age, baseHalfPoints = baseHalf == 0 ? halfPoints : baseHalf, awardedHalfPoints = halfPoints });
    }

    private static bool Ready(RelayMessage m) => m.kind != "secret" || m.decoded;

    private static (int Basis, int Points)? Price(RelayState state, RelayMessage m, int age)
    {
        var r = state.ruleParameters;
        if (DispatchPolicy.IsSharedContest(m))
        {
            if (age > m.deadlineTicks) return null;
            bool earlierOpponent = state.messages.Exists(other =>
                other.sharedTaskId == m.sharedTaskId && other.side != m.side &&
                other.deliveredTick >= 0 && other.deliveredTick < state.tick);
            int first = m.kind == "assault" ? r.assaultFirstHalfPoints : r.urgentFirstHalfPoints;
            return (first, earlierOpponent ? r.urgentLaterHalfPoints : first);
        }
        if (m.kind == "broadcast") return (r.broadcastHalfPoints, r.broadcastHalfPoints);
        int face = m.kind == "secret" ? r.secretBaseHalfPoints : r.plainBaseHalfPoints;
        int award = age <= m.deadlineTicks ? 3 * face / 2
            : age <= m.deadlineTicks + r.lateWindowTicks ? face : face / 2;
        return (face, award);
    }

    public static bool Deliver(RelayState state, RelayMessage m)
    {
        if (!DispatchPolicy.Waiting(m) || !Ready(m)) return false;
        int age = state.tick - m.createdTick;
        var quote = Price(state, m, age);
        if (quote is not { } price) return false;
        Award(state, m.side, m.kind + "-delivery", price.Points, m.id, age, price.Basis);
        DispatchPolicy.Release(state, m);
        m.deliveredTick = state.tick;
        return true;
    }

    public static string ValidateLoad(RelayState s, RelayUnit u, int id, RelayMapData map)
    {
        if (u.materials > 0 || u.reservedMaterials > 0 || u.messageIds.Count >= PlainMessageSystem.Capacity(u, s.ruleParameters))
            return "message-capacity";
        var m = s.messages.Find(x => x.id == id);
        if (m == null || m.side != u.side || m.carrierId >= 0 || !DispatchPolicy.Waiting(m) || m.kind == "broadcast")
            return "message-unavailable";
        bool atSource = m.sharedTaskId >= 0 && m.stationId < 0
            ? map.sites.Any(site => site.kind == "hub" && (site.x, site.y) == (u.x, u.y))
            : (m.x, m.y) == (u.x, u.y);
        return atSource ? null : "message-unavailable";
    }

    public static string Load(RelayState s, RelayUnit u, int id, RelayMapData map)
    {
        var error = ValidateLoad(s, u, id, map);
        if (error != null) return error;
        var chosen = s.messages.Find(x => x.id == id);
        var candidates = s.messages.Where(m => m.id != id && m.kind == chosen.kind
            && ValidateLoad(s, u, m.id, map) == null).ToList();
        DispatchPolicy.FirstThenIncreasing(candidates, chosen, requestedIsInList: false);
        DispatchPolicy.PlaceInCargo(u, candidates, PlainMessageSystem.Capacity(u, s.ruleParameters),
            refreshCarrierLocation: true);
        return null;
    }

    public static void ProcessNetwork(RelayState s)
    {
        // Dispatch order is part of the legacy ledger and determines same-tick
        // event ordering (but same-tick urgent arrivals still each get first value).
        foreach (var message in s.messages)
            if (DispatchPolicy.Waiting(message)) VisitPost(s, message);
        foreach (var u in s.units) Decode(s, u);
        ExpireWhere(s, DispatchPolicy.HasFixedDeadline, 0);
    }

    private static RelayRadioNode Reach(RelayState s, RelayMessage m, int x, int y) =>
        RadioNetwork.Covering(s, m.side, x, y);

    private static void VisitPost(RelayState s, RelayMessage m)
    {
        if (m.kind == "broadcast")
        {
            CheckBroadcast(s, m);
            return;
        }
        if (m.carrierId >= 0) return;
        if (m.stationId >= 0)
        {
            var station = s.nodes.Find(n => n.id == m.stationId);
            if (station != null)
            {
                if (Linked(station) && Ready(m)) Deliver(s, m);
                return;
            }
            m.stationId = -1; // A vanished node returns this item to the field.
        }
        if (s.frontline != null && m.kind == "plain") return;
        var pickup = Reach(s, m, m.x, m.y);
        if (pickup == null && m.sharedTaskId >= 0)
            for (int i = 0; i < 4 && pickup == null; i++)
                pickup = Reach(s, m, 47 + i % 2, 47 + i / 2);
        if (pickup == null) return;
        if (Ready(m))
            Deliver(s, m);
        else
        {
            RelayRadioNode office = s.nodes.Find(n => n.side == m.side && n.kind == "communicator" && Linked(n)) ?? pickup;
            (m.stationId, m.x, m.y) = (office.id, office.x, office.y);
        }
    }

    private static bool Linked(RelayRadioNode node) => node.active && node.connectedToHome;

    private static void CheckBroadcast(RelayState s, RelayMessage m)
    {
        if (Reach(s, m, m.x, m.y) == null || Reach(s, m, m.secondX, m.secondY) == null)
        {
            m.progressStartedTick = -1;
            return;
        }
        if (m.progressStartedTick < 0)
        {
            m.progressStartedTick = s.tick;
            return;
        }
        if (s.tick - m.progressStartedTick >= s.ruleParameters.broadcastHoldTicks &&
            s.tick - m.createdTick <= m.deadlineTicks)
            Deliver(s, m);
    }

    private static void ClearDecoding(RelayUnit u)
    {
        (u.decodeMessageId, u.decodeStartedTick) = (-1, -1);
        if (u.task == "decode") u.task = "idle";
    }

    private static void Decode(RelayState s, RelayUnit u)
    {
        if (!u.stationActive || s.tick < u.suppressedUntilTick || u.task is not ("idle" or "decode"))
        {
            ClearDecoding(u);
            return;
        }
        var inbox = s.messages.Where(m => m.kind == "secret" && m.side == u.side && !m.decoded &&
            DispatchPolicy.Waiting(m) && (m.stationId == u.id || m.carrierId == u.id)).ToList();
        inbox.Sort((a, b) => a.id.CompareTo(b.id));
        var next = inbox.Find(x => x.id == u.decodeMessageId) ?? inbox.FirstOrDefault();
        if (next == null)
        {
            ClearDecoding(u);
            return;
        }
        u.task = "decode";
        if (u.decodeMessageId != next.id) (u.decodeMessageId, u.decodeStartedTick) = (next.id, s.tick);
        if (s.tick - u.decodeStartedTick < s.ruleParameters.decodeTicks) return;
        next.decoded = true;
        ClearDecoding(u);
        if (next.carrierId == u.id)
        {
            u.messageIds.Remove(next.id);
            (next.carrierId, next.stationId, next.x, next.y) = (-1, u.id, u.x, u.y);
        }
        if (s.nodes.Exists(n => n.id == u.id && Linked(n))) Deliver(s, next);
    }

    public static void ExpireLateDispatches(RelayState s) =>
        ExpireWhere(s, m => m.kind is "plain" or "secret", s.ruleParameters.lateWindowTicks);

    private static void ExpireWhere(RelayState s, Func<RelayMessage, bool> eligible, int grace)
    {
        foreach (var m in s.messages)
        {
            if (!eligible(m) || !DispatchPolicy.Waiting(m) || s.tick - m.createdTick <= m.deadlineTicks + grace) continue;
            m.expired = true;
            DispatchPolicy.Release(s, m);
        }
    }
}
