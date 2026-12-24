using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using UnityEditor;
using UnityEngine;

namespace TuringSignalRelay.Editor
{
    // The reel is a local recording, generated exclusively by legal commands on the original fixtures.
    public static class DioramaTakeBuilder
    {
        const string Folder = "Assets/Game/Resources/Relay3D_Diorama/";
        static RelayCommandBatch Command(int tick, int unit, string action, int x = 0, int y = 0)
        {
            return new RelayCommandBatch { protocolVersion = 2, type = "relay-commands", side = unit / 100, tick = tick,
                actions = new[] { new RelayCommand { unitId = unit, action = action, x = x, y = y } } };
        }

        static RelayCommandBatch Red(int t)
        {
            switch (t)
            {
                case 0: return Command(t, 3, "moveTo", 32, 24);
                case 45: return Command(t, 4, "moveTo", 20, 29);
                case 540: return Command(t, 3, "pickup");
                case 543: return Command(t, 3, "moveTo", 40, 29);
                case 550: return Command(t, 4, "pickup");
                case 553: return Command(t, 4, "moveTo", 38, 28);
                case 850: return Command(t, 3, "buildBridge", 40, 30);
                case 890: return Command(t, 4, "buildRelay", 38, 28);
                case 923: return Command(t, 3, "moveTo", 30, 18);
                case 950: return Command(t, 4, "moveTo", 28, 20);
                case 980: return Command(t, 0, "moveTo", 40, 26);
                case 1500: return Command(t, 0, "moveTo", 40, 32);
                case 1567: return Command(t, 0, "moveTo", 41, 32);
                case 1583: return Command(t, 0, "setupStation");
                default: return null;
            }
        }

        [MenuItem("Turing Signal Relay/Diorama/Recreate proof take")]
        public static void Create()
        {
            var root = Path.GetFullPath(Path.Combine(Application.dataPath, "../.."));
            var config = JsonUtility.FromJson<RelayConfig>(File.ReadAllText(Path.Combine(root, "fixtures/protocol/relay-full-config.json")));
            var data = JsonUtility.FromJson<RelayMapData>(File.ReadAllText(Path.Combine(root, "fixtures/world/map-v1.json")));
            var engine = new RelayMatchEngine(config, data);
            var builder = new ObserverSnapshotBuilder(config, data);
            var output = Path.Combine(root, "artifacts/p1");
            Directory.CreateDirectory(output);
            var log = new System.Text.StringBuilder("tick,x,y,activity,suppressed,link,bridge,relay,stateHash\n");
            var frames = new System.Collections.Generic.List<ObserverFrame>();
            int connected = -1, lost = -1, restored = -1;
            ObserverFrame before = null;
            for (int t = 0; t < 1730; t++)
            {
                var blue = t == 0 ? Command(t, 100, "moveTo", 41, 38) : t == 1629 ? Command(t, 100, "suppress", 41, 32) : null;
                var red = Red(t);
                engine.Step(red, blue);
                if (red == null && blue == null && t != 909 && t < 1488) continue;
                var state = engine.GetSnapshot();
                foreach (var result in state.commandResults)
                {
                    var actor = state.units.First(u => u.id == result.unitId);
                    Debug.Log($"DIORAMA_CMD {engine.Tick} #{actor.id} ({actor.x},{actor.y}) {result.action} {result.reason}");
                    if (!result.accepted) throw new InvalidOperationException($"Unexpected rejection at {engine.Tick}: {result.reason}");
                }
                if (t == 909) before = builder.Create(state);
                if (t < 1488) continue;
                var snapshot = builder.Create(state);
                var unit = snapshot.entities.First(e => e.id == 0);
                var mast = snapshot.entities.Single(e => e.activity == "relay");
                bool linked = snapshot.links.Any(l => l.connected && ((l.from == 0 && l.to == mast.id) || (l.to == 0 && l.from == mast.id)));
                if (linked && connected < 0) connected = snapshot.tick;
                if (connected >= 0 && !linked && unit.suppressed && lost < 0) lost = snapshot.tick;
                if (lost >= 0 && linked && restored < 0) restored = snapshot.tick;
                if (!state.bridges.Any(b => b.crossingId == 4)) throw new InvalidOperationException("Bridge never completed.");
                string hash = engine.StateHash();
                log.AppendLine(FormattableString.Invariant($"{snapshot.tick},{unit.x:F4},{unit.y:F4},{unit.activity},{unit.suppressed},{linked},4,{mast.id},{hash}"));
                frames.Add(snapshot);
            }
            if (connected < 0 || lost <= connected || restored != lost + config.parameters.suppressionTicks ||
                before == null || before.entities.Single(e => e.id == 2000004).activity != "BuiltBridge:unavailable")
                throw new InvalidOperationException("Missing authoritative event sequence.");
            File.WriteAllText(Path.Combine(output, "event-trace.csv"), log.ToString());
            // Preserve absolute ticks. The built-in player consumes this private excerpt, never the public replay API.
            var take = new DioramaTake { frames = frames.ToArray(), unbuilt = before };
            Directory.CreateDirectory(Folder);
            using (var file = File.Create(Folder + "BridgeTake.bytes"))
            using (var gzip = new GZipStream(file, System.IO.Compression.CompressionLevel.Optimal))
            using (var writer = new StreamWriter(gzip)) writer.Write(JsonUtility.ToJson(take));
            AssetDatabase.Refresh();
            Debug.Log($"DIORAMA_TAKE_OK start={frames[0].tick} connect={connected} lost={lost} restored={restored} last={engine.StateHash()}");
        }
    }
}
