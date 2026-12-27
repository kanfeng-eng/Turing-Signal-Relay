using Microsoft.AspNetCore.HttpOverrides;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.StaticFiles;
using TuringSignalRelay.Evaluation;
using TuringSignalRelay.Platform;

var builder = WebApplication.CreateBuilder(args);
var paths = new ContestPaths(); paths.Initialize();
string keys = paths.File("keys"); Directory.CreateDirectory(keys);
if (OperatingSystem.IsLinux()) File.SetUnixFileMode(keys, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
builder.Services.AddSingleton(paths);
builder.Services.AddDbContext<ContestDb>(options => ContestProvider.Configure(options, paths));
builder.Services.AddIdentity<ContestUser, IdentityRole>(options => {
    options.Password.RequiredLength = 12;
    options.Lockout.MaxFailedAccessAttempts = 5;
    options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
}).AddEntityFrameworkStores<ContestDb>().AddDefaultTokenProviders();
builder.Services.ConfigureApplicationCookie(options => {
    options.Cookie.Name = "tsr.session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.ExpireTimeSpan = TimeSpan.FromHours(6);
    options.SlidingExpiration = true;
    options.LoginPath = "/Login";
    options.Events.OnRedirectToLogin = context => {
        if (context.Request.Path.StartsWithSegments("/api")) context.Response.StatusCode = 401;
        else context.Response.Redirect("/Login");
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context => { context.Response.StatusCode = 403; return Task.CompletedTask; };
});
builder.Services.AddDataProtection().SetApplicationName("TuringSignalRelay.Contest").PersistKeysToFileSystem(new DirectoryInfo(keys));
builder.Services.AddAntiforgery(options => options.HeaderName = "X-CSRF-TOKEN");
// ASP.NET Core defaults trust only loopback proxies. Nginx must replace the forwarded headers.
builder.Services.Configure<ForwardedHeadersOptions>(options => {
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.ForwardLimit = 1;
});
builder.Services.AddRateLimiter(options => {
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.OnRejected = async (rejection, cancellation) => {
        if (rejection.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retry))
            rejection.HttpContext.Response.Headers.RetryAfter = ((int)Math.Ceiling(retry.TotalSeconds)).ToString(System.Globalization.CultureInfo.InvariantCulture);
        if (rejection.HttpContext.Request.Path.StartsWithSegments("/api"))
        {
            rejection.HttpContext.Response.ContentType = "application/json; charset=utf-8";
            await rejection.HttpContext.Response.WriteAsync("{\"error\":\"请求过于频繁，请稍后再试。\"}", cancellation);
            return;
        }
        rejection.HttpContext.Response.ContentType = "text/plain; charset=utf-8";
        await rejection.HttpContext.Response.WriteAsync("注册尝试过多，请稍后再试。", cancellation);
    };
    options.AddPolicy("player-registration", context => !HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetNoLimiter("registration-form")
        : RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 6, Window = TimeSpan.FromMinutes(10), QueueLimit = 0, AutoReplenishment = true
        }));
    options.AddPolicy("survey-submit", context => !HttpMethods.IsPost(context.Request.Method)
        ? RateLimitPartition.GetNoLimiter("survey-read")
        : RateLimitPartition.GetFixedWindowLimiter(context.Connection.RemoteIpAddress?.ToString() ?? "unknown", _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20, Window = TimeSpan.FromMinutes(5), QueueLimit = 0, AutoReplenishment = true
        }));
});
builder.Services.AddRazorPages(options => { options.Conventions.AuthorizeFolder("/"); options.Conventions.AllowAnonymousToPage("/Login"); options.Conventions.AllowAnonymousToPage("/Register"); })
    .AddMvcOptions(options => options.SuppressImplicitRequiredAttributeForNonNullableReferenceTypes = true);
