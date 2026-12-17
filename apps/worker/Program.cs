using System.Text.Json;
using TuringSignalRelay.Evaluation;
using TuringSignalRelay.Worker;

try
{
    if (args.Length == 1 && args[0] == "verify-config")
    {
        var admission = WorkerAdmission.Validate(new ContestPaths(), ContestProvider.UsePostgres);
        Console.WriteLine($"WORKER_ADMISSION_VALIDATED provider={(admission.UsePostgres ? "postgresql" : "sqlite")} database=not-checked worker=not-started");
        return 0;
    }
    if (args.Length == 1 && args[0] == "verify-database")
    {
        var paths = new ContestPaths();
        var admission = WorkerAdmission.Validate(paths, ContestProvider.UsePostgres);
        if (admission.UsePostgres)
        {
            await using var inspected = await WorkerDatabase.OpenVerifiedPostgresAsync(admission, CancellationToken.None);
        }
        else await WorkerDatabase.VerifySqliteReadOnlyAsync(paths, CancellationToken.None);
        Console.WriteLine("WORKER_DATABASE_VERIFIED worker=not-started");
        return 0;
    }
    if (args.Length == 1 && args[0] == "serve")
    {
        await EvaluationWorker.RunAsync();
        return 0;
    }
    // Explicit compatibility command for our own old Unity judge. Never pass
    // a contestant program or downloaded executable to this command.
    string[] bootstrap = args.Length == 4 && args[0] == "bootstrap" ? args[1..] : args;
    if (bootstrap.Length != 3)
    {
        Console.Error.WriteLine("Usage: Worker verify-config | verify-database | serve | bootstrap TRUSTED_JUDGE NEW_OUTPUT TIMEOUT_SECONDS");
        return 2;
    }
    var output = Path.GetFullPath(bootstrap[1]);
    if (Directory.Exists(output) || File.Exists(output)) throw new IOException("Use a new output directory.");
    if (!int.TryParse(bootstrap[2], out int timeout) || timeout < 1 || timeout > 3600)
        throw new ArgumentException("Timeout must be 1..3600 seconds.");
    var runner = new BootstrapMatchRunner();
    var reports = new List<BootstrapRun>();
    for (int game = 0; game < 2; game++)
        reports.Add(await runner.RunAsync(bootstrap[0], Path.Combine(output, "game-" + game),
            TimeSpan.FromSeconds(timeout), CancellationToken.None));
    await File.WriteAllTextAsync(Path.Combine(output, "runs.json"), JsonSerializer.Serialize(reports,
        new JsonSerializerOptions { WriteIndented = true }));
    Console.WriteLine("BOOTSTRAP_PAIR_FINISHED games=2 succeeded=" + reports.Count(result => result.Succeeded));
    return reports.All(result => result.Succeeded) ? 0 : 1;
}
catch (System.Data.Common.DbException)
{
    Console.Error.WriteLine("Worker could not verify the target database.");
    return 1;
}
catch (Exception error) when (error is InvalidOperationException or ArgumentException or IOException or InvalidDataException
    or JsonException or UnauthorizedAccessException or PlatformNotSupportedException)
{
    // Output is a local operator log, not a browser response. Don't echo approval or connection contents.
    Console.Error.WriteLine(error is IOException ?
        "Worker could not open or exclusively lock a required operator file." : error.Message);
    return 1;
}
