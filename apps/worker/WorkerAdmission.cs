using System.Security.Cryptography;
using System.Text.Json;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Worker;

/// <summary>Read-only admission; this command never creates an approval or starts a job.</summary>
internal sealed record WorkerAdmission(string DataRoot, string SnapshotSha256, bool UsePostgres)
{
    private const string Helper = "/usr/local/libexec/tsr-sandbox";
    internal const string RunsRoot = "/var/lib/tsr-sandbox/runs";
    private const string HostLock = "/var/lib/tsr-sandbox/worker-r4.lock";
    private readonly static StringComparison PathComparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    internal static WorkerAdmission Validate(ContestPaths paths, bool usePostgres)
    {
        string provider = usePostgres ? "postgresql" : "sqlite";
        var data = ConfiguredPath("TSR_DATA", paths.Data);
        var repository = ConfiguredPath("TSR_REPOSITORY", paths.Repository);
        if (Contains(data, repository) || Contains(repository, data))
            throw new InvalidOperationException("The data root must not be inside the source repository or contain it.");
        if (!string.Equals(paths.SandboxHelper, Helper, StringComparison.Ordinal))
            throw new InvalidOperationException("Sandbox helper must match the approved audited Linux path.");

        string approvalPath = NeedEnvironmentPath("TSR_WORKER_ADMISSION");
        if (Contains(data, approvalPath) || Contains(repository, approvalPath))
            throw new InvalidOperationException("Keep the operator admission file outside the data root and repository.");
        string migrationPath = Path.Combine(Path.GetDirectoryName(data)
            ?? throw new InvalidOperationException("Invalid data root."), "migration-ledger.json");
        using var approval = ReadSmallObject(approvalPath);
        var a = approval.RootElement;
        if (Field(a, "schema") != "tsr-worker-admission-v1" || Field(a, "verdict") != "verified" ||
            Field(a, "provider") != provider)
            throw new InvalidDataException("The Worker requires an explicit verified admission for its configured database provider.");
        if (!PathEquals(Absolute(Field(a, "dataRoot"), "admission dataRoot"), data) ||
            !PathEquals(Absolute(Field(a, "repositoryRoot"), "admission repositoryRoot"), repository) ||
            Field(a, "sandboxHelper") != Helper || Field(a, "sandboxRunsRoot") != RunsRoot)
            throw new InvalidDataException("Admission target or sandbox does not match runtime configuration.");
        string expected = Field(a, "snapshotSha256");
        if (!IsDigest(expected)) throw new InvalidDataException("Missing canonical snapshot digest.");
        RequireUnredirected(data, directory: true);
        RequireUnredirected(repository, directory: true);
        if (!usePostgres)
        {
            using var migration = ReadSmallObject(migrationPath);
            var m = migration.RootElement;
            string verified = Field(m, "snapshotSha256");
            if (Field(m, "schema") != "tsr-migration-v1" || Field(m, "verdict") != "verified" ||
                Field(m, "provider") != provider || !IsDigest(verified) ||
                !CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expected), Convert.FromHexString(verified)))
                throw new InvalidDataException("SQLite needs a verified ledger for this migration snapshot.");
            RequireUnredirected(paths.Database, directory: false); // never initialize a target
        }
        RequireUnredirected(paths.File("submissions"), directory: true);
        RequireUnredirected(paths.File("matches"), directory: true);
        VerifyFixture(repository, "fixtures/protocol/relay-full-config.json",
            "9be41709c81d75dca5727e15e110faa624dd827aa8a5ff678edb7aca5deb2821");
        VerifyFixture(repository, "fixtures/world/map-v1.json",
            "b7c5a97e3d61cfbac89719b554b005b95b3363ed46da41108468ebcf16459784");
        return new WorkerAdmission(data, expected, usePostgres);
    }

    internal void RequireLinuxIsolation()
    {
        RequireUnredirected(Helper, directory: false);
        RequireUnredirected(RunsRoot, directory: true);
        RequireUnredirected(HostLock, directory: false);
        if (!File.Exists("/usr/bin/sudo"))
            throw new InvalidOperationException("The approved Linux sandbox supervisor is not installed.");
    }

    internal static FileStream AcquireHostOwnership() =>
        new(HostLock, FileMode.Open, FileAccess.ReadWrite, FileShare.None);

    internal FileStream AcquireDataOwnership()
    {
        string path = Path.Combine(DataRoot, "worker.lock");
        try { RequireUnredirected(path, directory: false); }
        catch (FileNotFoundException) { }
        return new(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
    }

    private static bool IsDigest(string value) => value.Length == 64 &&
        value.All(c => c is >= '0' and <= '9' or >= 'a' and <= 'f');

    private static string ConfiguredPath(string variable, string effective)
    {
        var path = NeedEnvironmentPath(variable);
        if (!PathEquals(path, Path.TrimEndingDirectorySeparator(effective)))
            throw new InvalidOperationException($"{variable} does not match the effective path.");
        return path;
    }

    private static string NeedEnvironmentPath(string variable) =>
        Absolute(Environment.GetEnvironmentVariable(variable) ?? "", variable);

    private static string Absolute(string value, string label)
    {
        if (!Path.IsPathFullyQualified(value) || value.StartsWith(@"\\", StringComparison.Ordinal))
            throw new InvalidOperationException($"{label} must be an explicit local absolute path.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(value));
    }

    private static bool PathEquals(string first, string second) => string.Equals(first, second, PathComparison);

    private static bool Contains(string directory, string target) => PathEquals(directory, target) ||
        target.StartsWith(Path.EndsInDirectorySeparator(directory) ? directory : directory + Path.DirectorySeparatorChar, PathComparison);

    private static void RequireUnredirected(string path, bool directory)
    {
        var current = Path.GetFullPath(path);
        for (var component = current; component is not null; component = Path.GetDirectoryName(component))
        {
            var flags = File.GetAttributes(component);
            if ((flags & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("A Worker preflight path redirects to a different location.");
            bool isDirectory = (flags & FileAttributes.Directory) != 0;
            if (isDirectory != (component != current || directory))
                throw new InvalidDataException("An expected Worker directory or file has the wrong type.");
        }
    }

    private static JsonDocument ReadSmallObject(string path)
    {
        RequireUnredirected(path, directory: false);
        if (OperatingSystem.IsLinux() && (File.GetUnixFileMode(path) & (UnixFileMode.GroupWrite |
            UnixFileMode.OtherRead | UnixFileMode.OtherWrite | UnixFileMode.OtherExecute)) != 0)
            throw new InvalidDataException("A Worker gate document has unsafe permissions.");
        using var source = File.OpenRead(path);
        if (source.Length is < 2 or > 16384)
            throw new InvalidDataException("A Worker gate document is missing or exceeds its size bound.");
        var document = JsonDocument.Parse(source);
        var root = document.RootElement;
        if (root.ValueKind != JsonValueKind.Object ||
            root.EnumerateObject().Select(p => p.Name).Distinct(StringComparer.Ordinal).Count() != root.EnumerateObject().Count())
        {
            document.Dispose();
            throw new InvalidDataException("A Worker gate document is malformed or contains duplicate keys.");
        }
        return document;
    }

    private static string Field(JsonElement json, string name) =>
        json.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String
            ? value.GetString()! : throw new InvalidDataException($"Missing Worker verification field: {name}.");

    private static void VerifyFixture(string repository, string relative, string expected)
    {
        string path = Path.Combine(repository, relative);
        RequireUnredirected(path, directory: false);
        using var stream = File.OpenRead(path);
        if (stream.Length is < 2 or > 1024 * 1024 ||
            !CryptographicOperations.FixedTimeEquals(SHA256.HashData(stream), Convert.FromHexString(expected)))
            throw new InvalidDataException("A fixed evaluation input is missing or has a mismatching digest.");
    }
}
