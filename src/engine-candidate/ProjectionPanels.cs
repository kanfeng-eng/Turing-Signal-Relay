using System;
using System.Collections.Generic;
using System.Globalization;

namespace TuringSignalRelay
{
    public sealed partial class ObserverSnapshotBuilder
    {
        private sealed class PanelCounts
        {
            public int inHub, stations, bridges;
            public readonly List<string> roster = new List<string>();
            public readonly List<string> scoreOrder = new List<string>();
            public readonly Dictionary<string, int> halfPoints = new Dictionary<string, int>(StringComparer.Ordinal);

            public void AddAward(RelayScoreEntry item)
            {
                string name = ScoreLabel(item.reason);
                if (halfPoints.TryGetValue(name, out int past))
                    halfPoints[name] = past + item.awardedHalfPoints;
                else
                {
                    halfPoints.Add(name, item.awardedHalfPoints);
                    scoreOrder.Add(name);
                }
            }

            public string Breakdown()
            {
                var rows = new string[scoreOrder.Count];
                for (int i = 0; i < rows.Length; i++)
                {
                    string key = scoreOrder[i];
                    rows[i] = $"{key} {halfPoints[key] / 2f}";
                }
                return string.Join("  ", rows);
            }
        }

        private (float[] progress, string[] summary, string[] breakdown, string[] roster) TeamBanners(RelayState state)
        {
            var result = (progress: new float[2], summary: new string[2], breakdown: new string[2], roster: new string[2]);
            var counts = new[] { new PanelCounts(), new PanelCounts() };
            foreach (var character in state.units)
            {
                int side = character.side;
                if (side != 0 && side != 1) continue;
                var panel = counts[side];
                if (character.x >= 47 && character.x <= 48 && character.y >= 47 && character.y <= 48)
                    ++panel.inHub;
                string stationStatus = character.stationActive ? " · 台站工作中" : "";
                panel.roster.Add($"{RoleLabel(character.role)}{character.id % 100 + 1} {TaskLabel(character.task)}{stationStatus} · 报文{character.messageIds.Count} 器材{character.materials}");
            }
            foreach (var relay in state.stations)
                if (relay.side == 0 || relay.side == 1) ++counts[relay.side].stations;
            foreach (var bridge in state.bridges)
                if (bridge.side == 0 || bridge.side == 1) ++counts[bridge.side].bridges;
            foreach (var award in state.ledger)
                if (award.side == 0 || award.side == 1) counts[award.side].AddAward(award);

            var rule = state.ruleParameters;
            for (int side = 0; side < 2; side++)
            {
                var data = counts[side];
                bool online = HubHasReceiver(state, side);
                int materials = state.hubMaterials[side];
                float people = Math.Min(rule.hubUnits, data.inHub) / (float)rule.hubUnits;
                float kits = Math.Min(rule.hubMaterials, materials) / (float)rule.hubMaterials;
                result.progress[side] = (people + kits + (online ? 1 : 0)) / 3f;
                result.summary[side] = $"枢纽人数 {data.inHub}/{rule.hubUnits}  器材 {materials}/{rule.hubMaterials}  链路{(online ? "已接通" : "待接通")}\n中继 {data.stations}  桥梁 {data.bridges}";
                result.breakdown[side] = data.Breakdown();
                result.roster[side] = string.Join("\n", data.roster);
            }
            if (duel)
            {
                var run = state.duel;
                result.summary[0] = $"红方进攻 · 枢纽有人{YesNo(run.attackerPresent)} · 己方联通{YesNo(run.attackerConnected)}\n突破保持 {run.heldTicks / 10f}/10 秒";
                result.summary[1] = $"蓝方防守 · 枢纽链路{(run.defenderConnected ? "已接通" : "已断开")}\n守至03:00且未被突破即胜";
                result.progress[0] = Math.Min(1f, run.heldTicks / (float)RelayDuelDefinition.HoldTicks);
                result.progress[1] = Math.Min(1f, state.tick / (float)RelayDuelDefinition.DurationTicks);
            }
            return result;
        }

        private bool HubHasReceiver(RelayState state, int side)
        {
            foreach (var cell in presentationMap.sites)
                if (cell.kind == "hub" && RadioNetwork.Covering(state, side, cell.x, cell.y) != null)
                    return true;
            return false;
        }

        private static string LatestScores(RelayState state)
        {
            int count = Math.Min(state.ledger.Count, 4);
            var recent = new string[count];
            int start = state.ledger.Count - count;
            for (int i = 0; i < count; i++)
            {
                var award = state.ledger[start + i];
                var zone = award.reason == "frontline-control" && state.frontline != null
                    ? Array.Find(state.frontline, marker => marker.id == award.messageId)
                    : null;
                string title = zone != null ? LaneLabel(zone.lane) + "夺取" : ScoreLabel(award.reason);
                recent[i] = $"{Clock(award.tick)} {SideLabel(award.side)} +{award.awardedHalfPoints / 2f}  {title}";
            }
            return string.Join("\n", recent);
        }

