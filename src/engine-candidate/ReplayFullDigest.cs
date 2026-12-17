using System.IO;

namespace TuringSignalRelay;

internal static class RelayFullStateHash
{
    internal static void Write(BinaryWriter writer, RelayState state) => WriteCanonical(new ReplayBinaryWire(writer), state);

    internal static void WriteCanonical(IReplayWire wire, RelayState state)
    {
        Prefix(wire, state);
        AugmentCommonEntities(wire, state);
        WriteNetwork(wire, state);
    }

    private static void Prefix(IReplayWire wire, RelayState state)
    {
        wire.Text("TSR_FULL_RULES_V1");
        wire.Text(state.weather);
        wire.Integers([state.weatherReduction, state.eventFocusUnitId, state.eventFocusMessageId]);
        wire.Items(state.hubMaterials, static (w, value) => w.Integer(value));
        wire.Items(state.compensationCount, static (w, value) => w.Integer(value));
    }

    private static void AugmentCommonEntities(IReplayWire wire, RelayState state)
    {
        // These arrays reuse the ordering and lengths supplied by the common snapshot.
        wire.Items(state.units, static (w, unit) =>
        {
            w.Integers([unit.materials, unit.reservedMaterials, unit.suppressedUntilTick, unit.suppressReadyTick]);
            w.Flag(unit.stationActive);
            w.Integers([unit.decodeMessageId, unit.decodeStartedTick]);
        });
        wire.Items(state.messages, static (w, message) =>
        {
            w.Integers([message.deadlineTicks, message.sharedTaskId, message.stationId]);
            w.Flag(message.decoded);
            w.Flag(message.expired);
            w.Integers([message.secondX, message.secondY, message.progressStartedTick]);
        });
        wire.Items(state.resources, static (w, resource) =>
        {
            w.Text(resource.kind);
            w.Integer(resource.availableTick);
        });
    }

    private static void WriteNetwork(IReplayWire wire, RelayState state)
    {
        wire.Counted(state.stations, static (w, station) =>
            w.Integers([station.id, station.side, station.x, station.y, station.suppressedUntilTick]));
        wire.Counted(state.bridges, static (w, bridge) =>
            w.Integers([bridge.crossingId, bridge.side, bridge.completedTick]));
        wire.Counted(state.nodes, static (w, node) =>
        {
            w.Integers([node.id, node.side, node.x, node.y]);
            w.Text(node.kind);
            w.Integer(node.radius);
            w.Flag(node.active);
            w.Flag(node.connectedToHome);
        });
        wire.Counted(state.links, static (w, link) => w.Integers([link.from, link.to]));
    }
}