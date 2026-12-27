#nullable enable
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using TuringSignalRelay.Evaluation;

namespace TuringSignalRelay.Platform;

public static class BroadcastRelay
{
    private static readonly HttpClient ProgramClient = new(new HttpClientHandler
    {
        UseCookies = false,
        UseProxy = false,
        AllowAutoRedirect = false
    })
    {
        Timeout = TimeSpan.FromSeconds(3)
    };

    private static readonly HttpClient ProxyClient = new(new HttpClientHandler
    {
        UseCookies = false,
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None
    })
    {
        Timeout = TimeSpan.FromSeconds(45)
    };

    private static readonly HttpClient MediaClient = new(new HttpClientHandler
    {
        UseCookies = false,
        UseProxy = false,
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.None
    })
    {
        Timeout = TimeSpan.FromMinutes(10)
    };

    private static readonly Regex KeyPattern = new(@"^[A-Z0-9-]+-[1-9][0-9]*-[12]$", RegexOptions.Compiled);
    private static readonly HashSet<string> AllowedArtifactNames = new(StringComparer.Ordinal) { "result", "replay-1", "replay-2" };

    private static bool TryGetLoopbackPort(string envName, HttpContext ctx, out int port)
    {
        port = 0;
        return int.TryParse(Environment.GetEnvironmentVariable(envName), out port)
            && port >= 1024 && port <= 65535 && port != ctx.Connection.LocalPort;
    }

    private static string DeskModeFile(ContestPaths paths) => paths.File("finals-portal", "desk-mode.json");

