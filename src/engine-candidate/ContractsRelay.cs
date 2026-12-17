using System;
using System.Collections.Generic;

[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TuringSignalRelay.World")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TuringSignalRelay.Rules")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TuringSignalRelay.Integration")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("TuringSignalRelay.Presentation")]

namespace TuringSignalRelay;

// Public fields deliberately stay in wire order, with the legacy names and defaults.
// Copies create separate mutable collections; public field layout has no new members.
internal static class ContractCopies
{
    internal static T[] Rebuild<T>(T[] source, Func<T, T> copy)
    {
        if (source == null) throw new ArgumentNullException("array");
        var result = new T[source.Length];
        for (int i = 0; i < result.Length; i++) result[i] = copy(source[i]);
        return result;
    }

    internal static List<T> Rebuild<T>(List<T> source, Func<T, T> copy)
    {
        var result = new List<T>(source.Count);
        foreach (T value in source) result.Add(copy(value));
        return result;
    }
}

[Serializable]
public sealed class RelayConfig
{
    public const string ApprovedRulesHash = "d40030db80eeda806c921adcce8f4f963481df53ec93fcc734f8993aa7966318";
    public int protocolVersion = 2;
    public string rulesVersion = "signal-relay-1.0";
    public string featureSet = "movement-plain-report-v1";
    public string rulesHash;
    public string supplementalRulesHash = "";
    public int seed;
    public int durationTicks = 9000;
    public RelayRuleParameters parameters;
    public string parametersHash = "";

    private const string OwnershipDigest = "dd49f601362b03585fb677833f72382ee8ce69bcccf71ca0c89472bab583b2ed";
    private const string BasicMode = "movement-plain-report-v1";

    public void Validate()
    {
        bool full = FullRules();
        ValidateParameterBinding(full);
        bool knownMode = full || featureSet == BasicMode;
        if (!knownMode || durationTicks is < 1 or > 9000 ||
            (protocolVersion, rulesVersion, rulesHash) != (2, "signal-relay-1.0", ApprovedRulesHash))
            throw new ArgumentException("Invalid relay configuration.");

        if (!full) return; // The accepted approved digest is already canonical ASCII hex.
        if (supplementalRulesHash != OwnershipDigest)
            throw new ArgumentException("Approved material ownership supplement is required.");
        if (durationTicks != (IsDuel() ? RelayDuelDefinition.DurationTicks : 9000))
            throw new ArgumentException("Invalid game duration for this mode.");
    }

    private void ValidateParameterBinding(bool full)
    {
        bool empty = string.IsNullOrEmpty(parametersHash);
        if (parameters == null)
        {
            if (!empty) throw new ArgumentException("Missing rule parameters.");
            return;
        }

        parameters.Validate();
        string digest = RelayStateHash.Parameters(parameters);
        bool defaultTerms = digest == RelayStateHash.DefaultParametersHash;
        bool permittedForMode = full || (defaultTerms && empty);
        bool bound = parametersHash == digest || (empty && defaultTerms);
        if (!permittedForMode || !bound) throw new ArgumentException("Rule parameter digest mismatch.");
    }

    public RelayConfig Copy() => new() {
        protocolVersion = protocolVersion, rulesVersion = rulesVersion, featureSet = featureSet,
        rulesHash = rulesHash, supplementalRulesHash = supplementalRulesHash, seed = seed,
        durationTicks = durationTicks, parameters = parameters?.Copy(), parametersHash = parametersHash,
    };

    public bool IsDuel() => featureSet == RelayDuelDefinition.FeatureSet;
    public bool IsFrontline() => featureSet == RelayFrontlineDefinition.FeatureSet;
    public bool FullRules() => featureSet is "relay-full-v1" or RelayDuelDefinition.FeatureSet or RelayFrontlineDefinition.FeatureSet;
}

[Serializable]
public sealed class RelaySite
{
    public int id, side, x, y;
    public string kind;

    public RelaySite Copy() => new() { id = id, side = side, x = x, y = y, kind = kind };
}

[Serializable]
public sealed class RelayMapData
{
    public string mapVersion = "map-v1";
    public int width = 96, height = 96;
    public string[] rows;
    public RelaySite[] sites;
    public CrossingDefinition[] crossings;
}

[Serializable]
public sealed class RelayCommand
{
    public int unitId;
    public string action;
    public int x, y, messageId, targetUnitId, ticks = 1;

