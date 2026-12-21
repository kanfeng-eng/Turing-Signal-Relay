#nullable enable
using System.Security.Cryptography;
using System.Text;

namespace TuringSignalRelay.Evaluation;

public sealed class MysterySideActions
{
    public int Moves { get; set; }
    public int SetupStations { get; set; }
    public int WithdrawStations { get; set; }
    public int Suppresses { get; set; }
    public int Pickups { get; set; }
    public int Transfers { get; set; }
    public int HubDeliveries { get; set; }
    public int BuildBridgeOrders { get; set; }
    public int BuildRelayOrders { get; set; }
}

public sealed class MysteryActionDigest
{
    public MysterySideActions Self { get; set; } = new();
    public MysterySideActions Opp { get; set; } = new();

    public static MysteryActionDigest Extract(RelayRecording? recording, int[] teamOrder, int challengerTeam = 0)
    {
        var digest = new MysteryActionDigest();
        if (recording?.frames == null || teamOrder is not { Length: 2 }) return digest;
        int selfSide = teamOrder[0] == challengerTeam ? 0 : 1;

        foreach (var frame in recording.frames)
        {
            if (frame?.batches == null) continue;
            foreach (var batch in frame.batches)
            {
                if (batch?.actions == null || batch.side is not (0 or 1)) continue;
                var bucket = batch.side == selfSide ? digest.Self : digest.Opp;
                foreach (var cmd in batch.actions)
                {
                    if (cmd == null) continue;
                    switch (cmd.action)
                    {
                        case "moveTo": bucket.Moves++; break;
                        case "setupStation": bucket.SetupStations++; break;
                        case "withdrawStation": bucket.WithdrawStations++; break;
                        case "suppress": bucket.Suppresses++; break;
                        case "pickup": bucket.Pickups++; break;
                        case "transferMaterials": bucket.Transfers++; break;
                        case "deliverMaterials": bucket.HubDeliveries++; break;
                        case "buildBridge": bucket.BuildBridgeOrders++; break;
                        case "buildRelay": bucket.BuildRelayOrders++; break;
                    }
                }
            }
        }
        return digest;
    }
}

/// <summary>
/// Deterministic, zero-LLM, side-channel-safe 6-beat Bo2 Shortwave Broadcast Commentary &
/// 4-Pillar Qualitative Telemetry mapper for Mystery Box matches.
/// Combines in-memory RelayState structures (bridges, fixed relay stations, radio nodes,
/// decoded/expired secret messages, hub materials, lane ledger) AND in-memory unit-action digests
/// (setupStation, suppress, transferMaterials, deliverMaterials, moveTo) into vivid,
/// engineering-rich commentary with ZERO coordinates, ZERO exact scores/ticks, ZERO seeds,
/// ZERO replay retention, and SSR opponent-detail shielding.
/// </summary>
public static class MysteryCommentaryGenerator
{
    private static readonly Dictionary<string, string[]> OpeningTemplates = new(StringComparer.Ordinal)
    {
        ["SSR"] = [
            "接收机捕获一段高能量密度加密短波，载波特征直指初赛八强保密池。",
            "主频突然出现极稳的强信号锁定，本场盲盒隔空接通了初赛八强梯队。",
            "短波频谱瞬间拉满，本次对手来自初赛八强匿名样本库。",
            "一段几乎没有杂波的高阶载波切入频道，来源标定为初赛八强频段。",
            "高优先级加密握手完成，你的版本将在无视野盲测中直面初赛八强。",
            "稀缺频段接入成功，对端对应本届初赛八强强队之一。"
        ],
        ["SR"] = [
            "接收机锁定一段高密度短波，对手来自初赛 9 至 20 名强队频段。",
            "中高频载波稳步切入，本次盲盒匹配到初赛前二十精锐梯队。",
            "加密频段同步完成，对端信号来自初赛强队区间。",
            "一段节奏紧凑的强载波接入频道，来源归类为初赛 9 至 20 名池。",
            "信号包络规整有力，本场将与初赛前二十强匿名版本展开双局博弈。",
            "高活跃度匿名波段握手成功，对手处于初赛第二梯队前列。"
        ],
        ["R"] = [
            "常规短波频段接入，本次盲盒匹配到初赛正式完赛版本。",
            "标准加密信道握手完成，对端为初赛正选匿名队伍。",
            "接收机捕获一段平稳的初赛电波，双方进入盲盒换边切磋。",
            "无标识配对完成，对手来自本届初赛正式完赛梯队。",
            "标准波段锁频成功，本次交手对象为初赛正选匿名样本。",
            "常规载波信号清晰，双方正式展开盲盒双局换边对抗。"
        ],
        ["N"] = [
            "接收机从历史归档频段打捞出一段赛季早期切片，盲盒切磋启动。",
            "一段带着赛季演进印记的历史电波接入频道，对端为非终版提交。",
            "时间切片信号握手完成，本次盲盒命中了某支队伍迭代途中的旧版代码。",
            "归档波段重新发声，双方将在双局换边中检验这份历史工程切片。",
            "短波捕获到一份赛季早期编译切片，进入加密盲盒试炼。",
            "历史频段解锁成功，对端来自本届赛事演进过程中的早期版本。"
        ]
    };