        private string DescribeMatch(RelayState state, string front)
        {
            if (duel)
            {
                if (!state.completed) return "攻防决胜 · 红攻蓝守 · 连通枢纽并断开守方链路，连续保持10秒";
                return state.duel.winnerSide == 0 ? "攻防决胜结束 · 红方突破获胜" : "攻防决胜结束 · 蓝方守住获胜";
            }
            if (state.completed)
            {
                int balance = state.scoreHalfPoints[0].CompareTo(state.scoreHalfPoints[1]);
                return "比赛结束 · " + (balance == 0 ? "本局同分" : balance > 0 ? "红方本局领先" : "蓝方本局领先");
            }
            if (front != null) return front;
            if (state.tick < state.ruleParameters.secretFirstTick) return "出发阶段 · 送平报、取器材、建立链路";
            return state.tick < state.ruleParameters.hubOpenTick
                ? "转战阶段 · 译电、通播、维护通信网"
                : "决胜阶段 · 争总攻令、完成人员/链路/器材三目标";
        }

        private static string AddFrontline(RelayState state, List<ObserverEntity> drawing, ref int focus, out int next)
        {
            var windows = new List<string>();
            var now = state.tick;
            next = -1;
            foreach (var zone in state.frontline)
            {
                int boundary = now < zone.opensTick ? zone.opensTick : zone.closesTick;
                if (boundary > now && (next == -1 || boundary < next)) next = boundary;
                if (!zone.InWindow(now)) continue;

                string lane = LaneLabel(zone.lane);
                int controller = zone.winnerSide >= 0 ? zone.winnerSide : zone.progressSide;
                var status = ZoneStatus(zone, controller);
                var marker = ZoneMarker(zone, controller, lane, status);
                drawing.Add(marker);
                windows.Add($"{lane} 红{zone.redStrength}:蓝{zone.blueStrength} {status}");
                if (focus < 0 && (zone.opensTick == now || zone.capturedTick == now))
                    focus = marker.id;
            }
            if (windows.Count != 0) return string.Join("  |  ", windows);
            return next < 0 ? "前线关闭 · 完成剩余报文和枢纽任务" : $"下轮前线 {Clock(next)} · 平报需主动取送";
        }

        private static string ZoneStatus(RelayFrontlineObjective zone, int controller)
        {
            if (zone.winnerSide >= 0) return SideLabel(controller) + "已夺取";
            if (controller < 0) return zone.redStrength > 0 && zone.blueStrength > 0 ? "争夺中" : "待占领";
            string seconds = (zone.heldTicks / 10f).ToString("0.0", CultureInfo.InvariantCulture);
            return $"{SideLabel(controller)} {seconds}/8秒";
        }

        private static ObserverEntity ZoneMarker(RelayFrontlineObjective zone, int controller, string lane, string status) =>
            new ObserverEntity
            {
                id = 6_000_000 + zone.id, side = controller, kind = 4, visibleToMask = AllSides, activity = "frontline",
                x = (zone.minX + zone.maxX) * 0.5f, y = (zone.minY + zone.maxY) * 0.5f,
                zoneWidth = zone.maxX - zone.minX + 1, zoneHeight = zone.maxY - zone.minY + 1,
                shortLabel = lane + "前线",
                label = $"{lane}前线 · {status}\n红方联通 {zone.redStrength} / 蓝方联通 {zone.blueStrength}\n奖励 {zone.rewardHalfPoints / 2} 分"
            };

        private static string SideLabel(int side) => side == 0 ? "红方" : "蓝方";
        private static string YesNo(bool yes) => yes ? "是" : "否";
        private static string Clock(int tick) => $"{tick / 600:00}:{tick / 10 % 60:00}";

        private static string LaneLabel(string lane) => lane switch { "west" => "西翼", "east" => "东翼", _ => "中央" };
        private static string RoleLabel(UnitRole role) => role switch
        {
            UnitRole.Communicator => "通信员",
            UnitRole.Engineer => "工兵",
            _ => "运输员"
        };

        private static string SiteLabel(string kind) => kind switch
        {
            "headquarters" => "指挥所",
            "report" => "前沿报点",
            "depot" => "兵站",
            "central-depot" => "公共兵站",
            "hub" => "联合枢纽",
            "airdrop" => "公共空投",
            _ => kind
        };
        private static string MessageLabel(string kind) => kind switch
        {
            "plain" => "平报",
            "urgent" => "急报",
            "secret" => "密报",
            "broadcast" => "通播",
            "assault" => "总攻令",
            _ => kind
        };
        private static string ScoreLabel(string reason) => reason switch
        {
            "bridge-construction" => "建桥",
            "relay-construction" => "建中继",
            "hub-personnel" => "枢纽人员",
            "hub-network" => "枢纽通信",
            "hub-materials" => "枢纽器材",
            "material-remainder" => "器材结余",
            "frontline-control" => "前线争夺",
            _ => MessageLabel(reason.Replace("-delivery", ""))
        };
        private static string TaskLabel(string task) => task switch
        {
            "idle" => "待命/驻守",
            "moveTo" or "move" => "前往目标",
            "setupStation" => "正在架台",
            "decode" => "正在译电",
            "buildBridge" => "正在建桥",
            "buildRelay" => "正在建中继",
            "pickup" => "装载器材",
            "deliverMaterials" => "向枢纽交付器材",
            "loadMsg" => "取报",
            "deliverMsg" => "交报",
            "wait" => "等待",
            _ => task
        };
    }
}