    public RelayCommand Copy() => new() {
        unitId = unitId, action = action, x = x, y = y, messageId = messageId,
        targetUnitId = targetUnitId, ticks = ticks,
    };
}

[Serializable]
public sealed class RelayCommandBatch
{
    public int protocolVersion;
    public string type;
    public int side, tick;
    public RelayCommand[] actions = new RelayCommand[0];
}

[Serializable]
public sealed class RelayCell
{
    public int x, y;

    public RelayCell() { }
    public RelayCell(int xValue, int yValue) => (x, y) = (xValue, yValue);
    public RelayCell Copy() => new(x, y);
}

[Serializable]
public sealed class RelayUnit
{
    public int id, side, x, y;
    public UnitRole role;
    public string task = "idle";
    public int targetX, targetY, taskUntilTick, waitingSinceTick = -1, blockedTicks;
    public int edgeX, edgeY, edgeCompleteTick, crossingId = -1;
    public RelayCell[] path = new RelayCell[0];
    public int pathIndex;
    public int actionMessageId = -1, actionTargetUnitId = -1;
    public int taskDuration;
    public int materials, reservedMaterials, suppressedUntilTick, suppressReadyTick;
    public bool stationActive;
    public int decodeMessageId = -1, decodeStartedTick = -1;
    public List<int> messageIds = new List<int>();

    public RelayUnit Copy() => new() {
        id = id, side = side, x = x, y = y, role = role, task = task,
        targetX = targetX, targetY = targetY, taskUntilTick = taskUntilTick,
        waitingSinceTick = waitingSinceTick, blockedTicks = blockedTicks,
        edgeX = edgeX, edgeY = edgeY, edgeCompleteTick = edgeCompleteTick, crossingId = crossingId,
        path = ContractCopies.Rebuild(path, static cell => cell.Copy()), pathIndex = pathIndex,
        actionMessageId = actionMessageId, actionTargetUnitId = actionTargetUnitId, taskDuration = taskDuration,
        materials = materials, reservedMaterials = reservedMaterials, suppressedUntilTick = suppressedUntilTick,
        suppressReadyTick = suppressReadyTick, stationActive = stationActive, decodeMessageId = decodeMessageId,
        decodeStartedTick = decodeStartedTick, messageIds = new List<int>(messageIds),
    };
}

[Serializable]
public sealed class RelayMessage
{
    public int id, side, x, y, createdTick;
    public int carrierId = -1, deliveredTick = -1;
    public string kind = "plain";
    public int deadlineTicks = 600, sharedTaskId = -1, stationId = -1;
    public bool decoded, expired;
    public int secondX, secondY, progressStartedTick = -1;

    public RelayMessage Copy() => new() {
        id = id, side = side, x = x, y = y, createdTick = createdTick, carrierId = carrierId,
        deliveredTick = deliveredTick, kind = kind, deadlineTicks = deadlineTicks, sharedTaskId = sharedTaskId,
        stationId = stationId, decoded = decoded, expired = expired, secondX = secondX, secondY = secondY,
        progressStartedTick = progressStartedTick,
    };
}

[Serializable]
public sealed class RelayScoreEntry
{
    public int tick, side, messageId, ageTicks, baseHalfPoints = 20, awardedHalfPoints;
    public string reason = "plain-delivery";

    public RelayScoreEntry Copy() => new() { tick = tick, side = side, messageId = messageId, ageTicks = ageTicks,
        baseHalfPoints = baseHalfPoints, awardedHalfPoints = awardedHalfPoints, reason = reason };
}

[Serializable]
public sealed class RelayResource
{
    public int id, side, x, y, amount;
    public string kind = "depot";
    public int availableTick;

    public RelayResource Copy() => new() { id = id, side = side, x = x, y = y, amount = amount,
        kind = kind, availableTick = availableTick };
}

[Serializable]
public sealed class RelayFixedStation
{
    public int id, side, x, y, suppressedUntilTick;
    public RelayFixedStation Copy() => new() { id = id, side = side, x = x, y = y,
        suppressedUntilTick = suppressedUntilTick };
}

[Serializable]
public sealed class RelayBuiltBridge
{
    public int crossingId, side, completedTick;
    public RelayBuiltBridge Copy() => new() { crossingId = crossingId, side = side, completedTick = completedTick };
}

