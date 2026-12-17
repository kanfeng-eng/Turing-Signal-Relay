using System;
using System.Collections.Generic;

namespace TuringSignalRelay
{
    public sealed partial class ObserverSnapshotBuilder
    {
        private const int MapStride = 96;
        private const int AllSides = 3;
        private readonly RelayConfig settings;
        private readonly RelayMap world;
        private readonly RelayMapData presentationMap;
        private readonly int[] terrain;
        private readonly bool full, duel;
        private readonly int siteBase, crossingBase, messageBase;
        private readonly Dictionary<int, CrossingDefinition> crossingById;

        public ObserverSnapshotBuilder(RelayConfig settings, RelayMapData data)
        {
            this.settings = settings.Copy();
            world = new RelayMap(data);
            presentationMap = world.Export();
            terrain = Array.ConvertAll(string.Concat(presentationMap.rows).ToCharArray(), digit => digit - '0');
            full = this.settings.FullRules();
            duel = this.settings.IsDuel();
            siteBase = full ? 1_000_000 : 10_000;
            crossingBase = full ? 2_000_000 : 15_000;
            messageBase = full ? 5_000_000 : 20_000;
            crossingById = new Dictionary<int, CrossingDefinition>();
            foreach (var crossing in presentationMap.crossings)
                crossingById.Add(crossing.id, crossing);
        }

        public ObserverFrame Create(RelayState state)
        {
            var visibility = VisibilitySystem.Masks(world, state);
            var entities = DrawEntities(state, visibility);
            var links = DrawLinks(state);
            var banners = TeamBanners(state);
            int marker = state.eventFocusUnitId >= 0
                ? state.eventFocusUnitId
                : state.eventFocusMessageId < 0 ? -1 : messageBase + state.eventFocusMessageId;
            int nextFrontline = -1;
            string front = state.frontline == null ? null : AddFrontline(state, entities, ref marker, out nextFrontline);

            return new ObserverFrame
            {
                protocolVersion = 1,
                type = "observer-frame",
                tick = state.tick,
                durationTicks = settings.durationTicks,
                terrain = terrain,
                visibleToMask = visibility,
                staticTerrainKnown = true,
                scoreHalfPoints = (int[])state.scoreHalfPoints.Clone(),
                entities = entities.ToArray(),
                links = links,
                weather = state.weather,
                eventText = string.Join("\n", state.events),
                rulesVersion = settings.rulesVersion + "/" + settings.featureSet,
                hubProgress = Math.Max(banners.progress[0], banners.progress[1]),
                hubProgressBySide = banners.progress,
                eventFocusId = marker,
                nextEventTick = NextMarker(state, nextFrontline),
                teamSummary = banners.summary,
                scoreBreakdown = banners.breakdown,
                unitRoster = banners.roster,
                latestScore = LatestScores(state),
                matchSummary = DescribeMatch(state, front)
            };
        }

        private List<ObserverEntity> DrawEntities(RelayState state, int[] visibility)
        {
            // The groups and list order are intentionally part of the recording contract.
            var drawing = new List<ObserverEntity>();
            foreach (var unit in state.units)
                drawing.Add(DrawUnit(state, unit, visibility));
            foreach (var site in presentationMap.sites)
            {
                var title = SiteLabel(site.kind);
                drawing.Add(new ObserverEntity
                {
                    id = siteBase + site.id, side = site.side, kind = 4,
                    x = site.x, y = site.y, visibleToMask = AllSides, activity = site.kind,
                    label = title, shortLabel = title
                });
            }

            var completedBridges = new HashSet<int>();
            foreach (var bridge in state.bridges) completedBridges.Add(bridge.crossingId);
            foreach (var crossing in presentationMap.crossings)
            {
                var kind = crossing.kind;
                bool passable = kind switch
                {
                    CrossingKind.BuiltBridge => completedBridges.Contains(crossing.id),
                    CrossingKind.Ferry => crossing.enabled && RelayMap.FerryOpen(state.tick, state.ruleParameters),
                    _ => crossing.enabled
                };
                var hint = passable ? "可通行" : kind == CrossingKind.BuiltBridge ? "待建造" : "已关闭";
                drawing.Add(new ObserverEntity
                {
                    id = crossingBase + crossing.id, side = -1, kind = 4, visibleToMask = AllSides,
                    x = (crossing.fromX + crossing.toX) / 2f, y = (crossing.fromY + crossing.toY) / 2f,
                    activity = passable ? $"{kind}:available" : $"{kind}:unavailable",
                    label = $"{kind} {hint}",
                    shortLabel = kind switch { CrossingKind.Ferry => "渡口", CrossingKind.BuiltBridge => "架桥点", _ => "铁索桥" }
                });
            }

            foreach (var station in state.stations)
            {
                drawing.Add(new ObserverEntity
                {
                    id = 3_000_000 + station.id, side = station.side, kind = 4, x = station.x, y = station.y,
                    visibleToMask = OwnerAndCell(visibility, station.x, station.y, station.side),
                    activity = "relay", suppressed = station.suppressedUntilTick > state.tick,
                    label = $"固定中继 {station.id}", shortLabel = "中继"
                });
            }
            if (full)
            {
                foreach (var resource in state.resources)
                {
                    if (resource.availableTick > state.tick) continue;
                    string title = SiteLabel(resource.kind);
                    int mask = visibility[resource.y * MapStride + resource.x];
                    drawing.Add(new ObserverEntity
                    {
                        id = 4_000_000 + resource.id, side = resource.side, kind = 4, x = resource.x, y = resource.y,
                        visibleToMask = resource.side < 0 ? mask : mask | (1 << resource.side),
                        activity = resource.kind, label = $"{title} 器材 {resource.amount}",
                        shortLabel = $"{title} {resource.amount}"
                    });
                }
            }
            foreach (var message in state.messages)
                AddMessage(state, message, visibility, drawing);
            return drawing;
        }