builder.Services.AddScoped<ContestOperations>();
builder.Services.AddScoped<PlatformUpgradeOperations>();
builder.Services.AddScoped<OfficialAiOperations>();
builder.Services.AddSingleton<OfficialTrialArenaService>();
builder.Services.AddSingleton<FinalEntryService>();
builder.Services.AddSingleton<FinalsPortalService>();
builder.Services.AddHostedService<FinalsSmokeDispatcher>();
builder.Services.AddSingleton<JudgeMessageService>();
builder.Services.AddSingleton<PlaygroundService>();
builder.Services.AddSingleton<AiSurveyService>();
builder.Services.AddScoped<SubmissionReviewService>();
builder.Services.AddScoped<AccountAdmin>();
builder.Services.AddScoped<PlayerRegistration>(); builder.Services.AddScoped<VersionManagement>();
builder.Services.ConfigureHttpJsonOptions(options => options.SerializerOptions.IncludeFields = true);
builder.WebHost.ConfigureKestrel(options => options.Limits.MaxRequestBodySize = 576 * 1024);
var app = builder.Build();
using (var scope = app.Services.CreateScope())
{
    var db = scope.ServiceProvider.GetRequiredService<ContestDb>();
    if (ContestProvider.UsePostgres)
    {
        await db.Database.OpenConnectionAsync();
        try
        {
            await using var marker = db.Database.GetDbConnection().CreateCommand();
            marker.CommandText = "SELECT count(*) FROM public.\"R4Migration\" WHERE \"SchemaVersion\"='r4-pg-1'";
            if (Convert.ToInt64(await marker.ExecuteScalarAsync()) != 1)
                throw new InvalidOperationException("R4 PostgreSQL migration marker is missing or ambiguous.");
        }
        finally { await db.Database.CloseConnectionAsync(); }
    }
    else
    {
        await ContestDatabase.UpgradeAsync(db, paths);
        await db.Database.ExecuteSqlRawAsync("PRAGMA journal_mode=WAL;");
    }
    if (args.Length > 0 && args[0] == "import-official-ai")
    {
        if (!builder.Configuration.GetValue<bool>(OfficialAiOperations.Feature))
            throw new InvalidOperationException("Official AI is disabled. Enable it explicitly only in the intended environment.");
        var operations = scope.ServiceProvider.GetRequiredService<OfficialAiOperations>();
        Submission entry;
        if (args.Length == 2 && Path.GetExtension(args[1]).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            await using var input = File.OpenRead(args[1]);
            var parsed = await SubmissionPackage.ReadAsync(input, CancellationToken.None);
            using var source = new MemoryStream(parsed.Source, writable: false);
            entry = await operations.ImportAsync(parsed.Manifest.Name, parsed.Manifest.Version, parsed.Manifest.Description, source, CancellationToken.None);
        }
        else if (args.Length == 4 && Path.GetExtension(args[1]).Equals(".cpp", StringComparison.OrdinalIgnoreCase))
        {
            await using var source = File.OpenRead(args[1]);
            entry = await operations.ImportAsync(args[2], args[3], "", source, CancellationToken.None);
        }
        else throw new ArgumentException("import-official-ai <package.zip> OR import-official-ai <source.cpp> <name> <version>");
        Console.WriteLine("OFFICIAL_AI_QUEUED " + entry.Id);
        return;
    }
    if (args.Length == 1 && args[0] == "migrate")
    {
        Console.WriteLine("CONTEST_DATABASE_MIGRATED");
        return;
    }
    if (args.Length == 2 && args[0] == "create-judge")
    {
        string password = Console.ReadLine() ?? "";
        var result = await scope.ServiceProvider.GetRequiredService<AccountAdmin>().CreateJudgeAsync(args[1], password);
        if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(x => x.Description)));
        Console.WriteLine("JUDGE_ACCOUNT_CREATED " + args[1]);
        return;
    }
    if (args.Length == 2 && args[0] == "create-screen")
    {
        string password = Console.ReadLine() ?? "";
        var result = await scope.ServiceProvider.GetRequiredService<AccountAdmin>().CreateScreenAsync(args[1], password);
        if (!result.Succeeded) throw new InvalidOperationException(string.Join(" ", result.Errors.Select(x => x.Description)));
        Console.WriteLine("SCREEN_ACCOUNT_CREATED " + args[1]);
        return;
    }
    if (args.Length == 2 && args[0] == "backup")
    {
        if (ContestProvider.UsePostgres) throw new InvalidOperationException("Use an approved PostgreSQL backup, not the SQLite backup command."); string destination = Path.GetFullPath(args[1]);
        if (File.Exists(destination)) throw new IOException("Use a new backup file.");
        await db.Database.OpenConnectionAsync();
        using var backup = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = destination }.ToString());
        backup.Open();
        ((Microsoft.Data.Sqlite.SqliteConnection)db.Database.GetDbConnection()).BackupDatabase(backup);
        Console.WriteLine("DATABASE_BACKUP_COMPLETED");
        return;
    }
}
app.UseForwardedHeaders();
app.Use(async (context, next) => {
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    context.Response.Headers["Referrer-Policy"] = "same-origin";
    bool observer = context.Request.Path.StartsWithSegments("/observer");
    bool desk = context.Request.Path.StartsWithSegments("/desk");
    bool audience = context.Request.Path.StartsWithSegments("/live-client") || context.Request.Path.StartsWithSegments("/key");
    context.Response.Headers["Content-Security-Policy"] = desk
        ? "default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self' blob:; img-src 'self' data: blob:; media-src 'self' blob:; connect-src 'self'; frame-src 'self'; frame-ancestors 'self'; object-src 'none'; base-uri 'self'; form-action 'self'"
        : observer
            ? "default-src 'self'; style-src 'self'; script-src 'self' 'wasm-unsafe-eval'; worker-src 'self' blob:; img-src 'self' data: blob:; connect-src 'self'; frame-ancestors 'self'; base-uri 'self'; form-action 'self'"
            : audience
                ? "default-src 'self'; style-src 'self' 'unsafe-inline'; script-src 'self'; frame-ancestors 'none'; object-src 'none'; base-uri 'none'"
                : "default-src 'self'; style-src 'self'; script-src 'self'; frame-src 'self'; frame-ancestors 'none'; base-uri 'self'; form-action 'self'";
    context.Response.Headers.CacheControl = "no-store";
    await next();
});
var staticTypes = new FileExtensionContentTypeProvider();
staticTypes.Mappings[".wasm"] = "application/wasm";
staticTypes.Mappings[".data"] = "application/octet-stream";
staticTypes.Mappings[".gz"] = "application/octet-stream";
staticTypes.Mappings[".md"] = "text/markdown; charset=utf-8";
staticTypes.Mappings[".zip"] = "application/zip";
app.UseStaticFiles(new StaticFileOptions {
    ContentTypeProvider = staticTypes,
    OnPrepareResponse = context => {
        string name = context.File.Name;
        if (context.Context.Request.Path.StartsWithSegments("/observer") && name.EndsWith(".gz", StringComparison.Ordinal))
        {
            context.Context.Response.Headers.ContentEncoding = "gzip";
            context.Context.Response.ContentType = name.EndsWith(".wasm.gz", StringComparison.Ordinal) ? "application/wasm"
                : name.EndsWith(".js.gz", StringComparison.Ordinal) ? "application/javascript" : "application/octet-stream";
            if (System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-f0-9]{32,64}\\.", System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                context.Context.Response.Headers.CacheControl = "public,max-age=86400,immutable";
        }
    }
});
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapRazorPages();
ContestApi.Map(app); SessionApi.Map(app); WorkflowApi.Map(app); R4FeatureApi.Map(app);
JudgeTeamApi.Map(app);
FinalEntryApi.Map(app);
FinalsPortalApi.Map(app);
BroadcastRelay.Map(app);
JudgeMessageApi.Map(app);
SubmissionPackageApi.Map(app);
PlatformUpgradeApi.Map(app);
PreliminaryApi.Map(app);
PlaygroundApi.Map(app);
AiSurveyApi.Map(app);
app.Run();