[Serializable]
public sealed class RelayRadioNode
{
    public int id, side, x, y, radius;
    public string kind;
    public bool active, connectedToHome;

    public RelayRadioNode Copy() => new() { id = id, side = side, x = x, y = y, radius = radius,
        kind = kind, active = active, connectedToHome = connectedToHome };
}

[Serializable]
public sealed class RelayRadioLink
{
    public int from, to;
    public RelayRadioLink Copy() => new() { from = from, to = to };
}

[Serializable]
public sealed class RelayCommandResult
{
    public int side, unitId;
    public string action, reason;
    public bool accepted;
}

[Serializable]
public sealed class RelayState
{
    internal RelayRuleParameters ruleParameters = new RelayRuleParameters();
    public int protocolVersion = 2;
    public string type = "relay-snapshot";
    public int tick;
    public bool completed;
    public RelayDuelState duel;
    public RelayFrontlineObjective[] frontline;
    public int[] scoreHalfPoints = new int[2];
    public List<RelayUnit> units = new List<RelayUnit>();
    public List<RelayMessage> messages = new List<RelayMessage>();
    public List<RelayScoreEntry> ledger = new List<RelayScoreEntry>();
    public List<RelayResource> resources = new List<RelayResource>();
    public List<RelayFixedStation> stations = new List<RelayFixedStation>();
    public List<RelayBuiltBridge> bridges = new List<RelayBuiltBridge>();
    public List<RelayRadioNode> nodes = new List<RelayRadioNode>();
    public List<RelayRadioLink> links = new List<RelayRadioLink>();
    public int[] hubMaterials = new int[2], compensationCount = new int[2];
    public int weatherReduction;
    public string weather = "clear";
    public int eventFocusUnitId = -1, eventFocusMessageId = -1;
    public RelayCommandResult[] commandResults = new RelayCommandResult[0];
    public string[] events = new string[0];

    private static RelayCommandResult CopyReply(RelayCommandResult r) => new() {
        side = r.side, unitId = r.unitId, action = r.action, reason = r.reason, accepted = r.accepted,
    };

    public RelayState Copy() => new() {
        protocolVersion = protocolVersion, type = type, tick = tick, completed = completed,
        duel = duel?.Copy(),
        frontline = frontline == null ? null : ContractCopies.Rebuild(frontline, static a => a.Copy()),
        ruleParameters = ruleParameters.Copy(), scoreHalfPoints = (int[])scoreHalfPoints.Clone(),
        units = ContractCopies.Rebuild(units, static a => a.Copy()),
        messages = ContractCopies.Rebuild(messages, static a => a.Copy()),
        ledger = ContractCopies.Rebuild(ledger, static a => a.Copy()),
        resources = ContractCopies.Rebuild(resources, static a => a.Copy()),
        stations = ContractCopies.Rebuild(stations, static a => a.Copy()),
        bridges = ContractCopies.Rebuild(bridges, static a => a.Copy()),
        nodes = ContractCopies.Rebuild(nodes, static a => a.Copy()),
        links = ContractCopies.Rebuild(links, static a => a.Copy()),
        hubMaterials = (int[])hubMaterials.Clone(), compensationCount = (int[])compensationCount.Clone(),
        weatherReduction = weatherReduction, weather = weather,
        eventFocusUnitId = eventFocusUnitId, eventFocusMessageId = eventFocusMessageId,
        commandResults = ContractCopies.Rebuild(commandResults, CopyReply), events = (string[])events.Clone(),
    };
}

[Serializable]
public sealed class RelayObservation
{
    public int protocolVersion = 2;
    public string type = "relay-frame";
    public int tick, side;
    public bool completed;
    public RelayDuelState duel;
    public RelayFrontlineObjective[] frontline;
    public string rulesVersion, featureSet, mapHash;
    public int[] scoreHalfPoints;
    public RelayUnit[] units;
    public RelayUnit[] visibleEnemies;
    public RelayMessage[] messages;
    public RelayResource[] resources;
    public RelayRadioNode[] nodes = new RelayRadioNode[0];
    public RelayRadioLink[] links = new RelayRadioLink[0];
    public RelayFixedStation[] stations = new RelayFixedStation[0];
    public RelayBuiltBridge[] bridges = new RelayBuiltBridge[0];
    public int[] hubMaterials = new int[2];
    public string weather = "clear";
}