    private sealed record GameTelemetry(
        int SelfScore,
        int OppScore,
        int SelfDeltaTotal,
        int DeltaOpen,
        int DeltaMid,
        int DeltaStorm,
        int DeltaLate,
        int LeadChanges,
        int FrontlineDelta,
        int PlainDelta,
        int SecretDelta,
        int InfraDelta,
        int SelfPlainCount,
        int OppPlainCount,
        int SelfPlainTimelyCount,
        int SelfPlainPreStorm,
        int SelfPlainPostStorm,
        int SelfSecretDecoded,
        int SelfSecretExpired,
        int SelfSecretLateCount,
        int SelfBridgeCount,
        int OppBridgeCount,
        int SelfFirstBridgeTick,
        int OppFirstBridgeTick,
        int SelfStationCount,
        int OppStationCount,
        int SelfConnectedNodes,
        int SelfHubMaterials,
        bool HubPersonnel,
        bool HubNetwork,
        bool HubMaterials,
        int WestDelta,
        int CenterDelta,
        int EastDelta,
        bool SelfWon,
        bool OppWon,
        bool SelfComeback,
        bool OppComeback,
        bool SelfForfeit,
        bool OppForfeit,
        MysterySideActions SelfAct,
        MysterySideActions OppAct)
    {
        public int HubCount => (HubPersonnel ? 1 : 0) + (HubNetwork ? 1 : 0) + (HubMaterials ? 1 : 0);
    }

    public static MysteryCommentaryRecord Generate(
        ContestMatch match,
        RelaySeriesResult series,
        IReadOnlyList<MysteryActionDigest?>? actionDigests = null)
    {
        string rarity = PlaygroundKinds.ParseMysteryRarity(match.RoundName);
        int hashSeed = DeterministicInt(match.Id);
        string outcome = series.winnerTeam == 0 ? "win" : series.winnerTeam == 1 ? "loss" : "draw";

        var d1 = actionDigests is { Count: > 0 } ? actionDigests[0] : null;
        var d2 = actionDigests is { Count: > 1 } ? actionDigests[1] : null;
        var g1 = AnalyzeGame(series.games is { Length: > 0 } ? series.games[0] : null, d1, challengerTeam: 0);
        var g2 = AnalyzeGame(series.games is { Length: > 1 } ? series.games[1] : null, d2, challengerTeam: 0);

        bool hasDecisive = series.decisiveGame != null;
        bool oppFault = g1.OppForfeit || g2.OppForfeit || (series.decisiveGame is { forfeit: true } dg && FaultBelongsToTeam(dg, 1));
        bool selfFault = g1.SelfForfeit || g2.SelfForfeit || (series.decisiveGame is { forfeit: true } dg2 && FaultBelongsToTeam(dg2, 0));
        bool refund = oppFault && !selfFault;

        int sumFrontline = g1.FrontlineDelta + g2.FrontlineDelta;
        int sumPlain = g1.PlainDelta + g2.PlainDelta;
        int sumSecret = g1.SecretDelta + g2.SecretDelta;
        int sumInfra = g1.InfraDelta + g2.InfraDelta;
        int sumOpen = g1.DeltaOpen + g2.DeltaOpen;
        int sumMid = g1.DeltaMid + g2.DeltaMid;
        int sumStorm = g1.DeltaStorm + g2.DeltaStorm;
        int sumLate = g1.DeltaLate + g2.DeltaLate;
        int sumPreStorm = sumOpen + sumMid;

        int sumPlainCnt = g1.SelfPlainCount + g2.SelfPlainCount;
        int sumPlainOpp = g1.OppPlainCount + g2.OppPlainCount;
        int sumPlainTimely = g1.SelfPlainTimelyCount + g2.SelfPlainTimelyCount;
        double timelyRatio = sumPlainCnt > 0 ? (double)sumPlainTimely / sumPlainCnt : 0.0;
        int preStormPlain = g1.SelfPlainPreStorm + g2.SelfPlainPreStorm;
        int postStormPlain = g1.SelfPlainPostStorm + g2.SelfPlainPostStorm;
        double stormRetention = preStormPlain >= 4 ? (double)postStormPlain / preStormPlain : -1.0;

        int totalBridgesSelf = g1.SelfBridgeCount + g2.SelfBridgeCount;
        int totalBridgesOpp = g1.OppBridgeCount + g2.OppBridgeCount;
        int totalStationsSelf = g1.SelfStationCount + g2.SelfStationCount;
        int totalStationsOpp = g1.OppStationCount + g2.OppStationCount;
        int hubTotal6 = g1.HubCount + g2.HubCount;
        int netDiff = series.totalScoreHalfPoints is { Length: 2 }
            ? Math.Abs(series.totalScoreHalfPoints[0] - series.totalScoreHalfPoints[1])
            : Math.Abs(g1.SelfDeltaTotal + g2.SelfDeltaTotal);

        var metrics = BuildMetrics(
            sumFrontline, sumPlain, sumSecret, sumInfra,
            timelyRatio, sumPlainCnt, sumPlainOpp,
            totalBridgesSelf, totalBridgesOpp, totalStationsSelf, hubTotal6, sumStorm,
            g1, g2, rarity);

        var stamps = EvaluateMatchStamps(
            rarity, outcome, refund, hasDecisive, netDiff, g1, g2,
            sumFrontline, sumPlain, sumSecret, sumInfra, sumStorm, sumPreStorm);

        string archetype = ClassifyArchetype(outcome, refund, selfFault, hasDecisive, netDiff, g1, g2, sumStorm, sumPreStorm, sumSecret, sumFrontline);

        string[] openings = OpeningTemplates.GetValueOrDefault(rarity, OpeningTemplates["R"]);
        int openingIdx = Math.Abs(hashSeed) % openings.Length;

        string beat1 = RenderOpeningAndBuildings(openings[openingIdx], g1, g2, totalBridgesSelf, totalBridgesOpp, totalStationsSelf, totalStationsOpp, rarity, selfFault, oppFault, hashSeed + 7);
        string beat2 = RenderGame1Red(g1, rarity, hashSeed + 17);
        string beat3 = RenderGame2Blue(g1, g2, rarity, hashSeed + 31);
        string beat4 = RenderStormAndActions(g1, g2, sumStorm, timelyRatio, sumPlainCnt, sumPlainOpp, stormRetention, rarity, selfFault, oppFault, hashSeed + 47);
        string beat5 = RenderEndgameAndCoaching(g1, g2, hasDecisive, selfFault, oppFault, outcome, netDiff,
            sumOpen, sumMid, sumStorm, sumLate, sumFrontline, sumPlain, sumSecret, sumInfra, hashSeed + 61);
        string beat6 = RenderVerdict(outcome, rarity, archetype, refund, stamps, hashSeed + 79);

        return new MysteryCommentaryRecord
        {
            Schema = "tsr-mystery-commentary-v2",
            RarityTier = rarity,
            Outcome = outcome,
            Archetype = archetype,
            OpponentFaultRefund = refund,
            OpeningVariant = openingIdx,
            Metrics = metrics,
            Stamps = stamps,
            Beats =
            [
                new() { Phase = "capture", Label = "频段与基建", Text = beat1 },
                new() { Phase = "game1", Label = "首局执红", Text = beat2 },
                new() { Phase = "game2", Label = "易边执蓝", Text = beat3 },
                new() { Phase = "telemetry", Label = "动作与雷暴", Text = beat4 },
                new() { Phase = "finish", Label = "复盘诊断", Text = beat5 },
                new() { Phase = "verdict", Label = "终局电报", Text = beat6 }
            ]
        };
    }

