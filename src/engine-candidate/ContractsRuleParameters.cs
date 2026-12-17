using System;
using System.Collections.Generic;

namespace TuringSignalRelay;

// The 84 fields are intentionally emitted in the frozen serialization and first-error order.
[Serializable]
public sealed class RelayRuleParameters
{
    public int communicatorCount = 3;
    public int engineerCount = 2;
    public int transporterCount = 2;
    public int plainFirstTick = 200;
    public int plainPeriodTicks = 300;
    public int plainDeadlineTicks = 600;
    public int lateWindowTicks = 300;
    public int plainBaseHalfPoints = 20;
    public int urgentFirstTick = 1800;
    public int urgentPeriodTicks = 1200;
    public int urgentCount = 6;
    public int urgentDeadlineTicks = 300;
    public int urgentFirstHalfPoints = 90;
    public int urgentLaterHalfPoints = 40;
    public int secretFirstTick = 2400;
    public int secretPeriodTicks = 1800;
    public int secretCount = 4;
    public int secretDeadlineTicks = 900;
    public int secretBaseHalfPoints = 50;
    public int broadcastFirstTick = 3600;
    public int broadcastPeriodTicks = 1800;
    public int broadcastCount = 3;
    public int broadcastDeadlineTicks = 600;
    public int broadcastHoldTicks = 30;
    public int broadcastHalfPoints = 40;
    public int assaultTick = 7200;
    public int assaultFirstHalfPoints = 120;
    public int decodeTicks = 50;
    public int depotPeriodTicks = 250;
    public int depotRefreshAmount = 2;
    public int depotCapacity = 6;
    public int centralDepotTick = 3000;
    public int airdropTick = 1200;
    public int airdropAmount = 4;
    public int stormTick = 3600;
    public int stormDurationTicks = 450;
    public int stormReduction = 3;
    public int interferenceTick = 4800;
    public int interferenceDurationTicks = 300;
    public int interferenceReduction = 5;
    public int stationSetupTicks = 20;
    public int communicatorRadius = 9;
    public int relayRadius = 12;
    public int suppressionRadius = 7;
    public int suppressionTicks = 40;
    public int suppressionCooldownTicks = 250;
    public int bridgeCost = 3;
    public int relayCost = 2;
    public int bridgeBuildTicks = 60;
    public int relayBuildTicks = 50;
    public int bridgeScoreLimit = 3;
    public int relayScoreLimit = 4;
    public int bridgeHalfPoints = 40;
    public int relayHalfPoints = 30;
    public int hubOpenTick = 5400;
    public int hubUnits = 3;
    public int hubMaterials = 6;
    public int hubConditionHalfPoints = 80;
    public int remainderLimit = 10;
    public int remainderHalfPoints = 2;
    public int compensationPercent = 15;
    public int compensationLimit = 2;
    public int communicatorSpeed = 120;
    public int engineerSpeed = 90;
    public int transporterSpeed = 70;
    public int roadMultiplier = 10;
    public int grassMultiplier = 14;
    public int mountainMultiplier = 22;
    public int communicatorVision = 5;
    public int engineerVision = 4;
    public int transporterVision = 3;
    public int headquartersVision = 3;
    public int communicatorReports = 1;
    public int transporterReports = 3;
    public int engineerMaterials = 3;
    public int transporterMaterials = 6;
    public int replanTicks = 10;
    public int ropeBridgeTicks = 20;
    public int ferryTicks = 30;
    public int builtBridgeTicks = 20;
    public int transporterCrossingMultiplier = 2;
    public int ferryFirstTick = 2400;
    public int ferryPeriodTicks = 450;
    public int ferryOpenTicks = 150;

