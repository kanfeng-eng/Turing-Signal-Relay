from pathlib import Path
import json
root=Path.cwd()
fields={'plainFirstTick':200,'plainPeriodTicks':300,'plainDeadlineTicks':600,'lateWindowTicks':300,'plainBaseHalfPoints':20,'urgentFirstTick':1800,'urgentPeriodTicks':1200,'urgentCount':6,'urgentDeadlineTicks':300,'urgentFirstHalfPoints':90,'urgentLaterHalfPoints':40,'secretFirstTick':2400,'secretPeriodTicks':1800,'secretCount':4,'secretDeadlineTicks':900,'secretBaseHalfPoints':50,'broadcastFirstTick':3600,'broadcastPeriodTicks':1800,'broadcastCount':3,'broadcastDeadlineTicks':600,'broadcastHoldTicks':30,'broadcastHalfPoints':40,'assaultTick':7200,'assaultFirstHalfPoints':120,'decodeTicks':50,'depotPeriodTicks':250,'depotRefreshAmount':2,'depotCapacity':6,'centralDepotTick':3000,'airdropTick':1200,'airdropAmount':4,'stormTick':3600,'stormDurationTicks':450,'stormReduction':3,'interferenceTick':4800,'interferenceDurationTicks':300,'interferenceReduction':5,'stationSetupTicks':20,'communicatorRadius':9,'relayRadius':12,'suppressionRadius':7,'suppressionTicks':40,'suppressionCooldownTicks':250,'bridgeCost':3,'relayCost':2,'bridgeBuildTicks':60,'relayBuildTicks':50,'bridgeScoreLimit':3,'relayScoreLimit':4,'bridgeHalfPoints':40,'relayHalfPoints':30,'hubOpenTick':5400,'hubUnits':3,'hubMaterials':6,'hubConditionHalfPoints':80,'remainderLimit':10,'remainderHalfPoints':2,'compensationPercent':15,'compensationLimit':2}
p=root/'game/Assets/Game/Core/RelayModels.cs'
s=p.read_text(encoding='utf-8-sig')
block='    [Serializable]\n    public sealed class RelayRuleParameters\n    {\n'+''.join(f'        public int {name} = {value};\n' for name,value in fields.items())+'''        public RelayRuleParameters Copy() { return (RelayRuleParameters)MemberwiseClone(); }
        public void Validate()
        {
            foreach (var field in typeof(RelayRuleParameters).GetFields())
            {
                int value = (int)field.GetValue(this);
                if (value < 1 || value > 9000) throw new ArgumentException("Invalid rule parameter " + field.Name);
            }
            if (compensationPercent > 100 || stormTick + stormDurationTicks > 9000 || interferenceTick + interferenceDurationTicks > 9000)
                throw new ArgumentException("Invalid rule parameter range.");
        }
    }

'''
s=s.replace('    [Serializable]\n    public sealed class RelayConfig',block+'    [Serializable]\n    public sealed class RelayConfig',1)
p.write_text(s,encoding='utf-8')
# Preserve old replay hashes by keeping the default fixture's parameter digest implicit.
(root/'fixtures/rules/parameters-v1.json').write_text(json.dumps(fields,indent=2)+'\n')
def replace(file,changes):
 p=root/file;s=p.read_text(encoding='utf-8-sig')
 for a,b in changes:
  assert a in s,(file,a)
  s=s.replace(a,b)
 p.write_text(s,encoding='utf-8')