    private static bool FaultBelongsToTeam(RelayGameOutcome g, int teamIndex) =>
        g.forfeit && g.faultSide is 0 or 1 && g.teamBySide is { Length: 2 } && g.teamBySide[g.faultSide] == teamIndex;

    private static GameTelemetry AnalyzeGame(RelayGameOutcome? game, MysteryActionDigest? digest, int challengerTeam)
    {
        var selfAct = digest?.Self ?? new MysterySideActions();
        var oppAct = digest?.Opp ?? new MysterySideActions();
        if (game?.result?.finalSnapshot == null || game.teamBySide is not { Length: 2 })
            return new(0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 99999, 99999, 0, 0, 0, 0, false, false, false, 0, 0, 0, false, false, false, false, false, false, selfAct, oppAct);

        int selfSide = game.teamBySide[0] == challengerTeam ? 0 : 1;
        int oppSide = 1 - selfSide;
        bool selfForfeit = game.forfeit && game.faultSide == selfSide;
        bool oppForfeit = game.forfeit && game.faultSide == oppSide;

        var snap = game.result.finalSnapshot;
        int selfScore = snap.scoreHalfPoints is { Length: 2 } ? snap.scoreHalfPoints[selfSide] : 0;
        int oppScore = snap.scoreHalfPoints is { Length: 2 } ? snap.scoreHalfPoints[oppSide] : 0;
        int totalDelta = selfScore - oppScore;

        var laneByObjectiveId = new Dictionary<int, string>();
        if (snap.frontline != null)
        {
            foreach (var obj in snap.frontline)
                laneByObjectiveId[obj.id] = obj.lane ?? "";
        }

        int dOpen = 0, dMid = 0, dStorm = 0, dLate = 0;
        int dFront = 0, dPlain = 0, dSecret = 0, dInfra = 0;
        int selfPlain = 0, oppPlain = 0, selfPlainTimely = 0, selfPlainPre = 0, selfPlainPost = 0, selfSecretLate = 0;
        int west = 0, center = 0, east = 0;
        bool hubP = false, hubN = false, hubM = false;
        int runningDelta = 0, prevSign = 0, leadChanges = 0;

        if (snap.ledger != null)
        {
            foreach (var entry in snap.ledger.OrderBy(e => e.tick))
            {
                if (entry.side is not (0 or 1)) continue;
                int signed = entry.side == selfSide ? entry.awardedHalfPoints : -entry.awardedHalfPoints;
                runningDelta += signed;
                int curSign = runningDelta > 20 ? 1 : runningDelta < -20 ? -1 : 0;
                if (curSign != 0)
                {
                    if (prevSign != 0 && curSign != prevSign) leadChanges++;
                    prevSign = curSign;
                }

                if (entry.tick <= 1800) dOpen += signed;
                else if (entry.tick <= 3600) dMid += signed;
                else if (entry.tick <= 6000) dStorm += signed;
                else dLate += signed;

                switch (entry.reason)
                {
                    case "frontline-control":
                        dFront += signed;
                        if (laneByObjectiveId.TryGetValue(entry.messageId, out var lane))
                        {
                            if (lane == "west") west += signed;
                            else if (lane == "center") center += signed;
                            else if (lane == "east") east += signed;
                        }
                        break;
                    case "plain-delivery":
                        dPlain += signed;
                        if (entry.side == selfSide)
                        {
                            selfPlain++;
                            if (entry.awardedHalfPoints > entry.baseHalfPoints) selfPlainTimely++;
                            if (entry.tick <= 3600) selfPlainPre++;
                            else if (entry.tick <= 7200) selfPlainPost++;
                        }
                        else oppPlain++;
                        break;
                    case "secret-delivery":
                    case "urgent-delivery":
                    case "assault-delivery":
                        dSecret += signed;
                        if (entry.side == selfSide && entry.tick > 5400) selfSecretLate++;
                        break;
                    case "bridge-construction":
                    case "relay-construction":
                    case "hub-personnel":
                    case "hub-network":
                    case "hub-materials":
                    case "material-remainder":
                        dInfra += signed;
                        if (entry.side == selfSide)
                        {
                            if (entry.reason == "hub-personnel") hubP = true;
                            else if (entry.reason == "hub-network") hubN = true;
                            else if (entry.reason == "hub-materials") hubM = true;
                        }
                        break;
                }
            }
        }

        int selfBridges = 0, oppBridges = 0, selfFirstBridge = 99999, oppFirstBridge = 99999;
        if (snap.bridges != null)
        {
            foreach (var b in snap.bridges)
            {
                if (b.side == selfSide)
                {
                    selfBridges++;
                    if (b.completedTick < selfFirstBridge) selfFirstBridge = b.completedTick;
                }
                else if (b.side == oppSide)
                {
                    oppBridges++;
                    if (b.completedTick < oppFirstBridge) oppFirstBridge = b.completedTick;
                }
            }
        }

        int selfStations = 0, oppStations = 0;
        if (snap.stations != null)
        {
            foreach (var st in snap.stations)
            {
                if (st.side == selfSide) selfStations++;
                else if (st.side == oppSide) oppStations++;
            }
        }

        int selfConnectedNodes = 0;
        if (snap.nodes != null)
        {
            foreach (var n in snap.nodes)
            {
                if (n.side == selfSide && n.connectedToHome && n.active) selfConnectedNodes++;
            }
        }

        int selfSecretDecoded = 0, selfSecretExpired = 0;
        if (snap.messages != null)
        {
            foreach (var msg in snap.messages)
            {
                if (msg.side != selfSide || msg.kind == "plain") continue;
                if (msg.decoded && msg.deliveredTick >= 0) selfSecretDecoded++;
                else if (msg.expired) selfSecretExpired++;
            }
        }

        int selfHubMat = snap.hubMaterials is { Length: 2 } ? snap.hubMaterials[selfSide] : 0;

        bool selfWon = oppForfeit || (!selfForfeit && totalDelta > 0);
        bool oppWon = selfForfeit || (!oppForfeit && totalDelta < 0);
        int preStorm = dOpen + dMid;
        bool selfComeback = selfWon && preStorm < -90 && (dStorm + dLate) > 140;
        bool oppComeback = oppWon && preStorm > 90 && (dStorm + dLate) < -140;

        return new(
            selfScore, oppScore, totalDelta,
            dOpen, dMid, dStorm, dLate, leadChanges,
            dFront, dPlain, dSecret, dInfra,
            selfPlain, oppPlain, selfPlainTimely, selfPlainPre, selfPlainPost,
            selfSecretDecoded, selfSecretExpired, selfSecretLate,
            selfBridges, oppBridges, selfFirstBridge, oppFirstBridge,
            selfStations, oppStations, selfConnectedNodes, selfHubMat,
            hubP, hubN, hubM,
            west, center, east,
            selfWon, oppWon, selfComeback, oppComeback,
            selfForfeit, oppForfeit,
            selfAct, oppAct);
    }