    public RelayRuleParameters Copy() => new() {
        communicatorCount = communicatorCount, engineerCount = engineerCount, transporterCount = transporterCount,
        plainFirstTick = plainFirstTick, plainPeriodTicks = plainPeriodTicks, plainDeadlineTicks = plainDeadlineTicks,
        lateWindowTicks = lateWindowTicks, plainBaseHalfPoints = plainBaseHalfPoints, urgentFirstTick = urgentFirstTick,
        urgentPeriodTicks = urgentPeriodTicks, urgentCount = urgentCount, urgentDeadlineTicks = urgentDeadlineTicks,
        urgentFirstHalfPoints = urgentFirstHalfPoints, urgentLaterHalfPoints = urgentLaterHalfPoints, secretFirstTick = secretFirstTick,
        secretPeriodTicks = secretPeriodTicks, secretCount = secretCount, secretDeadlineTicks = secretDeadlineTicks,
        secretBaseHalfPoints = secretBaseHalfPoints, broadcastFirstTick = broadcastFirstTick, broadcastPeriodTicks = broadcastPeriodTicks,
        broadcastCount = broadcastCount, broadcastDeadlineTicks = broadcastDeadlineTicks, broadcastHoldTicks = broadcastHoldTicks,
        broadcastHalfPoints = broadcastHalfPoints, assaultTick = assaultTick, assaultFirstHalfPoints = assaultFirstHalfPoints,
        decodeTicks = decodeTicks, depotPeriodTicks = depotPeriodTicks, depotRefreshAmount = depotRefreshAmount,
        depotCapacity = depotCapacity, centralDepotTick = centralDepotTick, airdropTick = airdropTick,
        airdropAmount = airdropAmount, stormTick = stormTick, stormDurationTicks = stormDurationTicks,
        stormReduction = stormReduction, interferenceTick = interferenceTick, interferenceDurationTicks = interferenceDurationTicks,
        interferenceReduction = interferenceReduction, stationSetupTicks = stationSetupTicks, communicatorRadius = communicatorRadius,
        relayRadius = relayRadius, suppressionRadius = suppressionRadius, suppressionTicks = suppressionTicks,
        suppressionCooldownTicks = suppressionCooldownTicks, bridgeCost = bridgeCost, relayCost = relayCost,
        bridgeBuildTicks = bridgeBuildTicks, relayBuildTicks = relayBuildTicks, bridgeScoreLimit = bridgeScoreLimit,
        relayScoreLimit = relayScoreLimit, bridgeHalfPoints = bridgeHalfPoints, relayHalfPoints = relayHalfPoints,
        hubOpenTick = hubOpenTick, hubUnits = hubUnits, hubMaterials = hubMaterials,
        hubConditionHalfPoints = hubConditionHalfPoints, remainderLimit = remainderLimit, remainderHalfPoints = remainderHalfPoints,
        compensationPercent = compensationPercent, compensationLimit = compensationLimit, communicatorSpeed = communicatorSpeed,
        engineerSpeed = engineerSpeed, transporterSpeed = transporterSpeed, roadMultiplier = roadMultiplier,
        grassMultiplier = grassMultiplier, mountainMultiplier = mountainMultiplier, communicatorVision = communicatorVision,
        engineerVision = engineerVision, transporterVision = transporterVision, headquartersVision = headquartersVision,
        communicatorReports = communicatorReports, transporterReports = transporterReports, engineerMaterials = engineerMaterials,
        transporterMaterials = transporterMaterials, replanTicks = replanTicks, ropeBridgeTicks = ropeBridgeTicks,
        ferryTicks = ferryTicks, builtBridgeTicks = builtBridgeTicks, transporterCrossingMultiplier = transporterCrossingMultiplier,
        ferryFirstTick = ferryFirstTick, ferryPeriodTicks = ferryPeriodTicks, ferryOpenTicks = ferryOpenTicks,
    };

    public void Validate()
    {
        if (communicatorCount + engineerCount + transporterCount > 100)
            throw new ArgumentException("Unit counts exceed the side identifier range.");
        foreach (var field in OrderedWireValues())
            if (field.Value is < 1 or > 9000)
                throw new ArgumentException("Invalid rule parameter " + field.Name);

        ValidateTravel();
        ValidateWindowEnds();
        ValidateDispatchDomain();
    }

    private void ValidateTravel()
    {
        int steepestMultiplier = Math.Max(roadMultiplier, Math.Max(grassMultiplier, mountainMultiplier));
        if (ferryOpenTicks > ferryPeriodTicks || steepestMultiplier > 100)
            throw new ArgumentException("Invalid movement parameters.");
    }

    private void ValidateWindowEnds()
    {
        if (compensationPercent > 100 || stormDurationTicks > 9000 - stormTick ||
            interferenceDurationTicks > 9000 - interferenceTick)
            throw new ArgumentException("Invalid rule parameter range.");
    }

    private void ValidateDispatchDomain()
    {
        int plainWindows = (8999 - plainFirstTick) / plainPeriodTicks + 1;
        int largestCategory = Math.Max(plainWindows, Math.Max(urgentCount, Math.Max(secretCount, broadcastCount)));
        bool fractionalBase = ((plainBaseHalfPoints | secretBaseHalfPoints) & 1) != 0;
        if (largestCategory > 50 || fractionalBase)
            throw new ArgumentException("Rule parameters exceed task identifiers or half-point precision.");
    }

