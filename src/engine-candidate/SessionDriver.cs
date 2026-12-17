namespace TuringSignalRelay;

// Stable public DTO names and field order are part of the saved match format.
[Serializable]
public sealed class RelayAiInit
{
    public string type = "relay-init";
    public int protocolVersion = 2;
    public int side;
    public RelayConfig config;
    public RelayMapData map;
}

[Serializable]
public sealed class RelayAiReady
{
    public string type;
    public int protocolVersion;
    public int side;
}

public interface IRelayAiJson
{
    string Initialization(RelayAiInit value);
    string Frame(RelayObservation value);
    RelayAiReady Ready(string text);
    RelayCommandBatch Commands(string text);
}

[Serializable]
public sealed class RelayAiGame
{
    public string type = "cpp-ai-match";
    public RelayRecording recording;
    public RelayResult result;
    public bool cpuBudgetEnforced;
    public string[] failures = new string[2];
    public string[] diagnostics = new string[2];
    public int[] timeouts = new int[2];
    public long[] observedPeakBytes = new long[2];
}

/// <summary>
/// Candidate adjudication only. The two labels are retained solely for call-site
/// compatibility; no path is opened or executed. A supervisor-supplied factory is mandatory.
/// </summary>
public static class RelayAiSession
{
    public const int StartupMilliseconds = 2000;
    public const int FrameWallMilliseconds = 100;

    private sealed class Seat(int index, RelayAiGame game, IRelayAiJson codec, CancellationToken stop)
    {
        private AiProcessBridge? endpoint;

        private void Reject(Exception reason) =>
            game.failures[index] = $"{reason.GetType().Name}: {reason.Message}";

        public async Task Connect(Func<int,AiProcessBridge> factory, RelayConfig config, RelayMapData map)
        {
            stop.ThrowIfCancellationRequested();
            try
            {
                endpoint = factory(index);
                if (game.cpuBudgetEnforced && !endpoint.PreciseCpuAvailable)
                    throw new PlatformNotSupportedException("Precise CPU accounting unavailable.");
                var message = new RelayAiInit { side = index, config = config, map = map };
                var line = await endpoint.ExchangeAsync(codec.Initialization(message), -1, null, StartupMilliseconds, false, stop);
                if (line == null) throw new InvalidDataException("AI startup timeout.");
                if (codec.Ready(line) is not { protocolVersion: 2, type: "relay-ready" } answer || answer.side != index)
                    throw new InvalidDataException("Invalid initialization response.");
            }
            catch (Exception ex) when (ex is not (OperationCanceledException or PlatformNotSupportedException))
            {
                Reject(ex);
            }
        }

        public async Task<RelayCommandBatch?> Observe(RelayMatchEngine board)
        {
            try
            {
                RelayCommandBatch? latest = null;
                int Envelope(string packet)
                {
                    latest = codec.Commands(packet);
                    if (latest is not { type: "relay-commands", protocolVersion: 2 } || latest.side != index)
                        throw new InvalidDataException("Invalid response envelope.");
                    return latest.tick;
                }
                var request = codec.Frame(board.GetObservation(index));
                var text = await endpoint!.ExchangeAsync(request, board.Tick, Envelope,
                    FrameWallMilliseconds, game.cpuBudgetEnforced, stop);
                if (text == null)
                {
                    if (++game.timeouts[index] >= 3) game.failures[index] = "Three computation timeouts.";
                    return null;
                }
                if (latest == null || latest.tick != board.Tick || latest.actions is not { Length: <=128 }
                    || latest.actions.Any(a => a == null))
                    throw new InvalidDataException("Invalid command batch.");
                return latest;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Reject(ex);
                return null;
            }
        }

        public void Finish()
        {
            if (endpoint == null) return;
            game.observedPeakBytes[index] = endpoint.ObservedPeakBytes;
            if (game.failures[index] == null) endpoint.Complete();
        }

        public void Release()
        {
            if (endpoint == null) return;
            endpoint.Dispose();
            game.diagnostics[index] = endpoint.Diagnostics;
        }
    }

    public static async Task<RelayAiGame> RunAsync(RelayConfig config, RelayMapData map, string[] paths,
        IRelayAiJson json, bool strictCpu, CancellationToken cancellation,
        Action<int>? progress = null, Func<int,AiProcessBridge>? bridgeFactory = null,
        Action<RelayMatchEngine>? capture = null)
    {
        if (paths is not { Length: 2 } || json == null)
            throw new ArgumentException("Two programs and a codec are required.");
        if (bridgeFactory == null) throw new PlatformNotSupportedException("A verified isolated transport is required.");
        var board = new RelayMatchEngine(config, map);
        var trace = new RelayRecording
        {
            config = board.Config, map = board.MapData,
            mapHash = board.MapHash, initialStateHash = board.StateHash()
        };
        var game = new RelayAiGame { cpuBudgetEnforced = strictCpu, recording = trace };
        var red = new Seat(0, game, json, cancellation);
        var blue = new Seat(1, game, json, cancellation);
        var history = new List<RelayRecordedTick>();
        bool Fault() => game.failures.Any(f => f != null);
        capture?.Invoke(board);
        try
        {
            await red.Connect(bridgeFactory, config, map);
            await blue.Connect(bridgeFactory, config, map);
            while (!board.Completed && !Fault())
            {
                cancellation.ThrowIfCancellationRequested();
                var pair = await Task.WhenAll(red.Observe(board), blue.Observe(board));
                if (Fault()) break;
                board.Step(pair[0], pair[1]);
                history.Add(new RelayRecordedTick
                {
                    tick = board.Tick,
                    stateHash = board.StateHash(),
                    batches = pair.OfType<RelayCommandBatch>().ToArray()
                });
                if (board.Tick % 10 == 0) capture?.Invoke(board);
                if (board.Tick % 1000 == 0) progress?.Invoke(board.Tick);
            }
            trace.frames = history.ToArray();
            if (board.Completed) game.result = RelayScenario.Result(board);
            else
            {
                trace.forfeit = true;
                trace.faultSide = game.failures.All(e => e != null) ? 2 : Array.FindIndex(game.failures, s => s != null);
                trace.terminationReason = string.Join(" | ", game.failures.Where(e => e != null));
                game.result = new RelayResult
                {
                    status = "forfeit", config = board.Config, mapHash = board.MapHash,
                    stateHash = board.StateHash(), finalSnapshot = board.GetSnapshot()
                };
            }
            red.Finish();
            blue.Finish();
            return game;
        }
        finally
        {
            try { red.Release(); }
            finally { blue.Release(); }
        }
    }
}
