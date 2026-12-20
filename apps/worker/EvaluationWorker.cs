using System.Runtime.InteropServices;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Worker;

public static class EvaluationWorker
{
    public static async Task RunAsync()
    {
        if (!OperatingSystem.IsLinux())
            throw new PlatformNotSupportedException("正式评测 Worker 只能在已批准的 Linux 隔离环境运行。");
        string protocol = Environment.GetEnvironmentVariable("TSR_WORKER_RESULT_PROTOCOL") ?? "r3-compatible";
        if (protocol is not ("r3-compatible" or "r4-atomic-v1"))
            throw new InvalidOperationException("Unknown Worker result protocol.");
        bool atomic = protocol == "r4-atomic-v1";
        var paths = new ContestPaths();
        var admission = WorkerAdmission.Validate(paths, ContestProvider.UsePostgres);
        admission.RequireLinuxIsolation();
        // Separate roots must never both clean up the same host sandbox. The
        // operator pre-provisions this file for the sole R4 service identity.
        using var hostOwner = WorkerAdmission.AcquireHostOwnership();
        using var dataOwner = admission.AcquireDataOwnership();
        // Re-read both gates after taking the locks, before recovery or helper calls.
        if (WorkerAdmission.Validate(paths, ContestProvider.UsePostgres) != admission)
            throw new InvalidDataException("Worker admission changed while acquiring exclusive ownership.");

        using var stop = new CancellationTokenSource();
        ConsoleCancelEventHandler interrupt = (_, eventArgs) => { eventArgs.Cancel = true; stop.Cancel(); };
        Console.CancelKeyPress += interrupt;
        try
        {
            using var termination = PosixSignalRegistration.Create(PosixSignal.SIGTERM, context =>
                { context.Cancel = true; stop.Cancel(); });
            var builder = new DbContextOptionsBuilder<ContestDb>();
            ContestProvider.Configure(builder, paths);
            await using var postgres = admission.UsePostgres
                ? await WorkerDatabase.OpenVerifiedPostgresAsync(admission, stop.Token) : null;
            int ownerPid = 0;
            if (postgres is not null)
            {
                ownerPid = await WorkerDatabase.AcquirePostgresOwnershipAsync(postgres, stop.Token);
                // Share the already-open physical session. A dropped session
                // cancels work; never reuse an unlocked connection after reconnecting.
                postgres.StateChange += (sender, change) =>
                {
                    if (change.CurrentState is System.Data.ConnectionState.Closed or System.Data.ConnectionState.Broken)
                        _ = stop.CancelAsync();
                };
                builder.UseNpgsql(postgres, contextOwnsConnection: false);
            }
            else
            {
                await WorkerDatabase.VerifySqliteReadOnlyAsync(paths, stop.Token);
            }
            var options = builder.Options;
            var sandbox = new SandboxClient(paths);
            using (var initial = new ContestDb(options))
            {
                if (!atomic)
                {
                    var interrupted = await initial.Matches.AsNoTracking().Where(m=>m.Status=="running").ToListAsync(stop.Token);
                    foreach (var match in interrupted.Where(m=> EvaluationAttemptPaths.HasSafeId(m.Id) && m.Attempts is >=1 and <=2))
                    {
                        var target=paths.File(EvaluationAttemptPaths.Relative(match.Id,match.Attempts),AttemptPublication.SealName);
                        if (File.Exists(target) || Directory.Exists(EvaluationAttemptPaths.Stage(paths,match.Id,match.Attempts)))
                            throw new InvalidDataException("Resume the interrupted R4 attempt with its original result protocol before changing it.");
                    }
                }
                foreach (string directory in Directory.EnumerateDirectories(WorkerAdmission.RunsRoot))
                {
                    string token = Path.GetFileName(directory);
                    if (!Guid.TryParseExact(token, "N", out _)) continue;
                    if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0)
                        throw new InvalidDataException("Sandbox recovery found a redirected run directory.");
                    await sandbox.InvokeAsync("release", token, null, null, stop.Token);
                }
                if (atomic) await new AtomicEvaluation(initial, paths, sandbox).RecoverAsync(stop.Token);
                else await new EvaluationProcessor(initial, paths, sandbox).RecoverAsync(stop.Token);
            }
            int concurrency = admission.UsePostgres && !atomic && int.TryParse(Environment.GetEnvironmentVariable("TSR_WORKER_CONCURRENCY"), out int w)
                ? Math.Clamp(w, 1, 2)
                : 1;
            DbContextOptions<ContestDb> workerOptions = options;
            if (concurrency > 1)
            {
                var poolBuilder = new DbContextOptionsBuilder<ContestDb>();
                ContestProvider.Configure(poolBuilder, paths);
                workerOptions = poolBuilder.Options;
            }
            Console.WriteLine($"EVALUATION_WORKER_READY concurrency={concurrency}");
            async Task RunSlotAsync(int slot)
            {
                while (!stop.IsCancellationRequested)
                {
                    if (postgres is not null && (postgres.State != System.Data.ConnectionState.Open ||
                        postgres.ProcessID != ownerPid))
                        throw new InvalidOperationException("Lost PostgreSQL Worker ownership; stop instead of reconnecting.");
                    using var db = new ContestDb(workerOptions);
                    bool processed = atomic
                        ? await new AtomicEvaluation(db, paths, sandbox).ProcessOneAsync(stop.Token)
                        : await new EvaluationProcessor(db, paths, sandbox).ProcessOneAsync(stop.Token);
                    if (!processed)
                    {
                        bool hunted = slot == 0 && await BossPreBattleDispatcher.TryEnqueueProactiveHuntAsync(db, paths, stop.Token);
                        if (!hunted) await Task.Delay(1000, stop.Token);
                    }
                }
            }
            if (concurrency == 1)
                await RunSlotAsync(0);
            else
                await Task.WhenAll(Enumerable.Range(0, concurrency).Select(RunSlotAsync));
        }
        catch (OperationCanceledException) when (stop.IsCancellationRequested) { }
        finally
        {
            Console.CancelKeyPress -= interrupt;
        }
        Console.WriteLine("EVALUATION_WORKER_STOPPED");
    }
}
