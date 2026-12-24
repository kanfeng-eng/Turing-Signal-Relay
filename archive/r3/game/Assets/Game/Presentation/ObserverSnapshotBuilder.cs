using System.Collections.Generic;

namespace TuringSignalRelay
{
    public sealed class ObserverSnapshotBuilder
    {
        private readonly RelayConfig config;
        private readonly RelayMap map;
        private readonly RelayMapData definition;
        private readonly int[] terrain;

        public ObserverSnapshotBuilder(RelayConfig settings, RelayMapData data)
        {
            config = settings.Copy();
            map = new RelayMap(data);
            definition = map.Export();
            terrain = new int[96 * 96];
            for (int y = 0; y < 96; y++)
                for (int x = 0; x < 96; x++) terrain[y * 96 + x] = definition.rows[y][x] - '0';
        }

        public ObserverFrame Create(RelayState state)
        {
            int[] masks = VisibilitySystem.Masks(map, state);
            var entities = new List<ObserverEntity>();
            foreach (var unit in state.units)
            {
                float progress = EdgeProgress(state, unit);
                entities.Add(new ObserverEntity { id = unit.id, side = unit.side, x = unit.x, y = unit.y,
                    kind = (int)unit.role, visibleToMask = masks[unit.y * 96 + unit.x] | (1 << unit.side),
                    shortLabel = RoleName(unit.role) + (unit.id % 100 + 1),
                    activity = unit.suppressReadyTick > state.tick &&
                        state.tick < unit.suppressReadyTick - state.ruleParameters.suppressionCooldownTicks + state.ruleParameters.suppressionTicks ? "suppress" : unit.edgeCompleteTick > state.tick ? "move" : unit.task,
                    suppressed = unit.stationActive && state.tick < unit.suppressedUntilTick,
                    label = RoleName(unit.role) + " #" + unit.id + "  " + TaskName(unit.task) + "\n报文 " + unit.messageIds.Count +
                        (config.FullRules() ? "  器材 " + unit.materials + "  预留 " + unit.reservedMaterials + "  台站" + (unit.stationActive ? "已架设" : "未架设") : "") });
                entities[entities.Count - 1].x += (unit.edgeX - unit.x) * progress;
                entities[entities.Count - 1].y += (unit.edgeY - unit.y) * progress;
            }
            foreach (var site in definition.sites)
                entities.Add(new ObserverEntity { id = SiteId(site), side = site.side, kind = 4,
                    x = site.x, y = site.y, visibleToMask = 3, activity = site.kind, label = SiteName(site.kind), shortLabel = SiteName(site.kind) });
            foreach (var crossing in definition.crossings)
            {
                bool available = crossing.kind == CrossingKind.BuiltBridge ? state.bridges.Exists(value => value.crossingId == crossing.id) :
                    crossing.enabled && (crossing.kind != CrossingKind.Ferry || RelayMap.FerryOpen(state.tick, state.ruleParameters));
                entities.Add(new ObserverEntity { id = (config.FullRules() ? 2000000 : 15000) + crossing.id, side = -1, kind = 4,
                    x = (crossing.fromX + crossing.toX) / 2f, y = (crossing.fromY + crossing.toY) / 2f,
                    activity = crossing.kind + ":" + (available ? "available" : "unavailable"),
                    visibleToMask = 3, shortLabel = crossing.kind == CrossingKind.Ferry ? "渡口" : crossing.kind == CrossingKind.BuiltBridge ? "架桥点" : "铁索桥",
                    label = crossing.kind + " " + (available ? "可通行" : crossing.kind == CrossingKind.BuiltBridge ? "待建造" : "已关闭") });
            }
            foreach (var station in state.stations)
                entities.Add(new ObserverEntity { id = 3000000 + station.id, side = station.side, kind = 4, x = station.x, y = station.y,
                    visibleToMask = masks[station.y * 96 + station.x] | (1 << station.side), activity = "relay", suppressed = state.tick < station.suppressedUntilTick, label = "固定中继 " + station.id, shortLabel = "中继" });
            if (config.FullRules()) foreach (var resource in state.resources)
                if (resource.availableTick <= state.tick)
                    entities.Add(new ObserverEntity { id = 4000000 + resource.id, side = resource.side, kind = 4, x = resource.x, y = resource.y,
                        visibleToMask = masks[resource.y * 96 + resource.x] | (resource.side >= 0 ? 1 << resource.side : 0), activity = resource.kind, label = SiteName(resource.kind) + " 器材 " + resource.amount, shortLabel = SiteName(resource.kind) + " " + resource.amount });
            foreach (var message in state.messages)
                if (message.deliveredTick < 0 && !message.expired)
                {
                    entities.Add(new ObserverEntity { id = MessageId(message.id), side = message.side, kind = 3,
                        x = message.x, y = message.y, visibleToMask = masks[message.y * 96 + message.x] | (1 << message.side),
                        shortLabel = MessageName(message.kind), label = MessageName(message.kind) + " #" + message.id + " 携带者 " + message.carrierId + " 已译电 " + message.decoded });
                    if (message.kind == "broadcast") entities.Add(new ObserverEntity { id = MessageId(message.id + 1000), side = message.side, kind = 3,
                        x = message.secondX, y = message.secondY, visibleToMask = 1 << message.side, label = "broadcast second target " + message.id });
                }
            var links = new List<ObserverLink>();
            foreach (var link in state.links)
                links.Add(new ObserverLink { from = NodeId(state.nodes.Find(value => value.id == link.from)), to = NodeId(state.nodes.Find(value => value.id == link.to)), connected = true });
            var hub = new float[2];
            var summaries = new string[2];
            var breakdown = new string[2];
            var rosters = new string[2];
            for (int side = 0; side < 2; side++)
            {
                int members = state.units.FindAll(unit => unit.side == side && unit.x >= 47 && unit.x <= 48 && unit.y >= 47 && unit.y <= 48).Count;
                bool connected = System.Array.Exists(definition.sites, site => site.kind == "hub" && RadioNetwork.Covering(state, side, site.x, site.y) != null);
                hub[side] = (System.Math.Min(state.ruleParameters.hubUnits, members) / (float)state.ruleParameters.hubUnits +
                    System.Math.Min(state.ruleParameters.hubMaterials, state.hubMaterials[side]) / (float)state.ruleParameters.hubMaterials + (connected ? 1 : 0)) / 3;
                summaries[side] = "枢纽人数 " + members + "/" + state.ruleParameters.hubUnits + "  器材 " + state.hubMaterials[side] + "/" + state.ruleParameters.hubMaterials +
                    "  链路" + (connected ? "已接通" : "待接通") + "\n中继 " + state.stations.FindAll(item => item.side == side).Count + "  桥梁 " + state.bridges.FindAll(item => item.side == side).Count;
                var totals = new Dictionary<string, int>();
                foreach (var entry in state.ledger) if (entry.side == side) {
                    string reason = ScoreName(entry.reason);
                    if (!totals.ContainsKey(reason)) totals[reason] = 0;
                    totals[reason] += entry.awardedHalfPoints;
                }
                var lines = new List<string>();
                foreach (var pair in totals) lines.Add(pair.Key + " " + pair.Value / 2f);
                breakdown[side] = string.Join("  ", lines);
                var roster = new List<string>();
                foreach (var unit in state.units) if (unit.side == side)
                    roster.Add(RoleName(unit.role) + (unit.id % 100 + 1) + " " + TaskName(unit.task) +
                        (unit.stationActive ? " · 台站工作中" : "") + " · 报文" + unit.messageIds.Count + " 器材" + unit.materials);
                rosters[side] = string.Join("\n", roster);
            }
            var scored = new List<string>();
            for (int i = System.Math.Max(0, state.ledger.Count - 4); i < state.ledger.Count; i++) {
                var entry = state.ledger[i];
                string what = ScoreName(entry.reason);
                if (entry.reason == "frontline-control" && state.frontline != null)
                {
                    var objective = System.Array.Find(state.frontline, zone => zone.id == entry.messageId);
                    if (objective != null) what = LaneName(objective.lane) + "夺取";
                }
                scored.Add(Clock(entry.tick) + " " + (entry.side == 0 ? "红方" : "蓝方") + " +" + entry.awardedHalfPoints / 2f + "  " + what);
            }
            if (config.IsDuel())
            {
                summaries[0] = "红方进攻 · 枢纽有人" + (state.duel.attackerPresent ? "是" : "否") + " · 己方联通" + (state.duel.attackerConnected ? "是" : "否") +
                    "\n突破保持 " + state.duel.heldTicks / 10f + "/10 秒";
                summaries[1] = "蓝方防守 · 枢纽链路" + (state.duel.defenderConnected ? "已接通" : "已断开") + "\n守至03:00且未被突破即胜";
                hub[0] = System.Math.Min(1, state.duel.heldTicks / (float)RelayDuelDefinition.HoldTicks);
                hub[1] = System.Math.Min(1, state.tick / (float)RelayDuelDefinition.DurationTicks);
            }
            int focus = state.eventFocusUnitId >= 0 ? state.eventFocusUnitId : state.eventFocusMessageId >= 0 ? MessageId(state.eventFocusMessageId) : -1;
            int nextFrontline = -1;
            string frontlineSummary = state.frontline == null ? null : DescribeFrontline(state, entities, ref focus, out nextFrontline);
            return new ObserverFrame { protocolVersion = 1, type = "observer-frame", tick = state.tick,
                durationTicks = config.durationTicks, terrain = terrain, visibleToMask = masks, staticTerrainKnown = true,
                scoreHalfPoints = (int[])state.scoreHalfPoints.Clone(), entities = entities.ToArray(), links = links.ToArray(),
                teamSummary = summaries, scoreBreakdown = breakdown, unitRoster = rosters, latestScore = string.Join("\n", scored),
                matchSummary = config.IsDuel() ? (state.completed ? (state.duel.winnerSide == 0 ? "攻防决胜结束 · 红方突破获胜" : "攻防决胜结束 · 蓝方守住获胜") :
                    "攻防决胜 · 红攻蓝守 · 连通枢纽并断开守方链路，连续保持10秒") : state.completed ? "比赛结束 · " + (state.scoreHalfPoints[0] == state.scoreHalfPoints[1] ? "本局同分" : state.scoreHalfPoints[0] > state.scoreHalfPoints[1] ? "红方本局领先" : "蓝方本局领先") :
                    frontlineSummary ?? (state.tick < state.ruleParameters.secretFirstTick ? "出发阶段 · 送平报、取器材、建立链路" : state.tick < state.ruleParameters.hubOpenTick ? "转战阶段 · 译电、通播、维护通信网" : "决胜阶段 · 争总攻令、完成人员/链路/器材三目标"),
                weather = state.weather, hubProgressBySide = hub, hubProgress = System.Math.Max(hub[0], hub[1]),
                nextEventTick = config.IsDuel() ? (state.duel.holdStartedTick < 0 ? config.durationTicks : System.Math.Min(config.durationTicks, state.duel.holdStartedTick + RelayDuelDefinition.HoldTicks)) :
                    state.frontline != null ? nextFrontline : FullRuleSystem.NextEventTick(state.tick, config.durationTicks, state.ruleParameters, config.FullRules()),
                eventFocusId = focus,
                rulesVersion = config.rulesVersion + "/" + config.featureSet, eventText = string.Join("\n", state.events) };
        }
        private static string DescribeFrontline(RelayState state, List<ObserverEntity> entities, ref int focus, out int nextTick)
        {
            var summaries = new List<string>();
            nextTick = -1;
            foreach (var zone in state.frontline)
            {
                int windowBoundary = zone.opensTick > state.tick ? zone.opensTick : zone.closesTick;
                if (windowBoundary > state.tick && (nextTick < 0 || windowBoundary < nextTick)) nextTick = windowBoundary;
                if (!zone.InWindow(state.tick)) continue;
                string lane = LaneName(zone.lane);
                int owner = zone.winnerSide >= 0 ? zone.winnerSide : zone.progressSide;
                string controllingSide = owner == 0 ? "红方" : "蓝方";
                string status = zone.winnerSide >= 0 ? controllingSide + "已夺取" : owner >= 0 ?
                    controllingSide + " " + (zone.heldTicks / 10f).ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "/8秒" :
                    zone.redStrength > 0 && zone.blueStrength > 0 ? "争夺中" : "待占领";
                summaries.Add(lane + " 红" + zone.redStrength + ":蓝" + zone.blueStrength + " " + status);
                int marker = 6000000 + zone.id;
                entities.Add(new ObserverEntity { id = marker, kind = 4, side = owner, visibleToMask = 3, activity = "frontline",
                    x = (zone.minX + zone.maxX) * .5f, y = (zone.minY + zone.maxY) * .5f,
                    zoneWidth = zone.maxX - zone.minX + 1, zoneHeight = zone.maxY - zone.minY + 1,
                    label = lane + "前线 · " + status + "\n红方联通 " + zone.redStrength + " / 蓝方联通 " + zone.blueStrength + "\n奖励 " + zone.rewardHalfPoints / 2 + " 分",
                    shortLabel = lane + "前线" });
                if (focus < 0 && (zone.opensTick == state.tick || zone.capturedTick == state.tick)) focus = marker;
            }
            if (summaries.Count > 0) return string.Join("  |  ", summaries);
            return nextTick >= 0 ? "下轮前线 " + Clock(nextTick) + " · 平报需主动取送" : "前线关闭 · 完成剩余报文和枢纽任务";
        }
        private static string LaneName(string lane) { return lane == "west" ? "西翼" : lane == "east" ? "东翼" : "中央"; }
        private float EdgeProgress(RelayState state, RelayUnit unit)
        {
            if (unit.edgeCompleteTick <= state.tick) return 0;
            var crossing = System.Array.Find(definition.crossings, value => value.id == unit.crossingId);
            int duration = crossing == null ? GridPathfinder.EnterTicks(map.Grid.At(new GridPosition(unit.edgeX, unit.edgeY)), unit.role, state.ruleParameters) :
                GridPathfinder.CrossingTicks(crossing.kind, unit.role, state.ruleParameters);
            return System.Math.Max(0, System.Math.Min(1, 1 - (unit.edgeCompleteTick - state.tick) / (float)duration));
        }
        private static string Clock(int tick) { return (tick / 600).ToString("00") + ":" + (tick / 10 % 60).ToString("00"); }
        private static string RoleName(UnitRole role) { return role == UnitRole.Communicator ? "通信员" : role == UnitRole.Engineer ? "工兵" : "运输员"; }
        private static string SiteName(string kind) {
            switch (kind) { case "headquarters": return "指挥所"; case "report": return "前沿报点"; case "depot": return "兵站"; case "central-depot": return "公共兵站"; case "hub": return "联合枢纽"; case "airdrop": return "公共空投"; default: return kind; }
        }
        private static string MessageName(string kind) {
            switch (kind) { case "plain": return "平报"; case "urgent": return "急报"; case "secret": return "密报"; case "broadcast": return "通播"; case "assault": return "总攻令"; default: return kind; }
        }
        private static string ScoreName(string reason) {
            switch (reason) { case "bridge-construction": return "建桥"; case "relay-construction": return "建中继"; case "hub-personnel": return "枢纽人员"; case "hub-network": return "枢纽通信"; case "hub-materials": return "枢纽器材"; case "material-remainder": return "器材结余"; case "frontline-control": return "前线争夺"; default: return MessageName(reason.Replace("-delivery", "")); }
        }
        private static string TaskName(string task) {
            switch (task) { case "idle": return "待命/驻守"; case "moveTo": case "move": return "前往目标"; case "setupStation": return "正在架台"; case "decode": return "正在译电"; case "buildBridge": return "正在建桥"; case "buildRelay": return "正在建中继"; case "pickup": return "装载器材"; case "deliverMaterials": return "向枢纽交付器材"; case "loadMsg": return "取报"; case "deliverMsg": return "交报"; case "wait": return "等待"; default: return task; }
        }
        private int SiteId(RelaySite site) { return (config.FullRules() ? 1000000 : 10000) + site.id; }
        private int MessageId(int id) { return (config.FullRules() ? 5000000 : 20000) + id; }
        private int NodeId(RelayRadioNode node)
        {
            if (node.kind == "communicator") return node.id;
            if (node.kind == "relay") return 3000000 + node.id - 20000;
            return SiteId(System.Array.Find(definition.sites, site => site.kind == "headquarters" && site.side == node.side));
        }
    }
}
