namespace TuringSignalRelay;

/// <summary>Read-only event calendar used by the candidate observer and world tick.</summary>
internal static class WorldSchedule
{
    internal static int Next(int now, int duration, RelayRuleParameters r, bool full)
    {
        int next = Periodic(now, r.plainFirstTick, r.plainPeriodTicks, 50, duration);
        if (!full) return next;
        foreach (var tick in FullCandidates(now, duration, r))
            if (tick > now && tick < duration && (next < 0 || tick < next))
                next = tick;
        return next;
    }

    private static IEnumerable<int> FullCandidates(int now, int stop, RelayRuleParameters r)
    {
        yield return Periodic(now, r.urgentFirstTick, r.urgentPeriodTicks, r.urgentCount, stop);
        yield return Periodic(now, r.secretFirstTick, r.secretPeriodTicks, r.secretCount, stop);
        yield return Periodic(now, r.broadcastFirstTick, r.broadcastPeriodTicks, r.broadcastCount, stop);
        yield return Periodic(now, r.depotPeriodTicks, r.depotPeriodTicks, stop / r.depotPeriodTicks, stop);
        yield return r.airdropTick;
        yield return r.centralDepotTick;
        yield return r.ferryFirstTick;
        yield return r.stormTick;
        int crossings = stop / r.ferryPeriodTicks + 1;
        yield return Periodic(now, r.ferryFirstTick, r.ferryPeriodTicks, crossings, stop);
        yield return Periodic(now, r.ferryFirstTick + r.ferryOpenTicks, r.ferryPeriodTicks, crossings, stop);
        yield return r.stormTick + r.stormDurationTicks;
        yield return r.interferenceTick;
        yield return r.interferenceTick + r.interferenceDurationTicks;
        yield return r.hubOpenTick;
        yield return r.assaultTick;
    }

    private static int Periodic(int now, int first, int interval, int count, int stop)
    {
        int nextIndex = now < first ? 0 : (now - first) / interval + 1;
        long next = first + (long)nextIndex * interval;
        return nextIndex < count && next < stop ? (int)next : -1;
    }

    private static bool Includes(int now, int first, int duration) => now >= first && now < first + duration;

    internal static void Weather(RelayState state, List<string> events)
    {
        var rules = state.ruleParameters;
        bool storm = Includes(state.tick, rules.stormTick, rules.stormDurationTicks);
        bool interference = Includes(state.tick, rules.interferenceTick, rules.interferenceDurationTicks);
        int smallerRange = Math.Max(storm ? rules.stormReduction : 0, interference ? rules.interferenceReduction : 0);
        // For equal active reductions interference is the public weather label.
        string label = interference && smallerRange == rules.interferenceReduction
            ? "interference" : storm ? "storm" : "clear";
        if (state.weather != label && events != null) events.Add("weather " + label);
        (state.weather, state.weatherReduction) = (label, smallerRange);
    }
}

/// <summary>Warehouse positions, ownership and ordered compensation; no scoring logic.</summary>
internal sealed class WorkshopStock(RelayMapData definition)
{
    internal bool Hub(int x, int y) => definition.sites.Any(s => s.kind == "hub" && At(s, x, y));

    internal void Prepare(RelayState s)
    {
        s.resources.Clear();
        foreach (var site in definition.sites)
            if (site.kind is "depot" or "headquarters")
                s.resources.Add(New(site.kind == "depot" ? site.id : 30000 + site.side,
                    site.side, site.x, site.y, site.kind));
        var central = Array.Find(definition.sites, x => x.kind == "central-depot");
        s.resources.Add(New(central.id, -1, central.x, central.y, "central-depot", s.ruleParameters.centralDepotTick));
        s.resources.Add(New(3000, -1, 47, 47, "airdrop", s.ruleParameters.airdropTick));
        s.resources.Sort((a, b) => a.id.CompareTo(b.id));
    }

    private static RelayResource New(int id, int side, int x, int y, string kind, int available = 0) =>
        new() { id = id, side = side, x = x, y = y, kind = kind, availableTick = available };

    internal void Replenish(RelayState s)
    {
        var r = s.ruleParameters;
        if (s.tick == r.airdropTick) s.resources.Find(x => x.kind == "airdrop").amount = r.airdropAmount;
        if (s.tick % r.depotPeriodTicks != 0) return;
        foreach (var stock in s.resources)
        {
            bool recurring = stock.kind == "depot" ||
                (stock.kind == "central-depot" && s.tick > r.centralDepotTick);
            if (recurring)
                stock.amount = Math.Min(r.depotCapacity, stock.amount + r.depotRefreshAmount);
        }
        for (int side = 0; side < 2; side++)
        {
            int opponent = s.scoreHalfPoints[1 - side];
            int own = s.scoreHalfPoints[side];
            if (opponent <= 0 || (long)(opponent - own) * 100 <= (long)opponent * r.compensationPercent ||
                s.compensationCount[side] >= r.compensationLimit) continue;
            var candidate = s.resources.Where(x => x.kind == "depot" && x.side == side && x.amount < r.depotCapacity)
                .OrderBy(x => x.amount).ThenBy(x => x.id).FirstOrDefault();
            if (candidate == null) continue;
            candidate.amount++;
            s.compensationCount[side]++;
        }
    }

    private static bool At(RelaySite s, int x, int y) => (s.x, s.y) == (x, y);

    private bool AccessPoint(RelayResource stock, RelayUnit u) => stock.kind switch {
        "airdrop" => Hub(u.x, u.y),
        "central-depot" => definition.sites.Any(s => s.kind == "central-depot" && At(s, u.x, u.y)),
        _ => (stock.x, stock.y) == (u.x, u.y),
    };

    internal RelayResource Pickup(RelayState s, RelayUnit unit) => s.resources.Find(stock =>
        (stock.side == unit.side || stock.side == -1) && stock.availableTick <= s.tick
        && stock.amount > 0 && AccessPoint(stock, unit));

    internal RelayResource Unload(RelayState s, RelayUnit unit) => s.resources.Find(stock =>
        stock.side == unit.side && (stock.kind == "headquarters" ||
        (stock.kind == "depot" && stock.amount < s.ruleParameters.depotCapacity)) && AccessPoint(stock, unit));

    internal RelayCell[] VisibleFrom(RelayResource resource)
    {
        string collection = resource.kind switch { "airdrop" => "hub", "central-depot" => "central-depot", _ => null };
        return collection == null ? [new RelayCell(resource.x, resource.y)]
            : definition.sites.Where(x => x.kind == collection).Select(x => new RelayCell(x.x, x.y)).ToArray();
    }
}