    private static string ClassifyArchetype(
        string outcome, bool refund, bool selfFault, bool hasDecisive, int netDiff,
        GameTelemetry g1, GameTelemetry g2, int sumStorm, int sumPreStorm, int sumSecret, int sumFrontline)
    {
        if (refund) return "对端失稳返还";
        if (selfFault) return "帧预算中断局";
        if (hasDecisive) return outcome == "win" ? "加赛绝杀局" : "加赛惜败局";
        if (outcome == "draw") return "双边均势局";
        int totalSuppress = g1.SelfAct.Suppresses + g2.SelfAct.Suppresses + g1.OppAct.Suppresses + g2.OppAct.Suppresses;
        if (outcome == "win")
        {
            if ((!g1.SelfWon && g2.SelfWon) || g1.SelfComeback || g2.SelfComeback || (sumPreStorm < -110 && sumStorm > 80))
                return "逆风翻盘局";
            if (g1.SelfWon && g2.SelfWon && netDiff >= 500)
                return "双边压制局";
            if (totalSuppress >= 6)
                return "电抗博弈胜";
            if (g1.SelfWon && g2.SelfWon)
                return "双边连胜局";
            if (netDiff < 160)
                return "毫厘险胜局";
            if (sumSecret >= 140)
                return "密信致胜局";
            if (sumStorm >= 120)
                return "雷暴发力局";
            return "稳健控场局";
        }
        else
        {
            if (g1.SelfWon && g2.OppWon) return "换边遭逆转";
            if (netDiff < 160) return "毫厘惜败局";
            if (totalSuppress >= 6) return "电抗拉锯局";
            if (g1.LeadChanges + g2.LeadChanges >= 4) return "拉锯告负局";
            if (sumFrontline <= -260) return "正面高压局";
            return "强敌试炼局";
        }
    }

    private static (string Level, string Label) BandMetric(int delta, int edgeCut, int domCut)
    {
        if (delta >= domCut) return ("dominant", "明显占优");
        if (delta >= edgeCut) return ("edge", "略占上风");
        if (delta <= -domCut) return ("pressured", "明显承压");
        if (delta <= -edgeCut) return ("behind", "略处下风");
        return ("even", "势均力敌");
    }

    private static List<MysteryMetricItem> BuildMetrics(
        int dFront, int dPlain, int dSecret, int dInfra,
        double timelyRatio, int plainSelf, int plainOpp,
        int bridgesSelf, int bridgesOpp, int stationsSelf, int hubTotal6, int dStorm,
        GameTelemetry g1, GameTelemetry g2, string rarity)
    {
        var f = BandMetric(dFront, 70, 220);
        var p = BandMetric(dPlain, 80, 240);
        var s = BandMetric(dSecret, 60, 180);
        var i = BandMetric(dInfra, 40, 120);

        string fHint = rarity == "SSR"
            ? (dFront >= 70 ? "多线波次推进占先" : dFront <= -70 ? "正面阵地抗压偏紧" : "多线交锋拉锯均衡")
            : DominantLaneHint(g1.WestDelta + g2.WestDelta, g1.CenterDelta + g2.CenterDelta, g1.EastDelta + g2.EastDelta);

        string pHint = plainSelf == 0
            ? "常规信件样本较少"
            : timelyRatio >= 0.72
                ? (plainSelf > plainOpp + 4 ? "高频投递且时效率出众" : "高时效加分率稳健")
                : timelyRatio >= 0.45
                    ? (plainSelf < plainOpp - 4 ? "时效平稳但总量略落后" : "链路吞吐节奏平稳")
                    : "投递链路偏长、时效衰减";

        int secExpired = g1.SelfSecretExpired + g2.SelfSecretExpired;
        string sHint = dSecret >= 60
            ? (g1.SelfSecretLateCount + g2.SelfSecretLateCount >= 2 ? "中后期密信破译收割精准" : "高价值密信转化到位")
            : dSecret <= -60
                ? (secExpired >= 2 ? "部分密信破译超时流失" : "密信窗口被对端抢占")
                : "双方密信节奏咬合接近";

        string iHint = $"我方建桥 {bridgesSelf} 座 · 中继站 {stationsSelf} 座" + (hubTotal6 >= 5 ? " · 枢纽满额" : "");

        return
        [
            new() { Key = "frontline", Label = "正面夺点", Level = f.Level, LevelLabel = f.Label, Hint = fHint },
            new() { Key = "plain", Label = "普信吞吐", Level = p.Level, LevelLabel = p.Label, Hint = pHint },
            new() { Key = "secret", Label = "密信博弈", Level = s.Level, LevelLabel = s.Label, Hint = sHint },
            new() { Key = "infra", Label = "基建与枢纽", Level = i.Level, LevelLabel = i.Label, Hint = iHint }
        ];
    }