        private ObserverEntity DrawUnit(RelayState state, RelayUnit unit, int[] visibility)
        {
            var rule = state.ruleParameters;
            bool moving = unit.edgeCompleteTick > state.tick;
            bool showingSuppression = unit.suppressReadyTick > state.tick &&
                state.tick < unit.suppressReadyTick - rule.suppressionCooldownTicks + rule.suppressionTicks;

            float fraction = 0;
            if (moving)
            {
                int travelTicks = crossingById.TryGetValue(unit.crossingId, out var crossing)
                    ? GridPathfinder.CrossingTicks(crossing.kind, unit.role, rule)
                    : GridPathfinder.EnterTicks(world.Grid.At(new GridPosition(unit.edgeX, unit.edgeY)), unit.role, rule);
                fraction = Math.Max(0f, Math.Min(1f, 1f - (unit.edgeCompleteTick - state.tick) / (float)travelTicks));
            }

            string role = RoleLabel(unit.role);
            string details = $"{role} #{unit.id}  {TaskLabel(unit.task)}\n报文 {unit.messageIds.Count}";
            if (full)
                details += $"  器材 {unit.materials}  预留 {unit.reservedMaterials}  台站{(unit.stationActive ? "已架设" : "未架设")}";
            return new ObserverEntity
            {
                id = unit.id, side = unit.side, kind = (int)unit.role,
                x = unit.x + (unit.edgeX - unit.x) * fraction,
                y = unit.y + (unit.edgeY - unit.y) * fraction,
                // Interpolation is presentation only; fog is measured at the committed cell.
                visibleToMask = OwnerAndCell(visibility, unit.x, unit.y, unit.side),
                shortLabel = $"{role}{unit.id % 100 + 1}", label = details,
                activity = showingSuppression ? "suppress" : moving ? "move" : unit.task,
                suppressed = unit.stationActive && unit.suppressedUntilTick > state.tick
            };
        }

        private void AddMessage(RelayState state, RelayMessage message, int[] visibility, List<ObserverEntity> drawing)
        {
            if (message.deliveredTick >= 0 || message.expired) return;
            string title = MessageLabel(message.kind);
            drawing.Add(new ObserverEntity
            {
                id = messageBase + message.id, side = message.side, kind = 3, x = message.x, y = message.y,
                visibleToMask = OwnerAndCell(visibility, message.x, message.y, message.side),
                shortLabel = title, label = $"{title} #{message.id} 携带者 {message.carrierId} 已译电 {message.decoded}"
            });
            if (message.kind == "broadcast")
            {
                drawing.Add(new ObserverEntity
                {
                    id = messageBase + (message.id + 1000), side = message.side, kind = 3,
                    x = message.secondX, y = message.secondY,
                    // The second target is private even when its tile is visible to the other side.
                    visibleToMask = 1 << message.side,
                    label = $"broadcast second target {message.id}"
                });
            }
        }

        private ObserverLink[] DrawLinks(RelayState state)
        {
            var result = new ObserverLink[state.links.Count];
            if (result.Length == 0) return result;

            var firstById = new Dictionary<int, RelayRadioNode>();
            foreach (var node in state.nodes)
                if (!firstById.ContainsKey(node.id)) firstById.Add(node.id, node);

            for (int i = 0; i < result.Length; i++)
            {
                var edge = state.links[i];
                firstById.TryGetValue(edge.from, out var left);
                firstById.TryGetValue(edge.to, out var right);
                result[i] = new ObserverLink { from = LinkEntityId(left), to = LinkEntityId(right), connected = true };
            }
            return result;
        }

        private int LinkEntityId(RelayRadioNode node) => node.kind switch
        {
            "communicator" => node.id,
            "relay" => 3_000_000 + node.id - 20_000,
            _ => siteBase + Array.Find(presentationMap.sites, site => site.kind == "headquarters" && site.side == node.side).id
        };

        private static int OwnerAndCell(int[] field, int x, int y, int side) => field[y * MapStride + x] | (1 << side);

        private int NextMarker(RelayState state, int nextFrontline)
        {
            if (duel)
            {
                int start = state.duel.holdStartedTick;
                return start < 0 ? settings.durationTicks : Math.Min(settings.durationTicks, start + RelayDuelDefinition.HoldTicks);
            }
            return state.frontline != null ? nextFrontline :
                FullRuleSystem.NextEventTick(state.tick, settings.durationTicks, state.ruleParameters, full);
        }
    }
}
