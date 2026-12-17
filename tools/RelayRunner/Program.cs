using System;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using TuringSignalRelay;

internal static class Program
{
    internal static readonly JsonSerializerOptions Json = new JsonSerializerOptions {
        IncludeFields = true, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };

    internal static T Read<T>(string path)
    {
        return JsonSerializer.Deserialize<T>(File.ReadAllText(path), Json);
    }

    internal static void Write<T>(string path, T value)
    {
        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write))
            JsonSerializer.Serialize(stream, value, Json);
    }

    private static int Main(string[] args)
    {
        try
        {
            if (args.Length == 3 && args[0] == "compare")
                return ReplayComparison.Compare(args[1], args[2]);
            if (args.Length == 4 && args[0] == "configure")
            {
                var configured = Read<RelayConfig>(args[1]);
                configured.parameters = Read<RelayRuleParameters>(args[2]);
                configured.parametersHash = RelayStateHash.Parameters(configured.parameters);
                configured.Validate();
                Write(args[3], configured);
                Console.WriteLine("RULE_PARAMETERS_VERIFIED " + configured.parametersHash);
                return 0;
            }
            if (args.Length == 2 && args[0] == "bridge-check")
            {
                AiBridgeChecks.Run(Path.GetFullPath(args[1])).GetAwaiter().GetResult();
                return 0;
            }
            if (args.Length >= 5 && args[0] == "series")
            {
                string seriesRoot = Path.GetFullPath(args[1]), seriesOutput = Path.GetFullPath(args[4]);
                if (Directory.Exists(seriesOutput) || File.Exists(seriesOutput)) throw new IOException("Use a new series directory.");
                Directory.CreateDirectory(seriesOutput);
                bool strict = Array.IndexOf(args, "--strict-cpu") >= 0, full = Array.IndexOf(args, "--full-rules") >= 0;
                bool frontline = Array.IndexOf(args, "--frontline") >= 0;
                var first = AiMatchRunner.Run(seriesRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.Combine(seriesOutput, "game-1"), strict, full, frontline: frontline);
                var second = AiMatchRunner.Run(seriesRoot, Path.GetFullPath(args[3]), Path.GetFullPath(args[2]), Path.Combine(seriesOutput, "game-2"), strict, full, frontline: frontline);
                System.Threading.Tasks.Task.WhenAll(first, second).GetAwaiter().GetResult();
                first.Result.teamBySide = new[] { 0, 1 }; second.Result.teamBySide = new[] { 1, 0 };
                var summary = RelaySeries.Aggregate(first.Result, second.Result);
                if (summary.status == "needs-decisive-stage")
                {
                    var decisive = AiMatchRunner.Run(seriesRoot, Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.Combine(seriesOutput, "game-3"), strict, true, true).GetAwaiter().GetResult();
                    decisive.teamBySide = new[] { 0, 1 };
                    summary = RelaySeries.Aggregate(first.Result, second.Result, 0, decisive);
                }
                Write(Path.Combine(seriesOutput, "series.result.json"), summary);
                Console.WriteLine("CPP_AI_SERIES_" + summary.status.ToUpperInvariant() + " winner=" + summary.winnerTeam);
                return 0;
            }
            if (args.Length >= 5 && args[0] == "ai")
            {
                AiMatchRunner.Run(Path.GetFullPath(args[1]), Path.GetFullPath(args[2]), Path.GetFullPath(args[3]), Path.GetFullPath(args[4]),
                    Array.IndexOf(args, "--strict-cpu") >= 0, Array.IndexOf(args, "--full-rules") >= 0,
                    frontline: Array.IndexOf(args, "--frontline") >= 0).GetAwaiter().GetResult();
                return 0;
            }
            if (args.Length == 3 && args[0] == "verify")
            {
                var input = Read<RelayRecording>(args[1]);
                var replayed = RelayReplay.Verify(input);
                var verifiedResult = input.forfeit ? new RelayResult { status = "forfeit", config = replayed.Config, mapHash = replayed.MapHash,
                    stateHash = replayed.StateHash(), finalSnapshot = replayed.GetSnapshot() } : RelayScenario.Result(replayed);
                Write(args[2], verifiedResult);
                Console.WriteLine("RELAY_REPLAY_VERIFIED " + verifiedResult.stateHash);
                return 0;
            }
            if (args.Length != 3 || (args[0] != "check" && args[0] != "demo" && args[0] != "full-check"))
                throw new ArgumentException("Usage: RelayRunner check|demo|full-check ROOT NEW_OUTPUT_DIRECTORY; verify REPLAY NEW_RESULT_FILE; compare REFERENCE_REPLAY CANDIDATE_REPLAY.");
            string root = Path.GetFullPath(args[1]), output = Path.GetFullPath(args[2]);
            if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Use a new output directory.");
            var config = Read<RelayConfig>(Path.Combine(root, "fixtures/protocol/" + (args[0] == "full-check" ? "relay-full-config.json" : "relay-config.json")));
            var map = Read<RelayMapData>(Path.Combine(root, "fixtures/world/map-v1.json"));
            config.Validate();
            if (args[0] == "full-check") { FullChecks.Run(config, map); DuelChecks.Run(config, map, output); FrontlineChecks.Run(config, map, output); }
            if (args[0] == "check")
            {
                RelayChecks.Run(config, map);
                var sampleEngine = new RelayMatchEngine(config, map);
                var sampleState = Read<RelayState>(Path.Combine(root, "fixtures/protocol/relay-snapshot.json"));
                var sampleFrame = Read<RelayObservation>(Path.Combine(root, "fixtures/protocol/relay-frame.json"));
                if (RelayStateHash.Compute(config, sampleEngine.MapHash, sampleState) != sampleEngine.StateHash() ||
                    JsonSerializer.Serialize(sampleFrame, Json) != JsonSerializer.Serialize(sampleEngine.GetObservation(0), Json))
                    throw new Exception("Protocol fixtures differ from the authoritative initial state.");
                sampleEngine.Step(Read<RelayCommandBatch>(Path.Combine(root, "fixtures/protocol/relay-command.json")), null);
                if (sampleEngine.GetSnapshot().commandResults.Length != 1 || !sampleEngine.GetSnapshot().commandResults[0].accepted)
                    throw new Exception("Protocol command fixture was rejected.");
                Console.WriteLine("RELAY_PROTOCOL_FIXTURES_PASSED");
            }
            Directory.CreateDirectory(output);
            var initial = new RelayMatchEngine(config, map);
            Write(Path.Combine(output, "initial.frame.red.json"), initial.GetObservation(0));
            Write(Path.Combine(output, "initial.snapshot.json"), initial.GetSnapshot());
            var recording = RelayScenario.Run(config, map);
            var replayPath = Path.Combine(output, "relay.replay.json");
            Write(replayPath, recording);
            // Read back through the public file format before claiming success.
            var final = RelayReplay.Verify(Read<RelayRecording>(replayPath));
            var result = RelayScenario.Result(final);
            Write(Path.Combine(output, "relay.result.json"), result);
            if (result.finalSnapshot.messages.Count != (config.FullRules() ? 88 : 60) || result.finalSnapshot.ledger.Count == 0 ||
                result.finalSnapshot.scoreHalfPoints[0] <= 0 || result.finalSnapshot.scoreHalfPoints[1] <= 0)
                throw new Exception("Both scripted couriers must deliver reports in the full match.");
            Console.WriteLine("RELAY_SCENARIO_PASSED ticks=" + final.Tick + " scoresHalf=" +
                result.finalSnapshot.scoreHalfPoints[0] + "," + result.finalSnapshot.scoreHalfPoints[1] + " hash=" + result.stateHash);
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