prefix='game/Assets/Game/Rules/'
replace(prefix+'FullMessageSystem.cs',[
 ('state.tick >= 1800 && state.tick <= 7800 && (state.tick - 1800) % 1200 == 0','state.tick >= state.ruleParameters.urgentFirstTick && (state.tick - state.ruleParameters.urgentFirstTick) / state.ruleParameters.urgentPeriodTicks < state.ruleParameters.urgentCount && (state.tick - state.ruleParameters.urgentFirstTick) % state.ruleParameters.urgentPeriodTicks == 0'),
 ('(state.tick - 1800) / 1200','(state.tick - state.ruleParameters.urgentFirstTick) / state.ruleParameters.urgentPeriodTicks'),
 ('* 2, 300, 47, 47, true','* 2, state.ruleParameters.urgentDeadlineTicks, 47, 47, true'),
 ('state.tick >= 2400 && state.tick <= 7800 && (state.tick - 2400) % 1800 == 0','state.tick >= state.ruleParameters.secretFirstTick && (state.tick - state.ruleParameters.secretFirstTick) / state.ruleParameters.secretPeriodTicks < state.ruleParameters.secretCount && (state.tick - state.ruleParameters.secretFirstTick) % state.ruleParameters.secretPeriodTicks == 0'),
 ('(state.tick - 2400) / 1800','(state.tick - state.ruleParameters.secretFirstTick) / state.ruleParameters.secretPeriodTicks'),
 ('* 2, 900, site.x','* 2, state.ruleParameters.secretDeadlineTicks, site.x'),
 ('state.tick >= 3600 && state.tick <= 7200 && (state.tick - 3600) % 1800 == 0','state.tick >= state.ruleParameters.broadcastFirstTick && (state.tick - state.ruleParameters.broadcastFirstTick) / state.ruleParameters.broadcastPeriodTicks < state.ruleParameters.broadcastCount && (state.tick - state.ruleParameters.broadcastFirstTick) % state.ruleParameters.broadcastPeriodTicks == 0'),
 ('(state.tick - 3600) / 1800','(state.tick - state.ruleParameters.broadcastFirstTick) / state.ruleParameters.broadcastPeriodTicks'),
 ('* 2, 600, reports','* 2, state.ruleParameters.broadcastDeadlineTicks, reports'),
 ('state.tick == 7200','state.tick == state.ruleParameters.assaultTick'),
 ('400, 300,','400, state.ruleParameters.urgentDeadlineTicks,'),
 ('message.kind == "assault" ? 120 : 90','message.kind == "assault" ? state.ruleParameters.assaultFirstHalfPoints : state.ruleParameters.urgentFirstHalfPoints'),
 ('later ? 40 : basis','later ? state.ruleParameters.urgentLaterHalfPoints : basis'),
 ('basis = 40; half = 40','basis = state.ruleParameters.broadcastHalfPoints; half = basis'),
 ('message.kind == "secret" ? 50 : 20','message.kind == "secret" ? state.ruleParameters.secretBaseHalfPoints : state.ruleParameters.plainBaseHalfPoints'),
 ('message.deadlineTicks + 300','message.deadlineTicks + state.ruleParameters.lateWindowTicks'),
 ('message.progressStartedTick >= 30','message.progressStartedTick >= state.ruleParameters.broadcastHoldTicks'),
 ('unit.decodeStartedTick >= 50','unit.decodeStartedTick >= state.ruleParameters.decodeTicks')])
replace(prefix+'PlainMessageSystem.cs',[
 ('state.tick < 200 || state.tick >= 9000 || (state.tick - 200) % 300 != 0','state.tick < state.ruleParameters.plainFirstTick || state.tick >= 9000 || (state.tick - state.ruleParameters.plainFirstTick) % state.ruleParameters.plainPeriodTicks != 0'),
 ('(state.tick - 200) / 300','(state.tick - state.ruleParameters.plainFirstTick) / state.ruleParameters.plainPeriodTicks'),
 ('createdTick = state.tick,','createdTick = state.tick, deadlineTicks = state.ruleParameters.plainDeadlineTicks,')])