    private static string DominantLaneHint(int west, int center, int east)
    {
        int aw = Math.Abs(west), ac = Math.Abs(center), ae = Math.Abs(east);
        int max = Math.Max(aw, Math.Max(ac, ae));
        if (max < 50) return "三线波次拉锯均衡";
        int positiveLanes = (west >= 45 ? 1 : 0) + (center >= 45 ? 1 : 0) + (east >= 45 ? 1 : 0);
        if (positiveLanes >= 2) return "多线开花、全面压制";
        if (ac >= aw && ac >= ae) return center >= 0 ? "中路主轴率先打通" : "中路正面承受较大压迫";
        if (aw >= ae) return west >= 0 ? "西翼侧线节奏占优" : "西翼侧线易手偏多";
        return east >= 0 ? "东翼侧线推进顺畅" : "东翼侧线防守承压";
    }

    private static List<string> EvaluateMatchStamps(
        string rarity, string outcome, bool refund, bool hasDecisive, int netDiff,
        GameTelemetry g1, GameTelemetry g2,
        int dFront, int dPlain, int dSecret, int dInfra, int dStorm, int dPreStorm)
    {
        var list = new List<string>();
        if (refund || outcome != "win") return list;

        if (g1.SelfWon && g2.SelfWon && !g1.OppForfeit && !g2.OppForfeit) list.Add("sweep");
        if ((!g1.SelfWon && g2.SelfWon) || g1.SelfComeback || g2.SelfComeback || (dPreStorm < -120 && dStorm > 80))
            list.Add("comeback");
        if (dStorm >= 90) list.Add("storm_rock");
        if (rarity == "SSR") list.Add("giant_slayer");
        if (dPlain >= 80 && dInfra >= 40) list.Add("signal_master");
        if (dSecret >= 120) list.Add("secret_ace");
        if (hasDecisive || (netDiff > 0 && netDiff <= 180)) list.Add("nail_biter");
        return list;
    }

    private static string RenderOpeningAndBuildings(
        string baseOpening, GameTelemetry g1, GameTelemetry g2,
        int bridgesSelf, int bridgesOpp, int stationsSelf, int stationsOpp,
        string rarity, bool selfFault, bool oppFault, int seed)
    {
        if (selfFault || oppFault) return baseOpening;

        int selfSetups = g1.SelfAct.SetupStations + g2.SelfAct.SetupStations;
        int oppSetups = g1.OppAct.SetupStations + g2.OppAct.SetupStations;
        int selfTransfers = g1.SelfAct.Transfers + g2.SelfAct.Transfers;
        bool fasterBridge = (g1.SelfFirstBridgeTick + 150 < g1.OppFirstBridgeTick) || (g2.SelfFirstBridgeTick + 150 < g2.OppFirstBridgeTick);
        bool slowerBridge = (g1.OppFirstBridgeTick + 150 < g1.SelfFirstBridgeTick) || (g2.OppFirstBridgeTick + 150 < g2.SelfFirstBridgeTick);

        string ownBuild = $"建筑方面，我方双局累计落成 {bridgesSelf} 座过河桥与 {stationsSelf} 座固定中继站";
        if (selfTransfers >= 2) ownBuild += "，工兵与运输兵之间配合了物资接力传递以提速铺网";
        else if (selfSetups >= 8) ownBuild += $"，通信兵并穿插进行了 {selfSetups} 次便携移动电台架设";

        string oppStyle;
        if (rarity == "SSR")
        {
            oppStyle = stationsOpp >= stationsSelf + 3
                ? "；对端偏向高密度固定中继骨干路线，信网纵深极厚"
                : oppSetups >= 10
                    ? "；对端通信兵走高频便携电台游走路线，机动补盲能力极强"
                    : fasterBridge
                        ? "；我方首桥抢通早于对端，前期过河节奏占先"
                        : slowerBridge
                            ? "；对端开局抢桥速度更果断，前期建立起先手压力"
                            : "；双方开局架桥与铺网节奏咬合紧密";
        }
        else
        {
            string oppB = bridgesOpp > bridgesSelf ? "建桥数量更积极" : bridgesOpp < bridgesSelf ? "建桥更克制" : "建桥数与我方持平";
            string oppNet = stationsOpp >= stationsSelf + 2
                ? "、偏重多座固定中继站铺开骨干网"
                : oppSetups >= 10
                    ? "、更依赖通信兵反复展开便携移动电台补位"
                    : "、中继基建规模与我方相近";
            string speed = fasterBridge ? "，我方首桥完工更快" : slowerBridge ? "，对端首桥落地更早" : "";
            oppStyle = $"；对手整体{oppB}{oppNet}{speed}";
        }

        return $"{baseOpening}{ownBuild}{oppStyle}。";
    }

