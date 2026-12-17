using System;
using System.Collections.Generic;

namespace TuringSignalRelay;

[Serializable]
public sealed class RelayRecordedTick
{
    public int tick;
    public RelayCommandBatch[] batches = new RelayCommandBatch[] {};
    public string stateHash;
}

[Serializable]
public sealed class RelayRecording
{
    public string type = "relay-replay";
    public int replayVersion = 1;
    public RelayConfig config;
    public RelayMapData map;
    public string mapHash, initialStateHash;
    public RelayRecordedTick[] frames;
    public string[] aiSourceHashes = new string[] {}, aiBinaryHashes = new string[] {};
    public string sdkSourceHash = "";
    public bool forfeit;
    public int faultSide = -1;
    public string terminationReason = "";
}

public static class RelayReplay
{
    public static RelayMatchEngine Verify(RelayRecording recording, Action<RelayMatchEngine> capture = null)
    {
        using IEnumerator<RelayMatchEngine> sequence = VerifiedSteps(recording).GetEnumerator();
        RelayMatchEngine last = null;
        while (sequence.MoveNext())
        {
            last = sequence.Current;
            capture?.Invoke(last);
        }
        return last;
    }

    public static IEnumerable<RelayMatchEngine> VerifiedSteps(RelayRecording recording)
    {
        ReadHeader(recording);
        var engine = new RelayMatchEngine(recording.config, recording.map);
        if (!string.Equals(engine.MapHash, recording.mapHash, StringComparison.Ordinal) ||
            !string.Equals(engine.StateHash(), recording.initialStateHash, StringComparison.Ordinal))
            throw new ArgumentException("Replay initial state or map digest mismatch.");
        yield return engine;

        // Validation remains lazy: the initial position is available, then each next tick is checked before yielding.
        RelayRecordedTick[] trajectory = recording.frames;
        foreach (RelayRecordedTick entry in trajectory)
        {
            var commands = VerifyFrame(entry, engine.Tick + 1);
            engine.Step(commands.Red, commands.Blue);
            if (!string.Equals(engine.StateHash(), entry.stateHash, StringComparison.Ordinal))
                throw new ArgumentException("Replay state digest mismatch at tick " + entry.tick);
            yield return engine;
        }
        if (!recording.forfeit && !engine.Completed)
            throw new ArgumentException("Replay does not reach a game result.");
    }

    private static void ReadHeader(RelayRecording recording)
    {
        const string invalid = "Invalid or incomplete relay replay.";
        if (recording is not { type: "relay-replay", replayVersion: 1, config: not null, frames: not null })
            throw new ArgumentException(invalid);
        int frames = recording.frames.Length;
        int duration = recording.config.durationTicks;
        if (frames > duration)
            throw new ArgumentException(invalid);
        if (recording.forfeit)
        {
            if (recording.faultSide is < 0 or > 2 || string.IsNullOrWhiteSpace(recording.terminationReason))
                throw new ArgumentException(invalid);
        }
        else if (!recording.config.IsDuel() && frames != duration)
        {
            throw new ArgumentException(invalid);
        }
    }

    private static (RelayCommandBatch Red, RelayCommandBatch Blue) VerifyFrame(RelayRecordedTick entry, int expectedTick)
    {
        if (entry?.tick != expectedTick)
            throw new ArgumentException("Replay skipped a tick.");
        if (entry.batches is not { Length: <= 2 })
            throw new ArgumentException("Invalid replay command array.");

        RelayCommandBatch red = null;
        RelayCommandBatch blue = null;
        foreach (RelayCommandBatch batch in entry.batches)
        {
            switch (batch?.side)
            {
                case 0 when red is null: red = batch; break;
                case 1 when blue is null: blue = batch; break;
                default: throw new ArgumentException("Duplicate or invalid replay side.");
            }
        }
        return (red, blue);
    }
}