    // Keep failure priority independent of runtime reflection ordering.
    private IEnumerable<(string Name, int Value)> OrderedWireValues()
    {
        yield return (nameof(communicatorCount), communicatorCount);
        yield return (nameof(engineerCount), engineerCount);
        yield return (nameof(transporterCount), transporterCount);
        yield return (nameof(plainFirstTick), plainFirstTick);
        yield return (nameof(plainPeriodTicks), plainPeriodTicks);
        yield return (nameof(plainDeadlineTicks), plainDeadlineTicks);
        yield return (nameof(lateWindowTicks), lateWindowTicks);
        yield return (nameof(plainBaseHalfPoints), plainBaseHalfPoints);
        yield return (nameof(urgentFirstTick), urgentFirstTick);
        yield return (nameof(urgentPeriodTicks), urgentPeriodTicks);
        yield return (nameof(urgentCount), urgentCount);
        yield return (nameof(urgentDeadlineTicks), urgentDeadlineTicks);
        yield return (nameof(urgentFirstHalfPoints), urgentFirstHalfPoints);
        yield return (nameof(urgentLaterHalfPoints), urgentLaterHalfPoints);
        yield return (nameof(secretFirstTick), secretFirstTick);
        yield return (nameof(secretPeriodTicks), secretPeriodTicks);
        yield return (nameof(secretCount), secretCount);
        yield return (nameof(secretDeadlineTicks), secretDeadlineTicks);
        yield return (nameof(secretBaseHalfPoints), secretBaseHalfPoints);
        yield return (nameof(broadcastFirstTick), broadcastFirstTick);
        yield return (nameof(broadcastPeriodTicks), broadcastPeriodTicks);
        yield return (nameof(broadcastCount), broadcastCount);
        yield return (nameof(broadcastDeadlineTicks), broadcastDeadlineTicks);
        yield return (nameof(broadcastHoldTicks), broadcastHoldTicks);
        yield return (nameof(broadcastHalfPoints), broadcastHalfPoints);
        yield return (nameof(assaultTick), assaultTick);
        yield return (nameof(assaultFirstHalfPoints), assaultFirstHalfPoints);
        yield return (nameof(decodeTicks), decodeTicks);
        yield return (nameof(depotPeriodTicks), depotPeriodTicks);
        yield return (nameof(depotRefreshAmount), depotRefreshAmount);
        yield return (nameof(depotCapacity), depotCapacity);
        yield return (nameof(centralDepotTick), centralDepotTick);
        yield return (nameof(airdropTick), airdropTick);
        yield return (nameof(airdropAmount), airdropAmount);
        yield return (nameof(stormTick), stormTick);
        yield return (nameof(stormDurationTicks), stormDurationTicks);
        yield return (nameof(stormReduction), stormReduction);
        yield return (nameof(interferenceTick), interferenceTick);
        yield return (nameof(interferenceDurationTicks), interferenceDurationTicks);
        yield return (nameof(interferenceReduction), interferenceReduction);
        yield return (nameof(stationSetupTicks), stationSetupTicks);
        yield return (nameof(communicatorRadius), communicatorRadius);
        yield return (nameof(relayRadius), relayRadius);
        yield return (nameof(suppressionRadius), suppressionRadius);
        yield return (nameof(suppressionTicks), suppressionTicks);
        yield return (nameof(suppressionCooldownTicks), suppressionCooldownTicks);
        yield return (nameof(bridgeCost), bridgeCost);
        yield return (nameof(relayCost), relayCost);
        yield return (nameof(bridgeBuildTicks), bridgeBuildTicks);
        yield return (nameof(relayBuildTicks), relayBuildTicks);
        yield return (nameof(bridgeScoreLimit), bridgeScoreLimit);
        yield return (nameof(relayScoreLimit), relayScoreLimit);
        yield return (nameof(bridgeHalfPoints), bridgeHalfPoints);
        yield return (nameof(relayHalfPoints), relayHalfPoints);
        yield return (nameof(hubOpenTick), hubOpenTick);
        yield return (nameof(hubUnits), hubUnits);
        yield return (nameof(hubMaterials), hubMaterials);
        yield return (nameof(hubConditionHalfPoints), hubConditionHalfPoints);
        yield return (nameof(remainderLimit), remainderLimit);
        yield return (nameof(remainderHalfPoints), remainderHalfPoints);
        yield return (nameof(compensationPercent), compensationPercent);
        yield return (nameof(compensationLimit), compensationLimit);
        yield return (nameof(communicatorSpeed), communicatorSpeed);
        yield return (nameof(engineerSpeed), engineerSpeed);
        yield return (nameof(transporterSpeed), transporterSpeed);
        yield return (nameof(roadMultiplier), roadMultiplier);
        yield return (nameof(grassMultiplier), grassMultiplier);
        yield return (nameof(mountainMultiplier), mountainMultiplier);
        yield return (nameof(communicatorVision), communicatorVision);
        yield return (nameof(engineerVision), engineerVision);
        yield return (nameof(transporterVision), transporterVision);
        yield return (nameof(headquartersVision), headquartersVision);
        yield return (nameof(communicatorReports), communicatorReports);
        yield return (nameof(transporterReports), transporterReports);
        yield return (nameof(engineerMaterials), engineerMaterials);
        yield return (nameof(transporterMaterials), transporterMaterials);
        yield return (nameof(replanTicks), replanTicks);
        yield return (nameof(ropeBridgeTicks), ropeBridgeTicks);
        yield return (nameof(ferryTicks), ferryTicks);
        yield return (nameof(builtBridgeTicks), builtBridgeTicks);
        yield return (nameof(transporterCrossingMultiplier), transporterCrossingMultiplier);
        yield return (nameof(ferryFirstTick), ferryFirstTick);
        yield return (nameof(ferryPeriodTicks), ferryPeriodTicks);
        yield return (nameof(ferryOpenTicks), ferryOpenTicks);
    }
}