    private static string DominantPillarClause(GameTelemetry g, string rarity, bool forSelfWin, int seed)
    {
        int s = forSelfWin ? 1 : -1;
        int f = g.FrontlineDelta * s, p = g.PlainDelta * s, sec = g.SecretDelta * s, inf = g.InfraDelta * s;
        int best = Math.Max(Math.Max(f, p), Math.Max(sec, inf));
        if (best < 60)
            return Pick(seed, ["正面、信件与基建三路均衡发力", "各条得分线齐头并进、没有明显短板"]);
        if (f == best)
        {
            if (rarity == "SSR")
                return Pick(seed, ["多线正面波次的持续压迫成为决定性筹码", "正面阵地争夺的高转化率撑起了整局优势"]);
            string lane = DominantLaneName(g.WestDelta * s, g.CenterDelta * s, g.EastDelta * s);
            return Pick(seed, [
                $"{lane}正面波次连续拿点成为最直接的拉开点",
                $"在{lane}阵地建立了高密度站位优势并把领先滚大",
                $"{lane}夺点效率明显高出一截，迫使对手疲于补防"
            ]);
        }
        if (p == best)
            return Pick(seed, [
                "高频普信投递与稳定时效加分源源不断积累净差",
                "短链路普信循环效率惊人，靠持续经济雪球拖垮了对手节奏",
                "密集而高效的普信吞吐成为本局最稳健的得分引擎"
            ]);
        if (sec == best)
            return Pick(seed, [
                "关键刷新的高价值密信被精准破译并送达，瞬间改写比分曲线",
                "密信窗口的提前卡位与破译交付直接砸开了分差缺口",
                "几波高额密信交付打得极为果断，成为胜负天平的决定砝码"
            ]);
        return Pick(seed, [
            "完整的桥梁中继铺设与终盘枢纽考核贡献了关键分差",
            "扎实的基建布局与终盘三项枢纽收口为本局锁定了胜局"
        ]);
    }

    private static string DominantLaneName(int w, int c, int e)
    {
        if (c >= w && c >= e) return "中路";
        return w >= e ? "西线" : "东线";
    }

    private static string MarginBandText(int absDelta) => absDelta switch
    {
        < 110 => "微弱分差",
        < 280 => "稳健优势",
        _ => "显著压制"
    };

    private static string LeadDynamicsClause(GameTelemetry g, bool selfWon)
    {
        if (g.LeadChanges >= 3)
            return "整局比分多次交替领先，攻防转换节奏极快，";
        if (g.LeadChanges == 0 && Math.Abs(g.SelfDeltaTotal) >= 220)
            return selfWon ? "从前中期便一路领跑几乎未给对手喘息空间，" : "从开局便陷入持续承压，节奏始终被对手牵制，";
        return "";
    }

    private static string ActionSparkClause(GameTelemetry g)
    {
        if (g.SelfAct.Suppresses >= 3 && g.OppAct.Suppresses >= 3)
            return "双方通信兵多次前压互施电子压制，电台反复断连重启";
        if (g.OppAct.Suppresses >= 3)
            return "对端通信兵多次抵近发动电子压制，刻意干扰我方前线电台与中继站";
        if (g.SelfAct.Suppresses >= 3)
            return "我方通信兵主动前出施放电子压制，有效迟滞了对端中继转发";
        if (g.SelfSecretExpired >= 2)
            return "我方有部分密信未能在时限前完成破译送达，损失了可观爆发分";
        if (g.SelfSecretDecoded >= 3)
            return "我方密信现场破译与护送衔接非常利落";
        return "";
    }

    private static string RenderGame1Red(GameTelemetry g1, string rarity, int seed)
    {
        if (g1.SelfForfeit)
            return "首局执红行进途中我方触发异常中断，未能走完九千帧，首局提前告负。";
        if (g1.OppForfeit)
            return "首局执红期间对端载波突然强烈衰减并中断，我方顺势拿下首局。";

        string driver = DominantPillarClause(g1, rarity, forSelfWin: g1.SelfWon, seed + 3);
        string band = MarginBandText(Math.Abs(g1.SelfDeltaTotal));
        string leadDyn = LeadDynamicsClause(g1, g1.SelfWon);
        string spark = ActionSparkClause(g1);
        string sparkTail = string.IsNullOrEmpty(spark) ? "" : $"；局中{spark}";

        if (g1.SelfComeback)
            return $"首局执红前半程一度处于落后局面，但 3600 帧雷暴收缩后局势彻底反转，{driver}{sparkTail}，后程完成翻盘。";
        if (g1.OppComeback)
            return $"首局执红开局曾握有先手优势，可惜雷暴收缩后节奏断档，对端凭借{driver}在中后段完成反超{sparkTail}。";
        if (g1.SelfWon)
            return $"首局执红{leadDyn}我方以{band}拔得头筹，{driver}{sparkTail}。";
        if (g1.OppWon)
            return $"首局执红{leadDyn}对端以{band}先声夺人，{driver}{sparkTail}。";
        return $"首局执红双方寸土不让，九千帧战罢比分精确打平{sparkTail}，悬念全部押注在换边次局。";
    }

