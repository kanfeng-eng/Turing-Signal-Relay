using System;

namespace TuringSignalRelay;

internal static class ContractModeConfig
{
    internal static RelayConfig ForFeature(RelayConfig source, string mode, int? duration = null)
    {
        RelayConfig selected = source.Copy();
        selected.featureSet = mode;
        if (duration.HasValue) selected.durationTicks = duration.Value;
        selected.Validate();
        return selected;
    }
}

public static class RelayDuelDefinition
{
    public const string FeatureSet = "relay-duel-v2";
    public const string SeriesVersion = "signal-relay-series-2";
    public const int DurationTicks = 1800, HoldTicks = 100;

    public static bool UsesDecisiveGame(string seriesVersion) =>
        seriesVersion is SeriesVersion or RelayFrontlineDefinition.SeriesVersion;

    public static RelayConfig Configuration(RelayConfig original) =>
        ContractModeConfig.ForFeature(original, FeatureSet, DurationTicks);

    public static RelayMapData Map() => DecisiveLayout.Create();
}

internal static class DecisiveLayout
{
    private const int Size = 96;
    private const int Across = Size - 1;
    private const int FirstMeadow = 32;
    private const int MeadowSize = 32;

    private static readonly (string Kind, int X, int Y)[] TeamSites = {
        ("headquarters", 37, 37),
        ("report", 39, 41), ("report", 41, 39), ("report", 42, 41),
        ("depot", 38, 37), ("depot", 37, 38),
    };

    private static readonly (string Kind, int X, int Y)[] PublicSites = {
        ("hub", 47, 47), ("hub", 48, 47), ("hub", 47, 48), ("hub", 48, 48),
        ("central-depot", 46, 49), ("central-depot", 49, 46),
    };

    private static readonly (CrossingKind Kind, int X, int Y)[] Shortcuts = {
        (CrossingKind.RopeBridge, 34, 34), (CrossingKind.Ferry, 34, 39),
        (CrossingKind.BuiltBridge, 34, 44), (CrossingKind.BuiltBridge, 34, 49),
        (CrossingKind.BuiltBridge, 34, 54),
    };

    private static (int X, int Y) Seat(int side, int x, int y) =>
        side == 0 ? (x, y) : (Across - x, Across - y);

    internal static RelayMapData Create()
    {
        // Each call owns its arrays. Bridge holes are drawn over the immutable initial meadow.
        var tiles = new char[Size][];
        for (int y = 0; y < Size; y++)
        {
            tiles[y] = new char[Size];
            Array.Fill(tiles[y], '2');
            if (y >= FirstMeadow && y < FirstMeadow + MeadowSize)
                Array.Fill(tiles[y], '1', FirstMeadow, MeadowSize);
        }

        var connectors = new CrossingDefinition[2 * Shortcuts.Length];
        for (int index = 0; index < connectors.Length; index++)
        {
            var item = Shortcuts[index / 2];
            var (x, y) = Seat(index % 2, item.X, item.Y);
            tiles[y][x] = '2';
            connectors[index] = new() { id = index, kind = item.Kind, fromX = x - 1, fromY = y,
                toX = x + 1, toY = y, enabled = item.Kind != CrossingKind.BuiltBridge };
        }

        var sites = new RelaySite[2 * TeamSites.Length + PublicSites.Length];
        for (int index = 0; index < 2 * TeamSites.Length; index++)
        {
            var item = TeamSites[index / 2];
            int side = index % 2;
            var (x, y) = Seat(side, item.X, item.Y);
            sites[index] = NewSite(index, side, item.Kind, x, y);
        }
        for (int index = 0; index < PublicSites.Length; index++)
        {
            var item = PublicSites[index];
            int id = 2 * TeamSites.Length + index;
            sites[id] = NewSite(id, -1, item.Kind, item.X, item.Y);
        }
        return new() { mapVersion = "map-v1", width = Size, height = Size,
            rows = Array.ConvertAll(tiles, static t => new string(t)), sites = sites, crossings = connectors };
    }

    private static RelaySite NewSite(int index, int side, string kind, int x, int y) =>
        new() { id = index, side = side, kind = kind, x = x, y = y };
}

[Serializable]
public sealed class RelayDuelState
{
    public int attackerSide = 0, defenderSide = 1, holdStartedTick = -1, heldTicks, winnerSide = -1;
    public bool attackerPresent, attackerConnected, defenderConnected;
    public RelayDuelState Copy() => new() { attackerSide = attackerSide, defenderSide = defenderSide,
        holdStartedTick = holdStartedTick, heldTicks = heldTicks, winnerSide = winnerSide,
        attackerPresent = attackerPresent, attackerConnected = attackerConnected, defenderConnected = defenderConnected };
}

public static class RelayFrontlineDefinition
{
    public const string FeatureSet = "relay-frontline-v3";
    public const string SeriesVersion = "signal-relay-series-3";
    public const int FirstTick = 1800, PeriodTicks = 900, WindowTicks = 750, WaveCount = 8;
    public const int MinimumUnits = 2, HoldTicks = 80;
    public const int CenterHalfPoints = 180, FlankHalfPoints = 120, FinalCenterHalfPoints = 240;

    public static RelayConfig Configuration(RelayConfig original) => ContractModeConfig.ForFeature(original, FeatureSet);

    public static RelayFrontlineObjective[] Schedule()
    {
        var schedule = new RelayFrontlineObjective[WaveCount + WaveCount / 2];
        int slot = 0;
        for (int wave = 0; wave < WaveCount; wave++)
        {
            int at = FirstTick + wave * PeriodTicks;
            if ((wave & 1) == 0)
            {
                schedule[slot] = Objective(slot, at, "center", 45, 50,
                    wave == 6 ? FinalCenterHalfPoints : CenterHalfPoints);
                slot++;
                continue;
            }
            schedule[slot] = Objective(slot, at, "west", 35, 39, FlankHalfPoints);
            slot++;
            schedule[slot] = Objective(slot, at, "east", 56, 60, FlankHalfPoints);
            slot++;
        }
        return schedule;
    }

    private static RelayFrontlineObjective Objective(int slot, int start, string lane, int left, int right, int award) =>
        new() { id = 500 + slot, lane = lane, minX = left, maxX = right, minY = 45, maxY = 50,
            opensTick = start, closesTick = start + WindowTicks, rewardHalfPoints = award };
}

[Serializable]
public sealed class RelayFrontlineObjective
{
    public int id, minX, maxX, minY, maxY, opensTick, closesTick, rewardHalfPoints;
    public string lane;
    public int redStrength, blueStrength;
    public int progressSide = -1, holdStartedTick = -1, heldTicks;
    public int winnerSide = -1, capturedTick = -1;

    public bool Contains(int x, int y) => minX <= x && maxX >= x && minY <= y && maxY >= y;
    public bool InWindow(int tick) => opensTick <= tick && closesTick > tick;

    public RelayFrontlineObjective Copy() => new() {
        id = id, minX = minX, maxX = maxX, minY = minY, maxY = maxY, opensTick = opensTick,
        closesTick = closesTick, rewardHalfPoints = rewardHalfPoints, lane = lane,
        redStrength = redStrength, blueStrength = blueStrength, progressSide = progressSide,
        holdStartedTick = holdStartedTick, heldTicks = heldTicks, winnerSide = winnerSide, capturedTick = capturedTick,
    };
}