    public static string GetActiveDeskMode(ContestPaths paths)
    {
        try
        {
            string f = DeskModeFile(paths);
            if (!File.Exists(f)) return "live";
            using var doc = JsonDocument.Parse(File.ReadAllText(f));
            string? m = doc.RootElement.TryGetProperty("mode", out var el) ? el.GetString() : null;
            if (string.Equals(m, "rehearsal", StringComparison.OrdinalIgnoreCase)
                && !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TSR_REHEARSAL_PORT")))
                return "rehearsal";
        }
        catch { }
        return "live";
    }

    public static string SetActiveDeskMode(ContestPaths paths, string mode)
    {
        string normalized = string.Equals(mode, "rehearsal", StringComparison.OrdinalIgnoreCase) ? "rehearsal" : "live";
        if (normalized == "rehearsal" && string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TSR_REHEARSAL_PORT")))
            throw new InvalidOperationException("彩排实例未配置。");
        string f = DeskModeFile(paths);
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        ContestJson.Write(f, new { mode = normalized, updatedUtc = DateTime.UtcNow.ToString("O") });
        return normalized;
    }

    private static bool TryGetActiveDeskPort(HttpContext ctx, ContestPaths paths, out int port, out string activeMode)
    {
        activeMode = GetActiveDeskMode(paths);
        string envName = activeMode == "rehearsal" ? "TSR_REHEARSAL_PORT" : "TSR_BROADCAST_PORT";
        return TryGetLoopbackPort(envName, ctx, out port);
    }

    private static bool TryGetActiveAudiencePort(HttpContext ctx, ContestPaths paths, out int port, out string activeMode)
    {
        activeMode = GetActiveDeskMode(paths);
        string envName = activeMode == "rehearsal" ? "TSR_REHEARSAL_AUDIENCE_PORT" : "TSR_AUDIENCE_PORT";
        return TryGetLoopbackPort(envName, ctx, out port);
    }

    private static string? GetConfiguredSecret(string envName)
    {
        string? val = Environment.GetEnvironmentVariable(envName);
        return !string.IsNullOrWhiteSpace(val) && val.Trim().Length >= 24 ? val.Trim() : null;
    }

    private static bool SecretEquals(string? provided, string? expected)
    {
        if (string.IsNullOrEmpty(provided) || string.IsNullOrEmpty(expected)) return false;
        byte[] a = Encoding.UTF8.GetBytes(provided);
        byte[] b = Encoding.UTF8.GetBytes(expected);
        return a.Length == b.Length && CryptographicOperations.FixedTimeEquals(a, b);
    }

    private static string? ReplayStore(HttpContext ctx)
    {
        ctx.Response.Headers.CacheControl = "private, no-store";
        string? path = Environment.GetEnvironmentVariable("TSR_REPLAY_PUBLISH_ROOT");
        return !string.IsNullOrWhiteSpace(path)
            && Path.IsPathFullyQualified(path)
            && File.Exists(Path.Combine(path, ".single-game-releases"))
            ? path : null;
    }

    private static bool IsSameOriginPost(HttpContext ctx)
    {
        string? origin = ctx.Request.Headers.Origin.FirstOrDefault();
        if (string.IsNullOrEmpty(origin)) return true;
        string expected = $"{ctx.Request.Scheme}://{ctx.Request.Host}";
        return string.Equals(origin.TrimEnd('/'), expected.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsScreenAllowedGet(string subPath)
    {
        if (subPath is "screen" or "state" or "camera-status" or "audience-code.png" or "favicon.ico")
            return true;
        return subPath.StartsWith("ui/", StringComparison.Ordinal)
            || subPath.StartsWith("stage/", StringComparison.Ordinal)
            || subPath.StartsWith("cinema/", StringComparison.Ordinal)
            || subPath.StartsWith("observer/", StringComparison.Ordinal)
            || subPath.StartsWith("assets/", StringComparison.Ordinal)
            || subPath.StartsWith("media/", StringComparison.Ordinal)
            || subPath.StartsWith("data/", StringComparison.Ordinal)
            || subPath.StartsWith("api/matches/", StringComparison.Ordinal);
    }

    public static void Map(WebApplication app)
    {
        // 1. Authenticated single-game released replays (shown on /finals & /broadcast after judge click).
        app.MapGet("/api/broadcast/replays", (HttpContext ctx) =>
        {
            string? folder = ReplayStore(ctx);
            if (folder == null) return Results.Json(Array.Empty<object>());
            var rows = new List<object>();
            foreach (string dir in Directory.EnumerateDirectories(folder).OrderByDescending(Directory.GetCreationTimeUtc))
            {
                string id = Path.GetFileName(dir);
                string replayPath = Path.Combine(dir, "replay.json");
                string entryPath = Path.Combine(dir, "entry.json");
                if (!KeyPattern.IsMatch(id) || !File.Exists(replayPath) || !File.Exists(entryPath)) continue;
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllBytes(entryPath));
                    var el = doc.RootElement;
                    rows.Add(new { key = id, red = el.GetProperty("red").GetString(), blue = el.GetProperty("blue").GetString() });
                }
                catch (Exception ex) when (ex is IOException or JsonException or KeyNotFoundException)
                {
                    // Skip malformed entry cleanly without breaking other published games.
                }
            }
            return Results.Json(rows);
        }).RequireAuthorization();

        app.MapGet("/api/broadcast/replays/{key}", (HttpContext ctx, string key) =>
        {
            string? folder = ReplayStore(ctx);
            if (folder == null || !KeyPattern.IsMatch(key)) return Results.NotFound();
            string path = Path.Combine(folder, key, "replay.json");
            if (!File.Exists(path)) return Results.NotFound();
            return Results.File(path, "application/json", key + ".replay.json");
        }).RequireAuthorization();

        // 2. Public read-only finals programme page & revealed-only feed.
        app.MapGet("/broadcast", (IWebHostEnvironment env) =>
        {
            string page = Path.Combine(env.WebRootPath, "relay", "programme.html");
            return File.Exists(page)
                ? Results.File(page, "text/html; charset=utf-8")
                : Results.NotFound();
        }).AllowAnonymous();

        app.MapGet("/api/broadcast/workspace", (HttpContext ctx, IAntiforgery anti) =>
            Results.Json(new { token = anti.GetAndStoreTokens(ctx).RequestToken })).RequireAuthorization();

        app.MapGet("/api/broadcast/program", async (HttpContext ctx, ContestPaths paths) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            if (!TryGetActiveDeskPort(ctx, paths, out int port, out string activeMode))
                return Results.StatusCode(503);
            try
            {
                using var result = await ProgramClient.GetAsync($"http://127.0.0.1:{port}/api/broadcast/program", ctx.RequestAborted);
                if (result.StatusCode != HttpStatusCode.OK) return Results.StatusCode(503);
                using var doc = JsonDocument.Parse(await result.Content.ReadAsStringAsync(ctx.RequestAborted));
                var p = doc.RootElement;
                string? mode = p.GetProperty("mode").GetString();
                if (mode is not ("staging" or "live") && activeMode != "rehearsal" && Environment.GetEnvironmentVariable("TSR_BROADCAST_ALLOW_DEMO") != "1")
                    return Results.StatusCode(503);
                string[] allowed = ["mode", "title", "published", "match", "lesson", "award", "champion", "breakEnd"];
                var dict = allowed.ToDictionary(k => k, k => p.GetProperty(k).Clone());
                return Results.Json(dict);
            }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return Results.StatusCode(503);
            }
        }).AllowAnonymous();

        // Judge-only live/rehearsal mode control (instant hot-switch, zero restart).
        app.MapGet("/api/judge/finals/desk-mode", (ContestPaths paths) =>
        {
            bool rehAvail = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TSR_REHEARSAL_PORT"));
            return Results.Json(new { mode = GetActiveDeskMode(paths), rehearsalAvailable = rehAvail });
        }).RequireAuthorization(p => p.RequireRole("Judge"));

        app.MapPost("/api/judge/finals/desk-mode", async (HttpContext ctx, IAntiforgery csrf, ContestPaths paths) =>
        {
            if (!await csrf.IsRequestValidAsync(ctx)) return Results.BadRequest(new { error = "无效的防伪令牌，请刷新后重试。" });
            try
            {
                using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
                string reqMode = doc.RootElement.TryGetProperty("mode", out var el) ? (el.GetString() ?? "live") : "live";
                string next = SetActiveDeskMode(paths, reqMode);
                bool rehAvail = !string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("TSR_REHEARSAL_PORT"));
                return Results.Json(new { mode = next, rehearsalAvailable = rehAvail });
            }
            catch (Exception ex) when (ex is InvalidOperationException or JsonException)
            {
                return Results.BadRequest(new { error = ex.Message });
            }
        }).RequireAuthorization(p => p.RequireRole("Judge"));