    private static string RenderGame2Blue(GameTelemetry g1, GameTelemetry g2, string rarity, int seed)
    {
        if (g2.SelfForfeit)
            return "易边执蓝后我方再度出现信号中断，错失后手翻盘或扩大战果的机会。";
        if (g2.OppForfeit)
            return "易边执蓝后对端信号依旧不稳，场面对我方较为宽松。";

        int swing = g2.SelfDeltaTotal - g1.SelfDeltaTotal;
        string dropPillar = WeakestPillarDeltaName(
            g2.FrontlineDelta - g1.FrontlineDelta,
            g2.PlainDelta - g1.PlainDelta,
            g2.SecretDelta - g1.SecretDelta,
            g2.InfraDelta - g1.InfraDelta);

        string sideBalanceNote = swing <= -240
            ? $"换边执蓝后净效较首局回落明显（尤其在「{dropPillar}」下滑最突出），建议排查蓝方对称坐标映射与后手开局逻辑。"
            : swing >= 240
                ? "我方执蓝后手发挥反而比执红更锐利，防守反击与中后盘调度颇具章法。"
                : "红蓝双边表现曲线相当接近，算法两侧对称性与适配度较为稳健。";

        string driver2 = DominantPillarClause(g2, rarity, forSelfWin: g2.SelfWon, seed + 5);
        string leadDyn2 = LeadDynamicsClause(g2, g2.SelfWon);
        string spark2 = ActionSparkClause(g2);
        string sparkPart = string.IsNullOrEmpty(spark2) ? "" : $"，期间{spark2}";

        if (g1.SelfWon && g2.SelfWon)
            return $"易边执蓝后{leadDyn2}我方毫无松懈完成双边连胜，次局{driver2}{sparkPart}；{sideBalanceNote}";
        if (g1.OppWon && g2.OppWon)
            return $"易边执蓝后局面仍未破冰，对端在次局同样依靠{driver2}牢牢掌控节奏{sparkPart}；{sideBalanceNote}";
        if (g1.SelfWon && g2.OppWon)
            return $"易边执蓝风云突变，对端换到红方先手后凭{driver2}扳回一城{sparkPart}；{sideBalanceNote}";
        if (g1.OppWon && g2.SelfWon)
            return $"易边执蓝我方迅速找回手感，{leadDyn2}依靠{driver2}强势扳回一局{sparkPart}；{sideBalanceNote}";
        return $"易边执蓝双方依旧难分伯仲，两局走势高度咬合{sparkPart}；{sideBalanceNote}";
    }

    private static string WeakestPillarDeltaName(int df, int dp, int ds, int di)
    {
        int min = Math.Min(Math.Min(df, dp), Math.Min(ds, di));
        if (min == df) return "正面波次";
        if (min == dp) return "普信链路";
        if (min == ds) return "密信窗口";
        return "基建与枢纽";
    }

    private static string RenderStormAndActions(
        GameTelemetry g1, GameTelemetry g2, int sumStorm,
        double timelyRatio, int plainSelf, int plainOpp, double stormRetention,
        string rarity, bool selfFault, bool oppFault, int seed)
    {
        if (selfFault)
            return "本场因我方执行中断未能采全九千帧动作与雷暴样本，建议优先在队内自测检查单帧 CPU 峰值与边界空指针。";
        if (oppFault)
            return "对端波形提前失稳，雷暴期对抗数据不完整；从我方自身动作记录看，常规架桥、铺网与投递链路运转正常。";

        // Action highlights: electronic warfare, portable stations, hub deliveries
        int selfSup = g1.SelfAct.Suppresses + g2.SelfAct.Suppresses;
        int oppSup = g1.OppAct.Suppresses + g2.OppAct.Suppresses;
        int selfMob = g1.SelfAct.SetupStations + g2.SelfAct.SetupStations;
        int selfHubDel = g1.SelfAct.HubDeliveries + g2.SelfAct.HubDeliveries;

        var actNotes = new List<string>();
        if (selfSup + oppSup >= 4)
            actNotes.Add($"电子对抗活跃（我方主动压制 {selfSup} 次，对端亦频繁试探干扰）");
        else if (selfSup > 0)
            actNotes.Add($"我方通信兵执行了 {selfSup} 次定向电子压制");
        else if (oppSup >= 2)
            actNotes.Add("对端多次动用电子压制打击中继，而我方全程以纯发育运营应战");

        if (selfMob >= 6)
            actNotes.Add($"我方通信兵高频收放便携移动电台（共架设 {selfMob} 次）动态填补盲区");
        if (selfHubDel >= 2 || g1.SelfHubMaterials + g2.SelfHubMaterials > 0)
            actNotes.Add($"中后期工兵/运输兵向中心枢纽完成了 {Math.Max(selfHubDel, (g1.SelfHubMaterials + g2.SelfHubMaterials > 0 ? 1 : 0))} 轮物资投送");

        string actionPrefix = actNotes.Count > 0 ? string.Join("，", actNotes) + "；" : "";

        string stormPart = sumStorm >= 100
            ? "3600–6000 帧雷暴收缩期是我方高光时段，缩圈补网与抗衰减能力明显占优"
            : sumStorm <= -100
                ? "3600–6000 帧雷暴窗口净分出现明显回撤，信号半径收缩后补位中继与前线续航偏慢"
                : "3600–6000 帧雷暴窗口双方净效咬合紧密，均顶住了缩圈带来的覆盖压力";

        string retentionPart = stormRetention >= 0.90
            ? "，雷暴期普信吞吐几乎零掉速"
            : stormRetention >= 0.62
                ? "，雷暴期普信吞吐保持稳健留存"
                : stormRetention >= 0
                    ? "，雷暴期普信交付量较前期明显回落"
                    : "";

        string plainPart = plainSelf == 0
            ? "普信投递样本偏少"
            : timelyRatio >= 0.72
                ? (plainSelf >= plainOpp ? "普信兼具高吞吐与高时效加分率" : "普信单封时效极佳但总交付频次略低于对端")
                : timelyRatio >= 0.45
                    ? "普信时效处于中游稳态"
                    : "普信交付耗帧偏长，错失了不少时效加成";

        var missedHubs = new List<string>();
        if (!g1.HubPersonnel || !g2.HubPersonnel) missedHubs.Add("人员归位");
        if (!g1.HubNetwork || !g2.HubNetwork) missedHubs.Add("信网连通");
        if (!g1.HubMaterials || !g2.HubMaterials) missedHubs.Add("物资留存");

        string hubPart = missedHubs.Count == 0
            ? "终盘枢纽三项考核（人员、信网、物资）双局满额达标"
            : missedHubs.Count == 1
                ? $"终盘枢纽仅「{missedHubs[0]}」偶有漏分，8500 帧前顺手收口即可补齐"
                : $"终盘枢纽在「{string.Join("、", missedHubs)}」出现失分，建议核查最后 500 帧的回防与运资触发";

        return $"{actionPrefix}{stormPart}{retentionPart}；{plainPart}；{hubPart}。";
    }

