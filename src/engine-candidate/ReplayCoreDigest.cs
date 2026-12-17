using System;
using System.Linq;
using System.Reflection;

namespace TuringSignalRelay;

public static class BootstrapStateHash
{
    public static string Compute(MatchConfig config, Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.Validate();
        if (snapshot is not { scoreHalfPoints.Length: 2 } ||
            snapshot.protocolVersion != config.protocolVersion || snapshot.rulesVersion != config.rulesVersion ||
            snapshot.tick < 0 || snapshot.tick > config.durationTicks ||
            snapshot.completed != (snapshot.tick == config.durationTicks))
            throw new ArgumentException("Invalid bootstrap snapshot.");

        using var wire = new ReplayHashBuffer();
        wire.Raw("TSR_BOOTSTRAP_STATE_V1"u8);
        wire.Integers([config.protocolVersion, config.ticksPerSecond, config.durationTicks, config.seed]);
        wire.TextWithIntLength(config.rulesVersion);
        wire.Integer(snapshot.tick);
        wire.Flag(snapshot.completed);
        wire.Integers(snapshot.scoreHalfPoints);
        return wire.Sha256();
    }
}

public static class RelayStateHash
{
    private static readonly FieldInfo[] ParameterLayout = typeof(RelayRuleParameters).GetFields()
        .OrderBy(x => x.Name, StringComparer.Ordinal).ToArray();

    internal static readonly string DefaultParametersHash = Parameters(new RelayRuleParameters());

    public static string Parameters(RelayRuleParameters parameters)
    {
        using var wire = new ReplayHashBuffer();
        foreach (FieldInfo column in ParameterLayout)
        {
            wire.Text(column.Name);
            wire.Integer((int)column.GetValue(parameters));
        }
        return wire.Sha256();
    }

    public static string Map(RelayMapData map)
    {
        using var wire = new ReplayHashBuffer();
        wire.Text("TSR_MAP_V1");
        wire.Text(map.mapVersion);
        wire.Integers([map.width, map.height]);
        // Row count is implicit in the protocol. Sites and crossings are counted.
        wire.Items(map.rows, static (w, row) => w.Text(row));
        wire.Counted(map.sites, static (w, site) =>
        {
            w.Integers([site.id, site.side]);
            w.Text(site.kind);
            w.Integers([site.x, site.y]);
        });
        wire.Counted(map.crossings, static (w, edge) =>
        {
            w.Integers([edge.id, (int)edge.kind, edge.fromX, edge.fromY, edge.toX, edge.toY]);
            w.Flag(edge.enabled);
        });
        return wire.Sha256();
    }

    public static string Compute(RelayConfig config, string mapHash, RelayState state)
    {
        config.Validate();
        using var bytes = new ReplayHashBuffer();
        WriteMatchIdentity(bytes, config, mapHash);
        WriteCommonSnapshot(bytes, state);
        if (config.FullRules())
        {
            bytes.Text(config.supplementalRulesHash);
            RelayFullStateHash.WriteCanonical(bytes, state);
        }
        if (config.IsDuel())
            WriteDuel(bytes, state.duel);
        if (config.IsFrontline())
            WriteFrontline(bytes, state);
        return bytes.Sha256();
    }

    private static void WriteMatchIdentity(IReplayWire wire, RelayConfig config, string mapHash)
    {
        wire.Text("TSR_RELAY_STATE_V1");
        wire.Integer(config.protocolVersion);
        wire.Text(config.rulesVersion);
        wire.Text(config.featureSet);
        wire.Text(config.rulesHash);
        wire.Integers([config.seed, config.durationTicks]);
        wire.Text(mapHash);
        if (string.IsNullOrEmpty(config.parametersHash)) return;
        wire.Text("TSR_PARAMETERS_V1");
        wire.Text(config.parametersHash);
    }

    private static void WriteCommonSnapshot(IReplayWire wire, RelayState state)
    {
        wire.Integer(state.tick);
        wire.Flag(state.completed);
        wire.Items(state.scoreHalfPoints, static (w, value) => w.Integer(value));
        wire.Counted(state.units, WriteUnit);
        wire.Counted(state.messages, static (w, message) =>
        {
            w.Integers([message.id, message.side]);
            w.Text(message.kind);
            w.Integers([message.x, message.y, message.createdTick, message.carrierId, message.deliveredTick]);
        });
        wire.Counted(state.ledger, static (w, entry) =>
        {
            w.Integers([entry.tick, entry.side, entry.messageId, entry.ageTicks, entry.baseHalfPoints, entry.awardedHalfPoints]);
            w.Text(entry.reason);
        });

        // Compatibility detail: the command count precedes resources, but command bodies follow resources.
        wire.Integer(state.commandResults.Length);
        wire.Counted(state.resources, static (w, resource) =>
            w.Integers([resource.id, resource.side, resource.x, resource.y, resource.amount]));
        wire.Items(state.commandResults, static (w, command) =>
        {
            w.Integers([command.side, command.unitId]);
            w.Text(command.action ?? "");
            w.Text(command.reason);
            w.Flag(command.accepted);
        });
        wire.Counted(state.events, static (w, entry) => w.Text(entry));
    }

    private static void WriteUnit(IReplayWire wire, RelayUnit unit)
    {
        wire.Integers([unit.id, unit.side, (int)unit.role, unit.x, unit.y]);
        wire.Text(unit.task);
        wire.Integers([unit.targetX, unit.targetY, unit.taskUntilTick, unit.waitingSinceTick, unit.blockedTicks,
            unit.edgeX, unit.edgeY, unit.edgeCompleteTick, unit.crossingId, unit.pathIndex,
            unit.actionMessageId, unit.actionTargetUnitId, unit.taskDuration]);
        wire.Counted(unit.path, static (w, cell) => w.Integers([cell.x, cell.y]));
        wire.Counted(unit.messageIds, static (w, message) => w.Integer(message));
    }

    private static void WriteDuel(IReplayWire wire, RelayDuelState duel)
    {
        if (duel is null)
            throw new ArgumentException("Missing decisive state.");
        wire.Text("TSR_DUEL_V2");
        wire.Integers([duel.holdStartedTick, duel.heldTicks, duel.winnerSide]);
        wire.Flag(duel.attackerPresent);
        wire.Flag(duel.attackerConnected);
        wire.Flag(duel.defenderConnected);
    }

    private static void WriteFrontline(IReplayWire wire, RelayState state)
    {
        wire.Text("TSR_FRONTLINE_V3");
        wire.Counted(state.frontline, static (w, objective) =>
        {
            w.Integer(objective.id);
            w.Text(objective.lane);
            w.Integers([objective.minX, objective.maxX, objective.minY, objective.maxY,
                objective.opensTick, objective.closesTick, objective.rewardHalfPoints, objective.redStrength,
                objective.blueStrength, objective.progressSide, objective.holdStartedTick, objective.heldTicks,
                objective.winnerSide, objective.capturedTick]);
        });
    }
}