        // 3. Dedicated streaming upload route for Judge external media (MP4/PPT PNGs/PDF, up to 200 MiB).
        app.MapPost("/desk/media/upload", async (HttpContext ctx, ContestPaths paths) =>
        {
            if (ctx.User.Identity?.IsAuthenticated != true || !ctx.User.IsInRole("Judge"))
            {
                ctx.Response.StatusCode = ctx.User.Identity?.IsAuthenticated == true
                    ? StatusCodes.Status403Forbidden
                    : StatusCodes.Status401Unauthorized;
                return;
            }
            if (!IsSameOriginPost(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            if (!TryGetActiveDeskPort(ctx, paths, out int port, out string activeMode))
            {
                ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
            string? proxySecret = GetConfiguredSecret("TSR_DESK_PROXY_SECRET");
            if (proxySecret == null)
            {
                ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
                return;
            }
            var sizeFeature = ctx.Features.Get<IHttpMaxRequestBodySizeFeature>();
            if (sizeFeature != null && !sizeFeature.IsReadOnly)
                sizeFeature.MaxRequestBodySize = 205L * 1024 * 1024;

            using var req = new HttpRequestMessage(HttpMethod.Post, $"http://127.0.0.1:{port}/media/upload");
            req.Headers.Host = $"127.0.0.1:{port}";
            req.Headers.TryAddWithoutValidation("Origin", $"http://127.0.0.1:{port}");
            req.Headers.TryAddWithoutValidation("X-Desk", "1");
            req.Headers.TryAddWithoutValidation("X-Tsr-Proxy-Secret", proxySecret);
            req.Headers.TryAddWithoutValidation("X-Tsr-Verified-Role", "judge");
            req.Headers.TryAddWithoutValidation("X-Tsr-Verified-User", ctx.User.Identity?.Name ?? "");
            req.Headers.TryAddWithoutValidation("X-Tsr-Desk-Base", "/desk");
            req.Headers.TryAddWithoutValidation("X-Tsr-Desk-Mode", activeMode);
            req.Content = new StreamContent(ctx.Request.Body);
            if (!string.IsNullOrEmpty(ctx.Request.ContentType))
                req.Content.Headers.TryAddWithoutValidation("Content-Type", ctx.Request.ContentType);
            if (ctx.Request.ContentLength.HasValue)
                req.Content.Headers.ContentLength = ctx.Request.ContentLength.Value;

            await ForwardResponseAsync(ctx, req, forwardCookies: false, client: MediaClient);
        });

        // 3b. Formal Website-Authenticated Reverse Proxy for /desk (Judge = full control, BroadcastScreen = strict read-only screen).
        app.Map("/desk/{**subPath}", async (HttpContext ctx, ContestPaths paths, string? subPath) =>
        {
            await ProxyDeskAsync(ctx, paths, subPath ?? "");
        });

        // 4. Audience Mobile & 8-Station Player Dial Reverse Proxy (isolated Waitress gateway, zero staff routes).
        app.Map("/live-client/{**subPath}", async (HttpContext ctx, ContestPaths paths, string? subPath) =>
        {
            string target = string.IsNullOrEmpty(subPath) ? "/live-client" : "/" + subPath.TrimStart('/');
            await ProxyAudienceAsync(ctx, paths, target);
        }).AllowAnonymous();

        app.Map("/live-api/{**subPath}", async (HttpContext ctx, ContestPaths paths, string? subPath) =>
        {
            string target = "/" + (subPath ?? "").TrimStart('/');
            await ProxyAudienceAsync(ctx, paths, target);
        }).AllowAnonymous();

        app.Map("/key/{**subPath}", async (HttpContext ctx, ContestPaths paths, string? subPath) =>
        {
            string target = string.IsNullOrEmpty(subPath) ? "/key" : "/key/" + subPath.TrimStart('/');
            await ProxyAudienceAsync(ctx, paths, target);
        }).AllowAnonymous();

        // 5. Loopback-only Internal Production Bridge API (blocked by Nginx, gated by Loopback + constant-time shared secret).
        MapInternalBridge(app);
    }

    private static async Task ProxyDeskAsync(HttpContext ctx, ContestPaths paths, string subPath)
    {
        bool isJudge = ctx.User.Identity?.IsAuthenticated == true && ctx.User.IsInRole("Judge");
        bool isScreen = ctx.User.Identity?.IsAuthenticated == true && ctx.User.IsInRole("BroadcastScreen");
        if (ctx.User.Identity?.IsAuthenticated != true)
        {
            bool wantsHtml = HttpMethods.IsGet(ctx.Request.Method)
                && (ctx.Request.Headers.Accept.FirstOrDefault()?.Contains("text/html", StringComparison.OrdinalIgnoreCase) == true
                    || subPath is "" or "screen");
            if (wantsHtml)
            {
                string ret = Uri.EscapeDataString("/desk/" + subPath + ctx.Request.QueryString.Value);
                ctx.Response.Redirect("/login?returnUrl=" + ret);
            }
            else
            {
                ctx.Response.StatusCode = StatusCodes.Status401Unauthorized;
            }
            return;
        }
        if (!isJudge && !isScreen)
        {
            ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
            return;
        }

        // Redirect bare /desk (no trailing slash) so relative paths resolve under /desk/.
        if (ctx.Request.Path.Value == "/desk" && HttpMethods.IsGet(ctx.Request.Method))
        {
            ctx.Response.Redirect(isJudge ? "/desk/" : "/desk/screen");
            return;
        }
        if (!isJudge && subPath == "" && HttpMethods.IsGet(ctx.Request.Method))
        {
            ctx.Response.Redirect("/desk/screen");
            return;
        }

        if (!TryGetActiveDeskPort(ctx, paths, out int port, out string activeMode))
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.WriteAsync("总决赛导播服务尚未启动。", ctx.RequestAborted);
            return;
        }
        string? proxySecret = GetConfiguredSecret("TSR_DESK_PROXY_SECRET");
        if (proxySecret == null)
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }

        string method = ctx.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsPost(method))
        {
            ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }

