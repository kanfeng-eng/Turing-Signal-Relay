using System.Text.Json;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

internal static class ViewReplay
{
    // One replay conversion at a time. Existing files are reused without re-simulating.
    private static readonly SemaphoreSlim Conversion = new(1);
    private const long MaximumSourceBytes = 64L * 1024 * 1024;

    public static async Task<IResult> ReadAsync(ContestPaths paths, ContestMatch match, int game, int? side, CancellationToken cancel, bool download = false)
    {
        if (match.Status != "completed" || match.ResultDirectory.Length == 0) return Results.NotFound();
        string source = paths.File(match.ResultDirectory, $"game-{game}", "relay.replay.json");
        string name = side is int team ? $"observer-view-filtered-v5-{team}-{(download ? "export" : "screen")}.json" : "observer-view-v1.json";
        string target = paths.File(match.ResultDirectory, $"game-{game}", name);
        IResult Payload() => Results.File(target, "application/json; charset=utf-8",
            fileDownloadName: download ? $"game-{game}-own-replay.json" : null);
        if (File.Exists(target)) return Payload();
        if (!await Conversion.WaitAsync(0, cancel))
            return Results.Problem("回放画面正在生成，请稍后重试。", statusCode: 503);
        string? temp = null;
        try
        {
            if (File.Exists(target)) return Payload();
            if (!File.Exists(source)) return Results.NotFound();
            if (new FileInfo(source).Length > MaximumSourceBytes) throw new InvalidDataException();
            var replay = await ContestJson.ReadAsync<TuringSignalRelay.RelayRecording>(source, cancel);
            if (replay?.config == null || replay.frames == null || replay.config.durationTicks is < 1 or > 9000)
                throw new InvalidDataException();
            var builder = side.HasValue ? new TuringSignalRelay.ObserverSnapshotBuilder(replay.config, replay.map) : null;
            var data = await Task.Run(() => new
            {
                type = "tsr-view-replay-v1",
                width = 96,
                height = 96,
                terrain = replay.map.rows,
                ownSide = side,
                frames = TuringSignalRelay.RelayReplay.VerifiedSteps(replay).Where(engine =>
                {
                    cancel.ThrowIfCancellationRequested();
                    return engine.Tick % 10 == 0 || engine.Tick == replay.frames.Length;
                }).Select(engine =>
                {
                    var snapshot = engine.GetSnapshot();
                    return new
                    {
                        tick = engine.Tick,
                        scores = snapshot.scoreHalfPoints,
                        models = !download ? builder?.Create(snapshot).entities.Where(entity =>
                                entity.side == side || (entity.side >= 0 && entity.kind < 3))
                            .Select(entity => new { entity.id, entity.side, entity.kind, entity.x, entity.y,
                                activity = entity.side == side ? entity.activity : (entity.activity == "move" ? "move" : "idle"),
                                suppressed = entity.side == side && entity.suppressed,
                                shortLabel = entity.side == side ? entity.shortLabel : null }).ToArray() : null,
                        units = snapshot.units.Where(unit => !download || unit.side == side).Select(unit => new[] { unit.id, unit.side, unit.x, unit.y }).ToArray()
                    };
                }).ToArray()
            }, cancel);
            temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(file, data, cancellationToken: cancel);
            File.Move(temp, target, overwrite: false);
            temp = null;
            return Payload();
        }
        catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or InvalidOperationException)
        {
            return Results.Problem("回放画面暂时不可用。", statusCode: 503);
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch (IOException) { }
            Conversion.Release();
        }
    }

    public static async Task<IResult> ReadPublic3dAsync(ContestPaths paths, ContestMatch match, int game, CancellationToken cancel)
    {
        if (match.Status != "completed" || match.ResultDirectory.Length == 0) return Results.NotFound();
        string source = paths.File(match.ResultDirectory, $"game-{game}", "relay.replay.json");
        string target = paths.File(match.ResultDirectory, $"game-{game}", "observer-view-public-3d-v1.json");
        IResult Payload() => Results.File(target, "application/json; charset=utf-8");
        if (File.Exists(target)) return Payload();
        if (!await Conversion.WaitAsync(0, cancel))
            return Results.Problem("回放画面正在生成，请稍后重试。", statusCode: 503);
        string? temp = null;
        try
        {
            if (File.Exists(target)) return Payload();
            if (!File.Exists(source)) return Results.NotFound();
            if (new FileInfo(source).Length > MaximumSourceBytes) throw new InvalidDataException();
            var replay = await ContestJson.ReadAsync<TuringSignalRelay.RelayRecording>(source, cancel);
            if (replay?.config == null || replay.frames == null || replay.config.durationTicks is < 1 or > 9000)
                throw new InvalidDataException();
            var builder = new TuringSignalRelay.ObserverSnapshotBuilder(replay.config, replay.map);
            var data = await Task.Run(() => new
            {
                type = "tsr-view-replay-v1",
                width = 96,
                height = 96,
                terrain = replay.map.rows,
                ownSide = 0,
                frames = TuringSignalRelay.RelayReplay.VerifiedSteps(replay).Where(engine =>
                {
                    cancel.ThrowIfCancellationRequested();
                    return engine.Tick % 10 == 0 || engine.Tick == replay.frames.Length;
                }).Select(engine =>
                {
                    var snapshot = engine.GetSnapshot();
                    return new
                    {
                        tick = engine.Tick,
                        scores = snapshot.scoreHalfPoints,
                        models = builder.Create(snapshot).entities
                            .Where(entity => (entity.side is 0 or 1) && entity.kind < 3)
                            .Select(entity => new
                            {
                                entity.id,
                                entity.side,
                                entity.kind,
                                entity.x,
                                entity.y,
                                activity = entity.activity == "move" ? "move" : "idle",
                                suppressed = false,
                                shortLabel = (string?)null
                            }).ToArray(),
                        units = snapshot.units.Select(unit => new[] { unit.id, unit.side, unit.x, unit.y }).ToArray()
                    };
                }).ToArray()
            }, cancel);
            temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            await using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await JsonSerializer.SerializeAsync(file, data, cancellationToken: cancel);
            File.Move(temp, target, overwrite: false);
            temp = null;
            return Payload();
        }
        catch (Exception ex) when (ex is IOException or JsonException or ArgumentException or InvalidOperationException)
        {
            return Results.Problem("回放画面暂时不可用。", statusCode: 503);
        }
        finally
        {
            if (temp != null) try { File.Delete(temp); } catch (IOException) { }
            Conversion.Release();
        }
    }
}