    private static string RenderEndgameAndCoaching(
        GameTelemetry g1, GameTelemetry g2,
        bool hasDecisive, bool selfFault, bool oppFault, string outcome, int netDiff,
        int sumOpen, int sumMid, int sumStorm, int sumLate,
        int dFront, int dPlain, int dSecret, int dInfra, int seed)
    {
        if (selfFault)
            return "由于我方出现运行中断，双局汇总判负；建议先用本地基准用例压测最坏帧耗时，确保留足安全余量。";
        if (oppFault)
            return "对端信号未能完成完整对局，系统已按盲盒规则自动返还本次抽卡次数，不计入今日额度消耗。";

        var quarters = new (string Name, int AbsDelta, int Delta)[]
        {
            ("开局前 3 分钟基建窗", Math.Abs(sumOpen), sumOpen),
            ("1800–3600 帧中前期波次", Math.Abs(sumMid), sumMid),
            ("3600–6000 帧雷暴收缩期", Math.Abs(sumStorm), sumStorm),
            ("6000–9000 帧终盘收口段", Math.Abs(sumLate), sumLate)
        };
        var pivot = quarters.OrderByDescending(q => q.AbsDelta).First();

        var pillars = new (string Name, int Delta, string Tip)[]
        {
            ("正面波次抢点", dFront, "优化波次集结提前量与多线兵力配比"),
            ("普信链路时效", dPlain, "增加关键渡口中继节点并缩短投递跳数"),
            ("密信窗口博弈", dSecret, "提前预留机动通信兵卡位破译高价值密信"),
            ("架桥中继与终盘枢纽", dInfra, "加快首桥完工与物资接力节奏，并守住 8500 帧后枢纽三项达标")
        };
        var weakest = pillars.OrderBy(x => x.Delta).First();
        var strongest = pillars.OrderByDescending(x => x.Delta).First();

        if (hasDecisive)
            return outcome == "win"
                ? $"常规双局总分完全相同，双方打入 1800 帧攻防加赛；最终我方在短时高压决胜中笑到最后。全场最大转折落在「{pivot.Name}」，「{strongest.Name}」最亮眼，后续可顺手{weakest.Tip}。"
                : $"常规双局完全同分拖入 1800 帧攻防加赛，我方在最后三分钟惜败。复盘重点可聚焦「{weakest.Name}」，尝试{weakest.Tip}。";

        if (outcome == "draw")
            return $"双局汇总势均力敌握手言和；本场「{strongest.Name}」为你争取到主动权，但「{weakest.Name}」拉平了分差，下一步可尝试{weakest.Tip}。";

        if (outcome == "win")
        {
            string pace = netDiff < 160 ? "毫厘之间惊险收下胜利" : netDiff >= 560 ? "全程建立起清晰压制" : "稳健掌控全场节奏拿下胜利";
            string coach = weakest.Delta < -40
                ? $"虽然取胜，但「{weakest.Name}」仍有失分缺口，面对更高频段时建议{weakest.Tip}。"
                : $"全场「{strongest.Name}」发挥尤为亮眼，各模块协同完整、没有明显短板。";
            return $"本场胜负手主要集中在「{pivot.Name}」，我方在{pace}；{coach}";
        }
        else
        {
            string gap = netDiff < 160 ? "仅以毫厘之差惜败，离逆转只差最后一波节奏" : netDiff >= 560 ? "整体落入下风，对端架构完整度与执行密度更高" : "在中后段逐步被拉开分差";
            return $"本场核心分水岭出现在「{pivot.Name}」，我方{gap}；最主要失分来自「{weakest.Name}」，建议针对该维度做单变量调优——{weakest.Tip}。";
        }
    }

    private static string RenderVerdict(string outcome, string rarity, string archetype, bool refund, List<string> stamps, int seed)
    {
        string verdictLabel = outcome == "win" ? "胜" : outcome == "loss" ? "负" : "平";
        string tierLabel = rarity switch
        {
            "SSR" => "SSR · 八强频段",
            "SR" => "SR · 强队频段",
            "R" => "R · 初赛正选",
            _ => "N · 历史切片"
        };
        string archText = string.IsNullOrEmpty(archetype) ? "" : $"战局定性：{archetype} · ";
        string stampText = stamps.Count > 0
            ? "解锁邮戳：" + string.Join(" / ", stamps.Select(c => MysteryStampCatalog.ByCode.TryGetValue(c, out var d) ? d.Name : c)) + " · "
            : "";
        string tail = refund
            ? "对端信号异常，本次抽卡次数已自动返还；加密波段已销毁。"
            : Pick(seed, [
                "加密波段已于结算后销毁，无回放与随机种子留档。",
                "本次盲盒信号已关闭，不保留回放、种子及对手标识。",
                "短波通道已清空，本局仅留存胜负、4 维体检与 6 段战报摘要。"
            ]);
        return $"判定：{verdictLabel} · 频段：{tierLabel} · {archText}{stampText}{tail}";
    }

    private static string Pick(int seed, string[] options) =>
        options[Math.Abs(seed) % options.Length];

    private static int DeterministicInt(string key)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes("tsr-mystery-nlg-v2:" + key));
        return BitConverter.ToInt32(hash, 0) & int.MaxValue;
    }
}
