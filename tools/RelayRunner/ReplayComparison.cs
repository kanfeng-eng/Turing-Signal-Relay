using System;
using System.IO;
using System.Text.Json;
using TuringSignalRelay;

internal static class ReplayComparison
{
    private const long ReplayBytes = 64L * 1024 * 1024;

    public static int Compare(string referencePath, string candidatePath)
    {
        RelayRecording reference = Read(referencePath), candidate = Read(candidatePath);
        using var referenceTicks = RelayReplay.VerifiedSteps(reference).GetEnumerator();
        using var candidateTicks = RelayReplay.VerifiedSteps(candidate).GetEnumerator();
        int tick = 0;
        while (true)
        {
            bool hasReference = referenceTicks.MoveNext(), hasCandidate = candidateTicks.MoveNext();
            if (hasReference != hasCandidate) return Difference(tick, "replay length");
            if (!hasReference) break;
            RelayMatchEngine original = referenceTicks.Current, reviewed = candidateTicks.Current;
            if (original.Tick != tick || reviewed.Tick != tick) return Difference(tick, "tick");
            if (tick == 0)
            {
                if (!Equal(reference.config, candidate.config)) return Difference(tick, "relay config");
                if (original.MapHash != reviewed.MapHash) return Difference(tick, "map");
                if (reference.initialStateHash != candidate.initialStateHash) return Difference(tick, "initial state");
            }
            else
            {
                RelayRecordedTick before = reference.frames[tick - 1], after = candidate.frames[tick - 1];
                if (!Equal(before.batches, after.batches)) return Difference(tick, "command batches");
                if (before.stateHash != after.stateHash) return Difference(tick, "state hash");
            }
            if (!Equal(original.GetObservation(0), reviewed.GetObservation(0))) return Difference(tick, "red input observation");
            if (!Equal(original.GetObservation(1), reviewed.GetObservation(1))) return Difference(tick, "blue input observation");
            if (!Equal(original.GetSnapshot(), reviewed.GetSnapshot())) return Difference(tick, "snapshot, event or score ledger");
            tick++;
        }
        if (reference.forfeit != candidate.forfeit || reference.faultSide != candidate.faultSide ||
            !string.Equals(reference.terminationReason, candidate.terminationReason, StringComparison.Ordinal))
            return Difference(tick - 1, "termination");
        Console.WriteLine($"RELAY_REPLAY_COMPATIBLE ticks={tick - 1} (initial frame plus each validated state)");
        return 0;
    }

    private static RelayRecording Read(string path)
    {
        using var stream = File.OpenRead(path);
        if (stream.Length == 0 || stream.Length > ReplayBytes) throw new InvalidDataException("Replay file length is out of bounds.");
        return JsonSerializer.Deserialize<RelayRecording>(stream, Program.Json)
            ?? throw new InvalidDataException("Missing replay data.");
    }

    private static bool Equal<T>(T reference, T candidate) =>
        JsonSerializer.SerializeToUtf8Bytes(reference, Program.Json).AsSpan()
            .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(candidate, Program.Json));

    private static int Difference(int tick, string field)
    {
        Console.Error.WriteLine($"RELAY_REPLAY_DIFFERENCE tick={tick} field={field}");
        return 1;
    }
}