replace(prefix+'RadioNetwork.cs', [('9 - state.weatherReduction','state.ruleParameters.communicatorRadius - state.weatherReduction'),('12 - state.weatherReduction','state.ruleParameters.relayRadius - state.weatherReduction')])
replace(prefix+'FullRuleSystem.cs',[
 ('availableTick = 3000','availableTick = state.ruleParameters.centralDepotTick'),('availableTick = 1200','availableTick = state.ruleParameters.airdropTick'),
 ('state.tick >= 3600 && state.tick < 4050 ? 3 : state.tick >= 4800 && state.tick < 5100 ? 5 : 0','state.tick >= state.ruleParameters.stormTick && state.tick < state.ruleParameters.stormTick + state.ruleParameters.stormDurationTicks ? state.ruleParameters.stormReduction : state.tick >= state.ruleParameters.interferenceTick && state.tick < state.ruleParameters.interferenceTick + state.ruleParameters.interferenceDurationTicks ? state.ruleParameters.interferenceReduction : 0'),
 ('state.weatherReduction == 3 ? "storm" : state.weatherReduction == 5 ? "interference" : "clear"','state.tick >= state.ruleParameters.stormTick && state.tick < state.ruleParameters.stormTick + state.ruleParameters.stormDurationTicks ? "storm" : state.tick >= state.ruleParameters.interferenceTick && state.tick < state.ruleParameters.interferenceTick + state.ruleParameters.interferenceDurationTicks ? "interference" : "clear"'),
 ('state.tick == 1200','state.tick == state.ruleParameters.airdropTick'),('.amount = 4;','.amount = state.ruleParameters.airdropAmount;'),
 ('state.tick % 250','state.tick % state.ruleParameters.depotPeriodTicks'),('state.tick > 3000','state.tick > state.ruleParameters.centralDepotTick'),
 ('Math.Min(6, resource.amount + 2)','Math.Min(state.ruleParameters.depotCapacity, resource.amount + state.ruleParameters.depotRefreshAmount)'),
 ('(long)leading * 15','(long)leading * state.ruleParameters.compensationPercent'),('state.compensationCount[side] >= 2','state.compensationCount[side] >= state.ruleParameters.compensationLimit'),
 ('value.amount < 6','value.amount < state.ruleParameters.depotCapacity'),
 ('state.tick, 20)','state.tick, state.ruleParameters.stationSetupTicks)'),('command.y, 7)','command.y, state.ruleParameters.suppressionRadius)'),
 ('state.tick + 40','state.tick + state.ruleParameters.suppressionTicks'),('state.tick + 250','state.tick + state.ruleParameters.suppressionCooldownTicks'),
 ('state.tick < 5400','state.tick < state.ruleParameters.hubOpenTick'),('state.tick >= 5400','state.tick >= state.ruleParameters.hubOpenTick'),
 ('int cost = bridge ? 3 : 2','int cost = bridge ? state.ruleParameters.bridgeCost : state.ruleParameters.relayCost'),
 ('bridge ? 60 : 50','bridge ? state.ruleParameters.bridgeBuildTicks : state.ruleParameters.relayBuildTicks'),
 ('.Count <= 3) FullMessageSystem.Award(state, unit.side, "bridge-construction", 40)','.Count <= state.ruleParameters.bridgeScoreLimit) FullMessageSystem.Award(state, unit.side, "bridge-construction", state.ruleParameters.bridgeHalfPoints)'),
 ('.Count <= 4) FullMessageSystem.Award(state, unit.side, "relay-construction", 30)','.Count <= state.ruleParameters.relayScoreLimit) FullMessageSystem.Award(state, unit.side, "relay-construction", state.ruleParameters.relayHalfPoints)'),
 ('.Count >= 3) FullMessageSystem.Award(state, side, "hub-personnel", 80)','.Count >= state.ruleParameters.hubUnits) FullMessageSystem.Award(state, side, "hub-personnel", state.ruleParameters.hubConditionHalfPoints)'),
 ('"hub-network", 80','"hub-network", state.ruleParameters.hubConditionHalfPoints'),
 ('state.hubMaterials[side] >= 6','state.hubMaterials[side] >= state.ruleParameters.hubMaterials'),('"hub-materials", 80','"hub-materials", state.ruleParameters.hubConditionHalfPoints'),
 ('Math.Min(10, remaining) * 2','Math.Min(state.ruleParameters.remainderLimit, remaining) * state.ruleParameters.remainderHalfPoints')])
print('PARAMETER_REFACTOR_APPLIED')