        byte[]? bodyBytes = null;
        if (HttpMethods.IsPost(method))
        {
            if (!IsSameOriginPost(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            if (ms.Length > 65536)
            {
                ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }
            bodyBytes = ms.ToArray();
        }

        // Strict defense-in-depth for BroadcastScreen role: read-only + playback frame/presence heartbeat ONLY.
        if (!isJudge)
        {
            if (HttpMethods.IsGet(method) || HttpMethods.IsHead(method))
            {
                if (!IsScreenAllowedGet(subPath))
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
            else if (HttpMethods.IsPost(method))
            {
                bool allowedPost = subPath == "output-presence";
                if (!allowedPost && subPath == "event" && bodyBytes != null)
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(bodyBytes);
                        if (doc.RootElement.TryGetProperty("op", out var opEl) && opEl.GetString() == "monitor")
                            allowedPost = true;
                    }
                    catch (JsonException) { }
                }
                if (!allowedPost)
                {
                    ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
            }
        }

        string upstreamUrl = $"http://127.0.0.1:{port}/{subPath}{ctx.Request.QueryString.Value}";
        using var req = new HttpRequestMessage(new HttpMethod(method), upstreamUrl);
        req.Headers.Host = $"127.0.0.1:{port}";
        if (HttpMethods.IsPost(method))
        {
            req.Headers.TryAddWithoutValidation("Origin", $"http://127.0.0.1:{port}");
            if (ctx.Request.Headers.TryGetValue("X-Desk", out var xdesk))
                req.Headers.TryAddWithoutValidation("X-Desk", xdesk.ToArray());
            req.Content = new ByteArrayContent(bodyBytes ?? Array.Empty<byte>());
            if (!string.IsNullOrEmpty(ctx.Request.ContentType))
                req.Content.Headers.TryAddWithoutValidation("Content-Type", ctx.Request.ContentType);
        }
        if (ctx.Request.Headers.TryGetValue("If-None-Match", out var inm))
            req.Headers.TryAddWithoutValidation("If-None-Match", inm.ToArray());
        if (ctx.Request.Headers.TryGetValue("Accept", out var acc))
            req.Headers.TryAddWithoutValidation("Accept", acc.ToArray());
        if (ctx.Request.Headers.TryGetValue("Range", out var rng))
            req.Headers.TryAddWithoutValidation("Range", rng.ToArray());
        if (ctx.Request.Headers.TryGetValue("If-Range", out var irng))
            req.Headers.TryAddWithoutValidation("If-Range", irng.ToArray());

        // Inject server-verified identity headers (never trusted from browser!).
        req.Headers.TryAddWithoutValidation("X-Tsr-Proxy-Secret", proxySecret);
        req.Headers.TryAddWithoutValidation("X-Tsr-Verified-Role", isJudge ? "judge" : "screen");
        req.Headers.TryAddWithoutValidation("X-Tsr-Verified-User", ctx.User.Identity?.Name ?? "");
        req.Headers.TryAddWithoutValidation("X-Tsr-Desk-Base", "/desk");
        req.Headers.TryAddWithoutValidation("X-Tsr-Desk-Mode", activeMode);

        bool longStream = subPath.StartsWith("media/file/", StringComparison.Ordinal) || subPath.EndsWith(".m4a", StringComparison.OrdinalIgnoreCase);
        await ForwardResponseAsync(ctx, req, forwardCookies: false, client: longStream ? MediaClient : ProxyClient);
    }

    private static async Task ProxyAudienceAsync(HttpContext ctx, ContestPaths paths, string targetPath)
    {
        if (!TryGetActiveAudiencePort(ctx, paths, out int port, out _))
        {
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            ctx.Response.ContentType = "text/plain; charset=utf-8";
            await ctx.Response.WriteAsync("现场观众互动入口尚未开启。", ctx.RequestAborted);
            return;
        }
        string method = ctx.Request.Method;
        if (!HttpMethods.IsGet(method) && !HttpMethods.IsHead(method) && !HttpMethods.IsPost(method))
        {
            ctx.Response.StatusCode = StatusCodes.Status405MethodNotAllowed;
            return;
        }
        byte[]? bodyBytes = null;
        if (HttpMethods.IsPost(method))
        {
            if (!IsSameOriginPost(ctx))
            {
                ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
                return;
            }
            using var ms = new MemoryStream();
            await ctx.Request.Body.CopyToAsync(ms, ctx.RequestAborted);
            if (ms.Length > 4096)
            {
                ctx.Response.StatusCode = StatusCodes.Status413PayloadTooLarge;
                return;
            }
            bodyBytes = ms.ToArray();
        }

        string upstreamUrl = $"http://127.0.0.1:{port}{targetPath}{ctx.Request.QueryString.Value}";
        using var req = new HttpRequestMessage(new HttpMethod(method), upstreamUrl);
        req.Headers.Host = $"127.0.0.1:{port}";
        if (HttpMethods.IsPost(method))
        {
            req.Headers.TryAddWithoutValidation("Origin", $"http://127.0.0.1:{port}");
            if (ctx.Request.Headers.TryGetValue("X-Desk", out var xdesk))
                req.Headers.TryAddWithoutValidation("X-Desk", xdesk.ToArray());
            req.Content = new ByteArrayContent(bodyBytes ?? Array.Empty<byte>());
            if (!string.IsNullOrEmpty(ctx.Request.ContentType))
                req.Content.Headers.TryAddWithoutValidation("Content-Type", ctx.Request.ContentType);
        }
        // Only forward audience seat_* cookie — NEVER leak R4 tsr.session cookie to audience gateway!
        var seatCookies = ctx.Request.Cookies
            .Where(kv => kv.Key.StartsWith("seat_", StringComparison.Ordinal))
            .Select(kv => $"{kv.Key}={kv.Value}")
            .ToArray();
        if (seatCookies.Length > 0)
            req.Headers.TryAddWithoutValidation("Cookie", string.Join("; ", seatCookies));
        if (ctx.Connection.RemoteIpAddress != null)
            req.Headers.TryAddWithoutValidation("X-Forwarded-For", ctx.Connection.RemoteIpAddress.ToString());

        await ForwardResponseAsync(ctx, req, forwardCookies: true);
    }

    private static async Task ForwardResponseAsync(HttpContext ctx, HttpRequestMessage req, bool forwardCookies, HttpClient? client = null)
    {
        try
        {
            using var resp = await (client ?? ProxyClient).SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ctx.RequestAborted);
            ctx.Response.StatusCode = (int)resp.StatusCode;
            foreach (var h in resp.Headers)
            {
                if (h.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase)
                    || h.Key.Equals("Connection", StringComparison.OrdinalIgnoreCase)
                    || h.Key.Equals("Content-Security-Policy", StringComparison.OrdinalIgnoreCase)
                    || h.Key.Equals("X-Frame-Options", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (h.Key.Equals("Set-Cookie", StringComparison.OrdinalIgnoreCase) && !forwardCookies)
                    continue;
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            }
            foreach (var h in resp.Content.Headers)
            {
                if (h.Key.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                    continue;
                ctx.Response.Headers[h.Key] = h.Value.ToArray();
            }
            await resp.Content.CopyToAsync(ctx.Response.Body, ctx.RequestAborted);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException)
        {
            if (!ctx.Response.HasStarted)
                ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
        }
    }

    private sealed record EnqueueRequest(
        string SubA,
        string SubB,
        int Seed,
        string Token,
        string RoundKey,
        string Phase);

    private static void MapInternalBridge(WebApplication app)
    {
        bool AuthorizeBridge(HttpContext ctx)
        {
            if (ctx.Connection.RemoteIpAddress == null || !IPAddress.IsLoopback(ctx.Connection.RemoteIpAddress))
                return false;
            string? expected = GetConfiguredSecret("TSR_BRIDGE_SECRET");
            string? provided = ctx.Request.Headers["X-Tsr-Bridge-Secret"].FirstOrDefault();
            return SecretEquals(provided, expected);
        }

        app.MapGet("/api/internal/finals-bridge/roster", async (HttpContext ctx, ContestDb db, FinalsPortalService portal) =>
        {
            if (!AuthorizeBridge(ctx)) return Results.NotFound();
            var (_, roster) = await portal.BuildExportsAsync(db, ctx.RequestAborted);
            var node = JsonSerializer.SerializeToNode(roster)!.AsObject();
            var cfg = portal.GetSnapshot();
            node["smokeConfigured"] = (await portal.ResolveSmokeBaselineAsync(db, cfg, ctx.RequestAborted)) != null;
            if (cfg.HotfixEndUtc.HasValue)
                node["end"] = new DateTimeOffset(DateTime.SpecifyKind(cfg.HotfixEndUtc.Value, DateTimeKind.Utc)).ToUnixTimeSeconds();
            return Results.Text(node.ToJsonString(), "application/json; charset=utf-8");
        }).AllowAnonymous();

        app.MapGet("/api/internal/finals-bridge/progress", async (HttpContext ctx, ContestDb db, FinalsPortalService portal) =>
        {
            if (!AuthorizeBridge(ctx)) return Results.NotFound();
            var overview = await portal.GetJudgeOverviewAsync(db, ctx.RequestAborted);
            var judge = JsonSerializer.SerializeToElement(overview);
            var rows = new List<object>();
            foreach (var row in judge.GetProperty("teams").EnumerateArray())
            {
                if (!row.GetProperty("hotfixEligible").GetBoolean()) continue;
                var attempts = row.GetProperty("hotfixAttempts");
                int count = attempts.GetArrayLength();
                var last = count > 0 ? attempts[0] : default;
                rows.Add(new
                {
                    slot = row.GetProperty("seed").GetInt32(),
                    count,
                    revert = row.GetProperty("revertToBaseline").GetBoolean(),
                    compile = count == 0 ? "" : last.GetProperty("compileStatus").GetString(),
                    smoke = count == 0 ? "" : last.GetProperty("smokeStatus").GetString(),
                    verified = count > 0 && last.GetProperty("verified").GetBoolean()
                });
            }
            return Results.Json(new { phase = judge.GetProperty("hotfixPhase").GetString(), rows });
        }).AllowAnonymous();

        app.MapPost("/api/internal/finals-bridge/enqueue", async (HttpContext ctx, EnqueueRequest req, ContestDb db, ContestOperations ops, FinalsPortalService portal) =>
        {
            if (!AuthorizeBridge(ctx)) return Results.NotFound();
            var (_, roster) = await portal.BuildExportsAsync(db, ctx.RequestAborted);
            var list = JsonSerializer.SerializeToElement(roster);
            if (!list.GetProperty("initialEffectivelyFrozen").GetBoolean())
                return Results.BadRequest(new { error = "freeze first" });
            string? stage = list.GetProperty("hotfixPhase").GetString();
            bool late = req.Phase == "B";
            bool placement = req.RoundKey == "P7";
            if (placement
                ? (req.Phase != "A" || stage is not ("open" or "grace" or "sealed") || req.SubA == req.SubB)
                : stage != (late ? "sealed" : "idle"))
                return Results.BadRequest(new { error = "phase mismatch" });
            foreach (string sub in new[] { req.SubA, req.SubB })
            {
                bool valid = list.GetProperty("entries").EnumerateArray().Any(x =>
                    x.GetProperty("effectiveSubmissionId").GetString() == sub
                    && (!placement || (!x.GetProperty("hotfixEligible").GetBoolean() && x.GetProperty("baselineSubmissionId").GetString() == sub))
                    && (!late || x.GetProperty("hotfixEligible").GetBoolean()));
                if (!valid) return Results.BadRequest(new { error = "roster drift" });
            }
            var match = await ops.CreateMatchAsync(req.SubA, req.SubB, req.Seed, req.Token, "finals", ctx.RequestAborted, eventName: "FinalsLive", roundName: req.RoundKey);
            if (match.EventName != "FinalsLive" || match.RoundName != req.RoundKey)
                return Results.Conflict(new { error = "round mismatch" });
            return Results.Json(new { id = match.Id });
        }).AllowAnonymous();

        app.MapGet("/api/internal/finals-bridge/collect/{matchId}", async (HttpContext ctx, string matchId, string token, ContestDb db, ContestPaths paths) =>
        {
            if (!AuthorizeBridge(ctx)) return Results.NotFound();
            var match = await db.Matches.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(m => m.Id == matchId && m.Kind == "finals" && m.RequestKey == token, ctx.RequestAborted);
            if (match == null) return Results.NotFound(new { error = "match not found" });
            var receipt = new Dictionary<string, object>();
            if (match.Status == "completed")
            {
                var artifacts = await db.Artifacts.IgnoreQueryFilters().AsNoTracking()
                    .Where(a => a.MatchId == match.Id && AllowedArtifactNames.Contains(a.Name))
                    .ToListAsync(ctx.RequestAborted);
                if (artifacts.Count != 3)
                    return Results.Problem("Missing required finals artifacts.", statusCode: 500);
                foreach (string key in new[] { "result", "replay-1", "replay-2" })
                {
                    var item = artifacts.Single(a => a.Name == key);
                    string src = Path.GetFullPath(paths.File(item.RelativePath));
                    if (!src.StartsWith(paths.Data + Path.DirectorySeparatorChar, StringComparison.Ordinal))
                        return Results.Problem("Unsafe artifact path.", statusCode: 500);
                    await using var stream = File.OpenRead(src);
                    string actualHash = Convert.ToHexStringLower(await SHA256.HashDataAsync(stream, ctx.RequestAborted));
                    if (stream.Length != item.Bytes || !actualHash.Equals(item.Sha256, StringComparison.OrdinalIgnoreCase))
                        return Results.Problem("Artifact hash mismatch.", statusCode: 500);
                    receipt[key] = new { sha256 = item.Sha256, bytes = item.Bytes };
                }
            }
            return Results.Json(new { status = match.Status, receipt });
        }).AllowAnonymous();

        app.MapGet("/api/internal/finals-bridge/artifact/{matchId}/{name}", async (HttpContext ctx, string matchId, string name, string token, ContestDb db, ContestPaths paths) =>
        {
            if (!AuthorizeBridge(ctx)) return Results.NotFound();
            if (!AllowedArtifactNames.Contains(name)) return Results.NotFound();
            var match = await db.Matches.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(m => m.Id == matchId && m.Kind == "finals" && m.RequestKey == token && m.Status == "completed", ctx.RequestAborted);
            if (match == null) return Results.NotFound();
            var item = await db.Artifacts.IgnoreQueryFilters().AsNoTracking()
                .SingleOrDefaultAsync(a => a.MatchId == match.Id && a.Name == name, ctx.RequestAborted);
            if (item == null) return Results.NotFound();
            string src = Path.GetFullPath(paths.File(item.RelativePath));
            if (!src.StartsWith(paths.Data + Path.DirectorySeparatorChar, StringComparison.Ordinal) || !File.Exists(src))
                return Results.NotFound();
            return Results.File(src, "application/json; charset=utf-8");
        }).AllowAnonymous();
    }
}
