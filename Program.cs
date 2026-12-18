using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Caching.Memory;

var contentRoot = Directory.Exists(Path.Combine(AppContext.BaseDirectory, "wwwroot"))
    ? AppContext.BaseDirectory
    : Directory.GetCurrentDirectory();

var builder = WebApplication.CreateBuilder(new WebApplicationOptions
{
    Args = args,
    ContentRootPath = contentRoot
});

bool isDesktopMode = OperatingSystem.IsWindows() &&
    !args.Any(a => a.Equals("--server", StringComparison.OrdinalIgnoreCase) ||
                   a.Equals("--headless", StringComparison.OrdinalIgnoreCase) ||
                   a.StartsWith("--urls", StringComparison.OrdinalIgnoreCase)) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_URLS")) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("ASPNETCORE_HTTP_PORTS")) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("PORT")) &&
    string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("DOTNET_RUNNING_IN_CONTAINER"));

if (isDesktopMode)
{
    var chosenPort = DesktopAppLauncher.PickLocalPort(5050);
    builder.WebHost.UseUrls($"http://127.0.0.1:{chosenPort}");
}

builder.Services.AddMemoryCache();
builder.Services.AddHttpClient("ShikimoriClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Squadov-Anime/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    MaxConnectionsPerServer = 12
});

builder.Services.AddHttpClient("MediaClient", (sp, client) =>
{
    var config = sp.GetRequiredService<IConfiguration>();
    var timeoutSec = config.GetValue<int?>("MediaApi:RequestTimeoutSeconds") is > 1 and <= 30
        ? config.GetValue<int>("MediaApi:RequestTimeoutSeconds")
        : 4;
    client.Timeout = TimeSpan.FromSeconds(timeoutSec);
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
    client.DefaultRequestHeaders.Accept.Clear();
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    MaxConnectionsPerServer = 12
});

builder.Services.AddHttpClient("JikanClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Squadov-Anime/1.0");
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2)
});

builder.Services.AddHttpClient("AniListClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Squadov-Anime/1.0");
    client.DefaultRequestHeaders.Accept.Clear();
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2)
});

builder.Services.AddHttpClient("ProbeClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(4);
    client.DefaultRequestHeaders.UserAgent.ParseAdd("Squadov-Anime/1.0 (LatencyProbe)");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3),
    AllowAutoRedirect = false
});

builder.Services.AddHttpClient("PlayerProxyClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36");
    client.DefaultRequestHeaders.Accept.Clear();
    client.DefaultRequestHeaders.Accept.ParseAdd("application/json");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(3),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2)
});

builder.Services.AddHttpClient("HlsProxyClient", client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
    client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
}).ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler
{
    ConnectTimeout = TimeSpan.FromSeconds(4),
    PooledConnectionLifetime = TimeSpan.FromMinutes(2),
    AllowAutoRedirect = true
});

var app = builder.Build();
LocalListsStore.Configure(app.Configuration, app.Environment.ContentRootPath, isDesktopMode);

app.UseDefaultFiles();
app.UseStaticFiles();

app.MapGet("/api/health", () => Results.Ok(new
{
    status = "ok",
    service = "Squadov-Anime",
    source = "Shikimori",
    desktopMode = isDesktopMode,
    adblockProxyActive = DesktopAdBlockProxy.IsRunning,
    timestamp = DateTimeOffset.UtcNow
}));

app.MapGet("/api/adblock/status", () => Results.Ok(DesktopAdBlockProxy.GetStatus(isDesktopMode)));

app.MapGet("/api/adblock/check", (string? host) =>
{
    var clean = (host ?? "").Trim();
    return Results.Ok(new
    {
        host = clean,
        blocked = !string.IsNullOrEmpty(clean) && DesktopAdBlockProxy.IsBlockedAdHost(clean)
    });
});

app.MapGet("/api/lists", async (IMemoryCache cache, CancellationToken ct) =>
{
    var snapshot = await LocalListsStore.GetSnapshotAsync(cache, ct);
    return Results.Ok(snapshot);
});

app.MapPost("/api/lists/custom", async (HttpRequest req, IMemoryCache cache, CancellationToken ct) =>
{
    LocalListNamePayload? body;
    try
    {
        body = await req.ReadFromJsonAsync<LocalListNamePayload>(ct);
    }
    catch
    {
        return Results.BadRequest(new { ok = false, error = "Invalid JSON payload" });
    }

    var (ok, error, snapshot, created) = await LocalListsStore.CreateCustomListAsync(body?.Name, cache, ct);
    if (!ok) return Results.BadRequest(new { ok = false, error });
    return Results.Ok(new { ok = true, list = created, data = snapshot });
});

app.MapMethods("/api/lists/{listId}", new[] { "PATCH", "PUT" }, async (string listId, HttpRequest req, IMemoryCache cache, CancellationToken ct) =>
{
    LocalListNamePayload? body;
    try
    {
        body = await req.ReadFromJsonAsync<LocalListNamePayload>(ct);
    }
    catch
    {
        return Results.BadRequest(new { ok = false, error = "Invalid JSON payload" });
    }

    var (ok, statusCode, error, snapshot) = await LocalListsStore.RenameListAsync(listId, body?.Name, cache, ct);
    if (!ok) return statusCode == 404 ? Results.NotFound(new { ok = false, error }) : Results.BadRequest(new { ok = false, error });
    return Results.Ok(snapshot);
});

app.MapDelete("/api/lists/{listId}", async (string listId, IMemoryCache cache, CancellationToken ct) =>
{
    var (ok, statusCode, error, snapshot) = await LocalListsStore.DeleteCustomListAsync(listId, cache, ct);
    if (!ok) return statusCode == 404 ? Results.NotFound(new { ok = false, error }) : Results.BadRequest(new { ok = false, error });
    return Results.Ok(snapshot);
});

app.MapPost("/api/lists/{listId}/items", async (string listId, HttpRequest req, IMemoryCache cache, CancellationToken ct) =>
{
    LocalListItemInput? body;
    try
    {
        body = await req.ReadFromJsonAsync<LocalListItemInput>(ct);
    }
    catch
    {
        return Results.BadRequest(new { ok = false, error = "Invalid JSON payload" });
    }

    var (ok, statusCode, error, snapshot) = await LocalListsStore.UpsertItemAsync(listId, body, cache, ct);
    if (!ok) return statusCode == 404 ? Results.NotFound(new { ok = false, error }) : Results.BadRequest(new { ok = false, error });
    return Results.Ok(snapshot);
});

app.MapPatch("/api/lists/{listId}/items/{itemId}", async (string listId, string itemId, HttpRequest req, IMemoryCache cache, CancellationToken ct) =>
{
    LocalListItemPatchPayload? body;
    try
    {
        body = await req.ReadFromJsonAsync<LocalListItemPatchPayload>(ct);
    }
    catch
    {
        return Results.BadRequest(new { ok = false, error = "Invalid JSON payload" });
    }

    var (ok, statusCode, error, snapshot) = await LocalListsStore.PatchItemAsync(listId, itemId, body, cache, ct);
    if (!ok) return statusCode == 404 ? Results.NotFound(new { ok = false, error }) : Results.BadRequest(new { ok = false, error });
    return Results.Ok(snapshot);
});

app.MapDelete("/api/lists/{listId}/items/{itemId}", async (string listId, string itemId, IMemoryCache cache, CancellationToken ct) =>
{
    var (ok, statusCode, error, snapshot) = await LocalListsStore.RemoveItemAsync(listId, itemId, cache, ct);
    if (!ok) return statusCode == 404 ? Results.NotFound(new { ok = false, error }) : Results.BadRequest(new { ok = false, error });
    return Results.Ok(snapshot);
});

app.MapPost("/api/lists/import", async (HttpRequest req, IMemoryCache cache, CancellationToken ct) =>
{
    LocalListsImportPayload? body;
    try
    {
        body = await req.ReadFromJsonAsync<LocalListsImportPayload>(ct);
    }
    catch
    {
        return Results.BadRequest(new { ok = false, error = "Invalid JSON payload" });
    }

    var (ok, error, snapshot) = await LocalListsStore.ImportAsync(body, cache, ct);
    if (!ok) return Results.BadRequest(new { ok = false, error });
    return Results.Ok(snapshot);
});

app.MapGet("/site-logo", (HttpContext httpContext, IWebHostEnvironment env) =>
{
    var foundPath = SiteLogoResolver.FindLogoFile(env.ContentRootPath);
    if (!string.IsNullOrEmpty(foundPath) && File.Exists(foundPath))
    {
        var ext = Path.GetExtension(foundPath).ToLowerInvariant();
        var contentType = ext switch
        {
            ".png" => "image/png",
            ".webp" => "image/webp",
            ".jpg" or ".jpeg" => "image/jpeg",
            ".gif" => "image/gif",
            ".ico" => "image/x-icon",
            ".svg" => "image/svg+xml",
            _ => "application/octet-stream"
        };
        httpContext.Response.Headers.CacheControl = "public, max-age=300";
        return Results.File(foundPath, contentType);
    }

    // Fallback SVG avatar/favicon when no *Logo* image file exists in the workspace yet
    const string fallbackSvg = """
<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64">
  <defs>
    <linearGradient id="saGrad" x1="0" y1="0" x2="1" y2="1">
      <stop offset="0%" stop-color="#3b82f6"/>
      <stop offset="100%" stop-color="#22c55e"/>
    </linearGradient>
  </defs>
  <rect width="64" height="64" rx="16" fill="url(#saGrad)"/>
  <text x="50%" y="54%" dominant-baseline="middle" text-anchor="middle" fill="#ffffff" font-family="system-ui,-apple-system,sans-serif" font-weight="800" font-size="28">SA</text>
</svg>
""";
    httpContext.Response.Headers.CacheControl = "no-store";
    return Results.Content(fallbackSvg, "image/svg+xml; charset=utf-8");
});

app.MapGet("/api/genres", async (
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    const string cacheKey = "shikimori:genres";
    if (cache.TryGetValue(cacheKey, out List<AnimeGenre>? cached) && cached is not null)
    {
        return Results.Ok(new { genres = cached, fromCache = true });
    }

    var client = httpFactory.CreateClient("ShikimoriClient");
    try
    {
        using var resp = await client.GetAsync("https://shikimori.one/api/genres", ct);
        if (resp.IsSuccessStatusCode)
        {
            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            var list = new List<AnimeGenre>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var kind = el.TryGetProperty("kind", out var k) ? k.GetString() : null;
                if (kind is not (null or "anime")) continue;
                var id = el.GetProperty("id").GetInt32();
                var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                var russian = el.TryGetProperty("russian", out var r) ? r.GetString() ?? name : name;
                list.Add(new AnimeGenre(id, name, russian));
            }
            if (list.Count > 0)
            {
                cache.Set(cacheKey, list, TimeSpan.FromHours(12));
                return Results.Ok(new { genres = list, fromCache = false });
            }
        }
    }
    catch
    {
        // fall back to built-in Shikimori genre IDs
    }

    return Results.Ok(new { genres = FallbackCatalog.Genres, fromCache = false, usedFallback = true });
});

app.MapGet("/api/catalog", async (
    string? q,
    string? kind,
    string? status,
    string? genre,
    string? order,
    int? minScore,
    string? year,
    int? page,
    string? lang,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    var query = (q ?? "").Trim();
    var kindFilter = (kind ?? "").Trim().ToLowerInvariant();
    var statusFilter = (status ?? "").Trim().ToLowerInvariant();
    var genreFilter = (genre ?? "").Trim();
    var orderBy = (order ?? "popularity").Trim().ToLowerInvariant();
    var scoreFilter = minScore is > 0 and <= 9 ? minScore : null;
    var yearFilter = (year ?? "").Trim();
    var pageNum = Math.Clamp(page ?? 1, 1, 50);
    var normalizedLang = (lang ?? "uk").Trim().ToLowerInvariant() switch
    {
        "ru" => "ru",
        "en" => "en",
        _ => "uk"
    };

    if (orderBy is not ("popularity" or "ranked" or "aired_on" or "name" or "episodes"))
        orderBy = "popularity";

    var cacheKey = $"shikimori:catalog:{query.ToLowerInvariant()}:{kindFilter}:{statusFilter}:{genreFilter}:{orderBy}:{scoreFilter}:{yearFilter}:{pageNum}:{normalizedLang}";
    if (cache.TryGetValue(cacheKey, out CatalogResponse? cached) && cached is not null)
    {
        return Results.Ok(cached with { FromCache = true });
    }

    var client = httpFactory.CreateClient("ShikimoriClient");
    var (items, report) = await FetchShikimoriCatalogAsync(
        client, query, kindFilter, statusFilter, genreFilter, orderBy, scoreFilter, yearFilter, pageNum, ct);

    bool usedFallback = false;
    if (!report.Ok)
    {
        usedFallback = true;
        items = FallbackCatalog.Filter(query, kindFilter, statusFilter, genreFilter, orderBy, scoreFilter, yearFilter, normalizedLang);
    }

    if (items.Count > 0)
    {
        var malIds = items
            .Select(i => int.TryParse(i.MalId, out var mid) && mid > 0 ? mid : 0)
            .Where(mid => mid > 0)
            .Distinct()
            .ToList();

        if (malIds.Count > 0)
        {
            var aniListMap = await ExternalMetadataService.FetchAniListBatchByMalIdsAsync(
                httpFactory, cache, config, malIds, ct);

            items = items.Select(item =>
            {
                if (int.TryParse(item.MalId, out var mid) && aniListMap.TryGetValue(mid, out var al))
                {
                    var alCover = al.CoverUrl ?? al.BannerUrl;
                    var primaryPoster = string.IsNullOrEmpty(item.PosterUrl) && !string.IsNullOrEmpty(alCover)
                        ? alCover
                        : item.PosterUrl;
                    return item with
                    {
                        PosterUrl = primaryPoster,
                        FallbackPosterUrl = alCover ?? item.FallbackPosterUrl,
                        BannerUrl = al.BannerUrl ?? item.BannerUrl
                    };
                }
                return item;
            }).ToList();
        }
    }

    var response = new CatalogResponse(
        Items: items,
        Source: report,
        UsedFallback: usedFallback,
        FromCache: false,
        FetchedAt: DateTimeOffset.UtcNow
    );

    if (!usedFallback)
    {
        cache.Set(cacheKey, response, TimeSpan.FromHours(1));
    }

    return Results.Ok(response);
});

app.MapGet("/api/title", async (
    string? id,
    string? lang,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    var rawId = (id ?? "").Trim();
    if (string.IsNullOrEmpty(rawId))
    {
        return Results.BadRequest(new { error = "Missing id parameter" });
    }

    var targetId = rawId.Contains(':') ? rawId.Split(':')[^1] : rawId;
    var normalizedLang = (lang ?? "uk").Trim().ToLowerInvariant() switch
    {
        "ru" => "ru",
        "en" => "en",
        _ => "uk"
    };

    var cacheKey = $"shikimori:title:{targetId}:{normalizedLang}";
    if (cache.TryGetValue(cacheKey, out AnimeItem? cachedItem) && cachedItem is not null)
    {
        return Results.Ok(new { item = cachedItem, fromCache = true, usedFallback = false });
    }

    var client = httpFactory.CreateClient("ShikimoriClient");
    var liveItem = await FetchShikimoriByIdAsync(client, targetId, ct);

    AniListAnimeData? cachedAl = null;
    if (int.TryParse(targetId, out var numericId) && numericId > 0)
    {
        cache.TryGetValue($"anilist:anime:mal:{numericId}", out cachedAl);
    }

    if (liveItem is not null)
    {
        var fallbackPoster = cachedAl?.CoverUrl ?? cachedAl?.BannerUrl;
        var hasRealDesc = !string.IsNullOrWhiteSpace(liveItem.Description) &&
                          !liveItem.Description.StartsWith("Shikimori ID #", StringComparison.OrdinalIgnoreCase);
        var resolvedDesc = hasRealDesc
            ? liveItem.Description
            : (cachedAl?.Description ?? liveItem.Description);

        var enrichedItem = liveItem with
        {
            Description = resolvedDesc,
            PosterUrl = string.IsNullOrEmpty(liveItem.PosterUrl) && !string.IsNullOrEmpty(fallbackPoster)
                ? fallbackPoster
                : liveItem.PosterUrl,
            FallbackPosterUrl = fallbackPoster ?? liveItem.FallbackPosterUrl,
            BannerUrl = cachedAl?.BannerUrl ?? liveItem.BannerUrl
        };
        cache.Set(cacheKey, enrichedItem, TimeSpan.FromHours(2));
        return Results.Ok(new { item = enrichedItem, fromCache = false, usedFallback = false });
    }

    var fallback = FallbackCatalog.FindById(targetId, normalizedLang);
    if (fallback is not null)
    {
        var fallbackPoster = cachedAl?.CoverUrl ?? cachedAl?.BannerUrl;
        var enrichedFallback = fallback with
        {
            FallbackPosterUrl = fallbackPoster ?? fallback.FallbackPosterUrl,
            BannerUrl = cachedAl?.BannerUrl ?? fallback.BannerUrl
        };
        return Results.Ok(new { item = enrichedFallback, fromCache = false, usedFallback = true });
    }

    return Results.NotFound(new { error = "Anime not found" });
});

app.MapGet("/api/relations/{id}", async (
    string id,
    string? title,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    var rawId = (id ?? "").Trim();
    if (string.IsNullOrEmpty(rawId) || !Regex.IsMatch(rawId, @"^[a-zA-Z0-9_\-:]+$"))
    {
        return Results.BadRequest(new { error = "Invalid anime id" });
    }

    var targetId = rawId.Contains(':') ? rawId.Split(':')[^1] : rawId;
    var trimmedTitle = (title ?? "").Trim();
    var relCacheKey = $"relations:fast:{targetId}";
    if (cache.TryGetValue(relCacheKey, out List<RelatedAnimeDto>? cachedList) && cachedList is not null)
    {
        return Results.Ok(new { shikiId = targetId, relations = cachedList, fromCache = true });
    }

    var relations = await ExternalMetadataService.GetFastRelationsAsync(
        targetId, trimmedTitle, config, httpFactory, cache, ct);

    if (relations.Count > 0)
    {
        cache.Set(relCacheKey, relations, TimeSpan.FromHours(2));
    }

    return Results.Ok(new { shikiId = targetId, relations, fromCache = false });
});

app.MapGet("/api/metadata/{id}", async (
    string id,
    string? title,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    var rawId = (id ?? "").Trim();
    if (string.IsNullOrEmpty(rawId) || !Regex.IsMatch(rawId, @"^[a-zA-Z0-9_\-:]+$"))
    {
        return Results.BadRequest(new { error = "Invalid metadata id" });
    }

    var targetId = rawId.Contains(':') ? rawId.Split(':')[^1] : rawId;
    var trimmedTitle = (title ?? "").Trim();
    var metaCacheKey = $"metadata:{targetId}:{trimmedTitle.ToLowerInvariant()}";
    if (cache.TryGetValue(metaCacheKey, out ExternalMetadataDto? cachedMeta) && cachedMeta is not null)
    {
        return Results.Ok(cachedMeta);
    }

    var metadata = await ExternalMetadataService.GetMergedAsync(
        targetId, trimmedTitle, config, httpFactory, cache, ct, includeRelations: true);

    if (metadata.Sources.Jikan || metadata.Sources.Anilist || metadata.Relations.Count > 0)
    {
        cache.Set(metaCacheKey, metadata, TimeSpan.FromHours(1));
    }

    return Results.Ok(metadata);
});

app.MapGet("/api/media/{id}", async (
    string id,
    string? title,
    string? ruTitle,
    string? kind,
    string? status,
    int? year,
    int? episodes,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    var cleanId = (id ?? "").Trim();
    if (string.IsNullOrEmpty(cleanId) || !Regex.IsMatch(cleanId, @"^[a-zA-Z0-9_\-:]+$"))
    {
        return Results.BadRequest(new { error = "Invalid media id" });
    }

    var trimmedTitle = NormalizePlayerQueryTitle(title);
    var trimmedRuTitle = NormalizePlayerQueryTitle(ruTitle);
    var normalizedKind = NormalizeKindFilter(kind);
    var normalizedInputStatus = (status ?? "").Trim();
    int? expectedYear = year is > 1950 and < 2100 ? year : null;
    int? expectedEpisodes = episodes is > 0 and < 5000 ? episodes : null;

    var cacheKey = $"media_aniliberty_{cleanId}_{trimmedTitle.ToLowerInvariant()}_{trimmedRuTitle.ToLowerInvariant()}_{normalizedKind}_{expectedYear}_{expectedEpisodes}";

    var targetShikiIdPre = cleanId.Contains(':') ? cleanId.Split(':')[^1] : cleanId;
    if (IsAnnouncedStatus(normalizedInputStatus) || HasCachedAnnouncedStatus(cache, targetShikiIdPre))
    {
        return Results.Ok(BuildNotFoundMediaPayload(
            cleanId,
            trimmedTitle,
            "Аниме в статусе «Анонс» — озвучек и серий физически нет (доступен максимум трейлер)",
            404,
            ""));
    }

    if (cache.TryGetValue(cacheKey, out string? cachedJson) && !string.IsNullOrEmpty(cachedJson))
    {
        return Results.Content(cachedJson, "application/json; charset=utf-8");
    }

    var (baseUrl, searchUrl) = ResolveMediaApiEndpoints(config);
    if (string.IsNullOrEmpty(baseUrl))
    {
        return Results.Json(new
        {
            error = "MediaApi configuration is missing (configure MediaApi:BaseUrl or MediaApi:Host)"
        }, statusCode: 500);
    }

    var client = httpFactory.CreateClient("MediaClient");
    var resolvedId = cleanId;
    string lastRequestUrl = "";

    try
    {
        var targetShikiIdForCache = cleanId.Contains(':') ? cleanId.Split(':')[^1] : cleanId;
        if (string.IsNullOrEmpty(trimmedTitle) && string.IsNullOrEmpty(trimmedRuTitle))
        {
            var shikiClient = httpFactory.CreateClient("ShikimoriClient");
            var shikiItem = await FetchShikimoriByIdAsync(shikiClient, targetShikiIdForCache, ct);
            if (shikiItem is not null)
            {
                if (IsAnnouncedStatus(shikiItem.Status))
                {
                    return Results.Ok(BuildNotFoundMediaPayload(
                        cleanId,
                        shikiItem.OriginalTitle ?? shikiItem.Title,
                        "Аниме в статусе «Анонс» — озвучек и серий физически нет (доступен максимум трейлер)",
                        404,
                        ""));
                }
                trimmedTitle = !string.IsNullOrWhiteSpace(shikiItem.OriginalTitle)
                    ? shikiItem.OriginalTitle.Trim()
                    : shikiItem.Title.Trim();
                trimmedRuTitle = shikiItem.Title.Trim();
                if (string.IsNullOrEmpty(normalizedKind))
                    normalizedKind = NormalizeKindFilter(shikiItem.Kind);
                expectedYear ??= shikiItem.Year;
                expectedEpisodes ??= shikiItem.Episodes;
            }
        }
        else if (string.IsNullOrEmpty(trimmedTitle))
        {
            trimmedTitle = trimmedRuTitle;
        }

        // Fill missing kind/year/episodes synchronously from warm caches so sequel year/arc checks always work
        if (int.TryParse(targetShikiIdForCache, out var numericShikiId) && numericShikiId > 0 &&
            cache.TryGetValue($"anilist:anime:mal:{numericShikiId}", out AniListAnimeData? cachedAlForMedia) &&
            cachedAlForMedia is not null)
        {
            if (string.IsNullOrEmpty(normalizedKind))
                normalizedKind = NormalizeKindFilter(cachedAlForMedia.Format);
            expectedYear ??= cachedAlForMedia.Year;
            expectedEpisodes ??= cachedAlForMedia.Episodes;
        }
        if (cache.TryGetValue($"shikimori:title:{targetShikiIdForCache}:ru", out AnimeItem? cachedShikiMedia) &&
            cachedShikiMedia is not null)
        {
            if (string.IsNullOrEmpty(normalizedKind))
                normalizedKind = NormalizeKindFilter(cachedShikiMedia.Kind);
            expectedYear ??= cachedShikiMedia.Year;
            expectedEpisodes ??= cachedShikiMedia.Episodes;
            if (string.IsNullOrEmpty(trimmedRuTitle) && !string.IsNullOrWhiteSpace(cachedShikiMedia.Title))
                trimmedRuTitle = cachedShikiMedia.Title.Trim();
        }

        if (!string.IsNullOrEmpty(trimmedTitle))
        {
            if (!TryBuildSearchUri(searchUrl, trimmedTitle, out var primarySearchUri))
            {
                return Results.Json(new { error = "Invalid MediaApi:SearchUrl configuration" }, statusCode: 500);
            }

            lastRequestUrl = primarySearchUri.ToString();
            var targetShikiId = cleanId.Contains(':') ? cleanId.Split(':')[^1] : cleanId;

            var primarySearchRes = await FetchAniLibertySearchCachedAsync(client, cache, primarySearchUri, ct);
            if (!primarySearchRes.Ok)
            {
                return BuildUpstreamFailure("search", primarySearchUri, primarySearchRes.Status, primarySearchRes.Body ?? "",
                    primarySearchRes.Status == 404 ? 404 : 502);
            }

            string? matchedId = null;
            Uri lastSearchUri = primarySearchUri;
            int lastSearchStatus = primarySearchRes.Status;

            var initialTitles = new List<string> { trimmedTitle };
            if (!string.IsNullOrEmpty(trimmedRuTitle) &&
                !initialTitles.Contains(trimmedRuTitle, StringComparer.OrdinalIgnoreCase))
            {
                initialTitles.Add(trimmedRuTitle);
            }

            JsonDocument searchDoc;
            try
            {
                searchDoc = JsonDocument.Parse(primarySearchRes.Body ?? "");
            }
            catch (JsonException)
            {
                return BuildUpstreamFailure("search (invalid JSON)", primarySearchUri, lastSearchStatus, primarySearchRes.Body ?? "", 502);
            }

            using (searchDoc)
            {
                var itemsArr = ExtractSearchArray(searchDoc.RootElement);
                matchedId = SelectBestReleaseId(
                    itemsArr,
                    initialTitles,
                    normalizedKind,
                    expectedYear,
                    expectedEpisodes);
            }

            // Only query/await Jikan+AniList metadata if primary AniLiberty search did not produce a confident match
            if (string.IsNullOrEmpty(matchedId))
            {
                var externalMeta = await ExternalMetadataService.GetMergedAsync(
                    targetShikiId, trimmedTitle, config, httpFactory, cache, ct);
                if (IsAnnouncedStatus(externalMeta.Status))
                {
                    return Results.Ok(BuildNotFoundMediaPayload(
                        cleanId,
                        trimmedTitle,
                        "Аниме в статусе «Анонс» — озвучек и серий физически нет (доступен максимум трейлер)",
                        404,
                        ""));
                }
                var effectiveKind = !string.IsNullOrEmpty(normalizedKind)
                    ? normalizedKind
                    : NormalizeKindFilter(externalMeta.Format);
                var effectiveYear = expectedYear ?? externalMeta.Year;
                var effectiveEpisodes = expectedEpisodes ?? externalMeta.Episodes;

                var candidateTitles = new List<string>(initialTitles);
                foreach (var alt in new[] { externalMeta.TitleEnglish, externalMeta.TitleRomaji, externalMeta.TitleJapanese }
                             .Concat(externalMeta.Synonyms ?? []))
                {
                    if (!string.IsNullOrWhiteSpace(alt) &&
                        !candidateTitles.Contains(alt.Trim(), StringComparer.OrdinalIgnoreCase))
                    {
                        candidateTitles.Add(alt.Trim());
                    }
                }

                // Build broader franchise search queries (ONLY for querying AniLiberty HTTP search;
                // never add stripped Season-1 base titles into SelectBestReleaseId exact scoring titles).
                var altSearchQueries = new List<string>(candidateTitles);
                foreach (var baseTitle in candidateTitles.ToList())
                {
                    var simplified = StripSeasonAndBracketSuffixes(baseTitle);
                    if (!string.IsNullOrEmpty(simplified) &&
                        simplified.Length >= 4 &&
                        !altSearchQueries.Contains(simplified, StringComparer.OrdinalIgnoreCase))
                    {
                        altSearchQueries.Add(simplified);
                    }

                    var colonIdx = baseTitle.IndexOfAny([':', '—', '–']);
                    if (colonIdx > 4)
                    {
                        var prefix = baseTitle[..colonIdx].Trim();
                        if (prefix.Length >= 4 && !altSearchQueries.Contains(prefix, StringComparer.OrdinalIgnoreCase))
                        {
                            altSearchQueries.Add(prefix);
                        }
                    }
                }

                // Re-score primary search results with enriched external metadata first
                try
                {
                    using var primaryDocAgain = JsonDocument.Parse(primarySearchRes.Body ?? "");
                    var itemsArr = ExtractSearchArray(primaryDocAgain.RootElement);
                    matchedId = SelectBestReleaseId(itemsArr, candidateTitles, effectiveKind, effectiveYear, effectiveEpisodes);
                }
                catch (JsonException)
                {
                    // already checked
                }

                if (string.IsNullOrEmpty(matchedId) && altSearchQueries.Count > 1)
                {
                    var altQueries = altSearchQueries.Skip(1).Take(5).ToList();
                    var altTasks = altQueries
                        .Select(async q =>
                        {
                            if (!TryBuildSearchUri(searchUrl, q, out var altUri))
                                return (Uri: (Uri?)null, Body: (string?)null, Status: 0, Ok: false);

                            var res = await FetchAniLibertySearchCachedAsync(client, cache, altUri, ct);
                            return (Uri: (Uri?)altUri, res.Body, res.Status, res.Ok);
                        })
                        .ToList();

                    var altResults = await Task.WhenAll(altTasks);
                    foreach (var altRes in altResults)
                    {
                        if (!altRes.Ok || string.IsNullOrEmpty(altRes.Body) || altRes.Uri is null)
                            continue;

                        lastSearchUri = altRes.Uri;
                        lastSearchStatus = altRes.Status;
                        try
                        {
                            using var altDoc = JsonDocument.Parse(altRes.Body);
                            var arr = ExtractSearchArray(altDoc.RootElement);
                            matchedId = SelectBestReleaseId(arr, candidateTitles, effectiveKind, effectiveYear, effectiveEpisodes);
                            if (!string.IsNullOrEmpty(matchedId))
                                break;
                        }
                        catch (JsonException)
                        {
                            // ignore invalid fallback payload
                        }
                    }
                }

                // Secondary catalog search endpoint fallback when app/search/releases did not match
                if (string.IsNullOrEmpty(matchedId) &&
                    searchUrl.Contains("/app/search/releases", StringComparison.OrdinalIgnoreCase))
                {
                    var catalogSearchBase = Regex.Replace(searchUrl, @"/app/search/releases", "/anime/catalog/releases", RegexOptions.IgnoreCase);
                    foreach (var q in altSearchQueries.Take(3))
                    {
                        if (!TryBuildSearchUri(catalogSearchBase, q, out var catUri))
                            continue;

                        try
                        {
                            var catRes = await FetchAniLibertySearchCachedAsync(client, cache, catUri, ct);
                            if (!catRes.Ok || string.IsNullOrEmpty(catRes.Body))
                                continue;

                            using var catDoc = JsonDocument.Parse(catRes.Body);
                            var arr = ExtractSearchArray(catDoc.RootElement);
                            matchedId = SelectBestReleaseId(arr, candidateTitles, effectiveKind, effectiveYear, effectiveEpisodes);
                            if (!string.IsNullOrEmpty(matchedId))
                                break;
                        }
                        catch
                        {
                            // ignore fallback catalog failure
                        }
                    }
                }
            }

            if (string.IsNullOrEmpty(matchedId))
            {
                return Results.Ok(BuildNotFoundMediaPayload(
                    cleanId,
                    trimmedTitle,
                    $"Релиз не найден в этом источнике (совпадений по '{trimmedTitle}' не найдено)",
                    lastSearchStatus,
                    lastSearchUri.ToString()));
            }

            resolvedId = matchedId;
        }

        if (!TryBuildReleaseUri(baseUrl, resolvedId, out var releaseUri))
        {
            return Results.Json(new { error = "Invalid MediaApi:BaseUrl configuration" }, statusCode: 500);
        }

        lastRequestUrl = releaseUri.ToString();
        var releaseRes = await FetchAniLibertyReleaseCachedAsync(client, cache, resolvedId, releaseUri, ct);

        if (releaseRes.Status == 404)
        {
            return Results.Ok(BuildNotFoundMediaPayload(
                cleanId,
                trimmedTitle,
                "Релиз не найден в этом источнике",
                releaseRes.Status,
                releaseUri.ToString()));
        }

        if (!releaseRes.Ok)
        {
            return BuildUpstreamFailure("release", releaseUri, releaseRes.Status, releaseRes.Body ?? "", 502);
        }

        JsonDocument releaseDoc;
        try
        {
            releaseDoc = JsonDocument.Parse(releaseRes.Body ?? "");
        }
        catch (JsonException)
        {
            return BuildUpstreamFailure("release (invalid JSON)", releaseUri, releaseRes.Status, releaseRes.Body ?? "", 502);
        }

        using (releaseDoc)
        {
            var (payload, parseError, errorStatus) = TransformReleasePayload(
                releaseDoc.RootElement, resolvedId, trimmedTitle, releaseUri);

            if (payload is null)
            {
                if (errorStatus == 404)
                {
                    return Results.Ok(BuildNotFoundMediaPayload(
                        resolvedId,
                        trimmedTitle,
                        parseError ?? "Релиз не найден в этом источнике",
                        releaseRes.Status,
                        releaseUri.ToString()));
                }

                return Results.Json(new
                {
                    found = false,
                    demo = false,
                    episodes = Array.Empty<MediaEpisodeDto>(),
                    error = parseError ?? "Upstream release payload was empty or invalid",
                    upstreamStatus = releaseRes.Status,
                    url = releaseUri.ToString()
                }, statusCode: errorStatus);
            }

            var serializedJson = JsonSerializer.Serialize(payload);
            if (!string.IsNullOrEmpty(releaseRes.Body))
            {
                cache.Set($"aniliberty:release:{resolvedId}", releaseRes.Body, TimeSpan.FromHours(1));
            }
            cache.Set(cacheKey, serializedJson, TimeSpan.FromHours(1));
            return Results.Content(serializedJson, "application/json; charset=utf-8");
        }
    }
    catch (OperationCanceledException)
    {
        return Results.Json(new
        {
            found = false,
            demo = false,
            episodes = Array.Empty<MediaEpisodeDto>(),
            error = $"Upstream media API request timed out (URL: {lastRequestUrl})",
            url = lastRequestUrl
        }, statusCode: 504);
    }
    catch (Exception ex)
    {
        return Results.Json(new
        {
            found = false,
            demo = false,
            episodes = Array.Empty<MediaEpisodeDto>(),
            error = $"Upstream media API network error (URL: {lastRequestUrl}): {ex.Message}",
            url = lastRequestUrl
        }, statusCode: 502);
    }
});

static async Task<(string? Body, int Status, bool Ok)> FetchAniLibertySearchCachedAsync(
    HttpClient client,
    IMemoryCache cache,
    Uri searchUri,
    CancellationToken ct)
{
    var cacheKey = $"aniliberty:search:{searchUri}";
    if (cache.TryGetValue(cacheKey, out string? cachedBody) && !string.IsNullOrEmpty(cachedBody))
    {
        return (cachedBody, 200, true);
    }

    using var resp = await client.GetAsync(searchUri, ct);
    var body = await resp.Content.ReadAsStringAsync(ct);
    var status = (int)resp.StatusCode;

    if (resp.IsSuccessStatusCode && !string.IsNullOrWhiteSpace(body))
    {
        cache.Set(cacheKey, body, TimeSpan.FromMinutes(30));
    }

    return (body, status, resp.IsSuccessStatusCode);
}

static async Task<(string? Body, int Status, bool Ok)> FetchAniLibertyReleaseCachedAsync(
    HttpClient client,
    IMemoryCache cache,
    string releaseId,
    Uri releaseUri,
    CancellationToken ct)
{
    var cacheKey = $"aniliberty:release:{releaseId}";
    if (cache.TryGetValue(cacheKey, out string? cachedBody) && !string.IsNullOrEmpty(cachedBody))
    {
        return (cachedBody, 200, true);
    }

    using var resp = await client.GetAsync(releaseUri, ct);
    var body = await resp.Content.ReadAsStringAsync(ct);
    var status = (int)resp.StatusCode;

    return (body, status, resp.IsSuccessStatusCode);
}

static bool IsAnnouncedStatus(string? status)
{
    var s = (status ?? "").Trim().ToLowerInvariant();
    return s is "anons" or "анонс" or "announced" or "not_yet_released" or "not yet aired";
}

static bool HasCachedAnnouncedStatus(IMemoryCache cache, string shikiId)
{
    if (string.IsNullOrWhiteSpace(shikiId))
        return false;

    foreach (var lang in new[] { "ru", "uk", "en" })
    {
        if (cache.TryGetValue($"shikimori:title:{shikiId}:{lang}", out AnimeItem? shikiCached) &&
            shikiCached is not null &&
            IsAnnouncedStatus(shikiCached.Status))
        {
            return true;
        }
    }

    if (int.TryParse(shikiId, out var mid) && mid > 0 &&
        cache.TryGetValue($"anilist:anime:mal:{mid}", out AniListAnimeData? alCached) &&
        alCached is not null &&
        IsAnnouncedStatus(alCached.Status))
    {
        return true;
    }

    return false;
}

static MediaReleaseDto BuildNotFoundMediaPayload(
    string id,
    string? title,
    string error,
    int? upstreamStatus,
    string? url)
{
    var displayName = !string.IsNullOrWhiteSpace(title) ? title.Trim() : $"#{id}";
    return new MediaReleaseDto(
        Id: id,
        Found: false,
        Demo: false,
        Name: new MediaReleaseNameDto(displayName, null),
        ExternalPlayer: null,
        Episodes: [],
        Error: error,
        UpstreamStatus: upstreamStatus,
        Url: url
    );
}

static string NormalizeKindFilter(string? kind)
{
    return (kind ?? "").Trim().ToLowerInvariant() switch
    {
        "tv" or "tv_series" or "tv_short" => "tv",
        "movie" or "film" => "movie",
        "ova" => "ova",
        "ona" or "web" => "ona",
        "special" or "tv_special" => "special",
        _ => ""
    };
}

static JsonElement ExtractSearchArray(JsonElement root)
{
    if (root.ValueKind == JsonValueKind.Object &&
        root.TryGetProperty("data", out var dataProp) &&
        dataProp.ValueKind == JsonValueKind.Array)
    {
        return dataProp;
    }

    if (root.ValueKind == JsonValueKind.Array)
    {
        return root;
    }

    return default;
}

static string? SelectBestReleaseId(
    JsonElement arr,
    IReadOnlyList<string> candidateTitles,
    string? expectedKind,
    int? expectedYear,
    int? expectedEpisodes)
{
    if (arr.ValueKind != JsonValueKind.Array || arr.GetArrayLength() == 0)
        return null;

    var rawCandidateTitles = candidateTitles
        .Where(t => !string.IsNullOrWhiteSpace(t))
        .Select(t => t.Trim())
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .ToList();

    var normalizedTitles = rawCandidateTitles
        .Select(NormalizeTitleForCompare)
        .Where(t => !string.IsNullOrEmpty(t))
        .Distinct(StringComparer.Ordinal)
        .ToList();

    var primaryTitle = normalizedTitles.FirstOrDefault() ?? "";
    var expectedSeason = rawCandidateTitles
        .Select(ExtractSeasonNumber)
        .FirstOrDefault(s => s.HasValue);

    var franchiseBases = rawCandidateTitles
        .Select(StripFranchisePrefixForSeasonCheck)
        .Select(NormalizeTitleForCompare)
        .Where(t => t.Length >= 4)
        .Distinct(StringComparer.Ordinal)
        .ToList();

    var queryMentionsMovie = normalizedTitles.Any(t =>
        t.Contains("фильм", StringComparison.Ordinal) ||
        t.Contains("movie", StringComparison.Ordinal) ||
        t.Contains("film", StringComparison.Ordinal) ||
        t.Contains("рекап", StringComparison.Ordinal) ||
        t.Contains("recap", StringComparison.Ordinal));

    string? bestId = null;
    int bestScore = int.MinValue;

    foreach (var item in arr.EnumerateArray())
    {
        if (item.ValueKind != JsonValueKind.Object)
            continue;

        var id = ExtractIdString(item);
        if (string.IsNullOrEmpty(id))
            continue;

        // Require an actual title match against name.main / name.english (or exact name.alternative)
        // so unrelated releases are never picked as a fallback.
        if (!item.TryGetProperty("name", out var nameObj) || nameObj.ValueKind != JsonValueKind.Object)
            continue;

        var rawMainName = GetNamePropRaw(nameObj, "main");
        var rawEngName = GetNamePropRaw(nameObj, "english");
        var rawAltName = GetNamePropRaw(nameObj, "alternative");

        var mainName = NormalizeTitleForCompare(rawMainName);
        var engName = NormalizeTitleForCompare(rawEngName);
        var altName = NormalizeTitleForCompare(rawAltName);

        var releaseSeason = ExtractSeasonNumber(rawMainName)
            ?? ExtractSeasonNumber(rawEngName)
            ?? ExtractSeasonNumber(rawAltName);
        var releaseYear = ExtractReleaseYear(item);

        bool yearCloselyMatches = expectedYear.HasValue && releaseYear.HasValue && Math.Abs(releaseYear.Value - expectedYear.Value) <= 1;
        bool yearClearlyConflicts = expectedYear.HasValue && releaseYear.HasValue && Math.Abs(releaseYear.Value - expectedYear.Value) >= 2;

        // Never match an incompatible season number (e.g., Season 1/2 instead of Season 3, or vice versa)
        if (expectedSeason.HasValue && expectedSeason.Value >= 2)
        {
            if (releaseSeason.HasValue && releaseSeason.Value != expectedSeason.Value)
                continue;
            if (!releaseSeason.HasValue && !yearCloselyMatches)
            {
                var exactWithRequested = string.Equals(mainName, primaryTitle, StringComparison.Ordinal) ||
                                         string.Equals(engName, primaryTitle, StringComparison.Ordinal);
                if (!exactWithRequested)
                    continue;
            }
        }
        else if (!expectedSeason.HasValue && releaseSeason.HasValue && releaseSeason.Value >= 2 && !yearCloselyMatches)
        {
            // e.g. requested Season 1 or named Season 3 (without "3") -> don't match Season 2 from a different year
            var releaseMentionsExactCand = normalizedTitles.Any(t =>
                string.Equals(mainName, t, StringComparison.Ordinal) ||
                string.Equals(engName, t, StringComparison.Ordinal));
            if (!releaseMentionsExactCand)
                continue;
        }

        int titleScore = 0;
        bool isExactTitleMatch = false;
        if (normalizedTitles.Count > 0)
        {
            if (!string.IsNullOrEmpty(primaryTitle) &&
                (string.Equals(mainName, primaryTitle, StringComparison.Ordinal) ||
                 string.Equals(engName, primaryTitle, StringComparison.Ordinal)))
            {
                titleScore = 140;
                isExactTitleMatch = true;
            }
            else if (normalizedTitles.Any(t =>
                         string.Equals(mainName, t, StringComparison.Ordinal) ||
                         string.Equals(engName, t, StringComparison.Ordinal)))
            {
                titleScore = 115;
                isExactTitleMatch = true;
            }
            else if (normalizedTitles.Any(t => string.Equals(altName, t, StringComparison.Ordinal)))
            {
                titleScore = 95;
                isExactTitleMatch = true;
            }
            else if (TryPhraseTitleMatch(
                         mainName,
                         engName,
                         altName,
                         normalizedTitles,
                         franchiseBases,
                         yearCloselyMatches,
                         yearClearlyConflicts,
                         expectedSeason,
                         releaseSeason,
                         out var phrasePoints))
            {
                titleScore = phrasePoints;
            }
            else
            {
                // No title match after season/subtitle/year normalization -> skip completely
                continue;
            }
        }

        // For non-exact matches (prefix / word overlap / franchise+year), a 2+ year difference almost certainly indicates another season
        if (!isExactTitleMatch && yearClearlyConflicts)
            continue;

        int score = titleScore;

        // 2. Type/Kind priority: always prefer TV series over Movie unless a Movie is explicitly requested
        var releaseKind = ExtractReleaseKind(item);
        if (!string.IsNullOrEmpty(expectedKind))
        {
            if (!string.IsNullOrEmpty(releaseKind))
            {
                if (string.Equals(releaseKind, expectedKind, StringComparison.Ordinal))
                {
                    score += 120;
                }
                else if (expectedKind == "tv" && releaseKind == "movie")
                {
                    score -= 140;
                }
                else if (expectedKind == "movie" && releaseKind == "tv")
                {
                    score -= 100;
                }
                else
                {
                    score -= 45;
                }
            }
        }
        else if (!queryMentionsMovie && !string.IsNullOrEmpty(releaseKind))
        {
            if (releaseKind == "tv")
                score += 60;
            else if (releaseKind == "movie")
                score -= 110;
            else if (releaseKind is "ova" or "special")
                score -= 40;
        }

        if (!queryMentionsMovie && expectedKind != "movie")
        {
            var combinedTitle = $"{mainName} {engName} {altName}";
            if (combinedTitle.Contains("фильм", StringComparison.Ordinal) ||
                combinedTitle.Contains("movie", StringComparison.Ordinal) ||
                combinedTitle.Contains("film", StringComparison.Ordinal) ||
                combinedTitle.Contains("пересказ", StringComparison.Ordinal) ||
                combinedTitle.Contains("recap", StringComparison.Ordinal))
            {
                score -= 70;
            }
        }

        // 3. Release year matching score
        if (expectedYear.HasValue && releaseYear.HasValue)
        {
            var diff = Math.Abs(releaseYear.Value - expectedYear.Value);
            if (diff == 0)
                score += 70;
            else if (diff == 1)
                score += 25;
            else if (diff >= 3)
                score -= 80;
            else
                score -= 45;
        }

        // 4. Episode count matching & multi-episode series priority
        var releaseEpisodes = ExtractReleaseEpisodesTotal(item);
        if (releaseEpisodes.HasValue && releaseEpisodes.Value > 0)
        {
            if (expectedEpisodes.HasValue && expectedEpisodes.Value > 0)
            {
                var epDiff = Math.Abs(releaseEpisodes.Value - expectedEpisodes.Value);
                if (epDiff == 0)
                    score += 55;
                else if (epDiff <= 2)
                    score += 20;
                else if (expectedEpisodes.Value >= 6 && releaseEpisodes.Value == 1)
                    score -= 60;
            }
            else if (!queryMentionsMovie && expectedKind != "movie")
            {
                if (releaseEpisodes.Value > 1)
                    score += 30;
                else
                    score -= 50;
            }
        }

        if (score > bestScore)
        {
            bestScore = score;
            bestId = id;
        }
    }

    return bestId;
}

static string StripSeasonAndBracketSuffixes(string rawTitle)
{
    var cleaned = Regex.Replace(rawTitle ?? "", @"\s*[\[\(][^\]\)]{1,40}[\]\)]\s*", " ").Trim();
    cleaned = Regex.Replace(cleaned, @"\s+(?:Season|Part|Cour|Сезон|Часть)\s*\d+\s*$", "", RegexOptions.IgnoreCase).Trim();
    cleaned = Regex.Replace(cleaned, @"\s+(?:\d+(?:st|nd|rd|th)?)\s+(?:Season|Сезон)\s*$", "", RegexOptions.IgnoreCase).Trim();
    return Regex.Replace(cleaned, @"\s+", " ").Trim();
}

static string StripFranchisePrefixForSeasonCheck(string rawTitle)
{
    var s = StripSeasonAndBracketSuffixes(rawTitle);
    var colonIdx = s.IndexOfAny([':', '—', '–']);
    if (colonIdx > 3)
        s = s[..colonIdx].Trim();
    s = Regex.Replace(s, @"\s+\b(?:ii|iii|iv|v|vi)\b\s*$", "", RegexOptions.IgnoreCase).Trim();
    s = Regex.Replace(s, @"\s+[2-9]\s*$", "").Trim();
    return s;
}

static int? ExtractSeasonNumber(string? rawTitle)
{
    if (string.IsNullOrWhiteSpace(rawTitle))
        return null;

    var s = Regex.Replace(rawTitle, @"[^\p{L}\p{N}]+", " ").Trim();
    if (string.IsNullOrEmpty(s))
        return null;

    var m = Regex.Match(s, @"(?:^|\s)(?:season|сезон)\s*(\d{1,2})(?:\s|$)", RegexOptions.IgnoreCase);
    if (m.Success && int.TryParse(m.Groups[1].Value, out var s1) && s1 >= 1 && s1 <= 20)
        return s1;

    m = Regex.Match(s, @"(?:^|\s)(\d{1,2})(?:st|nd|rd|th)?\s*(?:season|сезон)(?:\s|$)", RegexOptions.IgnoreCase);
    if (m.Success && int.TryParse(m.Groups[1].Value, out var s2) && s2 >= 1 && s2 <= 20)
        return s2;

    m = Regex.Match(s, @"(?:^|\s)s(\d{1,2})(?:\s|$)", RegexOptions.IgnoreCase);
    if (m.Success && int.TryParse(m.Groups[1].Value, out var s3) && s3 >= 2 && s3 <= 20)
        return s3;

    m = Regex.Match(s, @"(?:^|\s)(ii|iii|iv|v|vi)(?:\s|$)", RegexOptions.IgnoreCase);
    if (m.Success)
    {
        return m.Groups[1].Value.ToLowerInvariant() switch
        {
            "ii" => 2,
            "iii" => 3,
            "iv" => 4,
            "v" => 5,
            "vi" => 6,
            _ => null
        };
    }

    // Check trailing digit 2..9 (e.g. "Магическая битва 2", "Магическая битва 3") or before colon in original string
    var rawDigitBeforeColon = Regex.Match(rawTitle, @"^.{4,}?\s+([2-9])\s*[:—–]");
    if (rawDigitBeforeColon.Success && int.TryParse(rawDigitBeforeColon.Groups[1].Value, out var s4))
        return s4;

    var trailing = Regex.Match(s, @"^.{4,}?\s+([2-9])$");
    if (trailing.Success && int.TryParse(trailing.Groups[1].Value, out var s5))
        return s5;

    return null;
}

static bool HasDistinguishingSequelSuffix(string longer, string shorterPrefix)
{
    if (longer.Length <= shorterPrefix.Length + 1)
        return false;
    var suffix = longer[(shorterPrefix.Length + 1)..].Trim();
    if (string.IsNullOrEmpty(suffix))
        return false;

    var ignoreTokens = new HashSet<string>(StringComparer.Ordinal)
    {
        "tv", "tvseries", "series", "ru", "rus", "sub", "dub", "hd", "fhd"
    };
    var significant = suffix.Split(' ', StringSplitOptions.RemoveEmptyEntries)
        .Where(tok => !ignoreTokens.Contains(tok))
        .ToArray();
    return significant.Length > 0;
}

static bool TryPhraseTitleMatch(
    string mainName,
    string engName,
    string altName,
    IReadOnlyList<string> normalizedTitles,
    IReadOnlyList<string> franchiseBases,
    bool yearCloselyMatches,
    bool yearClearlyConflicts,
    int? expectedSeason,
    int? releaseSeason,
    out int points)
{
    points = 0;
    var targets = new[] { mainName, engName, altName }.Where(n => !string.IsNullOrEmpty(n)).ToList();
    if (targets.Count == 0 || yearClearlyConflicts)
        return false;

    foreach (var cand in normalizedTitles)
    {
        if (cand.Length < 4)
            continue;

        var escaped = Regex.Escape(cand);
        foreach (var target in targets)
        {
            if (target.StartsWith(cand + " ", StringComparison.Ordinal))
            {
                if (!HasDistinguishingSequelSuffix(target, cand) || yearCloselyMatches)
                {
                    points = 75;
                    return true;
                }
            }

            // CRITICAL: Only match cand.StartsWith(target + " ") (e.g. "Jujutsu Kaisen: The Culling Game" starts with Season-1 "Jujutsu Kaisen")
            // if target has no missing arc/season suffix OR release year closely confirms it's the same season!
            if (target.Length >= 5 && cand.StartsWith(target + " ", StringComparison.Ordinal))
            {
                if (!HasDistinguishingSequelSuffix(cand, target) || yearCloselyMatches)
                {
                    points = yearCloselyMatches ? 80 : 75;
                    return true;
                }
                continue;
            }

            if (Regex.IsMatch(target, $@"(?:^|\s){escaped}(?:\s|$)") &&
                (!HasDistinguishingSequelSuffix(target, cand) || yearCloselyMatches))
            {
                points = 55;
                return true;
            }

            if (target.Length >= 5 && Regex.IsMatch(cand, $@"(?:^|\s){Regex.Escape(target)}(?:\s|$)"))
            {
                if (!HasDistinguishingSequelSuffix(cand, target) || yearCloselyMatches)
                {
                    points = 55;
                    return true;
                }
            }
        }
    }

    // Franchise prefix + matching broadcast year (e.g., Shikimori "Магическая битва: Смертельная миграция" 2026 vs AniLiberty "Магическая битва 3" 2026)
    if (yearCloselyMatches && (!expectedSeason.HasValue || !releaseSeason.HasValue || expectedSeason == releaseSeason))
    {
        foreach (var fBase in franchiseBases)
        {
            foreach (var target in targets)
            {
                if (string.Equals(target, fBase, StringComparison.Ordinal) ||
                    target.StartsWith(fBase + " ", StringComparison.Ordinal))
                {
                    points = 85;
                    return true;
                }
            }
        }
    }

    foreach (var cand in normalizedTitles)
    {
        var candWords = cand.Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 3)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
        if (candWords.Length < 3) continue;

        foreach (var target in targets)
        {
            var targetWords = target.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(w => w.Length >= 3)
                .ToHashSet(StringComparer.Ordinal);
            if (targetWords.Count < 3) continue;

            int matched = candWords.Count(w => targetWords.Contains(w));
            if (matched >= 3 && matched * 4 >= Math.Max(candWords.Length, targetWords.Count) * 3)
            {
                points = 45;
                return true;
            }
        }
    }

    return false;
}

static string GetNamePropRaw(JsonElement nameObj, string propName)
{
    if (!nameObj.TryGetProperty(propName, out var val) || val.ValueKind != JsonValueKind.String)
        return "";
    return (val.GetString() ?? "").Trim();
}

static string NormalizeTitleForCompare(string value)
{
    var lowered = value.Trim().ToLowerInvariant();
    var stripped = Regex.Replace(lowered, @"[^\p{L}\p{N}]+", " ");
    return Regex.Replace(stripped, @"\s+", " ").Trim();
}

static string ExtractReleaseKind(JsonElement item)
{
    if (!item.TryGetProperty("type", out var typeProp))
        return "";

    string? raw = null;
    if (typeProp.ValueKind == JsonValueKind.Object)
    {
        if (typeProp.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String)
            raw = v.GetString();
        else if (typeProp.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String)
            raw = n.GetString();
        else if (typeProp.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String)
            raw = d.GetString();
    }
    else if (typeProp.ValueKind == JsonValueKind.String)
    {
        raw = typeProp.GetString();
    }

    return NormalizeKindFilter(raw);
}

static int? ExtractReleaseYear(JsonElement item)
{
    if (item.TryGetProperty("year", out var yearProp))
    {
        if (yearProp.ValueKind == JsonValueKind.Number && yearProp.TryGetInt32(out var y))
            return y;
        if (yearProp.ValueKind == JsonValueKind.String && int.TryParse(yearProp.GetString(), out var py))
            return py;
    }

    if (item.TryGetProperty("season", out var seasonProp) &&
        seasonProp.ValueKind == JsonValueKind.Object &&
        seasonProp.TryGetProperty("year", out var syProp) &&
        syProp.ValueKind == JsonValueKind.Number &&
        syProp.TryGetInt32(out var sy))
    {
        return sy;
    }

    return null;
}

static int? ExtractReleaseEpisodesTotal(JsonElement item)
{
    if (item.TryGetProperty("episodes_total", out var epTotalProp))
    {
        if (epTotalProp.ValueKind == JsonValueKind.Number && epTotalProp.TryGetInt32(out var total))
            return total;
    }

    if (item.TryGetProperty("episodes", out var epProp))
    {
        if (epProp.ValueKind == JsonValueKind.Number && epProp.TryGetInt32(out var count))
            return count;
        if (epProp.ValueKind == JsonValueKind.Array)
            return epProp.GetArrayLength();
    }

    return null;
}

static (string BaseUrl, string SearchUrl) ResolveMediaApiEndpoints(IConfiguration config)
{
    var host = (config["MediaApi:Host"] ?? "").Trim().TrimEnd('/');
    var rawBase = (config["MediaApi:BaseUrl"] ?? "").Trim();
    var rawSearch = (config["MediaApi:SearchUrl"] ?? "").Trim();

    if (host.EndsWith("/api/v1", StringComparison.OrdinalIgnoreCase))
    {
        host = host[..^"/api/v1".Length];
    }

    var baseUrl = string.IsNullOrEmpty(rawBase)
        ? (string.IsNullOrEmpty(host) ? "" : $"{host}/api/v1/anime/releases/{{id}}")
        : (rawBase.StartsWith('/') && !string.IsNullOrEmpty(host) ? $"{host}{rawBase}" : rawBase);

    var searchUrl = string.IsNullOrEmpty(rawSearch)
        ? (string.IsNullOrEmpty(host) ? "" : $"{host}/api/v1/app/search/releases")
        : (rawSearch.StartsWith('/') && !string.IsNullOrEmpty(host) ? $"{host}{rawSearch}" : rawSearch);

    return (baseUrl, searchUrl);
}

static bool TryBuildSearchUri(string searchUrl, string title, out Uri uri)
{
    uri = null!;
    if (string.IsNullOrWhiteSpace(searchUrl))
        return false;

    var escaped = Uri.EscapeDataString(title);
    string target;
    if (searchUrl.Contains("{query}", StringComparison.OrdinalIgnoreCase))
    {
        target = searchUrl.Replace("{query}", escaped, StringComparison.OrdinalIgnoreCase);
    }
    else if (searchUrl.Contains("{title}", StringComparison.OrdinalIgnoreCase))
    {
        target = searchUrl.Replace("{title}", escaped, StringComparison.OrdinalIgnoreCase);
    }
    else
    {
        var sep = searchUrl.Contains('?') ? "&" : "?";
        var paramName = searchUrl.Contains("/anime/catalog/releases", StringComparison.OrdinalIgnoreCase)
            ? "f[search]"
            : "query";
        target = $"{searchUrl}{sep}{paramName}={escaped}";
    }

    return Uri.TryCreate(target, UriKind.Absolute, out uri!) &&
           (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

static bool TryBuildReleaseUri(string baseUrl, string releaseId, out Uri uri)
{
    uri = null!;
    if (string.IsNullOrWhiteSpace(baseUrl))
        return false;

    var escapedId = Uri.EscapeDataString(releaseId);
    var target = baseUrl.Contains("{id}", StringComparison.OrdinalIgnoreCase)
        ? baseUrl.Replace("{id}", escapedId, StringComparison.OrdinalIgnoreCase)
        : $"{baseUrl.TrimEnd('/')}/{escapedId}";

    return Uri.TryCreate(target, UriKind.Absolute, out uri!) &&
           (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);
}

static IResult BuildUpstreamFailure(string stage, Uri requestUri, int upstreamStatus, string rawBody, int httpResultCode)
{
    var stripped = Regex.Replace(rawBody ?? "", "<[^>]*>", " ");
    var normalized = Regex.Replace(stripped, @"\s+", " ").Trim();
    var preview = normalized.Length > 200 ? normalized[..200] : normalized;
    var message = $"Upstream {stage} error: HTTP {upstreamStatus} | URL: {requestUri} | Body: {preview}";

    return Results.Json(new
    {
        error = message,
        upstreamStatus,
        url = requestUri.ToString(),
        preview
    }, statusCode: httpResultCode);
}

static string? ExtractIdString(JsonElement obj)
{
    if (!obj.TryGetProperty("id", out var idProp))
        return null;

    return idProp.ValueKind switch
    {
        JsonValueKind.Number => idProp.GetInt64().ToString(CultureInfo.InvariantCulture),
        JsonValueKind.String => string.IsNullOrWhiteSpace(idProp.GetString()) ? null : idProp.GetString()!.Trim(),
        _ => null
    };
}

static (MediaReleaseDto? Payload, string? Error, int StatusCode) TransformReleasePayload(
    JsonElement root,
    string resolvedId,
    string? titleHint,
    Uri requestUri)
{
    var releaseEl = root;
    if (root.ValueKind == JsonValueKind.Object &&
        !root.TryGetProperty("episodes", out _) &&
        root.TryGetProperty("data", out var dataEl) &&
        dataEl.ValueKind == JsonValueKind.Object)
    {
        releaseEl = dataEl;
    }

    if (releaseEl.ValueKind != JsonValueKind.Object)
    {
        return (null, $"Unexpected release JSON shape from {requestUri}: expected object", 502);
    }

    var id = ExtractIdString(releaseEl) ?? resolvedId;

    string? mainName = null;
    string? englishName = null;
    if (releaseEl.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.Object)
    {
        if (nameEl.TryGetProperty("main", out var mainProp) && mainProp.ValueKind == JsonValueKind.String)
            mainName = mainProp.GetString()?.Trim();
        if (nameEl.TryGetProperty("english", out var engProp) && engProp.ValueKind == JsonValueKind.String)
            englishName = engProp.GetString()?.Trim();
    }

    if (string.IsNullOrWhiteSpace(mainName))
    {
        mainName = !string.IsNullOrWhiteSpace(englishName)
            ? englishName
            : (!string.IsNullOrWhiteSpace(titleHint) ? titleHint : $"Релиз #{id}");
    }

    string? externalPlayer = null;
    if (releaseEl.TryGetProperty("external_player", out var extEl) && extEl.ValueKind == JsonValueKind.String)
    {
        externalPlayer = NormalizeHttpUrl(extEl.GetString());
    }

    if (!releaseEl.TryGetProperty("episodes", out var episodesEl) || episodesEl.ValueKind != JsonValueKind.Array)
    {
        return (null, $"Release #{id} does not contain an 'episodes' array (URL: {requestUri})", 404);
    }

    var episodes = new List<MediaEpisodeDto>();
    var fallbackIndex = 1;
    foreach (var epEl in episodesEl.EnumerateArray())
    {
        if (epEl.ValueKind != JsonValueKind.Object)
        {
            fallbackIndex++;
            continue;
        }

        decimal ordinal = fallbackIndex;
        if (epEl.TryGetProperty("ordinal", out var ordEl))
        {
            if (ordEl.ValueKind == JsonValueKind.Number && ordEl.TryGetDecimal(out var decOrd))
            {
                ordinal = decOrd == decimal.Truncate(decOrd) ? decimal.Truncate(decOrd) : decOrd;
            }
            else if (ordEl.ValueKind == JsonValueKind.String &&
                     decimal.TryParse(ordEl.GetString(), NumberStyles.Number, CultureInfo.InvariantCulture, out var parsedOrd))
            {
                ordinal = parsedOrd == decimal.Truncate(parsedOrd) ? decimal.Truncate(parsedOrd) : parsedOrd;
            }
        }

        string? epName = null;
        if (epEl.TryGetProperty("name", out var epNameEl) && epNameEl.ValueKind == JsonValueKind.String)
        {
            var rawName = epNameEl.GetString()?.Trim();
            if (!string.IsNullOrEmpty(rawName))
                epName = rawName;
        }

        var hls1080 = NormalizeStreamUrl(epEl, "hls_1080", requestUri);
        var hls720 = NormalizeStreamUrl(epEl, "hls_720", requestUri);
        var hls480 = NormalizeStreamUrl(epEl, "hls_480", requestUri);
        if (string.IsNullOrEmpty(hls1080) && string.IsNullOrEmpty(hls720) && string.IsNullOrEmpty(hls480) &&
            epEl.TryGetProperty("hls", out var hlsObj) && hlsObj.ValueKind == JsonValueKind.Object)
        {
            hls1080 = NormalizeStreamUrl(hlsObj, "fhd", requestUri) ?? NormalizeStreamUrl(hlsObj, "1080", requestUri);
            hls720 = NormalizeStreamUrl(hlsObj, "hd", requestUri) ?? NormalizeStreamUrl(hlsObj, "720", requestUri);
            hls480 = NormalizeStreamUrl(hlsObj, "sd", requestUri) ?? NormalizeStreamUrl(hlsObj, "480", requestUri);
        }

        episodes.Add(new MediaEpisodeDto(ordinal, epName, hls1080, hls720, hls480));
        fallbackIndex++;
    }

    if (episodes.Count == 0)
    {
        return (null, $"Release #{id} returned an empty episodes list (URL: {requestUri})", 404);
    }

    bool hasAnyPlayableStream = episodes.Any(ep =>
        !string.IsNullOrEmpty(ep.Hls1080) ||
        !string.IsNullOrEmpty(ep.Hls720) ||
        !string.IsNullOrEmpty(ep.Hls480));

    if (!hasAnyPlayableStream && string.IsNullOrEmpty(externalPlayer))
    {
        return (null, $"Release #{id} has {episodes.Count} episodes, but no HLS stream URLs (hls_1080/hls_720/hls_480) were found", 404);
    }

    episodes = episodes.OrderBy(e => e.Ordinal).ToList();

    var dto = new MediaReleaseDto(
        Id: id,
        Found: true,
        Demo: false,
        Name: new MediaReleaseNameDto(mainName!, string.IsNullOrWhiteSpace(englishName) ? null : englishName),
        ExternalPlayer: externalPlayer,
        Episodes: episodes
    );

    return (dto, null, 200);
}

static string? NormalizeStreamUrl(JsonElement epEl, string propertyName, Uri requestUri)
{
    if (!epEl.TryGetProperty(propertyName, out var prop) || prop.ValueKind != JsonValueKind.String)
        return null;

    return NormalizeHttpUrl(prop.GetString(), requestUri);
}

static string? NormalizeHttpUrl(string? rawUrl, Uri? baseUri = null)
{
    var raw = rawUrl?.Trim();
    if (string.IsNullOrEmpty(raw))
        return null;

    if (raw.StartsWith("//", StringComparison.Ordinal))
    {
        var scheme = baseUri?.Scheme ?? Uri.UriSchemeHttps;
        raw = $"{scheme}:{raw}";
    }
    else if (raw.StartsWith('/') && baseUri is not null)
    {
        raw = $"{baseUri.Scheme}://{baseUri.Authority}{raw}";
    }

    return Uri.TryCreate(raw, UriKind.Absolute, out var parsed) &&
           (parsed.Scheme == Uri.UriSchemeHttp || parsed.Scheme == Uri.UriSchemeHttps)
        ? parsed.ToString()
        : null;
}

app.MapGet("/api/player/kodik", async (
    string? shikiId,
    string? dub,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    var cleanId = NormalizeShikimoriId(shikiId);
    if (string.IsNullOrEmpty(cleanId))
    {
        return BuildPlayerNoticeHtml(
            "Kodik",
            "Неверный Shikimori ID",
            "Передайте корректный параметр shikiId для поиска релиза в Kodik.",
            400);
    }

    var tokenResult = await ResolveKodikTokenAsync(config, httpFactory, cache, excludedTokens: null, ct, probeShikiId: cleanId);
    if (string.IsNullOrEmpty(tokenResult.Token))
    {
        return BuildPlayerNoticeHtml(
            "Kodik",
            "Токен Kodik недоступен",
            "Не удалось получить рабочий токен Kodik (укажите MediaApi:KodikToken в appsettings.json или проверьте доступность KodikTokensRepoUrl).",
            404);
    }

    var rawDub = (dub ?? "").Trim();
    var dubFilter = rawDub.ToLowerInvariant();
    var cacheKey = $"player:kodik:{cleanId}:{dubFilter}";
    if (cache.TryGetValue(cacheKey, out string? cachedLink) && !string.IsNullOrEmpty(cachedLink))
    {
        return Results.Redirect(cachedLink);
    }

    var fetchResult = await ResolveKodikEntriesAsync(cleanId, tokenResult, config, httpFactory, cache, ct);
    if (!fetchResult.UpstreamOk)
    {
        return BuildPlayerNoticeHtml("Kodik", fetchResult.ErrorTitle, fetchResult.ErrorDetail, fetchResult.StatusCode);
    }

    if (fetchResult.Entries.Count == 0)
    {
        return BuildPlayerNoticeHtml(
            "Kodik",
            "Релиз не найден",
            $"Для Shikimori ID #{cleanId} не найдено доступных озвучек в базе Kodik.",
            404);
    }

    string? resolvedLink;
    if (!string.IsNullOrEmpty(dubFilter))
    {
        resolvedLink = fetchResult.Entries
            .FirstOrDefault(e => KodikEntryMatchesDub(e, dubFilter))
            ?.Link;

        if (string.IsNullOrEmpty(resolvedLink))
        {
            return BuildPlayerNoticeHtml(
                "Kodik",
                "Озвучка не найдена",
                $"Для Shikimori ID #{cleanId} озвучка «{rawDub}» не найдена в базе Kodik.",
                404);
        }
    }
    else
    {
        resolvedLink = fetchResult.Entries.FirstOrDefault()?.Link;
    }

    if (string.IsNullOrEmpty(resolvedLink))
    {
        return BuildPlayerNoticeHtml(
            "Kodik",
            "Ссылка на плеер не найдена",
            "Kodik вернул результаты без корректной ссылки на iframe.",
            404);
    }

    cache.Set(cacheKey, resolvedLink, TimeSpan.FromHours(3));
    return Results.Redirect(resolvedLink);
});

app.MapGet("/api/player/animevost", async (
    HttpContext httpContext,
    string? title,
    int? e,
    int? episode,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    httpContext.Response.Headers.CacheControl = "no-store";

    var trimmedTitle = (title ?? "").Trim();
    if (string.IsNullOrEmpty(trimmedTitle))
    {
        return BuildPlayerNoticeHtml(
            "AnimeVost",
            "Не указано название тайтла",
            "Передайте параметр title для поиска в AnimeVost.",
            400);
    }

    var requestedEpisode = Math.Max(1, e ?? episode ?? 1);
    var resolved = await ResolveAnimeVostEntryAsync(trimmedTitle, config, httpFactory, cache, ct);
    if (resolved.Entry is not null && resolved.Entry.Episodes.Count > 0)
    {
        return RenderAnimeVostEpisodeResult(resolved.Entry, requestedEpisode);
    }

    return BuildPlayerNoticeHtml(
        "AnimeVost",
        resolved.ErrorTitle,
        resolved.ErrorDetail,
        resolved.StatusCode,
        resolved.ExternalFrameUrl);
});

app.MapGet("/api/player/alloha", async (
    HttpContext httpContext,
    string? shikiId,
    string? kpId,
    string? imdbId,
    string? title,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct) =>
{
    httpContext.Response.Headers.CacheControl = "no-store";

    var token = (config["MediaApi:AllohaToken"] ?? "").Trim();
    if (string.IsNullOrEmpty(token))
    {
        return BuildPlayerNoticeHtml(
            "Alloha",
            "Токен Alloha не задан",
            "Укажите MediaApi:AllohaToken в appsettings.json для активации плеера Alloha.",
            404);
    }

    var cleanId = NormalizeShikimoriId(shikiId);
    var cleanKp = NormalizeKinopoiskId(kpId);
    var cleanImdb = NormalizeImdbId(imdbId);
    var cleanTitle = NormalizePlayerQueryTitle(title);

    if (string.IsNullOrEmpty(cleanKp) && string.IsNullOrEmpty(cleanImdb) &&
        string.IsNullOrEmpty(cleanId) && string.IsNullOrEmpty(cleanTitle))
    {
        return BuildPlayerNoticeHtml(
            "Alloha",
            "Недостаточно данных для поиска",
            "Передайте kpId, imdbId, shikiId или title для поиска в базе Alloha.",
            400);
    }

    var resolved = await ResolveAllohaEntryAsync(cleanKp, cleanImdb, cleanId, cleanTitle, token, config, httpFactory, cache, ct);
    if (!string.IsNullOrEmpty(resolved.IframeUrl))
    {
        return Results.Redirect(resolved.IframeUrl);
    }

    return BuildPlayerNoticeHtml("Alloha", resolved.ErrorTitle, resolved.ErrorDetail, resolved.StatusCode);
});

app.MapGet("/api/player/aniboom", async (
    HttpContext httpContext,
    string? shikiId,
    string? title,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    ILoggerFactory loggerFactory,
    CancellationToken ct) =>
{
    httpContext.Response.Headers.CacheControl = "no-store";

    var aniboomEnabled = config.GetValue<bool?>("MediaApi:AniboomEnabled") ?? true;
    if (!aniboomEnabled)
    {
        return BuildPlayerNoticeHtml(
            "Aniboom",
            "Источник Aniboom отключён",
            "Установите MediaApi:AniboomEnabled = true в appsettings.json для использования Aniboom.",
            404);
    }

    var cleanId = NormalizeShikimoriId(shikiId);
    var cleanTitle = NormalizePlayerQueryTitle(title);

    if (string.IsNullOrEmpty(cleanId) && string.IsNullOrEmpty(cleanTitle))
    {
        return BuildPlayerNoticeHtml(
            "Aniboom",
            "Не указан тайтл",
            "Передайте shikiId или title для поиска релиза в Aniboom.",
            400);
    }

    var logger = loggerFactory.CreateLogger("AniboomResolver");
    var resolved = await ResolveAniboomEntryAsync(cleanId, cleanTitle, config, httpFactory, cache, ct, logger);
    if (!string.IsNullOrEmpty(resolved.IframeUrl))
    {
        if (Uri.TryCreate(resolved.IframeUrl, UriKind.Absolute, out var embedUri) &&
            !embedUri.IsLoopback &&
            embedUri.Host.Contains("aniboom.", StringComparison.OrdinalIgnoreCase))
        {
            var extractedHls = await TryExtractAniboomHlsFromEmbedAsync(embedUri, httpFactory, ct, logger);
            if (!string.IsNullOrEmpty(extractedHls))
            {
                var refererForCdn = $"{embedUri.Scheme}://{embedUri.Authority}/";
                var proxiedHls = $"/api/hls-proxy?url={Uri.EscapeDataString(extractedHls)}&ref={Uri.EscapeDataString(refererForCdn)}";
                return Results.Content(BuildAniboomHlsPlayerHtml(cleanTitle, proxiedHls), "text/html; charset=utf-8");
            }
        }

        return Results.Redirect(resolved.IframeUrl);
    }

    return BuildPlayerNoticeHtml("Aniboom", resolved.ErrorTitle, resolved.ErrorDetail, resolved.StatusCode);
});

app.MapGet("/api/hls-proxy", async (
    HttpContext httpContext,
    string? url,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    CancellationToken ct) =>
{
    var refParam = httpContext.Request.Query["ref"].FirstOrDefault();
    if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var targetUri))
    {
        return Results.BadRequest(new { error = "Invalid HLS target URL" });
    }

    if (targetUri.Scheme != Uri.UriSchemeHttp && targetUri.Scheme != Uri.UriSchemeHttps)
    {
        return Results.BadRequest(new { error = "Only HTTP/HTTPS URLs are allowed" });
    }

    if (!IsAllowedHlsCdnHost(targetUri.Host, config))
    {
        return Results.Json(new { error = $"CDN host '{targetUri.Host}' is not in MediaApi:HlsProxyAllowedDomains" }, statusCode: 403);
    }

    var hostCheck = await CheckPublicHostAsync(targetUri.Host, ct);
    if (hostCheck != HostCheckResult.Allowed)
    {
        return Results.BadRequest(new { error = "Private, local, or unreachable CDN host blocked" });
    }

    var refererHeader = $"{targetUri.Scheme}://{targetUri.Authority}/";
    var originHeader = $"{targetUri.Scheme}://{targetUri.Authority}";
    if (!string.IsNullOrWhiteSpace(refParam) &&
        Uri.TryCreate(refParam.Trim(), UriKind.Absolute, out var refUri) &&
        (refUri.Scheme == Uri.UriSchemeHttp || refUri.Scheme == Uri.UriSchemeHttps) &&
        IsAllowedHlsCdnHost(refUri.Host, config))
    {
        refererHeader = $"{refUri.Scheme}://{refUri.Authority}/";
        originHeader = $"{refUri.Scheme}://{refUri.Authority}";
    }

    var client = httpFactory.CreateClient("HlsProxyClient");
    using var req = new HttpRequestMessage(HttpMethod.Get, targetUri);
    req.Headers.TryAddWithoutValidation("Accept", "*/*");
    req.Headers.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
    req.Headers.TryAddWithoutValidation("Referer", refererHeader);
    req.Headers.TryAddWithoutValidation("Origin", originHeader);

    if (httpContext.Request.Headers.TryGetValue("Range", out var rangeValues) && !string.IsNullOrWhiteSpace(rangeValues))
    {
        req.Headers.TryAddWithoutValidation("Range", rangeValues.ToString());
    }

    try
    {
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        if (!resp.IsSuccessStatusCode && resp.StatusCode != HttpStatusCode.PartialContent)
        {
            return Results.Json(new
            {
                error = $"Upstream CDN returned HTTP {(int)resp.StatusCode}",
                host = targetUri.Host
            }, statusCode: (int)resp.StatusCode is >= 400 and < 600 ? (int)resp.StatusCode : 502);
        }

        var contentType = resp.Content.Headers.ContentType?.ToString() ?? "";
        bool isPlaylist = contentType.Contains("mpegurl", StringComparison.OrdinalIgnoreCase) ||
                          targetUri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase);

        if (isPlaylist)
        {
            var rawManifest = await resp.Content.ReadAsStringAsync(ct);
            var rewritten = RewriteHlsManifest(rawManifest, targetUri, refererHeader);
            httpContext.Response.Headers.CacheControl = "no-store";
            return Results.Content(rewritten, "application/vnd.apple.mpegurl; charset=utf-8");
        }

        httpContext.Response.StatusCode = (int)resp.StatusCode;
        httpContext.Response.ContentType = string.IsNullOrWhiteSpace(contentType) ? "video/mp2t" : contentType;
        if (resp.Content.Headers.ContentLength.HasValue)
        {
            httpContext.Response.ContentLength = resp.Content.Headers.ContentLength.Value;
        }
        if (resp.Headers.TryGetValues("Accept-Ranges", out var ar))
        {
            httpContext.Response.Headers["Accept-Ranges"] = ar.ToArray();
        }
        if (resp.Content.Headers.TryGetValues("Content-Range", out var cr))
        {
            httpContext.Response.Headers["Content-Range"] = cr.ToArray();
        }

        await using var upstreamStream = await resp.Content.ReadAsStreamAsync(ct);
        await upstreamStream.CopyToAsync(httpContext.Response.Body, ct);
        return Results.Empty;
    }
    catch (OperationCanceledException)
    {
        return Results.Json(new { error = "Upstream CDN timed out" }, statusCode: 504);
    }
    catch (Exception ex)
    {
        return Results.Json(new { error = $"HLS proxy error: {ex.Message}" }, statusCode: 502);
    }
});

app.MapGet("/api/player/availability", async (
    HttpContext httpContext,
    string? shikiId,
    string? title,
    string? kpId,
    string? imdbId,
    string? status,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    ILoggerFactory loggerFactory,
    CancellationToken ct) =>
{
    httpContext.Response.Headers.CacheControl = "no-store";

    var cleanId = NormalizeShikimoriId(shikiId);
    var cleanKp = NormalizeKinopoiskId(kpId);
    var cleanImdb = NormalizeImdbId(imdbId);
    var trimmedTitle = NormalizePlayerQueryTitle(title);

    if (IsAnnouncedStatus(status) || HasCachedAnnouncedStatus(cache, cleanId))
    {
        var announcedSources = new Dictionary<string, SourceAvailabilityStatusDto>(StringComparer.Ordinal)
        {
            ["kodik-all"] = new(false, true, "announced"),
            ["kodik-2x2"] = new(false, true, "announced"),
            ["kodik-anidub"] = new(false, true, "announced"),
            ["kodik-banda"] = new(false, true, "announced"),
            ["kodik-jam"] = new(false, true, "announced"),
            ["alloha"] = new(false, true, "announced"),
            ["aniboom"] = new(false, true, "announced"),
            ["animevost-direct"] = new(false, true, "announced")
        };
        return Results.Ok(new PlayerAvailabilityDto(
            KodikAll: false,
            Kodik2x2: false,
            KodikAnidub: false,
            KodikBanda: false,
            KodikJam: false,
            Alloha: false,
            Aniboom: false,
            AnimevostDirect: false,
            Sources: announcedSources
        ));
    }

    var allohaToken = (config["MediaApi:AllohaToken"] ?? "").Trim();
    var aniboomEnabled = config.GetValue<bool?>("MediaApi:AniboomEnabled") ?? true;
    var hasAllohaToken = !string.IsNullOrEmpty(allohaToken);

    var cacheKey = $"player:availability:v3:{cleanId}:{cleanKp}:{cleanImdb}:{trimmedTitle.ToLowerInvariant()}:{(hasAllohaToken ? 1 : 0)}:{(aniboomEnabled ? 1 : 0)}";
    if (!string.IsNullOrEmpty(cleanId) &&
        !string.IsNullOrEmpty(trimmedTitle) &&
        cache.TryGetValue(cacheKey, out PlayerAvailabilityDto? cachedAvailability) &&
        cachedAvailability is not null)
    {
        return Results.Ok(cachedAvailability);
    }

    using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
    timeoutCts.CancelAfter(TimeSpan.FromSeconds(10));
    var checkCt = timeoutCts.Token;

    KodikTokenResolveResult tokenResult;
    try
    {
        tokenResult = await ResolveKodikTokenAsync(config, httpFactory, cache, excludedTokens: null, checkCt, probeShikiId: cleanId);
    }
    catch
    {
        tokenResult = new KodikTokenResolveResult(null, false, false);
    }

    Task<KodikResolveResult> kodikTask;
    if (string.IsNullOrEmpty(cleanId))
    {
        kodikTask = Task.FromResult(new KodikResolveResult([], false, 400, "", ""));
    }
    else if (!tokenResult.UpstreamOk)
    {
        kodikTask = Task.FromResult(new KodikResolveResult([], false, 502, "", ""));
    }
    else if (string.IsNullOrEmpty(tokenResult.Token))
    {
        kodikTask = Task.FromResult(new KodikResolveResult([], true, 404, "", ""));
    }
    else
    {
        kodikTask = SafeResolveKodikEntriesAsync(cleanId, tokenResult, config, httpFactory, cache, checkCt);
    }

    Task<AnimeVostResolveResult> animeVostTask = !string.IsNullOrEmpty(trimmedTitle)
        ? SafeResolveAnimeVostEntryAsync(trimmedTitle, config, httpFactory, cache, checkCt)
        : Task.FromResult(new AnimeVostResolveResult(null, false, 400, "", "", null));

    Task<IframePlayerResolveResult> allohaTask;
    if (!hasAllohaToken)
    {
        allohaTask = Task.FromResult(new IframePlayerResolveResult(null, true, 404, "Токен Alloha не задан", "token_missing"));
    }
    else if (string.IsNullOrEmpty(cleanKp) && string.IsNullOrEmpty(cleanImdb) &&
             string.IsNullOrEmpty(cleanId) && string.IsNullOrEmpty(trimmedTitle))
    {
        allohaTask = Task.FromResult(new IframePlayerResolveResult(null, false, 400, "Нет идентификаторов", "missing_identifiers"));
    }
    else
    {
        allohaTask = SafeResolveAllohaEntryAsync(cleanKp, cleanImdb, cleanId, trimmedTitle, allohaToken, config, httpFactory, cache, checkCt);
    }

    var aniboomLogger = loggerFactory.CreateLogger("AniboomAvailability");
    Task<IframePlayerResolveResult> aniboomTask;
    if (!aniboomEnabled)
    {
        aniboomTask = Task.FromResult(new IframePlayerResolveResult(null, true, 404, "Aniboom отключён", "disabled"));
    }
    else if (string.IsNullOrEmpty(cleanId) && string.IsNullOrEmpty(trimmedTitle))
    {
        aniboomTask = Task.FromResult(new IframePlayerResolveResult(null, false, 400, "Нет идентификаторов", "missing_identifiers"));
    }
    else
    {
        aniboomTask = SafeResolveAniboomEntryAsync(cleanId, trimmedTitle, config, httpFactory, cache, checkCt, aniboomLogger);
    }

    await Task.WhenAll(kodikTask, animeVostTask, allohaTask, aniboomTask);

    var kodik = kodikTask.Result;
    var animeVost = animeVostTask.Result;
    var alloha = allohaTask.Result;
    var aniboom = aniboomTask.Result;

    bool kodikChecked = !string.IsNullOrEmpty(cleanId) && tokenResult.UpstreamOk && kodik.UpstreamOk;
    bool? kodikAll = null, kodik2x2 = null, kodikAnidub = null, kodikBanda = null, kodikJam = null;
    string? kodikReason = null;

    if (string.IsNullOrEmpty(cleanId))
    {
        kodikReason = "missing_shiki_id";
    }
    else if (!tokenResult.UpstreamOk || !kodik.UpstreamOk)
    {
        kodikReason = "upstream_unavailable";
    }
    else if (string.IsNullOrEmpty(tokenResult.Token))
    {
        kodikAll = kodik2x2 = kodikAnidub = kodikBanda = kodikJam = false;
        kodikReason = "no_working_token";
    }
    else
    {
        var kodikEntries = kodik.Entries;
        kodikAll = kodikEntries.Count > 0;
        kodik2x2 = kodikEntries.Any(e => KodikEntryMatchesDub(e, "2x2"));
        kodikAnidub = kodikEntries.Any(e => KodikEntryMatchesDub(e, "anidub"));
        kodikBanda = kodikEntries.Any(e => KodikEntryMatchesDub(e, "студийная банда"));
        kodikJam = kodikEntries.Any(e => KodikEntryMatchesDub(e, "jam club"));
    }

    bool avChecked = !string.IsNullOrEmpty(trimmedTitle) && animeVost.UpstreamOk;
    bool? avAvailable = avChecked
        ? animeVost.Entry is not null && animeVost.Entry.Episodes.Count > 0
        : null;
    string? avReason = string.IsNullOrEmpty(trimmedTitle)
        ? "missing_title"
        : (!animeVost.UpstreamOk ? "upstream_unavailable" : (avAvailable == true ? null : "episodes_not_found"));

    bool allohaChecked = !hasAllohaToken || !string.IsNullOrEmpty(cleanKp) || !string.IsNullOrEmpty(cleanImdb) || !string.IsNullOrEmpty(cleanId) || !string.IsNullOrEmpty(trimmedTitle);
    bool allohaAvailable = !string.IsNullOrEmpty(alloha.IframeUrl);
    string? allohaReason = !hasAllohaToken
        ? "token_missing"
        : (allohaAvailable ? null : (!alloha.UpstreamOk ? "upstream_unavailable" : "not_found"));

    bool aniboomChecked = !aniboomEnabled || ((!string.IsNullOrEmpty(cleanId) || !string.IsNullOrEmpty(trimmedTitle)) && aniboom.UpstreamOk);
    bool? aniboomAvailable = !aniboomEnabled
        ? false
        : (aniboomChecked ? !string.IsNullOrEmpty(aniboom.IframeUrl) : null);
    string? aniboomReason = !aniboomEnabled
        ? "disabled"
        : (!aniboomChecked ? "upstream_unavailable" : (aniboomAvailable == true ? null : "not_found"));

    var sources = new Dictionary<string, SourceAvailabilityStatusDto>(StringComparer.Ordinal)
    {
        ["kodik-all"] = new(kodikAll, kodikChecked, kodikAll == false ? (kodikReason ?? "not_found") : kodikReason),
        ["kodik-2x2"] = new(kodik2x2, kodikChecked, kodik2x2 == false ? (kodikReason ?? "dub_not_found") : kodikReason),
        ["kodik-anidub"] = new(kodikAnidub, kodikChecked, kodikAnidub == false ? (kodikReason ?? "dub_not_found") : kodikReason),
        ["kodik-banda"] = new(kodikBanda, kodikChecked, kodikBanda == false ? (kodikReason ?? "dub_not_found") : kodikReason),
        ["kodik-jam"] = new(kodikJam, kodikChecked, kodikJam == false ? (kodikReason ?? "dub_not_found") : kodikReason),
        ["alloha"] = new(allohaAvailable, allohaChecked, allohaReason),
        ["aniboom"] = new(aniboomAvailable, aniboomChecked, aniboomReason),
        ["animevost-direct"] = new(avAvailable, avChecked, avReason)
    };

    var availability = new PlayerAvailabilityDto(
        KodikAll: kodikAll,
        Kodik2x2: kodik2x2,
        KodikAnidub: kodikAnidub,
        KodikBanda: kodikBanda,
        KodikJam: kodikJam,
        Alloha: allohaAvailable,
        Aniboom: aniboomAvailable,
        AnimevostDirect: avAvailable,
        Sources: sources
    );

    if (kodikChecked && avChecked && aniboomChecked &&
        (!hasAllohaToken || alloha.UpstreamOk))
    {
        cache.Set(cacheKey, availability, TimeSpan.FromHours(2));
    }

    return Results.Ok(availability);
});

static async Task<IframePlayerResolveResult> SafeResolveAllohaEntryAsync(
    string cleanKp,
    string cleanImdb,
    string cleanId,
    string cleanTitle,
    string token,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct)
{
    try
    {
        return await ResolveAllohaEntryAsync(cleanKp, cleanImdb, cleanId, cleanTitle, token, config, httpFactory, cache, ct);
    }
    catch
    {
        return new IframePlayerResolveResult(null, false, 502, "Ошибка Alloha", "Не удалось проверить доступность Alloha.");
    }
}

static async Task<IframePlayerResolveResult> SafeResolveAniboomEntryAsync(
    string cleanId,
    string cleanTitle,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct,
    ILogger? logger = null)
{
    try
    {
        return await ResolveAniboomEntryAsync(cleanId, cleanTitle, config, httpFactory, cache, ct, logger);
    }
    catch (Exception ex)
    {
        logger?.LogWarning(ex, "[Aniboom] Unexpected exception during availability check for shikiId={ShikiId}, title='{Title}'", cleanId, cleanTitle);
        return new IframePlayerResolveResult(null, false, 502, "Ошибка Aniboom", "Не удалось проверить доступность Aniboom.");
    }
}

static async Task<IframePlayerResolveResult> ResolveAllohaEntryAsync(
    string cleanKp,
    string cleanImdb,
    string cleanId,
    string cleanTitle,
    string token,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct)
{
    var cacheKey = $"player:alloha:v1:{cleanKp}:{cleanImdb}:{cleanId}:{cleanTitle.ToLowerInvariant()}";
    if (cache.TryGetValue(cacheKey, out string? cachedUrl) && !string.IsNullOrEmpty(cachedUrl))
    {
        return new IframePlayerResolveResult(cachedUrl, true, 200, "", "");
    }

    var searchUrls = GetConfiguredUrlCandidates(
        config,
        "MediaApi:AllohaSearchUrl",
        "MediaApi:AllohaFallbackUrls",
        "https://api.alloha.tv/");

    var queries = new List<(string ParamName, string ParamValue)>();
    if (!string.IsNullOrEmpty(cleanKp)) queries.Add(("kp", cleanKp));
    if (!string.IsNullOrEmpty(cleanImdb)) queries.Add(("imdb", cleanImdb));
    if (!string.IsNullOrEmpty(cleanId)) queries.Add(("shiki", cleanId));
    if (!string.IsNullOrEmpty(cleanTitle)) queries.Add(("name", cleanTitle));

    var client = httpFactory.CreateClient("PlayerProxyClient");
    bool anyUpstreamSuccess = false;
    int lastStatusCode = 404;
    string lastErrorTitle = "Релиз не найден в Alloha";
    string lastErrorDetail = "Для выбранного аниме не найден плеер в базе Alloha.";

    foreach (var baseUrlStr in searchUrls)
    {
        if (!Uri.TryCreate(baseUrlStr, UriKind.Absolute, out _))
            continue;

        bool hostFailed = false;
        foreach (var (paramName, paramValue) in queries)
        {
            var sep = baseUrlStr.Contains('?') ? "&" : "?";
            var requestUrl = $"{baseUrlStr}{sep}token={Uri.EscapeDataString(token)}&{paramName}={Uri.EscapeDataString(paramValue)}";
            if (!Uri.TryCreate(requestUrl, UriKind.Absolute, out var requestUri))
                continue;

            try
            {
                using var resp = await client.GetAsync(requestUri, ct);
                if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    return new IframePlayerResolveResult(
                        null,
                        true,
                        404,
                        "Неверный токен Alloha",
                        "Сервер Alloha отклонил указанный MediaApi:AllohaToken.");
                }

                if ((int)resp.StatusCode >= 500)
                {
                    lastStatusCode = 502;
                    lastErrorTitle = $"Ошибка Alloha API (HTTP {(int)resp.StatusCode})";
                    lastErrorDetail = "Сервер Alloha временно недоступен.";
                    hostFailed = true;
                    break;
                }

                if (resp.StatusCode == HttpStatusCode.NotFound)
                {
                    anyUpstreamSuccess = true;
                    continue;
                }

                if (!resp.IsSuccessStatusCode)
                {
                    anyUpstreamSuccess = true;
                    continue;
                }

                anyUpstreamSuccess = true;
                var raw = await resp.Content.ReadAsStringAsync(ct);
                if (string.IsNullOrWhiteSpace(raw))
                    continue;

                using var doc = JsonDocument.Parse(raw);
                if (IsAllohaTokenError(doc.RootElement))
                {
                    return new IframePlayerResolveResult(
                        null,
                        true,
                        404,
                        "Неверный токен Alloha",
                        "Alloha API сообщил о недействительном токене.");
                }

                var iframeUrl = ExtractAllohaIframeUrl(doc.RootElement, cleanTitle, requestUri);
                if (!string.IsNullOrEmpty(iframeUrl))
                {
                    cache.Set(cacheKey, iframeUrl, TimeSpan.FromHours(8));
                    return new IframePlayerResolveResult(iframeUrl, true, 200, "", "");
                }
            }
            catch (OperationCanceledException)
            {
                lastStatusCode = 504;
                lastErrorTitle = "Таймаут запроса к Alloha";
                lastErrorDetail = "Сервер Alloha не ответил вовремя.";
                hostFailed = true;
                break;
            }
            catch (JsonException)
            {
                anyUpstreamSuccess = true;
            }
            catch (Exception ex)
            {
                lastStatusCode = 502;
                lastErrorTitle = "Ошибка сети при запросе к Alloha";
                lastErrorDetail = ex.Message;
                hostFailed = true;
                break;
            }
        }

        if (hostFailed)
            continue;
    }

    return new IframePlayerResolveResult(null, anyUpstreamSuccess, anyUpstreamSuccess ? 404 : lastStatusCode, lastErrorTitle, lastErrorDetail);
}

static string? ExtractJsonTrimmedString(JsonElement obj, string propName)
{
    if (obj.ValueKind == JsonValueKind.Object &&
        obj.TryGetProperty(propName, out var prop) &&
        prop.ValueKind == JsonValueKind.String)
    {
        var s = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }
    return null;
}

static bool IsAllohaTokenError(JsonElement root)
{
    if (root.ValueKind != JsonValueKind.Object)
        return false;

    if (root.TryGetProperty("status", out var st) && st.ValueKind == JsonValueKind.String &&
        string.Equals(st.GetString(), "error", StringComparison.OrdinalIgnoreCase))
    {
        var errInfo = ExtractJsonTrimmedString(root, "error_info") ?? ExtractJsonTrimmedString(root, "message") ?? ExtractJsonTrimmedString(root, "error") ?? "";
        if (errInfo.Contains("token", StringComparison.OrdinalIgnoreCase) ||
            errInfo.Contains("токен", StringComparison.OrdinalIgnoreCase) ||
            errInfo.Contains("auth", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }
    }

    return false;
}

static string? ExtractAllohaIframeUrl(JsonElement root, string? titleHint, Uri baseUri)
{
    if (root.ValueKind != JsonValueKind.Object)
        return null;

    if (root.TryGetProperty("data", out var dataEl))
    {
        if (dataEl.ValueKind == JsonValueKind.Object)
        {
            var direct = ExtractUrlFieldFromJsonObject(dataEl, baseUri, "iframe", "iframe_url", "embed", "embed_url", "player", "link", "url");
            if (!string.IsNullOrEmpty(direct))
                return direct;
        }
        else if (dataEl.ValueKind == JsonValueKind.Array)
        {
            var fromArr = PickBestIframeFromJsonArray(dataEl, titleHint, null, baseUri);
            if (!string.IsNullOrEmpty(fromArr))
                return fromArr;
        }
    }

    foreach (var arrName in new[] { "results", "list", "items" })
    {
        if (root.TryGetProperty(arrName, out var arrEl) && arrEl.ValueKind == JsonValueKind.Array)
        {
            var fromArr = PickBestIframeFromJsonArray(arrEl, titleHint, null, baseUri);
            if (!string.IsNullOrEmpty(fromArr))
                return fromArr;
        }
    }

    return ExtractUrlFieldFromJsonObject(root, baseUri, "iframe", "iframe_url", "embed", "embed_url", "player", "link", "url");
}

static async Task<IframePlayerResolveResult> ResolveAniboomEntryAsync(
    string cleanId,
    string cleanTitle,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct,
    ILogger? logger = null)
{
    var cacheKey = $"player:aniboom:v2:{cleanId}:{cleanTitle.ToLowerInvariant()}";
    if (cache.TryGetValue(cacheKey, out IframePlayerResolveResult? cachedRes) && cachedRes is not null)
    {
        return cachedRes;
    }

    var titleCandidates = new List<string>();
    if (!string.IsNullOrWhiteSpace(cleanTitle))
        titleCandidates.Add(cleanTitle.Trim());

    // Enrich missing/alternative titles from Shikimori / external metadata if helpful
    if (string.IsNullOrWhiteSpace(cleanTitle) && !string.IsNullOrEmpty(cleanId))
    {
        var shikiClient = httpFactory.CreateClient("ShikimoriClient");
        var shikiItem = await FetchShikimoriByIdAsync(shikiClient, cleanId, ct);
        if (shikiItem is not null)
        {
            foreach (var t in new[] { shikiItem.Title, shikiItem.OriginalTitle })
            {
                if (!string.IsNullOrWhiteSpace(t) && !titleCandidates.Contains(t.Trim(), StringComparer.OrdinalIgnoreCase))
                    titleCandidates.Add(t.Trim());
            }
        }
    }

    var primaryQueryTitle = titleCandidates.FirstOrDefault() ?? "";

    var searchUrls = GetConfiguredUrlCandidates(
        config,
        "MediaApi:AniboomSearchUrl",
        "MediaApi:AniboomFallbackUrls",
        "https://aniboom.one/");

    var client = httpFactory.CreateClient("PlayerProxyClient");
    bool anyUpstreamSuccess = false;
    int lastStatusCode = 404;
    string lastErrorTitle = "Релиз не найден в Aniboom";
    string lastErrorDetail = "Для выбранного аниме не найден плеер Aniboom.";
    string? lastDiagReason = null;

    var queriesToTry = titleCandidates.Count > 0
        ? titleCandidates.Take(2).ToList()
        : new List<string> { "" };

    foreach (var baseUrlStr in searchUrls)
    {
        bool hostTimedOutOrErrored = false;
        foreach (var queryTitle in queriesToTry)
        {
            var candidateRequests = BuildAniboomCandidateUrls(baseUrlStr, cleanId, queryTitle);
            foreach (var requestUri in candidateRequests)
            {
                var refererBase = $"{requestUri.Scheme}://{requestUri.Authority}/";
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Get, requestUri);
                    req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                    req.Headers.Accept.Clear();
                    req.Headers.TryAddWithoutValidation("Accept", "application/json, text/html, application/xhtml+xml;q=0.9, */*;q=0.8");
                    req.Headers.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
                    req.Headers.TryAddWithoutValidation("Referer", refererBase);

                    using var resp = await client.SendAsync(req, ct);
                    if ((int)resp.StatusCode >= 500)
                    {
                        lastStatusCode = 502;
                        lastErrorTitle = $"Ошибка Aniboom (HTTP {(int)resp.StatusCode})";
                        lastErrorDetail = "Сервер Aniboom временно недоступен.";
                        lastDiagReason = $"HTTP {(int)resp.StatusCode} from {requestUri}";
                        hostTimedOutOrErrored = true;
                        break;
                    }

                    if (!resp.IsSuccessStatusCode)
                    {
                        lastDiagReason = $"HTTP {(int)resp.StatusCode} from {requestUri}";
                        continue;
                    }

                    var raw = await resp.Content.ReadAsStringAsync(ct);
                    var contentType = resp.Content.Headers.ContentType?.MediaType;
                    var iframeUrl = ExtractAniboomIframeUrl(raw, contentType, cleanId, queryTitle, requestUri);
                    if (!string.IsNullOrEmpty(iframeUrl))
                    {
                        var okResult = new IframePlayerResolveResult(iframeUrl, true, 200, "", "");
                        cache.Set(cacheKey, okResult, TimeSpan.FromHours(8));
                        return okResult;
                    }

                    // Only count as confirmed "not found" if response was genuine JSON or search results page
                    var trimmedBody = raw.TrimStart();
                    if ((!string.IsNullOrEmpty(contentType) && contentType.Contains("json", StringComparison.OrdinalIgnoreCase)) ||
                        trimmedBody.StartsWith('{') ||
                        trimmedBody.StartsWith('['))
                    {
                        anyUpstreamSuccess = true;
                    }

                    lastDiagReason = $"200 OK from {requestUri}, but no valid iframe/embed found";
                }
                catch (OperationCanceledException)
                {
                    lastStatusCode = 504;
                    lastErrorTitle = "Таймаут запроса к Aniboom";
                    lastErrorDetail = "Сервер Aniboom не ответил вовремя.";
                    lastDiagReason = $"Timeout requesting {requestUri}";
                    hostTimedOutOrErrored = true;
                    break;
                }
                catch (Exception ex)
                {
                    lastStatusCode = 502;
                    lastErrorTitle = "Ошибка сети при запросе к Aniboom";
                    lastErrorDetail = ex.Message;
                    lastDiagReason = $"Network error requesting {requestUri}: {ex.Message}";
                    hostTimedOutOrErrored = true;
                    break;
                }
            }

            if (hostTimedOutOrErrored)
                break;
        }
    }

    // Secondary resolver via AnimeGO catalog (real source of aniboom.one/embed/{id} links)
    var configuredAnimeGo = config.GetSection("MediaApi:AnimeGoUrls").Get<string[]>();
    bool hasPrimaryLoopback = Uri.TryCreate(searchUrls.FirstOrDefault(), UriKind.Absolute, out var firstUri) && firstUri.IsLoopback;
    if ((configuredAnimeGo is { Length: > 0 } || !hasPrimaryLoopback))
    {
        if (titleCandidates.Count < 2 && !string.IsNullOrEmpty(cleanId))
        {
            var meta = await ExternalMetadataService.GetMergedAsync(cleanId, cleanTitle, config, httpFactory, cache, ct);
            foreach (var alt in new[] { meta.TitleRomaji, meta.TitleEnglish }.Concat(meta.Synonyms ?? []))
            {
                if (!string.IsNullOrWhiteSpace(alt) && !titleCandidates.Contains(alt.Trim(), StringComparer.OrdinalIgnoreCase))
                    titleCandidates.Add(alt.Trim());
            }
        }

        var animeGoUrls = (configuredAnimeGo is { Length: > 0 })
            ? configuredAnimeGo.Where(u => !string.IsNullOrWhiteSpace(u)).Select(u => u.Trim()).ToArray()
            : ["https://animego.org", "https://animego.me"];

        var agResult = await TryResolveAniboomViaAnimeGoAsync(
            client, animeGoUrls, titleCandidates, ct);
        if (!string.IsNullOrEmpty(agResult.IframeUrl))
        {
            var okResult = new IframePlayerResolveResult(agResult.IframeUrl, true, 200, "", "");
            cache.Set(cacheKey, okResult, TimeSpan.FromHours(8));
            return okResult;
        }

        if (agResult.ConfirmedNotFound)
        {
            anyUpstreamSuccess = true;
        }
        if (!string.IsNullOrEmpty(agResult.DiagReason))
        {
            lastDiagReason = agResult.DiagReason;
        }
    }

    var finalStatus = anyUpstreamSuccess ? 404 : lastStatusCode;
    logger?.LogWarning(
        "[Aniboom] Player not resolved for shikiId={ShikiId}, title='{Title}' (status={Status}): {Reason}",
        cleanId,
        primaryQueryTitle,
        finalStatus,
        lastDiagReason ?? "No search URLs matched");

    var failResult = new IframePlayerResolveResult(null, anyUpstreamSuccess, finalStatus, lastErrorTitle, lastErrorDetail);
    // Short cache (90 seconds) on empty or error result so transient issues recover quickly
    cache.Set(cacheKey, failResult, TimeSpan.FromSeconds(90));
    return failResult;
}

static async Task<(string? IframeUrl, bool ConfirmedNotFound, string? DiagReason)> TryResolveAniboomViaAnimeGoAsync(
    HttpClient client,
    IReadOnlyList<string> animeGoBaseUrls,
    IReadOnlyList<string> titleCandidates,
    CancellationToken ct)
{
    if (titleCandidates.Count == 0)
        return (null, false, "Missing title for AnimeGO lookup");

    string? lastDiag = null;
    bool confirmedEmptyCatalog = false;

    foreach (var rawBase in animeGoBaseUrls)
    {
        var baseUrl = rawBase.TrimEnd('/');
        if (!Uri.TryCreate(baseUrl, UriKind.Absolute, out var baseUri))
            continue;

        bool siteErrored = false;
        foreach (var q in titleCandidates.Take(2))
        {
            var searchUrl = $"{baseUrl}/search/anime?q={Uri.EscapeDataString(q)}";
            if (!Uri.TryCreate(searchUrl, UriKind.Absolute, out var searchUri))
                continue;

            try
            {
                using var searchReq = new HttpRequestMessage(HttpMethod.Get, searchUri);
                searchReq.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                searchReq.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
                searchReq.Headers.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
                searchReq.Headers.TryAddWithoutValidation("Referer", $"{baseUri.Scheme}://{baseUri.Authority}/");

                using var searchResp = await client.SendAsync(searchReq, ct);
                if (!searchResp.IsSuccessStatusCode)
                {
                    lastDiag = $"AnimeGO search HTTP {(int)searchResp.StatusCode} ({searchUri})";
                    if ((int)searchResp.StatusCode is 403 or >= 500)
                    {
                        siteErrored = true;
                        break;
                    }
                    continue;
                }

                var html = await searchResp.Content.ReadAsStringAsync(ct);
                if (string.IsNullOrWhiteSpace(html) ||
                    html.Contains("cf-browser-verification", StringComparison.OrdinalIgnoreCase) ||
                    html.Contains("Just a moment...", StringComparison.OrdinalIgnoreCase))
                {
                    lastDiag = $"AnimeGO returned challenge/empty page ({searchUri})";
                    siteErrored = true;
                    break;
                }

                var matched = PickBestAnimeGoCandidate(html, titleCandidates);
                if (matched is null)
                {
                    confirmedEmptyCatalog = true;
                    lastDiag = $"AnimeGO had no matching anime for '{q}'";
                    continue;
                }

                var playerEndpoint = $"{baseUrl}/anime/{matched.Value.Id}/player?_allow=true";
                if (!Uri.TryCreate(playerEndpoint, UriKind.Absolute, out var playerUri))
                    continue;

                using var playerReq = new HttpRequestMessage(HttpMethod.Get, playerUri);
                playerReq.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
                playerReq.Headers.TryAddWithoutValidation("Accept", "application/json, text/javascript, */*; q=0.01");
                playerReq.Headers.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
                playerReq.Headers.TryAddWithoutValidation("X-Requested-With", "XMLHttpRequest");
                playerReq.Headers.TryAddWithoutValidation("Referer", $"{baseUrl}{matched.Value.RelPath}");

                using var playerResp = await client.SendAsync(playerReq, ct);
                if (!playerResp.IsSuccessStatusCode)
                {
                    lastDiag = $"AnimeGO player endpoint HTTP {(int)playerResp.StatusCode} ({playerUri})";
                    continue;
                }

                var playerRaw = await playerResp.Content.ReadAsStringAsync(ct);
                var extracted = ExtractAniboomUrlFromAnimeGoPlayer(playerRaw, baseUri);
                if (!string.IsNullOrEmpty(extracted))
                {
                    return (extracted, true, null);
                }

                confirmedEmptyCatalog = true;
                lastDiag = $"AnimeGO id={matched.Value.Id} player list had no Aniboom embed";
            }
            catch (OperationCanceledException)
            {
                lastDiag = $"Timeout contacting AnimeGO ({searchUri})";
                siteErrored = true;
                break;
            }
            catch (Exception ex)
            {
                lastDiag = $"Network error contacting AnimeGO ({searchUri}): {ex.Message}";
                siteErrored = true;
                break;
            }
        }

        if (siteErrored)
            continue;
    }

    return (null, confirmedEmptyCatalog, lastDiag);
}

static (string Id, string RelPath)? PickBestAnimeGoCandidate(string html, IReadOnlyList<string> titleCandidates)
{
    var normCandidates = titleCandidates
        .Select(NormalizeTitleForCompare)
        .Where(s => !string.IsNullOrEmpty(s))
        .Distinct(StringComparer.Ordinal)
        .ToList();

    var matches = Regex.Matches(
        html,
        @"<a\b[^>]*href\s*=\s*[""'](?:https?://[^/""']+)?(/anime/([a-z0-9\-_]+-(\d+)))[""'][^>]*>(.*?)</a>",
        RegexOptions.IgnoreCase | RegexOptions.Singleline);

    (string Id, string RelPath)? best = null;
    int bestScore = int.MinValue;
    var seenIds = new HashSet<string>(StringComparer.Ordinal);

    foreach (Match m in matches)
    {
        var relPath = m.Groups[1].Value;
        var animeId = m.Groups[3].Value;
        if (!seenIds.Add(animeId)) continue;

        var rawInner = WebUtility.HtmlDecode(Regex.Replace(m.Groups[4].Value, "<[^>]+>", " "));
        var normInner = NormalizeTitleForCompare(rawInner);
        if (string.IsNullOrEmpty(normInner))
            normInner = NormalizeTitleForCompare(m.Groups[2].Value.Replace('-', ' '));

        int score = 0;
        foreach (var cand in normCandidates)
        {
            if (string.Equals(normInner, cand, StringComparison.Ordinal))
                score = Math.Max(score, 100);
            else if (normInner.Contains(cand, StringComparison.Ordinal) || cand.Contains(normInner, StringComparison.Ordinal))
                score = Math.Max(score, 60);
        }

        if (score <= 0) continue;
        if (score > bestScore)
        {
            bestScore = score;
            best = (animeId, relPath);
        }
    }

    return best;
}

static string? ExtractAniboomUrlFromAnimeGoPlayer(string rawPayload, Uri baseUri)
{
    if (string.IsNullOrWhiteSpace(rawPayload))
        return null;

    var text = rawPayload;
    if (text.TrimStart().StartsWith('{'))
    {
        try
        {
            using var doc = JsonDocument.Parse(text);
            if (doc.RootElement.TryGetProperty("data", out var dataEl) &&
                dataEl.ValueKind == JsonValueKind.Object &&
                dataEl.TryGetProperty("content", out var contentEl) &&
                contentEl.ValueKind == JsonValueKind.String)
            {
                text = contentEl.GetString() ?? text;
            }
            else if (doc.RootElement.TryGetProperty("content", out var rootContent) &&
                     rootContent.ValueKind == JsonValueKind.String)
            {
                text = rootContent.GetString() ?? text;
            }
        }
        catch (JsonException)
        {
            // Keep rawPayload
        }
    }

    var unescaped = WebUtility.HtmlDecode(text.Replace("\\/", "/"));
    var embedMatch = Regex.Match(
        unescaped,
        @"((?:https?:)?//(?:[a-z0-9\-]+\.)?aniboom\.(?:one|ru|tv|me|org)/embed/[a-zA-Z0-9_\-]+(?:\?[^""'\s<>]*)?)",
        RegexOptions.IgnoreCase);
    if (embedMatch.Success)
    {
        return NormalizeIframeHttpsUrl(embedMatch.Groups[1].Value, baseUri);
    }

    return null;
}

static async Task<string?> TryExtractAniboomHlsFromEmbedAsync(
    Uri embedUri,
    IHttpClientFactory httpFactory,
    CancellationToken ct,
    ILogger? logger = null)
{
    try
    {
        var client = httpFactory.CreateClient("PlayerProxyClient");
        using var req = new HttpRequestMessage(HttpMethod.Get, embedUri);
        req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/131.0.0.0 Safari/537.36");
        req.Headers.TryAddWithoutValidation("Accept", "text/html,application/xhtml+xml,application/xml;q=0.9,*/*;q=0.8");
        req.Headers.TryAddWithoutValidation("Accept-Language", "ru-RU,ru;q=0.9,en-US;q=0.8,en;q=0.7");
        req.Headers.TryAddWithoutValidation("Referer", "https://animego.org/");

        using var resp = await client.SendAsync(req, ct);
        if (!resp.IsSuccessStatusCode)
            return null;

        var html = await resp.Content.ReadAsStringAsync(ct);
        var paramMatch = Regex.Match(
            html,
            @"data-parameters\s*=\s*([""'])(.*?)\1",
            RegexOptions.IgnoreCase | RegexOptions.Singleline);
        if (!paramMatch.Success)
            return null;

        var jsonText = WebUtility.HtmlDecode(paramMatch.Groups[2].Value);
        using var doc = JsonDocument.Parse(jsonText);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return null;

        if (doc.RootElement.TryGetProperty("hls", out var hlsEl))
        {
            string? hlsRaw = hlsEl.ValueKind == JsonValueKind.String ? hlsEl.GetString() : null;
            if (!string.IsNullOrWhiteSpace(hlsRaw) && hlsRaw.TrimStart().StartsWith('{'))
            {
                using var hlsDoc = JsonDocument.Parse(hlsRaw);
                hlsRaw = ExtractJsonTrimmedString(hlsDoc.RootElement, "src");
            }
            else if (hlsEl.ValueKind == JsonValueKind.Object)
            {
                hlsRaw = ExtractJsonTrimmedString(hlsEl, "src");
            }

            var normalized = NormalizeHttpUrl(hlsRaw, embedUri);
            if (!string.IsNullOrEmpty(normalized))
                return normalized;
        }
    }
    catch (Exception ex)
    {
        logger?.LogDebug(ex, "[Aniboom] Failed extracting direct HLS from {EmbedUri}", embedUri);
    }

    return null;
}

static string BuildAniboomHlsPlayerHtml(string title, string proxiedHlsUrl)
{
    var safeTitle = WebUtility.HtmlEncode(string.IsNullOrWhiteSpace(title) ? "Aniboom" : title);
    var urlJson = JsonSerializer.Serialize(proxiedHlsUrl);

    return $@"<!DOCTYPE html>
<html lang=""ru"">
<head>
  <meta charset=""UTF-8"" />
  <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"" />
  <title>{safeTitle} — Aniboom</title>
  <script src=""https://cdn.jsdelivr.net/npm/hls.js@1""></script>
  <style>
    html, body {{ margin: 0; padding: 0; width: 100%; height: 100%; overflow: hidden; background: #000; }}
    #abPlayer {{ width: 100%; height: 100%; display: block; background: #000; object-fit: contain; }}
  </style>
</head>
<body>
  <video id=""abPlayer"" controls playsinline preload=""auto""></video>
  <script>
    (function () {{
      const streamUrl = {urlJson};
      const video = document.getElementById('abPlayer');
      if (!video || typeof streamUrl !== 'string') return;
      video.defaultMuted = false;
      video.muted = false;
      video.volume = 1;
      if (window.Hls && window.Hls.isSupported()) {{
        const hls = new window.Hls({{
          enableWorker: true,
          startFragPrefetch: true,
          maxBufferLength: 30,
          maxMaxBufferLength: 60,
          maxBufferSize: 120 * 1000 * 1000,
          fragLoadingTimeOut: 45000,
          fragLoadingMaxRetry: 3
        }});
        hls.loadSource(streamUrl);
        hls.attachMedia(video);
      }} else {{
        video.src = streamUrl;
      }}
    }})();
  </script>
</body>
</html>";
}

static bool IsAllowedHlsCdnHost(string host, IConfiguration config)
{
    var cleanHost = (host ?? "").Trim().TrimEnd('.').ToLowerInvariant();
    if (string.IsNullOrEmpty(cleanHost))
        return false;

    var configured = config.GetSection("MediaApi:HlsProxyAllowedDomains").Get<string[]>();
    IEnumerable<string> allowList = (configured is { Length: > 0 })
        ? configured
        :
        [
            "solodcdn.com",
            "aniliberty.top",
            "anilibria.tv",
            "anilibria.top",
            "libria.fun",
            "cdnlibs.org",
            "aniboom.one",
            "aniqit.com",
            "animevost.org",
            "vost.pw"
        ];

    foreach (var domain in allowList)
    {
        var d = (domain ?? "").Trim().TrimStart('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(d)) continue;
        if (cleanHost == d || cleanHost.EndsWith($".{d}", StringComparison.Ordinal))
            return true;
    }

    return false;
}

static string RewriteHlsManifest(string manifestText, Uri manifestUri, string refererHeader)
{
    if (string.IsNullOrEmpty(manifestText))
        return "";

    static string BuildProxySegmentUrl(string rawTarget, Uri baseUri, string refHeader)
    {
        if (!Uri.TryCreate(baseUri, rawTarget.Trim(), out var resolved))
            return rawTarget;
        if (resolved.Scheme != Uri.UriSchemeHttp && resolved.Scheme != Uri.UriSchemeHttps)
            return rawTarget;

        return $"/api/hls-proxy?url={Uri.EscapeDataString(resolved.ToString())}&ref={Uri.EscapeDataString(refHeader)}";
    }

    var lines = manifestText.Replace("\r\n", "\n").Split('\n');
    var sb = new StringBuilder(manifestText.Length + 512);

    foreach (var rawLine in lines)
    {
        var trimmed = rawLine.Trim();
        if (trimmed.StartsWith('#'))
        {
            var rewrittenTag = Regex.Replace(
                rawLine,
                @"URI=""([^""]+)""",
                m => $"URI=\"{BuildProxySegmentUrl(m.Groups[1].Value, manifestUri, refererHeader)}\"",
                RegexOptions.IgnoreCase);
            sb.Append(rewrittenTag).Append('\n');
        }
        else if (!string.IsNullOrEmpty(trimmed) && !trimmed.StartsWith("/api/hls-proxy", StringComparison.OrdinalIgnoreCase))
        {
            sb.Append(BuildProxySegmentUrl(trimmed, manifestUri, refererHeader)).Append('\n');
        }
        else
        {
            sb.Append(rawLine).Append('\n');
        }
    }

    return sb.ToString();
}

static List<Uri> BuildAniboomCandidateUrls(string baseUrlStr, string cleanId, string cleanTitle)
{
    var results = new List<Uri>();
    var trimmed = (baseUrlStr ?? "").Trim();
    if (string.IsNullOrEmpty(trimmed))
        return results;

    if (trimmed.Contains("{shikiId}", StringComparison.OrdinalIgnoreCase) ||
        trimmed.Contains("{shikimori_id}", StringComparison.OrdinalIgnoreCase) ||
        trimmed.Contains("{title}", StringComparison.OrdinalIgnoreCase))
    {
        var expanded = trimmed
            .Replace("{shikiId}", Uri.EscapeDataString(cleanId), StringComparison.OrdinalIgnoreCase)
            .Replace("{shikimori_id}", Uri.EscapeDataString(cleanId), StringComparison.OrdinalIgnoreCase)
            .Replace("{title}", Uri.EscapeDataString(cleanTitle), StringComparison.OrdinalIgnoreCase);
        if (Uri.TryCreate(expanded, UriKind.Absolute, out var templatedUri))
            results.Add(templatedUri);
        return results;
    }

    if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var baseUri))
        return results;

    var qsParts = new List<string>();
    if (!string.IsNullOrEmpty(cleanId))
        qsParts.Add($"shikimori_id={Uri.EscapeDataString(cleanId)}");
    if (!string.IsNullOrEmpty(cleanTitle))
        qsParts.Add($"title={Uri.EscapeDataString(cleanTitle)}");
    var qs = string.Join("&", qsParts);

    if (trimmed.EndsWith('/') && string.IsNullOrEmpty(baseUri.Query))
    {
        var baseDir = trimmed.TrimEnd('/');
        var suffix = string.IsNullOrEmpty(qs) ? "" : $"?{qs}";
        if (Uri.TryCreate($"{baseDir}/api/search{suffix}", UriKind.Absolute, out var apiSearchUri))
            results.Add(apiSearchUri);
        if (Uri.TryCreate($"{baseDir}/search{suffix}", UriKind.Absolute, out var webSearchUri))
            results.Add(webSearchUri);
    }
    else
    {
        var sep = trimmed.Contains('?') ? "&" : "?";
        var full = string.IsNullOrEmpty(qs) ? trimmed : $"{trimmed}{sep}{qs}";
        if (Uri.TryCreate(full, UriKind.Absolute, out var directUri))
            results.Add(directUri);
    }

    return results;
}

static string? ExtractAniboomIframeUrl(string raw, string? contentType, string cleanId, string cleanTitle, Uri requestUri)
{
    var trimmed = raw?.Trim();
    if (string.IsNullOrEmpty(trimmed))
        return null;

    bool looksJson = (!string.IsNullOrEmpty(contentType) && contentType.Contains("json", StringComparison.OrdinalIgnoreCase)) ||
                     trimmed.StartsWith('{') ||
                     trimmed.StartsWith('[');

    if (looksJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Array)
            {
                return PickBestIframeFromJsonArray(root, cleanTitle, cleanId, requestUri);
            }
            if (root.ValueKind == JsonValueKind.Object)
            {
                if (root.TryGetProperty("data", out var dataEl))
                {
                    if (dataEl.ValueKind == JsonValueKind.Object)
                    {
                        var url = ExtractUrlFieldFromJsonObject(dataEl, requestUri, "iframe", "iframe_url", "embed", "embed_url", "player", "player_url", "link", "url");
                        if (!string.IsNullOrEmpty(url)) return url;
                    }
                    else if (dataEl.ValueKind == JsonValueKind.Array)
                    {
                        var url = PickBestIframeFromJsonArray(dataEl, cleanTitle, cleanId, requestUri);
                        if (!string.IsNullOrEmpty(url)) return url;
                    }
                }

                foreach (var arrName in new[] { "results", "items", "list" })
                {
                    if (root.TryGetProperty(arrName, out var arrEl) && arrEl.ValueKind == JsonValueKind.Array)
                    {
                        var url = PickBestIframeFromJsonArray(arrEl, cleanTitle, cleanId, requestUri);
                        if (!string.IsNullOrEmpty(url)) return url;
                    }
                }

                return ExtractUrlFieldFromJsonObject(root, requestUri, "iframe", "iframe_url", "embed", "embed_url", "player", "player_url", "link", "url");
            }
        }
        catch (JsonException)
        {
            // Fall through to HTML parsing
        }
    }

    var iframeMatches = Regex.Matches(
        trimmed,
        @"<iframe\b[^>]*\bsrc\s*=\s*[""']([^""']+)[""']",
        RegexOptions.IgnoreCase);
    string? fallbackIframeUrl = null;
    foreach (Match m in iframeMatches)
    {
        var decoded = WebUtility.HtmlDecode(m.Groups[1].Value);
        var normalized = NormalizeIframeHttpsUrl(decoded, requestUri);
        if (string.IsNullOrEmpty(normalized))
            continue;

        if (normalized.Contains("aniboom", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("/embed", StringComparison.OrdinalIgnoreCase) ||
            normalized.Contains("player", StringComparison.OrdinalIgnoreCase))
        {
            return normalized;
        }

        if (!normalized.Contains("googletagmanager.com", StringComparison.OrdinalIgnoreCase) &&
            !normalized.Contains("doubleclick.net", StringComparison.OrdinalIgnoreCase))
        {
            fallbackIframeUrl ??= normalized;
        }
    }
    if (!string.IsNullOrEmpty(fallbackIframeUrl))
        return fallbackIframeUrl;

    var dataPlayerMatch = Regex.Match(
        trimmed,
        @"\bdata-(?:player|embed|iframe)\s*=\s*[""']([^""']+)[""']",
        RegexOptions.IgnoreCase);
    if (dataPlayerMatch.Success)
    {
        var decoded = WebUtility.HtmlDecode(dataPlayerMatch.Groups[1].Value);
        var normalized = NormalizeIframeHttpsUrl(decoded, requestUri);
        if (!string.IsNullOrEmpty(normalized))
            return normalized;
    }

    var inlineJsonMatch = Regex.Match(
        trimmed,
        @"[""'](?:iframe|iframe_url|embed_url)[""']\s*:\s*[""']((?:https?:)?\\?/\\?/[^""']+)[""']",
        RegexOptions.IgnoreCase);
    if (inlineJsonMatch.Success)
    {
        var unescaped = inlineJsonMatch.Groups[1].Value.Replace("\\/", "/");
        var normalized = NormalizeIframeHttpsUrl(unescaped, requestUri);
        if (!string.IsNullOrEmpty(normalized))
            return normalized;
    }

    if (trimmed.Contains("data-parameters", StringComparison.OrdinalIgnoreCase) &&
        (trimmed.Contains(".m3u8", StringComparison.OrdinalIgnoreCase) || trimmed.Contains(".mpd", StringComparison.OrdinalIgnoreCase)))
    {
        return NormalizeIframeHttpsUrl(requestUri.ToString(), requestUri);
    }

    return null;
}

static string? PickBestIframeFromJsonArray(JsonElement arr, string? titleHint, string? shikiIdHint, Uri baseUri)
{
    if (arr.ValueKind != JsonValueKind.Array)
        return null;

    var normQuery = NormalizeTitleForCompare(titleHint ?? "");
    string? bestUrl = null;
    int bestScore = int.MinValue;

    foreach (var item in arr.EnumerateArray())
    {
        if (item.ValueKind != JsonValueKind.Object) continue;
        var url = ExtractUrlFieldFromJsonObject(item, baseUri, "iframe", "iframe_url", "embed", "embed_url", "player", "player_url", "link", "url");
        if (string.IsNullOrEmpty(url)) continue;

        int score = 0;
        if (!string.IsNullOrEmpty(shikiIdHint))
        {
            var itemShiki = ExtractJsonTrimmedString(item, "shikimori_id") ?? ExtractJsonTrimmedString(item, "shiki_id");
            if (itemShiki is null && item.TryGetProperty("shikimori_id", out var sidNum) && sidNum.ValueKind == JsonValueKind.Number)
                itemShiki = sidNum.GetRawText();
            if (!string.IsNullOrEmpty(itemShiki) && string.Equals(itemShiki.Trim(), shikiIdHint, StringComparison.OrdinalIgnoreCase))
                score += 1000;
        }

        if (!string.IsNullOrEmpty(normQuery))
        {
            foreach (var tf in new[] { "title", "name", "original_name", "name_eng" })
            {
                var candidateTitle = ExtractJsonTrimmedString(item, tf);
                if (string.IsNullOrEmpty(candidateTitle)) continue;
                var normCandidate = NormalizeTitleForCompare(candidateTitle);
                if (string.Equals(normCandidate, normQuery, StringComparison.Ordinal))
                    score += 500;
                else if (normCandidate.Contains(normQuery, StringComparison.Ordinal) || normQuery.Contains(normCandidate, StringComparison.Ordinal))
                    score += 200;
            }
        }

        var typeStr = ExtractJsonTrimmedString(item, "type");
        if (string.Equals(typeStr, "serial", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(typeStr, "anime", StringComparison.OrdinalIgnoreCase))
        {
            score += 50;
        }

        if (score > bestScore)
        {
            bestScore = score;
            bestUrl = url;
        }
    }

    return bestUrl;
}

static string? ExtractUrlFieldFromJsonObject(JsonElement obj, Uri baseUri, params string[] fieldNames)
{
    foreach (var name in fieldNames)
    {
        if (obj.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String)
        {
            var normalized = NormalizeIframeHttpsUrl(prop.GetString(), baseUri);
            if (!string.IsNullOrEmpty(normalized))
                return normalized;
        }
    }

    return null;
}

static string? NormalizeIframeHttpsUrl(string? rawUrl, Uri? baseUri = null)
{
    var normalized = NormalizeHttpUrl(rawUrl, baseUri);
    if (string.IsNullOrEmpty(normalized))
        return null;

    if (Uri.TryCreate(normalized, UriKind.Absolute, out var uri) &&
        uri.Scheme == Uri.UriSchemeHttp &&
        !uri.IsLoopback)
    {
        var ub = new UriBuilder(uri)
        {
            Scheme = Uri.UriSchemeHttps,
            Port = uri.IsDefaultPort ? -1 : uri.Port
        };
        return ub.Uri.ToString();
    }

    return normalized;
}

static string NormalizeKinopoiskId(string? kpId)
{
    var trimmed = (kpId ?? "").Trim();
    return Regex.IsMatch(trimmed, @"^\d{1,12}$") ? trimmed : "";
}

static string NormalizeImdbId(string? imdbId)
{
    var trimmed = (imdbId ?? "").Trim();
    if (string.IsNullOrEmpty(trimmed)) return "";
    if (Regex.IsMatch(trimmed, @"^tt\d{4,12}$", RegexOptions.IgnoreCase))
        return trimmed.ToLowerInvariant();
    if (Regex.IsMatch(trimmed, @"^\d{4,12}$"))
        return $"tt{trimmed}";
    return "";
}

static string NormalizePlayerQueryTitle(string? title)
{
    var trimmed = (title ?? "").Trim();
    return trimmed.StartsWith('#') ? "" : trimmed;
}

static async Task<KodikResolveResult> SafeResolveKodikEntriesAsync(
    string cleanId,
    KodikTokenResolveResult tokenResult,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct)
{
    try
    {
        return await ResolveKodikEntriesAsync(cleanId, tokenResult, config, httpFactory, cache, ct);
    }
    catch
    {
        return new KodikResolveResult([], false, 502, "Ошибка Kodik", "Не удалось проверить доступность Kodik.");
    }
}

static async Task<AnimeVostResolveResult> SafeResolveAnimeVostEntryAsync(
    string trimmedTitle,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct)
{
    try
    {
        return await ResolveAnimeVostEntryAsync(trimmedTitle, config, httpFactory, cache, ct);
    }
    catch
    {
        return new AnimeVostResolveResult(null, false, 502, "Ошибка AnimeVost", "Не удалось проверить доступность AnimeVost.", null);
    }
}

static string NormalizeShikimoriId(string? shikiId)
{
    var rawId = (shikiId ?? "").Trim();
    var cleanId = rawId.Contains(':') ? rawId.Split(':')[^1] : rawId;
    return !string.IsNullOrEmpty(cleanId) && Regex.IsMatch(cleanId, @"^[a-zA-Z0-9_\-]+$")
        ? cleanId
        : "";
}

static async Task<KodikTokenResolveResult> ResolveKodikTokenAsync(
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    HashSet<string>? excludedTokens,
    CancellationToken ct,
    string? probeShikiId = null)
{
    var configuredToken = (config["MediaApi:KodikToken"] ?? "").Trim();
    if (!string.IsNullOrEmpty(configuredToken))
    {
        return new KodikTokenResolveResult(configuredToken, true, true);
    }

    const string cacheKey = "player:kodik:auto_token";
    if (cache.TryGetValue(cacheKey, out string? cachedToken) &&
        !string.IsNullOrEmpty(cachedToken) &&
        (excludedTokens is null || !excludedTokens.Contains(cachedToken)))
    {
        return new KodikTokenResolveResult(cachedToken, false, true);
    }

    var repoUrl = (config["MediaApi:KodikTokensRepoUrl"] ?? "https://raw.githubusercontent.com/YaNesyTortiK/AnimeParsers/main/kdk_tokns/tokens.json").Trim();
    if (!Uri.TryCreate(repoUrl, UriKind.Absolute, out var repoUri))
    {
        return new KodikTokenResolveResult(null, false, false);
    }

    var effectiveProbeId = !string.IsNullOrWhiteSpace(probeShikiId) ? probeShikiId.Trim() : "1535";

    await KodikTokenState.Gate.WaitAsync(ct);
    try
    {
        if (cache.TryGetValue(cacheKey, out cachedToken) &&
            !string.IsNullOrEmpty(cachedToken) &&
            (excludedTokens is null || !excludedTokens.Contains(cachedToken)))
        {
            return new KodikTokenResolveResult(cachedToken, false, true);
        }

        var client = httpFactory.CreateClient("PlayerProxyClient");
        using var repoResp = await client.GetAsync(repoUri, ct);
        if (!repoResp.IsSuccessStatusCode)
        {
            return new KodikTokenResolveResult(null, false, false);
        }

        using var doc = await JsonDocument.ParseAsync(await repoResp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var candidates = ExtractKodikTokenCandidates(doc.RootElement);
        if (candidates.Count == 0)
        {
            return new KodikTokenResolveResult(null, false, true);
        }

        var searchUrls = GetConfiguredUrlCandidates(
            config,
            "MediaApi:KodikSearchUrl",
            "MediaApi:KodikFallbackUrls",
            "https://kodikapi.com/search");

        foreach (var candidate in candidates.Take(8))
        {
            if (excludedTokens is not null && excludedTokens.Contains(candidate))
                continue;

            if (await TryValidateKodikTokenAsync(candidate, searchUrls, effectiveProbeId, client, ct))
            {
                cache.Set(cacheKey, candidate, TimeSpan.FromHours(12));
                return new KodikTokenResolveResult(candidate, false, true);
            }
        }

        return new KodikTokenResolveResult(null, false, true);
    }
    catch
    {
        return new KodikTokenResolveResult(null, false, false);
    }
    finally
    {
        KodikTokenState.Gate.Release();
    }
}

static async Task<bool> TryValidateKodikTokenAsync(
    string candidateToken,
    IReadOnlyList<string> searchUrls,
    string probeShikiId,
    HttpClient client,
    CancellationToken ct)
{
    foreach (var searchBase in searchUrls)
    {
        var sep = searchBase.Contains('?') ? "&" : "?";
        var testUrl = $"{searchBase}{sep}token={Uri.EscapeDataString(candidateToken)}&shikimori_id={Uri.EscapeDataString(probeShikiId)}";
        if (!Uri.TryCreate(testUrl, UriKind.Absolute, out var uri))
            continue;

        try
        {
            using var probeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            probeCts.CancelAfter(TimeSpan.FromMilliseconds(2500));
            using var resp = await client.GetAsync(uri, probeCts.Token);
            if (!resp.IsSuccessStatusCode)
                continue;

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(probeCts.Token), cancellationToken: probeCts.Token);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                continue;

            if (doc.RootElement.TryGetProperty("error", out var errEl) && errEl.ValueKind != JsonValueKind.Null)
                continue;

            if (doc.RootElement.TryGetProperty("results", out var resEl) && resEl.ValueKind == JsonValueKind.Array)
                return true;
        }
        catch
        {
            // Try next fallback URL
        }
    }

    return false;
}

static List<string> ExtractKodikTokenCandidates(JsonElement root)
{
    var candidates = new List<string>();
    if (root.ValueKind != JsonValueKind.Object)
        return candidates;

    foreach (var sectionName in new[] { "stable", "unstable" })
    {
        if (!root.TryGetProperty(sectionName, out var sectionEl))
            continue;

        IEnumerable<JsonElement> entries = sectionEl.ValueKind switch
        {
            JsonValueKind.Array => sectionEl.EnumerateArray(),
            JsonValueKind.Object => sectionEl.EnumerateObject().Select(p => p.Value),
            _ => []
        };

        foreach (var entry in entries)
        {
            if (entry.ValueKind != JsonValueKind.Object) continue;
            if (!entry.TryGetProperty("functions_availability", out var fnEl) ||
                fnEl.ValueKind != JsonValueKind.Object ||
                !fnEl.TryGetProperty("search", out var searchEl) ||
                searchEl.ValueKind != JsonValueKind.True)
            {
                continue;
            }

            if (!entry.TryGetProperty("tokn", out var toknEl) || toknEl.ValueKind != JsonValueKind.String)
                continue;

            var decoded = DecryptKodikRepoToken(toknEl.GetString());
            if (!string.IsNullOrEmpty(decoded) && !candidates.Contains(decoded, StringComparer.Ordinal))
            {
                candidates.Add(decoded);
            }
        }
    }

    return candidates;
}

static string? DecryptKodikRepoToken(string? tokn)
{
    var trimmed = tokn?.Trim();
    if (string.IsNullOrEmpty(trimmed) || trimmed.Length < 4)
        return null;

    int mid = trimmed.Length / 2;
    var p1 = ReverseString(trimmed[..mid]);
    var p2 = ReverseString(trimmed[mid..]);

    var d2 = DecodeBase64Utf8(p2);
    var d1 = DecodeBase64Utf8(p1);
    if (string.IsNullOrEmpty(d2) || string.IsNullOrEmpty(d1))
        return null;

    var combined = (d2 + d1).Trim();
    return string.IsNullOrEmpty(combined) ? null : combined;
}

static string ReverseString(string s)
{
    var chars = s.ToCharArray();
    Array.Reverse(chars);
    return new string(chars);
}

static string? DecodeBase64Utf8(string b64)
{
    try
    {
        var normalized = b64.Trim().Replace('-', '+').Replace('_', '/');
        int mod = normalized.Length % 4;
        if (mod != 0)
            normalized = normalized.PadRight(normalized.Length + (4 - mod), '=');
        var bytes = Convert.FromBase64String(normalized);
        return Encoding.UTF8.GetString(bytes);
    }
    catch
    {
        return null;
    }
}

static async Task<KodikResolveResult> ResolveKodikEntriesAsync(
    string cleanId,
    KodikTokenResolveResult initialTokenResult,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct)
{
    var entriesCacheKey = $"player:kodik:entries:{cleanId}";
    if (cache.TryGetValue(entriesCacheKey, out List<KodikResultEntry>? cachedEntries) && cachedEntries is not null)
    {
        return new KodikResolveResult(cachedEntries, true, 200, "", "");
    }

    var searchUrls = GetConfiguredUrlCandidates(
        config,
        "MediaApi:KodikSearchUrl",
        "MediaApi:KodikFallbackUrls",
        "https://kodikapi.com/search");

    var client = httpFactory.CreateClient("PlayerProxyClient");
    var excludedTokens = new HashSet<string>(StringComparer.Ordinal);
    var activeTokenResult = initialTokenResult;

    for (int attempt = 0; attempt < 2; attempt++)
    {
        var token = activeTokenResult.Token;
        if (string.IsNullOrEmpty(token))
            break;

        int lastStatusCode = 502;
        string lastErrorTitle = "Ошибка сети при запросе к Kodik";
        string lastErrorDetail = "Не удалось связаться с балансером Kodik.";
        bool tokenRejected = false;

        foreach (var searchBase in searchUrls)
        {
            var sep = searchBase.Contains('?') ? "&" : "?";
            var searchTarget = $"{searchBase}{sep}token={Uri.EscapeDataString(token)}&shikimori_id={Uri.EscapeDataString(cleanId)}";
            if (!Uri.TryCreate(searchTarget, UriKind.Absolute, out var searchUri))
                continue;

            try
            {
                using var resp = await client.GetAsync(searchUri, ct);
                if (resp.StatusCode is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden)
                {
                    tokenRejected = true;
                    lastStatusCode = 404;
                    lastErrorTitle = "Токен Kodik недействителен";
                    lastErrorDetail = "Кэшированный токен Kodik отклонён сервером.";
                    break;
                }

                if (!resp.IsSuccessStatusCode)
                {
                    lastStatusCode = resp.StatusCode == HttpStatusCode.NotFound ? 404 : 502;
                    lastErrorTitle = $"Ошибка Kodik API (HTTP {(int)resp.StatusCode})";
                    lastErrorDetail = "Не удалось получить список озвучек от балансера Kodik. Попробуйте другой плеер.";
                    continue;
                }

                using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
                if (doc.RootElement.ValueKind == JsonValueKind.Object &&
                    doc.RootElement.TryGetProperty("error", out var errEl) &&
                    errEl.ValueKind != JsonValueKind.Null)
                {
                    tokenRejected = true;
                    lastStatusCode = 404;
                    lastErrorTitle = "Токен Kodik недействителен";
                    lastErrorDetail = errEl.ValueKind == JsonValueKind.String
                        ? (errEl.GetString() ?? "Ошибка авторизации Kodik API.")
                        : "Ошибка авторизации Kodik API.";
                    break;
                }

                var parsedEntries = new List<KodikResultEntry>();

                if (doc.RootElement.TryGetProperty("results", out var results) && results.ValueKind == JsonValueKind.Array)
                {
                    foreach (var item in results.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        if (!item.TryGetProperty("link", out var linkEl) || linkEl.ValueKind != JsonValueKind.String) continue;
                        var candidate = NormalizeHttpUrl(linkEl.GetString());
                        if (string.IsNullOrEmpty(candidate)) continue;

                        string? trTitle = null;
                        string? trName = null;
                        if (item.TryGetProperty("translation", out var trEl) && trEl.ValueKind == JsonValueKind.Object)
                        {
                            if (trEl.TryGetProperty("title", out var tEl) && tEl.ValueKind == JsonValueKind.String)
                                trTitle = tEl.GetString()?.Trim();
                            if (trEl.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String)
                                trName = nEl.GetString()?.Trim();
                        }

                        parsedEntries.Add(new KodikResultEntry(candidate, trTitle, trName));
                    }
                }

                if (parsedEntries.Count > 0)
                {
                    cache.Set(entriesCacheKey, parsedEntries, TimeSpan.FromHours(3));
                }

                return new KodikResolveResult(parsedEntries, true, parsedEntries.Count > 0 ? 200 : 404, "", "");
            }
            catch (OperationCanceledException)
            {
                lastStatusCode = 504;
                lastErrorTitle = "Таймаут запроса к Kodik";
                lastErrorDetail = "Балансер Kodik не ответил за 5 секунд. Попробуйте другой плеер.";
            }
            catch (Exception ex)
            {
                lastStatusCode = 502;
                lastErrorTitle = "Ошибка сети при запросе к Kodik";
                lastErrorDetail = ex.Message;
            }
        }

        if (tokenRejected && !activeTokenResult.IsManual && attempt == 0)
        {
            cache.Remove("player:kodik:auto_token");
            excludedTokens.Add(token);
            activeTokenResult = await ResolveKodikTokenAsync(config, httpFactory, cache, excludedTokens, ct);
            if (!string.IsNullOrEmpty(activeTokenResult.Token))
                continue;
        }

        return new KodikResolveResult([], false, lastStatusCode, lastErrorTitle, lastErrorDetail);
    }

    return new KodikResolveResult([], false, 404, "Токен Kodik недоступен", "Не удалось подобрать рабочий токен Kodik.");
}

static async Task<AnimeVostResolveResult> ResolveAnimeVostEntryAsync(
    string trimmedTitle,
    IConfiguration config,
    IHttpClientFactory httpFactory,
    IMemoryCache cache,
    CancellationToken ct)
{
    var cacheKey = $"player:animevost:{trimmedTitle.ToLowerInvariant()}";
    if (cache.TryGetValue(cacheKey, out AnimeVostCacheEntry? cachedEntry) &&
        cachedEntry is not null &&
        cachedEntry.Episodes.Count > 0)
    {
        return new AnimeVostResolveResult(cachedEntry, true, 200, "", "", cachedEntry.FallbackUrl);
    }

    var searchUrls = GetConfiguredUrlCandidates(
        config,
        "MediaApi:AnimeVostSearchUrl",
        "MediaApi:AnimeVostFallbackUrls",
        "https://api.animevost.org/v1/search");
    var configuredPlaylistUrl = (config["MediaApi:AnimeVostPlaylistUrl"] ?? "https://api.animevost.org/v1/playlist").Trim();

    var client = httpFactory.CreateClient("PlayerProxyClient");
    int lastStatusCode = 502;
    string lastErrorTitle = "Ошибка сети при обращении к AnimeVost";
    string lastErrorDetail = "Не удалось связаться с серверами AnimeVost.";

    foreach (var searchUrlStr in searchUrls)
    {
        if (!Uri.TryCreate(searchUrlStr, UriKind.Absolute, out var searchUri))
            continue;

        try
        {
            HttpResponseMessage searchResp;
            using (var searchContent = new FormUrlEncodedContent([new KeyValuePair<string, string>("name", trimmedTitle)]))
            {
                searchResp = await client.PostAsync(searchUri, searchContent, ct);
            }

            if (!searchResp.IsSuccessStatusCode)
            {
                searchResp.Dispose();
                var sep = searchUrlStr.Contains('?') ? "&" : "?";
                if (Uri.TryCreate($"{searchUrlStr}{sep}name={Uri.EscapeDataString(trimmedTitle)}", UriKind.Absolute, out var getSearchUri))
                {
                    searchResp = await client.GetAsync(getSearchUri, ct);
                }
                else
                {
                    continue;
                }
            }

            using (searchResp)
            {
                if (!searchResp.IsSuccessStatusCode)
                {
                    lastStatusCode = searchResp.StatusCode == HttpStatusCode.NotFound ? 404 : 502;
                    lastErrorTitle = "Тайтл не найден";
                    lastErrorDetail = $"AnimeVost API вернул статус {(int)searchResp.StatusCode}.";
                    continue;
                }

                var searchRaw = await searchResp.Content.ReadAsStringAsync(ct);
                JsonDocument searchDoc;
                try
                {
                    searchDoc = JsonDocument.Parse(searchRaw);
                }
                catch (JsonException)
                {
                    lastStatusCode = 502;
                    lastErrorTitle = "Ошибка ответа AnimeVost";
                    lastErrorDetail = "Получен некорректный JSON от сервера AnimeVost.";
                    continue;
                }

                string? matchedId = null;
                string matchedTitle = trimmedTitle;
                var episodes = new List<AnimeVostEpisodeDto>();

                using (searchDoc)
                {
                    var dataArr = ExtractSearchArray(searchDoc.RootElement);
                    if (dataArr.ValueKind != JsonValueKind.Array || dataArr.GetArrayLength() == 0)
                    {
                        return new AnimeVostResolveResult(null, true, 404, "Тайтл не найден", $"По запросу «{trimmedTitle}» в AnimeVost ничего не найдено.", null);
                    }

                    JsonElement bestEl = default;
                    int bestScore = int.MinValue;
                    var normQuery = NormalizeTitleForCompare(trimmedTitle);

                    foreach (var item in dataArr.EnumerateArray())
                    {
                        if (item.ValueKind != JsonValueKind.Object) continue;
                        var itemId = ExtractIdString(item);
                        if (string.IsNullOrEmpty(itemId)) continue;

                        var itemTitle = item.TryGetProperty("title", out var tEl) && tEl.ValueKind == JsonValueKind.String
                            ? tEl.GetString() ?? ""
                            : "";
                        var normItemTitle = NormalizeTitleForCompare(itemTitle);
                        int score = 0;
                        if (!string.IsNullOrEmpty(normQuery))
                        {
                            if (string.Equals(normItemTitle, normQuery, StringComparison.Ordinal)) score += 100;
                            else if (normItemTitle.Contains(normQuery, StringComparison.Ordinal)) score += 60;
                        }

                        if (score > bestScore)
                        {
                            bestScore = score;
                            bestEl = item;
                            matchedId = itemId;
                            if (!string.IsNullOrWhiteSpace(itemTitle))
                                matchedTitle = itemTitle.Trim();
                        }
                    }

                    if (string.IsNullOrEmpty(matchedId))
                    {
                        return new AnimeVostResolveResult(null, true, 404, "Тайтл не найден", $"По запросу «{trimmedTitle}» в AnimeVost ничего не найдено.", null);
                    }

                    episodes = ExtractAnimeVostSeriesFromItem(bestEl);
                }

                if (episodes.Count == 0)
                {
                    var playlistCandidates = new List<string>();
                    if (!string.IsNullOrWhiteSpace(configuredPlaylistUrl))
                        playlistCandidates.Add(configuredPlaylistUrl);
                    var derivedPlaylist = searchUrlStr.EndsWith("/search", StringComparison.OrdinalIgnoreCase)
                        ? $"{searchUrlStr[..^"/search".Length]}/playlist"
                        : "";
                    if (!string.IsNullOrEmpty(derivedPlaylist) &&
                        !playlistCandidates.Contains(derivedPlaylist, StringComparer.OrdinalIgnoreCase))
                    {
                        playlistCandidates.Add(derivedPlaylist);
                    }

                    foreach (var plUrlStr in playlistCandidates)
                    {
                        if (!Uri.TryCreate(plUrlStr, UriKind.Absolute, out var playlistUri))
                            continue;

                        foreach (var useGet in new[] { false, true })
                        {
                            try
                            {
                                using var plResp = useGet
                                    ? await client.GetAsync($"{plUrlStr}{(plUrlStr.Contains('?') ? "&" : "?")}id={Uri.EscapeDataString(matchedId)}", ct)
                                    : await client.PostAsync(playlistUri, new FormUrlEncodedContent([new KeyValuePair<string, string>("id", matchedId)]), ct);

                                if (!plResp.IsSuccessStatusCode) continue;

                                var plRaw = await plResp.Content.ReadAsStringAsync(ct);
                                using var plDoc = JsonDocument.Parse(plRaw);
                                episodes = ExtractAnimeVostPlaylist(plDoc.RootElement);
                                if (episodes.Count > 0) break;
                            }
                            catch
                            {
                                // try next method / mirror
                            }
                        }

                        if (episodes.Count > 0) break;
                    }
                }

                var externalFrameUrl = NormalizeHttpUrl($"https://animevost.org/frame5.php?play={Uri.EscapeDataString(matchedId)}&old=1") ?? "";
                var entry = new AnimeVostCacheEntry(matchedId, matchedTitle, episodes, externalFrameUrl);

                if (episodes.Count > 0)
                {
                    cache.Set(cacheKey, entry, TimeSpan.FromHours(3));
                    return new AnimeVostResolveResult(entry, true, 200, "", "", externalFrameUrl);
                }

                return new AnimeVostResolveResult(
                    entry,
                    true,
                    404,
                    "Прямые видеопотоки не получены",
                    $"API AnimeVost не вернул прямых MP4-ссылок для «{matchedTitle}» (ID #{matchedId}). Переключитесь на AniLiberty или Kodik.",
                    externalFrameUrl);
            }
        }
        catch (OperationCanceledException)
        {
            lastStatusCode = 504;
            lastErrorTitle = "Таймаут запроса к AnimeVost";
            lastErrorDetail = "Сервер AnimeVost не ответил за 5 секунд. Попробуйте другой плеер.";
        }
        catch (Exception ex)
        {
            lastStatusCode = 502;
            lastErrorTitle = "Ошибка сети при обращении к AnimeVost";
            lastErrorDetail = ex.Message;
        }
    }

    return new AnimeVostResolveResult(null, false, lastStatusCode, lastErrorTitle, lastErrorDetail, null);
}

static List<string> GetConfiguredUrlCandidates(
    IConfiguration config,
    string primaryKey,
    string fallbackArrayKey,
    string defaultPrimary)
{
    var list = new List<string>();
    var primary = (config[primaryKey] ?? defaultPrimary).Trim();
    if (!string.IsNullOrEmpty(primary))
        list.Add(primary);

    var fallbacks = config.GetSection(fallbackArrayKey).Get<string[]>();
    if (fallbacks is not null)
    {
        foreach (var fb in fallbacks)
        {
            var trimmed = (fb ?? "").Trim();
            if (!string.IsNullOrEmpty(trimmed) && !list.Contains(trimmed, StringComparer.OrdinalIgnoreCase))
                list.Add(trimmed);
        }
    }

    return list;
}

static IReadOnlyList<string> GetKodikDubMatchTokens(string dubFilter)
{
    var norm = dubFilter.Trim().ToLowerInvariant();
    if (string.IsNullOrEmpty(norm)) return [];
    if (norm is "2x2" or "2х2")
        return ["2x2", "2х2"];
    if (norm.Contains("jam", StringComparison.Ordinal) || norm.Contains("джем", StringComparison.Ordinal))
        return [norm, "jam", "джем"];
    if (norm.Contains("банда", StringComparison.Ordinal) || norm.Contains("band", StringComparison.Ordinal))
        return [norm, "банда", "studioband", "studio band"];
    return [norm];
}

static bool KodikEntryMatchesDub(KodikResultEntry entry, string dubFilter)
{
    var tokens = GetKodikDubMatchTokens(dubFilter);
    if (tokens.Count == 0) return false;

    foreach (var candidate in new[] { entry.TranslationTitle, entry.TranslationName })
    {
        if (string.IsNullOrWhiteSpace(candidate)) continue;
        foreach (var token in tokens)
        {
            if (candidate.Contains(token, StringComparison.OrdinalIgnoreCase))
                return true;
        }
    }

    return false;
}

static List<AnimeVostEpisodeDto> ExtractAnimeVostSeriesFromItem(JsonElement item)
{
    var list = new List<AnimeVostEpisodeDto>();
    if (!item.TryGetProperty("series", out var seriesEl))
        return list;

    if (seriesEl.ValueKind == JsonValueKind.Array)
    {
        return ExtractAnimeVostPlaylist(seriesEl);
    }

    if (seriesEl.ValueKind == JsonValueKind.String)
    {
        var rawStr = seriesEl.GetString();
        if (!string.IsNullOrWhiteSpace(rawStr))
        {
            try
            {
                using var doc = JsonDocument.Parse(rawStr);
                return ExtractAnimeVostPlaylist(doc.RootElement);
            }
            catch (JsonException)
            {
                return list;
            }
        }
    }

    if (seriesEl.ValueKind == JsonValueKind.Object)
    {
        return ExtractAnimeVostPlaylist(seriesEl);
    }

    return list;
}

static List<AnimeVostEpisodeDto> ExtractAnimeVostPlaylist(JsonElement root)
{
    var list = new List<AnimeVostEpisodeDto>();
    var arr = root;
    if (root.ValueKind == JsonValueKind.Object)
    {
        if (root.TryGetProperty("playlist", out var rootPl) && rootPl.ValueKind == JsonValueKind.Array)
        {
            arr = rootPl;
        }
        else if (root.TryGetProperty("data", out var dataProp))
        {
            if (dataProp.ValueKind == JsonValueKind.Array)
            {
                arr = dataProp;
            }
            else if (dataProp.ValueKind == JsonValueKind.Object)
            {
                if (dataProp.TryGetProperty("playlist", out var nestedPl) && nestedPl.ValueKind == JsonValueKind.Array)
                    arr = nestedPl;
                else
                    arr = dataProp;
            }
        }
    }

    if (arr.ValueKind == JsonValueKind.Array)
    {
        int idx = 1;
        foreach (var ep in arr.EnumerateArray())
        {
            if (ep.ValueKind != JsonValueKind.Object) continue;
            var name = ep.TryGetProperty("name", out var nEl) && nEl.ValueKind == JsonValueKind.String
                ? (nEl.GetString() ?? $"Серия {idx}").Trim()
                : $"Серия {idx}";
            var hd = ep.TryGetProperty("hd", out var hdEl) && hdEl.ValueKind == JsonValueKind.String
                ? NormalizeHttpUrl(hdEl.GetString())
                : null;
            var std = ep.TryGetProperty("std", out var stdEl) && stdEl.ValueKind == JsonValueKind.String
                ? NormalizeHttpUrl(stdEl.GetString())
                : null;

            if (!string.IsNullOrEmpty(hd) || !string.IsNullOrEmpty(std))
            {
                list.Add(new AnimeVostEpisodeDto(name, hd, std));
            }
            idx++;
        }
    }
    else if (arr.ValueKind == JsonValueKind.Object)
    {
        foreach (var prop in arr.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
            {
                var url = NormalizeHttpUrl(prop.Value.GetString());
                if (!string.IsNullOrEmpty(url))
                {
                    list.Add(new AnimeVostEpisodeDto(prop.Name, url, url));
                }
            }
        }
    }

    return list;
}

static IResult BuildPlayerNoticeHtml(string sourceName, string heading, string details, int statusCode, string? externalLink = null)
{
    var safeSource = WebUtility.HtmlEncode(sourceName);
    var safeHeading = WebUtility.HtmlEncode(heading);
    var safeDetails = WebUtility.HtmlEncode(details);
    var safeLink = NormalizeHttpUrl(externalLink);
    var linkHtml = string.IsNullOrEmpty(safeLink)
        ? ""
        : $@"<p style=""margin-top:14px;""><a href=""{WebUtility.HtmlEncode(safeLink)}"" target=""_blank"" rel=""noopener noreferrer"" style=""color:#60a5fa;text-decoration:none;font-weight:600;"">Открыть внешний плеер в новой вкладке ↗</a></p>";

    var html = $@"<!DOCTYPE html>
<html lang=""ru"">
<head>
  <meta charset=""UTF-8"" />
  <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"" />
  <style>
    html, body {{ margin: 0; padding: 0; height: 100%; background: #070b12; color: #e6edf7; font-family: system-ui, -apple-system, sans-serif; display: grid; place-items: center; }}
    .card {{ max-width: 520px; margin: 16px; padding: 22px 24px; border-radius: 12px; background: #131a26; border: 1px solid #263248; text-align: center; }}
    .tag {{ display: inline-block; padding: 3px 10px; border-radius: 999px; font-size: 12px; font-weight: 700; background: rgba(59,130,246,.16); color: #60a5fa; margin-bottom: 10px; }}
    h2 {{ margin: 0 0 8px; font-size: 18px; }}
    p {{ margin: 0; font-size: 14px; color: #9aaac2; line-height: 1.5; }}
  </style>
</head>
<body>
  <div class=""card"">
    <div class=""tag"">{safeSource}</div>
    <h2>{safeHeading}</h2>
    <p>{safeDetails}</p>
    {linkHtml}
  </div>
</body>
</html>";

    return Results.Content(html, "text/html; charset=utf-8", statusCode: statusCode);
}

static IResult RenderAnimeVostEpisodeResult(AnimeVostCacheEntry entry, int episodeOrdinal)
{
    var selectedEp = entry.Episodes.ElementAtOrDefault(episodeOrdinal - 1) ?? entry.Episodes.FirstOrDefault();
    var hdUrl = NormalizeHttpUrl(selectedEp?.Hd);
    var stdUrl = NormalizeHttpUrl(selectedEp?.Std);
    var primaryUrl = hdUrl ?? stdUrl;
    var fallbackStreamUrl = !string.IsNullOrEmpty(hdUrl) && !string.IsNullOrEmpty(stdUrl) && hdUrl != stdUrl ? stdUrl : null;

    if (string.IsNullOrEmpty(primaryUrl))
    {
        return BuildPlayerNoticeHtml(
            "AnimeVost",
            "Поток недоступен",
            "Для выбранной серии не найден корректный HTTP/HTTPS видеопоток.",
            404,
            entry.FallbackUrl);
    }

    return Results.Content(BuildAnimeVostPlayerHtml(entry.Title, primaryUrl, fallbackStreamUrl), "text/html; charset=utf-8");
}

static string BuildAnimeVostPlayerHtml(string title, string streamUrl, string? fallbackStreamUrl = null)
{
    var safeTitle = WebUtility.HtmlEncode(title);
    var streamUrlJson = JsonSerializer.Serialize(streamUrl);
    var fallbackUrlJson = JsonSerializer.Serialize(fallbackStreamUrl ?? "");

    return $@"<!DOCTYPE html>
<html lang=""ru"">
<head>
  <meta charset=""UTF-8"" />
  <meta name=""viewport"" content=""width=device-width, initial-scale=1.0"" />
  <title>{safeTitle}</title>
  <style>
    html, body {{ margin: 0; padding: 0; width: 100%; height: 100%; overflow: hidden; background: #000; }}
    #player {{ width: 100%; height: 100%; display: block; background: #000; object-fit: contain; }}
  </style>
</head>
<body>
  <video id=""player"" controls playsinline></video>
  <script>
    (function () {{
      const primaryUrl = {streamUrlJson};
      const fallbackUrl = {fallbackUrlJson};
      const video = document.getElementById('player');
      if (!video || typeof primaryUrl !== 'string' || !/^https?:\/\//i.test(primaryUrl)) {{
        return;
      }}
      function ensureUnmuted() {{
        video.defaultMuted = false;
        video.muted = false;
        video.volume = 1;
      }}
      ensureUnmuted();
      video.addEventListener('loadedmetadata', ensureUnmuted, {{ once: true }});
      video.addEventListener('error', function () {{
        if (!video.dataset.triedFallback && typeof fallbackUrl === 'string' && /^https?:\/\//i.test(fallbackUrl) && video.src !== fallbackUrl) {{
          video.dataset.triedFallback = '1';
          ensureUnmuted();
          video.src = fallbackUrl;
        }}
      }});
      video.src = primaryUrl;
    }})();
  </script>
</body>
</html>";
}

app.MapGet("/api/probe", async (
    string? url,
    IHttpClientFactory httpFactory,
    CancellationToken ct) =>
{
    if (string.IsNullOrWhiteSpace(url) || !Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
    {
        return Results.BadRequest(new { ok = false, error = "Invalid URL" });
    }

    if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
    {
        return Results.BadRequest(new { ok = false, error = "Only HTTP/HTTPS URLs are allowed" });
    }

    var hostCheck = await CheckPublicHostAsync(uri.Host, ct);
    if (hostCheck == HostCheckResult.BlockedPrivate)
    {
        return Results.BadRequest(new { ok = false, blockedPrivate = true, error = "Private or local network hosts are blocked" });
    }
    if (hostCheck == HostCheckResult.DnsFailed)
    {
        return Results.Ok(new ProbeResult(false, uri.Host, 0, 0, uri.Scheme.ToUpperInvariant(), null, null, DateTimeOffset.UtcNow, "DNS unreachable"));
    }

    var client = httpFactory.CreateClient("ProbeClient");
    var sw = Stopwatch.StartNew();

    try
    {
        using var req = new HttpRequestMessage(HttpMethod.Head, uri);
        using var resp = await client.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);

        HttpStatusCode statusCode = resp.StatusCode;
        string? serverHeader = resp.Headers.Server.ToString();
        string? contentType = resp.Content.Headers.ContentType?.MediaType;

        if (statusCode == HttpStatusCode.MethodNotAllowed || statusCode == HttpStatusCode.NotImplemented)
        {
            sw.Restart();
            using var getReq = new HttpRequestMessage(HttpMethod.Get, uri);
            getReq.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 1024);
            using var getResp = await client.SendAsync(getReq, HttpCompletionOption.ResponseHeadersRead, ct);
            statusCode = getResp.StatusCode;
            serverHeader = getResp.Headers.Server.ToString();
            contentType = getResp.Content.Headers.ContentType?.MediaType;
        }

        sw.Stop();
        int code = (int)statusCode;
        bool reachable = code is >= 200 and < 400;

        return Results.Ok(new ProbeResult(
            Ok: reachable,
            Host: uri.Host,
            StatusCode: code,
            LatencyMs: (int)Math.Round(sw.Elapsed.TotalMilliseconds),
            Protocol: uri.Scheme.ToUpperInvariant(),
            Server: string.IsNullOrWhiteSpace(serverHeader) ? null : serverHeader,
            ContentType: contentType,
            CheckedAt: DateTimeOffset.UtcNow,
            Error: reachable ? null : $"HTTP {code}"
        ));
    }
    catch (OperationCanceledException)
    {
        sw.Stop();
        return Results.Ok(new ProbeResult(false, uri.Host, 0, (int)sw.Elapsed.TotalMilliseconds, uri.Scheme.ToUpperInvariant(), null, null, DateTimeOffset.UtcNow, "Timeout"));
    }
    catch (Exception ex)
    {
        sw.Stop();
        return Results.Ok(new ProbeResult(false, uri.Host, 0, (int)sw.Elapsed.TotalMilliseconds, uri.Scheme.ToUpperInvariant(), null, null, DateTimeOffset.UtcNow, ex.GetType().Name));
    }
});

if (isDesktopMode)
{
    DesktopAdBlockProxy.Start();
    await app.StartAsync();
    var listenUrl = app.Urls.FirstOrDefault() ?? "http://127.0.0.1:5050";
    var browserProcess = DesktopAppLauncher.LaunchAppWindow(listenUrl, DesktopAdBlockProxy.Port);

    if (browserProcess is not null)
    {
        var launchedAt = DateTimeOffset.UtcNow;
        await browserProcess.WaitForExitAsync();

        // If browser opened its own dedicated --app window (didn't just hand off to an existing process in <1.5s),
        // stop the local server automatically when the user closes the window.
        if ((DateTimeOffset.UtcNow - launchedAt).TotalSeconds >= 1.5)
        {
            await app.StopAsync();
            DesktopAdBlockProxy.Stop();
        }
        else
        {
            await app.WaitForShutdownAsync();
            DesktopAdBlockProxy.Stop();
        }
    }
    else
    {
        await app.WaitForShutdownAsync();
        DesktopAdBlockProxy.Stop();
    }
}
else
{
    app.Run();
}

static async Task<(List<AnimeItem> Items, SourceFetchReport Report)> FetchShikimoriCatalogAsync(
    HttpClient client,
    string query,
    string kind,
    string status,
    string genre,
    string order,
    int? minScore,
    string year,
    int page,
    CancellationToken ct)
{
    var sw = Stopwatch.StartNew();
    try
    {
        var qs = new List<string>
        {
            "limit=20",
            $"page={page}",
            $"order={Uri.EscapeDataString(order)}"
        };

        if (!string.IsNullOrEmpty(query))
            qs.Add($"search={Uri.EscapeDataString(query)}");
        if (!string.IsNullOrEmpty(kind))
            qs.Add($"kind={Uri.EscapeDataString(kind)}");
        if (!string.IsNullOrEmpty(status))
            qs.Add($"status={Uri.EscapeDataString(status)}");
        if (!string.IsNullOrEmpty(genre))
            qs.Add($"genre={Uri.EscapeDataString(genre)}");
        if (minScore.HasValue)
            qs.Add($"score={minScore.Value}");
        if (!string.IsNullOrEmpty(year))
            qs.Add($"season={Uri.EscapeDataString(year)}");

        var url = $"https://shikimori.one/api/animes?{string.Join("&", qs)}";
        using var resp = await client.GetAsync(url, ct);
        sw.Stop();

        if (!resp.IsSuccessStatusCode)
        {
            return ([], new SourceFetchReport("Shikimori", false, (int)sw.ElapsedMilliseconds, 0, $"HTTP {(int)resp.StatusCode}"));
        }

        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var items = new List<AnimeItem>();
        foreach (var el in doc.RootElement.EnumerateArray())
        {
            items.Add(ParseShikimoriListItem(el));
        }

        return (items, new SourceFetchReport("Shikimori", true, (int)sw.ElapsedMilliseconds, items.Count, null));
    }
    catch (Exception ex)
    {
        sw.Stop();
        return ([], new SourceFetchReport("Shikimori", false, (int)sw.ElapsedMilliseconds, 0, ex.Message));
    }
}

static async Task<AnimeItem?> FetchShikimoriByIdAsync(HttpClient client, string id, CancellationToken ct)
{
    try
    {
        using var resp = await client.GetAsync($"https://shikimori.one/api/animes/{Uri.EscapeDataString(id)}", ct);
        if (!resp.IsSuccessStatusCode) return null;

        using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var el = doc.RootElement;
        var baseItem = ParseShikimoriListItem(el);

        var genres = new List<string>();
        var genreIds = new List<int>();
        if (el.TryGetProperty("genres", out var gArr) && gArr.ValueKind == JsonValueKind.Array)
        {
            foreach (var g in gArr.EnumerateArray())
            {
                if (g.TryGetProperty("id", out var gid) && gid.ValueKind == JsonValueKind.Number)
                    genreIds.Add(gid.GetInt32());
                var gName = g.TryGetProperty("russian", out var gr) && !string.IsNullOrWhiteSpace(gr.GetString())
                    ? gr.GetString()!
                    : g.TryGetProperty("name", out var gn) ? gn.GetString() ?? "" : "";
                if (!string.IsNullOrWhiteSpace(gName))
                    genres.Add(gName);
            }
        }

        var rawDesc = el.TryGetProperty("description", out var descEl) ? descEl.GetString() ?? "" : "";
        var cleanDesc = Regex.Replace(rawDesc, @"\[/?[^\]]+\]", string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(cleanDesc))
            cleanDesc = baseItem.Description;

        return baseItem with
        {
            Genres = genres.Count > 0 ? genres : baseItem.Genres,
            GenreIds = genreIds.Count > 0 ? genreIds : baseItem.GenreIds,
            Description = cleanDesc
        };
    }
    catch
    {
        return null;
    }
}

static AnimeItem ParseShikimoriListItem(JsonElement el)
{
    var id = el.GetProperty("id").GetInt32().ToString();
    var name = el.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
    var russian = el.TryGetProperty("russian", out var r) ? r.GetString() : null;
    var title = !string.IsNullOrWhiteSpace(russian) ? russian! : name;

    string poster = "";
    if (el.TryGetProperty("image", out var img) && img.ValueKind == JsonValueKind.Object)
    {
        var rel = img.TryGetProperty("original", out var orig) ? orig.GetString()
            : img.TryGetProperty("preview", out var prev) ? prev.GetString() : "";
        poster = ExternalMetadataService.NormalizeShikimoriImageUrl(rel);
    }

    double? score = null;
    if (el.TryGetProperty("score", out var sc) && double.TryParse(sc.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsedScore))
    {
        score = parsedScore;
    }

    int? episodes = el.TryGetProperty("episodes", out var ep) && ep.ValueKind == JsonValueKind.Number
        ? ep.GetInt32()
        : null;
    if ((episodes is null or 0) && el.TryGetProperty("episodes_aired", out var ea) && ea.ValueKind == JsonValueKind.Number)
        episodes = ea.GetInt32();

    int? year = null;
    if (el.TryGetProperty("aired_on", out var aired) && aired.GetString() is { Length: >= 4 } airedStr && int.TryParse(airedStr[..4], out var y))
    {
        year = y;
    }

    var kind = el.TryGetProperty("kind", out var kd) ? kd.GetString() ?? "tv" : "tv";
    var status = el.TryGetProperty("status", out var st) ? st.GetString() ?? "released" : "released";
    var relUrl = el.TryGetProperty("url", out var u) ? u.GetString() ?? $"/animes/{id}" : $"/animes/{id}";

    return new AnimeItem(
        Id: id,
        ShikimoriId: id,
        MalId: id,
        Title: title,
        OriginalTitle: name,
        Kind: kind,
        Year: year,
        Score: score,
        Episodes: episodes > 0 ? episodes : 12,
        Status: status,
        Genres: [],
        GenreIds: [],
        Description: $"Shikimori ID #{id}",
        PosterUrl: poster,
        SourceUrl: $"https://shikimori.one{relUrl}",
        FetchedAt: DateTimeOffset.UtcNow
    );
}

static async Task<HostCheckResult> CheckPublicHostAsync(string host, CancellationToken ct)
{
    if (string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase))
        return HostCheckResult.BlockedPrivate;

    if (IPAddress.TryParse(host, out var directIp))
        return IsPublicIp(directIp) ? HostCheckResult.Allowed : HostCheckResult.BlockedPrivate;

    try
    {
        var addresses = await Dns.GetHostAddressesAsync(host, ct);
        if (addresses.Length == 0) return HostCheckResult.DnsFailed;
        return addresses.All(IsPublicIp) ? HostCheckResult.Allowed : HostCheckResult.BlockedPrivate;
    }
    catch
    {
        return HostCheckResult.DnsFailed;
    }
}

static bool IsPublicIp(IPAddress ip)
{
    if (IPAddress.IsLoopback(ip))
        return false;

    if (ip.IsIPv4MappedToIPv6)
        ip = ip.MapToIPv4();

    if (ip.AddressFamily == AddressFamily.InterNetwork)
    {
        var bytes = ip.GetAddressBytes();
        return bytes[0] switch
        {
            0 => false,
            10 => false,
            127 => false,
            169 when bytes[1] == 254 => false,
            172 when bytes[1] is >= 16 and <= 31 => false,
            192 when bytes[1] == 168 => false,
            _ => true
        };
    }

    if (ip.AddressFamily == AddressFamily.InterNetworkV6)
    {
        if (ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast)
            return false;
        var bytes = ip.GetAddressBytes();
        if ((bytes[0] & 0xFE) == 0xFC)
            return false;
    }

    return true;
}

public record CatalogResponse(
    List<AnimeItem> Items,
    SourceFetchReport Source,
    bool UsedFallback,
    bool FromCache,
    DateTimeOffset FetchedAt
);

public record SourceFetchReport(
    string Source,
    bool Ok,
    int LatencyMs,
    int Count,
    string? Error
);

public record AnimeGenre(int Id, string Name, string Russian);

public record AnimeItem(
    string Id,
    string ShikimoriId,
    string MalId,
    string Title,
    string? OriginalTitle,
    string Kind,
    int? Year,
    double? Score,
    int? Episodes,
    string Status,
    List<string> Genres,
    List<int> GenreIds,
    string Description,
    string PosterUrl,
    string SourceUrl,
    DateTimeOffset FetchedAt,
    string? FallbackPosterUrl = null,
    string? BannerUrl = null
);

enum HostCheckResult
{
    Allowed,
    BlockedPrivate,
    DnsFailed
}

public record ProbeResult(
    bool Ok,
    string Host,
    int StatusCode,
    int LatencyMs,
    string Protocol,
    string? Server,
    string? ContentType,
    DateTimeOffset CheckedAt,
    string? Error
);

public sealed record MediaEpisodeDto(
    [property: JsonPropertyName("ordinal")] decimal Ordinal,
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("hls_1080")] string? Hls1080,
    [property: JsonPropertyName("hls_720")] string? Hls720,
    [property: JsonPropertyName("hls_480")] string? Hls480
);

public sealed record MediaReleaseNameDto(
    [property: JsonPropertyName("main")] string Main,
    [property: JsonPropertyName("english")] string? English
);

public sealed record MediaReleaseDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("found")] bool Found,
    [property: JsonPropertyName("demo")] bool Demo,
    [property: JsonPropertyName("name")] MediaReleaseNameDto Name,
    [property: JsonPropertyName("external_player")] string? ExternalPlayer,
    [property: JsonPropertyName("episodes")] List<MediaEpisodeDto> Episodes,
    [property: JsonPropertyName("error")] string? Error = null,
    [property: JsonPropertyName("upstreamStatus")] int? UpstreamStatus = null,
    [property: JsonPropertyName("url")] string? Url = null
);

public sealed record AnimeVostEpisodeDto(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("hd")] string? Hd,
    [property: JsonPropertyName("std")] string? Std
);

public sealed record AnimeVostCacheEntry(
    string Id,
    string Title,
    List<AnimeVostEpisodeDto> Episodes,
    string FallbackUrl
);

public sealed record KodikResultEntry(
    string Link,
    string? TranslationTitle,
    string? TranslationName
);

public sealed record KodikResolveResult(
    List<KodikResultEntry> Entries,
    bool UpstreamOk,
    int StatusCode,
    string ErrorTitle,
    string ErrorDetail
);

public sealed record AnimeVostResolveResult(
    AnimeVostCacheEntry? Entry,
    bool UpstreamOk,
    int StatusCode,
    string ErrorTitle,
    string ErrorDetail,
    string? ExternalFrameUrl
);

public sealed record IframePlayerResolveResult(
    string? IframeUrl,
    bool UpstreamOk,
    int StatusCode,
    string ErrorTitle,
    string ErrorDetail
);

public sealed record SourceAvailabilityStatusDto(
    [property: JsonPropertyName("available")] bool? Available,
    [property: JsonPropertyName("checked")] bool Checked,
    [property: JsonPropertyName("reason")] string? Reason = null
);

public sealed record PlayerAvailabilityDto(
    [property: JsonPropertyName("kodik-all")] bool? KodikAll,
    [property: JsonPropertyName("kodik-2x2")] bool? Kodik2x2,
    [property: JsonPropertyName("kodik-anidub")] bool? KodikAnidub,
    [property: JsonPropertyName("kodik-banda")] bool? KodikBanda,
    [property: JsonPropertyName("kodik-jam")] bool? KodikJam,
    [property: JsonPropertyName("alloha")] bool? Alloha,
    [property: JsonPropertyName("aniboom")] bool? Aniboom,
    [property: JsonPropertyName("animevost-direct")] bool? AnimevostDirect,
    [property: JsonPropertyName("sources")] Dictionary<string, SourceAvailabilityStatusDto> Sources
);

public sealed record KodikTokenResolveResult(
    string? Token,
    bool IsManual,
    bool UpstreamOk
);

static class KodikTokenState
{
    public static readonly SemaphoreSlim Gate = new(1, 1);
}

public sealed record JikanAnimeData(
    int MalId,
    string? Title,
    string? TitleEnglish,
    string? TitleJapanese,
    List<string> Synonyms,
    string? Format,
    int? Year,
    int? Episodes,
    double? Score,
    string? Status,
    List<string> Studios,
    string? PosterUrl,
    string? TrailerEmbedUrl,
    string? Synopsis = null
);

public sealed record RelatedAnimeDto(
    [property: JsonPropertyName("id")] string Id,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("originalTitle")] string? OriginalTitle,
    [property: JsonPropertyName("relation")] string Relation,
    [property: JsonPropertyName("relationKey")] string RelationKey,
    [property: JsonPropertyName("kind")] string? Kind,
    [property: JsonPropertyName("year")] int? Year,
    [property: JsonPropertyName("posterUrl")] string? PosterUrl
);

public sealed record AniListAnimeData(
    int AnilistId,
    int? MalId,
    string? TitleRomaji,
    string? TitleEnglish,
    string? TitleNative,
    List<string> Synonyms,
    string? Format,
    int? Year,
    int? Episodes,
    int? AverageScore,
    string? Status,
    List<string> Studios,
    string? BannerUrl,
    string? CoverUrl,
    string? TrailerEmbedUrl,
    List<RelatedAnimeDto>? Relations = null,
    string? Description = null
);

public sealed record MetadataSourcesDto(
    [property: JsonPropertyName("jikan")] bool Jikan,
    [property: JsonPropertyName("anilist")] bool Anilist
);

public sealed record ExternalMetadataDto(
    [property: JsonPropertyName("shikiId")] string ShikiId,
    [property: JsonPropertyName("malId")] int? MalId,
    [property: JsonPropertyName("anilistId")] int? AnilistId,
    [property: JsonPropertyName("bannerUrl")] string? BannerUrl,
    [property: JsonPropertyName("posterUrl")] string? PosterUrl,
    [property: JsonPropertyName("malScore")] double? MalScore,
    [property: JsonPropertyName("anilistScore")] int? AnilistScore,
    [property: JsonPropertyName("studio")] string? Studio,
    [property: JsonPropertyName("studios")] List<string> Studios,
    [property: JsonPropertyName("status")] string? Status,
    [property: JsonPropertyName("format")] string? Format,
    [property: JsonPropertyName("year")] int? Year,
    [property: JsonPropertyName("episodes")] int? Episodes,
    [property: JsonPropertyName("trailerEmbedUrl")] string? TrailerEmbedUrl,
    [property: JsonPropertyName("titleEnglish")] string? TitleEnglish,
    [property: JsonPropertyName("titleJapanese")] string? TitleJapanese,
    [property: JsonPropertyName("titleRomaji")] string? TitleRomaji,
    [property: JsonPropertyName("synonyms")] List<string> Synonyms,
    [property: JsonPropertyName("sources")] MetadataSourcesDto Sources,
    [property: JsonPropertyName("relations")] List<RelatedAnimeDto> Relations,
    [property: JsonPropertyName("description")] string? Description = null
);

static class SiteLogoResolver
{
    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".webp", ".jpg", ".jpeg", ".svg", ".ico", ".gif"
    };

    public static string? FindLogoFile(string contentRoot)
    {
        var priorityDirs = new[]
        {
            Path.Combine(contentRoot, "wwwroot", "images"),
            Path.Combine(contentRoot, "wwwroot", "assets"),
            Path.Combine(contentRoot, "wwwroot"),
            Path.Combine(contentRoot, "images"),
            Path.Combine(contentRoot, "assets"),
            contentRoot
        };

        foreach (var dir in priorityDirs)
        {
            if (!Directory.Exists(dir)) continue;
            var match = Directory.EnumerateFiles(dir, "*", SearchOption.TopDirectoryOnly)
                .Where(f => ImageExtensions.Contains(Path.GetExtension(f)))
                .OrderByDescending(f => Path.GetFileNameWithoutExtension(f).Contains("logo", StringComparison.OrdinalIgnoreCase))
                .FirstOrDefault(f => Path.GetFileNameWithoutExtension(f).Contains("logo", StringComparison.OrdinalIgnoreCase));
            if (!string.IsNullOrEmpty(match))
                return match;
        }

        if (Directory.Exists(contentRoot))
        {
            foreach (var f in Directory.EnumerateFiles(contentRoot, "*", SearchOption.AllDirectories))
            {
                if (f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase) ||
                    f.Contains($"{Path.DirectorySeparatorChar}backup{Path.DirectorySeparatorChar}", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }
                if (ImageExtensions.Contains(Path.GetExtension(f)) &&
                    Path.GetFileNameWithoutExtension(f).Contains("logo", StringComparison.OrdinalIgnoreCase))
                {
                    return f;
                }
            }
        }

        return null;
    }
}

static class ExternalMetadataService
{
    private static readonly SemaphoreSlim JikanGate = new(1, 1);
    private static DateTimeOffset _lastJikanCallUtc = DateTimeOffset.MinValue;

    public static string NormalizeShikimoriImageUrl(string? rawRelOrUrl)
    {
        var trimmed = rawRelOrUrl?.Trim();
        if (string.IsNullOrEmpty(trimmed) ||
            trimmed.Contains("missing_", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }

        string resolved;
        if (trimmed.StartsWith("//", StringComparison.Ordinal))
            resolved = $"https:{trimmed}";
        else if (trimmed.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
                 trimmed.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            resolved = trimmed;
        else if (trimmed.StartsWith('/'))
            resolved = $"https://shikimori.io{trimmed}";
        else
            resolved = $"https://shikimori.io/{trimmed}";

        if (Uri.TryCreate(resolved, UriKind.Absolute, out var uri) &&
            (uri.Host.Equals("shikimori.one", StringComparison.OrdinalIgnoreCase) ||
             uri.Host.Equals("www.shikimori.one", StringComparison.OrdinalIgnoreCase)))
        {
            var ub = new UriBuilder(uri)
            {
                Scheme = Uri.UriSchemeHttps,
                Host = "shikimori.io",
                Port = -1
            };
            return ub.Uri.ToString();
        }

        return resolved;
    }

    public static async Task<JikanAnimeData?> FetchJikanAsync(
        IHttpClientFactory httpFactory,
        IMemoryCache cache,
        IConfiguration config,
        int malId,
        CancellationToken ct)
    {
        var cacheKey = $"jikan:anime:{malId}";
        if (cache.TryGetValue(cacheKey, out JikanAnimeData? cached) && cached is not null)
            return cached;

        var template = (config["MetadataApi:JikanBaseUrl"] ?? "https://api.jikan.moe/v4/anime/{id}").Trim();
        var url = template.Contains("{id}", StringComparison.OrdinalIgnoreCase)
            ? template.Replace("{id}", malId.ToString(CultureInfo.InvariantCulture), StringComparison.OrdinalIgnoreCase)
            : $"{template.TrimEnd('/')}/{malId}";

        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri))
            return null;

        await JikanGate.WaitAsync(ct);
        try
        {
            // Double-check cache after acquiring gate
            if (cache.TryGetValue(cacheKey, out cached) && cached is not null)
                return cached;

            var elapsed = DateTimeOffset.UtcNow - _lastJikanCallUtc;
            var minGap = TimeSpan.FromMilliseconds(360);
            if (elapsed < minGap)
            {
                await Task.Delay(minGap - elapsed, ct);
            }
            _lastJikanCallUtc = DateTimeOffset.UtcNow;

            var client = httpFactory.CreateClient("JikanClient");
            using var resp = await client.GetAsync(uri, ct);
            if (!resp.IsSuccessStatusCode)
                return null;

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Object)
                return null;

            var synonyms = new List<string>();
            if (data.TryGetProperty("title_synonyms", out var synArr) && synArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var s in synArr.EnumerateArray())
                {
                    if (s.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(s.GetString()))
                        synonyms.Add(s.GetString()!.Trim());
                }
            }

            var studios = new List<string>();
            if (data.TryGetProperty("studios", out var stArr) && stArr.ValueKind == JsonValueKind.Array)
            {
                foreach (var st in stArr.EnumerateArray())
                {
                    if (st.ValueKind == JsonValueKind.Object &&
                        st.TryGetProperty("name", out var stName) &&
                        stName.ValueKind == JsonValueKind.String &&
                        !string.IsNullOrWhiteSpace(stName.GetString()))
                    {
                        studios.Add(stName.GetString()!.Trim());
                    }
                }
            }

            int? year = null;
            if (data.TryGetProperty("year", out var yEl) && yEl.ValueKind == JsonValueKind.Number && yEl.TryGetInt32(out var yv))
            {
                year = yv;
            }
            else if (data.TryGetProperty("aired", out var airedEl) && airedEl.ValueKind == JsonValueKind.Object &&
                     airedEl.TryGetProperty("prop", out var propEl) && propEl.ValueKind == JsonValueKind.Object &&
                     propEl.TryGetProperty("from", out var fromEl) && fromEl.ValueKind == JsonValueKind.Object &&
                     fromEl.TryGetProperty("year", out var fyEl) && fyEl.ValueKind == JsonValueKind.Number && fyEl.TryGetInt32(out var fy))
            {
                year = fy;
            }

            int? episodes = data.TryGetProperty("episodes", out var epEl) && epEl.ValueKind == JsonValueKind.Number && epEl.TryGetInt32(out var ep)
                ? ep
                : null;

            double? score = data.TryGetProperty("score", out var scEl) && scEl.ValueKind == JsonValueKind.Number && scEl.TryGetDouble(out var sc)
                ? sc
                : null;

            string? posterUrl = null;
            if (data.TryGetProperty("images", out var imgs) && imgs.ValueKind == JsonValueKind.Object &&
                imgs.TryGetProperty("jpg", out var jpg) && jpg.ValueKind == JsonValueKind.Object)
            {
                posterUrl = GetTrimmedString(jpg, "large_image_url") ?? GetTrimmedString(jpg, "image_url");
            }

            string? trailerEmbed = null;
            if (data.TryGetProperty("trailer", out var trEl) && trEl.ValueKind == JsonValueKind.Object)
            {
                var ytId = GetTrimmedString(trEl, "youtube_id");
                var embedRaw = GetTrimmedString(trEl, "embed_url");
                var watchRaw = GetTrimmedString(trEl, "url");
                trailerEmbed = NormalizeYouTubeEmbedUrl(ytId, embedRaw, watchRaw);
            }

            var result = new JikanAnimeData(
                MalId: malId,
                Title: GetTrimmedString(data, "title"),
                TitleEnglish: GetTrimmedString(data, "title_english"),
                TitleJapanese: GetTrimmedString(data, "title_japanese"),
                Synonyms: synonyms,
                Format: GetTrimmedString(data, "type")?.ToLowerInvariant(),
                Year: year,
                Episodes: episodes,
                Score: score,
                Status: GetTrimmedString(data, "status"),
                Studios: studios,
                PosterUrl: posterUrl,
                TrailerEmbedUrl: trailerEmbed,
                Synopsis: CleanDescriptionText(GetTrimmedString(data, "synopsis"))
            );

            cache.Set(cacheKey, result, TimeSpan.FromHours(2));
            return result;
        }
        catch
        {
            return null;
        }
        finally
        {
            JikanGate.Release();
        }
    }

    public static async Task<AniListAnimeData?> FetchAniListAsync(
        IHttpClientFactory httpFactory,
        IMemoryCache cache,
        IConfiguration config,
        int? malId,
        string? searchTitle,
        CancellationToken ct)
    {
        var normalizedTitle = (searchTitle ?? "").Trim();
        var cacheKey = malId.HasValue
            ? $"anilist:anime:mal:{malId.Value}"
            : $"anilist:anime:search:{normalizedTitle.ToLowerInvariant()}";

        if (cache.TryGetValue(cacheKey, out AniListAnimeData? cached) && cached is not null)
            return cached;

        var endpoint = (config["MetadataApi:AniListGraphQlUrl"] ?? "https://graphql.anilist.co").Trim();
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            return null;

        var client = httpFactory.CreateClient("AniListClient");

        AniListAnimeData? data = null;
        if (malId.HasValue)
        {
            data = await QueryAniListSingleAsync(client, uri, malId.Value, null, ct);
        }

        if (data is null && !string.IsNullOrWhiteSpace(normalizedTitle))
        {
            data = await QueryAniListSingleAsync(client, uri, null, normalizedTitle, ct);
        }

        if (data is not null)
        {
            cache.Set(cacheKey, data, TimeSpan.FromHours(2));
        }

        return data;
    }

    public static async Task<Dictionary<int, AniListAnimeData>> FetchAniListBatchByMalIdsAsync(
        IHttpClientFactory httpFactory,
        IMemoryCache cache,
        IConfiguration config,
        IReadOnlyList<int> malIds,
        CancellationToken ct)
    {
        var result = new Dictionary<int, AniListAnimeData>();
        var missingIds = new List<int>();

        foreach (var mid in malIds)
        {
            if (mid <= 0) continue;
            if (cache.TryGetValue($"anilist:anime:mal:{mid}", out AniListAnimeData? cached) && cached is not null)
            {
                result[mid] = cached;
            }
            else if (!missingIds.Contains(mid))
            {
                missingIds.Add(mid);
            }
        }

        if (missingIds.Count == 0)
            return result;

        var endpoint = (config["MetadataApi:AniListGraphQlUrl"] ?? "https://graphql.anilist.co").Trim();
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri))
            return result;

        const string gqlBatch = @"
query ($ids: [Int]) {
  Page(perPage: 25) {
    media(idMal_in: $ids, type: ANIME) {
      id
      idMal
      title { romaji english native }
      synonyms
      format
      status
      episodes
      seasonYear
      averageScore
      bannerImage
      coverImage { extraLarge large }
      description(asHtml: false)
      studios(isMain: true) { nodes { name } }
      trailer { id site }
      relations {
        edges {
          relationType(version: 2)
          node {
            idMal
            type
            title { romaji english }
            format
            seasonYear
            coverImage { large medium }
          }
        }
      }
    }
  }
}";

        try
        {
            var client = httpFactory.CreateClient("AniListClient");
            var payload = new { query = gqlBatch, variables = new { ids = missingIds } };
            using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var resp = await client.PostAsync(uri, content, ct);
            if (!resp.IsSuccessStatusCode)
                return result;

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Object ||
                !dataEl.TryGetProperty("Page", out var pageEl) || pageEl.ValueKind != JsonValueKind.Object ||
                !pageEl.TryGetProperty("media", out var mediaArr) || mediaArr.ValueKind != JsonValueKind.Array)
            {
                return result;
            }

            foreach (var media in mediaArr.EnumerateArray())
            {
                var parsed = ParseAniListMediaElement(media, null);
                if (parsed?.MalId is int mid && mid > 0)
                {
                    result[mid] = parsed;
                    cache.Set($"anilist:anime:mal:{mid}", parsed, TimeSpan.FromHours(2));
                }
            }
        }
        catch
        {
            // Return whatever was cached without failing catalog load
        }

        return result;
    }

    private static async Task<AniListAnimeData?> QueryAniListSingleAsync(
        HttpClient client,
        Uri uri,
        int? idMal,
        string? search,
        CancellationToken ct)
    {
        const string gqlByIdMal = @"
query ($idMal: Int) {
  Media(idMal: $idMal, type: ANIME) {
    id
    idMal
    title { romaji english native }
    synonyms
    format
    status
    episodes
    seasonYear
    averageScore
    bannerImage
    coverImage { extraLarge large }
    description(asHtml: false)
    studios(isMain: true) { nodes { name } }
    trailer { id site }
    relations {
      edges {
        relationType(version: 2)
        node {
          idMal
          type
          title { romaji english }
          format
          seasonYear
          coverImage { large medium }
        }
      }
    }
  }
}";
        const string gqlBySearch = @"
query ($search: String) {
  Media(search: $search, type: ANIME) {
    id
    idMal
    title { romaji english native }
    synonyms
    format
    status
    episodes
    seasonYear
    averageScore
    bannerImage
    coverImage { extraLarge large }
    description(asHtml: false)
    studios(isMain: true) { nodes { name } }
    trailer { id site }
    relations {
      edges {
        relationType(version: 2)
        node {
          idMal
          type
          title { romaji english }
          format
          seasonYear
          coverImage { large medium }
        }
      }
    }
  }
}";

        object payload = idMal.HasValue
            ? new { query = gqlByIdMal, variables = new { idMal = idMal.Value } }
            : new { query = gqlBySearch, variables = new { search } };

        try
        {
            using var content = new ByteArrayContent(JsonSerializer.SerializeToUtf8Bytes(payload));
            content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
            using var resp = await client.PostAsync(uri, content, ct);
            if (!resp.IsSuccessStatusCode)
                return null;

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (!doc.RootElement.TryGetProperty("data", out var dataEl) || dataEl.ValueKind != JsonValueKind.Object)
                return null;
            if (!dataEl.TryGetProperty("Media", out var media) || media.ValueKind != JsonValueKind.Object)
                return null;

            return ParseAniListMediaElement(media, idMal);
        }
        catch
        {
            return null;
        }
    }

    private static AniListAnimeData? ParseAniListMediaElement(JsonElement media, int? fallbackMalId)
    {
        var anilistId = media.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.Number
            ? idEl.GetInt32()
            : 0;
        if (anilistId <= 0)
            return null;

        int? parsedMalId = media.TryGetProperty("idMal", out var malEl) && malEl.ValueKind == JsonValueKind.Number
            ? malEl.GetInt32()
            : fallbackMalId;

        string? romaji = null, english = null, nativeTitle = null;
        if (media.TryGetProperty("title", out var titleEl) && titleEl.ValueKind == JsonValueKind.Object)
        {
            romaji = GetTrimmedString(titleEl, "romaji");
            english = GetTrimmedString(titleEl, "english");
            nativeTitle = GetTrimmedString(titleEl, "native");
        }

        var synonyms = new List<string>();
        if (media.TryGetProperty("synonyms", out var synEl) && synEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var s in synEl.EnumerateArray())
            {
                if (s.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(s.GetString()))
                    synonyms.Add(s.GetString()!.Trim());
            }
        }

        var studios = new List<string>();
        if (media.TryGetProperty("studios", out var stEl) && stEl.ValueKind == JsonValueKind.Object &&
            stEl.TryGetProperty("nodes", out var nodesEl) && nodesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var n in nodesEl.EnumerateArray())
            {
                if (n.ValueKind == JsonValueKind.Object)
                {
                    var stName = GetTrimmedString(n, "name");
                    if (!string.IsNullOrEmpty(stName))
                        studios.Add(stName);
                }
            }
        }

        string? coverUrl = null;
        if (media.TryGetProperty("coverImage", out var covEl) && covEl.ValueKind == JsonValueKind.Object)
        {
            coverUrl = GetTrimmedString(covEl, "extraLarge") ?? GetTrimmedString(covEl, "large");
        }

        string? trailerEmbed = null;
        if (media.TryGetProperty("trailer", out var trEl) && trEl.ValueKind == JsonValueKind.Object)
        {
            var site = GetTrimmedString(trEl, "site");
            var trId = GetTrimmedString(trEl, "id");
            if (string.Equals(site, "youtube", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(trId))
            {
                trailerEmbed = NormalizeYouTubeEmbedUrl(trId, null, null);
            }
        }

        var relations = new List<RelatedAnimeDto>();
        if (media.TryGetProperty("relations", out var relRoot) && relRoot.ValueKind == JsonValueKind.Object &&
            relRoot.TryGetProperty("edges", out var edgesEl) && edgesEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var edge in edgesEl.EnumerateArray())
            {
                if (edge.ValueKind != JsonValueKind.Object) continue;
                var relType = GetTrimmedString(edge, "relationType") ?? "OTHER";
                if (!edge.TryGetProperty("node", out var node) || node.ValueKind != JsonValueKind.Object) continue;

                var mediaType = GetTrimmedString(node, "type");
                if (!string.Equals(mediaType, "ANIME", StringComparison.OrdinalIgnoreCase)) continue;
                if (!node.TryGetProperty("idMal", out var relMalEl) || relMalEl.ValueKind != JsonValueKind.Number) continue;

                var relId = relMalEl.GetInt32();
                if (relId <= 0) continue;

                string? relRomaji = null, relEnglish = null;
                if (node.TryGetProperty("title", out var rtEl) && rtEl.ValueKind == JsonValueKind.Object)
                {
                    relRomaji = GetTrimmedString(rtEl, "romaji");
                    relEnglish = GetTrimmedString(rtEl, "english");
                }
                var relTitle = relEnglish ?? relRomaji ?? $"#{relId}";
                var relKind = GetTrimmedString(node, "format")?.ToLowerInvariant();
                int? relYear = node.TryGetProperty("seasonYear", out var rsyEl) && rsyEl.ValueKind == JsonValueKind.Number ? rsyEl.GetInt32() : null;
                string? relPoster = null;
                if (node.TryGetProperty("coverImage", out var rcovEl) && rcovEl.ValueKind == JsonValueKind.Object)
                {
                    relPoster = GetTrimmedString(rcovEl, "large") ?? GetTrimmedString(rcovEl, "medium");
                }

                relations.Add(new RelatedAnimeDto(
                    Id: relId.ToString(CultureInfo.InvariantCulture),
                    Title: relTitle,
                    OriginalTitle: relRomaji,
                    Relation: relType,
                    RelationKey: NormalizeRelationCategory(relType, relKind),
                    Kind: relKind,
                    Year: relYear,
                    PosterUrl: relPoster
                ));
            }
        }

        return new AniListAnimeData(
            AnilistId: anilistId,
            MalId: parsedMalId,
            TitleRomaji: romaji,
            TitleEnglish: english,
            TitleNative: nativeTitle,
            Synonyms: synonyms,
            Format: GetTrimmedString(media, "format")?.ToLowerInvariant(),
            Year: media.TryGetProperty("seasonYear", out var syEl) && syEl.ValueKind == JsonValueKind.Number ? syEl.GetInt32() : null,
            Episodes: media.TryGetProperty("episodes", out var epEl) && epEl.ValueKind == JsonValueKind.Number ? epEl.GetInt32() : null,
            AverageScore: media.TryGetProperty("averageScore", out var asEl) && asEl.ValueKind == JsonValueKind.Number ? asEl.GetInt32() : null,
            Status: GetTrimmedString(media, "status"),
            Studios: studios,
            BannerUrl: GetTrimmedString(media, "bannerImage"),
            CoverUrl: coverUrl,
            TrailerEmbedUrl: trailerEmbed,
            Relations: relations,
            Description: CleanDescriptionText(GetTrimmedString(media, "description"))
        );
    }

    private static string? CleanDescriptionText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw))
            return null;
        var cleaned = Regex.Replace(raw, @"<[^>]+>", " ");
        cleaned = Regex.Replace(cleaned, @"\[/?[^\]]+\]", " ");
        cleaned = Regex.Replace(cleaned, @"\(Source:[^)]+\)", string.Empty, RegexOptions.IgnoreCase);
        cleaned = Regex.Replace(cleaned, @"\s{2,}", " ").Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? null : cleaned;
    }

    private static string? GetTrimmedString(JsonElement obj, string propName)
    {
        if (!obj.TryGetProperty(propName, out var prop) || prop.ValueKind != JsonValueKind.String)
            return null;
        var val = prop.GetString()?.Trim();
        return string.IsNullOrEmpty(val) ? null : val;
    }

    private static string? NormalizeYouTubeEmbedUrl(string? youtubeId, string? embedUrl, string? watchUrl)
    {
        var cleanId = youtubeId?.Trim();
        if (string.IsNullOrEmpty(cleanId) && !string.IsNullOrEmpty(embedUrl))
        {
            var m = Regex.Match(embedUrl, @"youtube(?:-nocookie)?\.com/embed/([a-zA-Z0-9_-]{6,})");
            if (m.Success) cleanId = m.Groups[1].Value;
        }
        if (string.IsNullOrEmpty(cleanId) && !string.IsNullOrEmpty(watchUrl))
        {
            var m = Regex.Match(watchUrl, @"(?:v=|youtu\.be/)([a-zA-Z0-9_-]{6,})");
            if (m.Success) cleanId = m.Groups[1].Value;
        }

        if (!string.IsNullOrEmpty(cleanId) && Regex.IsMatch(cleanId, @"^[a-zA-Z0-9_-]{6,}$"))
        {
            return $"https://www.youtube.com/embed/{cleanId}?rel=0";
        }

        if (!string.IsNullOrEmpty(embedUrl) &&
            Uri.TryCreate(embedUrl, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return uri.ToString();
        }

        return null;
    }

    private static string NormalizeRelationCategory(string? relation, string? kind)
    {
        var normRel = (relation ?? "").Trim().ToLowerInvariant().Replace("-", "_").Replace(" ", "_");
        var normKind = (kind ?? "").Trim().ToLowerInvariant();

        if (normRel is "sequel" or "продолжение")
            return "sequel";
        if (normRel is "prequel" or "предыстория" or "приквел")
            return "prequel";
        if (normRel is "spin_off" or "spinoff" or "side_story" or "спин_офф" or "ответвление" or "другая_история")
            return "spinoff";
        if (normRel is "alternative_setting" or "alternative_version" or "adaptation" or "parent_story" or "parent" or "full_story" or
            "альтернативная_версия" or "альтернативный_сеттинг" or "основная_история" or "полная_версия")
            return "alternative";
        if (normRel is "summary" or "пересказ" ||
            normKind is "movie" or "ova" or "special" or "tv_special")
            return "specials";

        return "other";
    }

    public static async Task<List<RelatedAnimeDto>> FetchShikimoriRelationsAsync(
        IHttpClientFactory httpFactory,
        IMemoryCache cache,
        IConfiguration config,
        string shikiId,
        CancellationToken ct)
    {
        var cacheKey = $"shikimori:relations:{shikiId}";
        if (cache.TryGetValue(cacheKey, out List<RelatedAnimeDto>? cached) && cached is not null)
            return cached;

        var rawTemplate = (config["MetadataApi:ShikimoriRelatedUrl"] ?? "https://shikimori.one/api/animes/{id}/related").Trim();
        var urlStr = rawTemplate.Replace("{id}", Uri.EscapeDataString(shikiId), StringComparison.OrdinalIgnoreCase);
        if (!Uri.TryCreate(urlStr, UriKind.Absolute, out var uri))
            return [];

        try
        {
            var client = httpFactory.CreateClient("ShikimoriClient");
            using var resp = await client.GetAsync(uri, ct);
            if (!resp.IsSuccessStatusCode)
                return [];

            using var doc = await JsonDocument.ParseAsync(await resp.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
            if (doc.RootElement.ValueKind != JsonValueKind.Array)
                return [];

            var list = new List<RelatedAnimeDto>();
            foreach (var item in doc.RootElement.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object) continue;
                if (!item.TryGetProperty("anime", out var animeEl) || animeEl.ValueKind != JsonValueKind.Object) continue;
                if (!animeEl.TryGetProperty("id", out var idEl) || idEl.ValueKind != JsonValueKind.Number) continue;

                var relId = idEl.GetInt32().ToString(CultureInfo.InvariantCulture);
                var name = GetTrimmedString(animeEl, "name") ?? "";
                var russian = GetTrimmedString(animeEl, "russian");
                var title = !string.IsNullOrWhiteSpace(russian) ? russian! : (!string.IsNullOrWhiteSpace(name) ? name : $"#{relId}");

                var relEn = GetTrimmedString(item, "relation");
                var relRu = GetTrimmedString(item, "relation_russian");
                var kind = GetTrimmedString(animeEl, "kind")?.ToLowerInvariant();

                int? relYear = null;
                var airedOn = GetTrimmedString(animeEl, "aired_on");
                if (!string.IsNullOrEmpty(airedOn) && airedOn.Length >= 4 && int.TryParse(airedOn[..4], out var parsedYear))
                {
                    relYear = parsedYear;
                }

                string? posterUrl = null;
                if (animeEl.TryGetProperty("image", out var imgEl) && imgEl.ValueKind == JsonValueKind.Object)
                {
                    var relPath = GetTrimmedString(imgEl, "preview") ?? GetTrimmedString(imgEl, "original");
                    var normalizedRelPoster = NormalizeShikimoriImageUrl(relPath);
                    if (!string.IsNullOrEmpty(normalizedRelPoster))
                        posterUrl = normalizedRelPoster;
                }

                list.Add(new RelatedAnimeDto(
                    Id: relId,
                    Title: title,
                    OriginalTitle: string.IsNullOrWhiteSpace(name) ? null : name,
                    Relation: relRu ?? relEn ?? "Связанное",
                    RelationKey: NormalizeRelationCategory(relEn ?? relRu, kind),
                    Kind: kind,
                    Year: relYear,
                    PosterUrl: posterUrl
                ));
            }

            if (list.Count > 0)
            {
                cache.Set(cacheKey, list, TimeSpan.FromHours(2));
            }

            return list;
        }
        catch
        {
            return [];
        }
    }

    public static async Task<List<RelatedAnimeDto>> GetFastRelationsAsync(
        string shikiId,
        string? titleHint,
        IConfiguration config,
        IHttpClientFactory httpFactory,
        IMemoryCache cache,
        CancellationToken ct)
    {
        int? malId = int.TryParse(shikiId, out var parsed) && parsed > 0 ? parsed : null;
        AniListAnimeData? cachedAl = null;
        if (malId.HasValue)
        {
            cache.TryGetValue($"anilist:anime:mal:{malId.Value}", out cachedAl);
        }

        var shikiTask = FetchShikimoriRelationsAsync(httpFactory, cache, config, shikiId, ct);
        var aniTask = cachedAl is not null
            ? Task.FromResult<AniListAnimeData?>(cachedAl)
            : FetchAniListAsync(httpFactory, cache, config, malId, titleHint, ct);

        var shikiRelations = await shikiTask;
        if (shikiRelations.Count > 0)
        {
            // Don't block on a slow AniList response when Shikimori already delivered relations
            await Task.WhenAny(aniTask, Task.Delay(300, ct));
        }
        else
        {
            await aniTask;
        }

        var aniRelations = aniTask.IsCompletedSuccessfully ? (aniTask.Result?.Relations ?? []) : [];
        var merged = new List<RelatedAnimeDto>();
        var seen = new HashSet<string>(StringComparer.Ordinal) { shikiId };
        foreach (var r in shikiRelations.Concat(aniRelations))
        {
            if (seen.Add(r.Id))
            {
                merged.Add(r);
            }
        }
        return merged;
    }

    public static async Task<ExternalMetadataDto> GetMergedAsync(
        string shikiId,
        string? titleHint,
        IConfiguration config,
        IHttpClientFactory httpFactory,
        IMemoryCache cache,
        CancellationToken ct,
        bool includeRelations = false)
    {
        int? malId = int.TryParse(shikiId, out var parsed) && parsed > 0 ? parsed : null;

        var jikanTask = malId.HasValue
            ? FetchJikanAsync(httpFactory, cache, config, malId.Value, ct)
            : Task.FromResult<JikanAnimeData?>(null);

        var anilistTask = FetchAniListAsync(httpFactory, cache, config, malId, titleHint, ct);
        var relationsTask = includeRelations
            ? FetchShikimoriRelationsAsync(httpFactory, cache, config, shikiId, ct)
            : Task.FromResult(new List<RelatedAnimeDto>());

        await Task.WhenAll(jikanTask, anilistTask, relationsTask);

        var jikan = jikanTask.Result;
        var anilist = anilistTask.Result;
        var shikiRelations = relationsTask.Result;

        var mergedRelations = new List<RelatedAnimeDto>();
        var seenRelIds = new HashSet<string>(StringComparer.Ordinal) { shikiId };
        if (includeRelations)
        {
            foreach (var r in shikiRelations.Concat(anilist?.Relations ?? []))
            {
                if (seenRelIds.Add(r.Id))
                {
                    mergedRelations.Add(r);
                }
            }
        }

        var studios = (jikan?.Studios is { Count: > 0 } ? jikan.Studios : anilist?.Studios) ?? [];
        var synonyms = new List<string>();
        foreach (var s in (jikan?.Synonyms ?? []).Concat(anilist?.Synonyms ?? []))
        {
            if (!string.IsNullOrWhiteSpace(s) && !synonyms.Contains(s, StringComparer.OrdinalIgnoreCase))
                synonyms.Add(s);
        }

        return new ExternalMetadataDto(
            ShikiId: shikiId,
            MalId: jikan?.MalId ?? anilist?.MalId ?? malId,
            AnilistId: anilist?.AnilistId,
            BannerUrl: anilist?.BannerUrl,
            PosterUrl: anilist?.CoverUrl ?? jikan?.PosterUrl,
            MalScore: jikan?.Score,
            AnilistScore: anilist?.AverageScore,
            Studio: studios.FirstOrDefault(),
            Studios: studios,
            Status: jikan?.Status ?? anilist?.Status,
            Format: jikan?.Format ?? anilist?.Format,
            Year: jikan?.Year ?? anilist?.Year,
            Episodes: jikan?.Episodes ?? anilist?.Episodes,
            TrailerEmbedUrl: jikan?.TrailerEmbedUrl ?? anilist?.TrailerEmbedUrl,
            TitleEnglish: jikan?.TitleEnglish ?? anilist?.TitleEnglish,
            TitleJapanese: jikan?.TitleJapanese ?? anilist?.TitleNative,
            TitleRomaji: jikan?.Title ?? anilist?.TitleRomaji,
            Synonyms: synonyms,
            Sources: new MetadataSourcesDto(jikan is not null, anilist is not null),
            Relations: mergedRelations,
            Description: jikan?.Synopsis ?? anilist?.Description
        );
    }
}

static class FallbackCatalog
{
    public static readonly List<AnimeGenre> Genres =
    [
        new(1, "Action", "Экшен"),
        new(2, "Adventure", "Приключения"),
        new(4, "Comedy", "Комедия"),
        new(8, "Drama", "Драма"),
        new(10, "Fantasy", "Фэнтези"),
        new(14, "Horror", "Ужасы"),
        new(7, "Mystery", "Детектив"),
        new(22, "Romance", "Романтика"),
        new(24, "Sci-Fi", "Фантастика"),
        new(36, "Slice of Life", "Повседневность"),
        new(30, "Sports", "Спорт"),
        new(37, "Supernatural", "Сверхъестественное"),
        new(41, "Thriller", "Триллер"),
        new(27, "Shounen", "Сёнен"),
        new(42, "Seinen", "Сэйнэн")
    ];

    private sealed record LocalizedAnime(
        AnimeItem BaseItem,
        Dictionary<string, (string Title, List<string> Genres, string Description)> Translations
    );

    private static readonly List<LocalizedAnime> Seed =
    [
        new(
            new("52991", "52991", "52991", "Фрірен, що проводжає в останню путь", "Sousou no Frieren", "tv", 2023, 9.3, 28, "released",
                [], [2, 8, 10, 27], "", "https://cdn.myanimelist.net/images/anime/1015/138006l.jpg", "https://shikimori.one/animes/52991-sousou-no-frieren", DateTimeOffset.UtcNow),
            new()
            {
                ["uk"] = ("Фрірен, що проводжає в останню путь", ["Пригоди", "Драма", "Фентезі"], "Після перемоги над Королем демонів ельфійка-маг Фрірен вирушає в нову подорож."),
                ["ru"] = ("Провожающая в последний путь Фрирен", ["Приключения", "Драма", "Фэнтези"], "После победы над Королём демонов эльфийка-маг Фрирен отправляется в новое путешествие."),
                ["en"] = ("Frieren: Beyond Journey's End", ["Adventure", "Drama", "Fantasy"], "After defeating the Demon King, elven mage Frieren embarks on a new journey.")
            }
        ),
        new(
            new("16498", "16498", "16498", "Атака титанів", "Shingeki no Kyojin", "tv", 2013, 8.6, 25, "released",
                [], [1, 8, 10, 27], "", "https://cdn.myanimelist.net/images/anime/10/47347l.jpg", "https://shikimori.one/animes/16498-shingeki-no-kyojin", DateTimeOffset.UtcNow),
            new()
            {
                ["uk"] = ("Атака титанів", ["Екшен", "Драма", "Фентезі"], "Людство ховається за велетенськими мурами від титанів."),
                ["ru"] = ("Атака титанов", ["Экшен", "Драма", "Фэнтези"], "Человечество укрылось за гигантскими стенами от титанов."),
                ["en"] = ("Attack on Titan", ["Action", "Drama", "Fantasy"], "Humanity lives behind giant walls to survive the Titans.")
            }
        ),
        new(
            new("5114", "5114", "5114", "Сталевий алхімік: Братерство", "Fullmetal Alchemist: Brotherhood", "tv", 2009, 9.1, 64, "released",
                [], [1, 2, 8, 10, 27], "", "https://cdn.myanimelist.net/images/anime/1208/94745l.jpg", "https://shikimori.one/animes/5114-fullmetal-alchemy-brotherhood", DateTimeOffset.UtcNow),
            new()
            {
                ["uk"] = ("Сталевий алхімік: Братерство", ["Екшен", "Пригоди", "Драма"], "Брати Елріки шукають Філософський камінь, щоб повернути свої тіла."),
                ["ru"] = ("Стальной алхимик: Братство", ["Экшен", "Приключения", "Драма"], "Братья Элрики ищут Философский камень, чтобы вернуть свои тела."),
                ["en"] = ("Fullmetal Alchemist: Brotherhood", ["Action", "Adventure", "Drama"], "Two brothers search for the Philosopher's Stone to restore their bodies.")
            }
        ),
        new(
            new("32281", "32281", "32281", "Твоє ім'я", "Kimi no Na wa.", "movie", 2016, 8.8, 1, "released",
                [], [8, 22, 37], "", "https://cdn.myanimelist.net/images/anime/5/87048l.jpg", "https://shikimori.one/animes/32281-kimi-no-na-wa", DateTimeOffset.UtcNow),
            new()
            {
                ["uk"] = ("Твоє ім'я", ["Драма", "Романтика", "Надприродне"], "Двоє підлітків із різних куточків Японії загадково міняються тілами у снах."),
                ["ru"] = ("Твоё имя", ["Драма", "Романтика", "Сверхъестественное"], "Двое подростков из разных уголков Японии загадочно меняются телами во снах."),
                ["en"] = ("Your Name.", ["Drama", "Romance", "Supernatural"], "Two teenagers share a profound, magical connection upon discovering they are swapping bodies.")
            }
        ),
        new(
            new("9253", "9253", "9253", "Брама Штейна", "Steins;Gate", "tv", 2011, 9.1, 24, "released",
                [], [8, 24, 41], "", "https://cdn.myanimelist.net/images/anime/1935/127974l.jpg", "https://shikimori.one/animes/9253-steins-gate", DateTimeOffset.UtcNow),
            new()
            {
                ["uk"] = ("Брама Штейна", ["Драма", "Фантастика", "Трилер"], "Самопроголошений божевільний учений випадково винаходить спосіб надсилати повідомлення в минуле."),
                ["ru"] = ("Врата Штейна", ["Драма", "Фантастика", "Триллер"], "Самопровозглашённый безумный учёный случайно изобретает способ отправлять сообщения в прошлое."),
                ["en"] = ("Steins;Gate", ["Drama", "Sci-Fi", "Thriller"], "A group of friends accidentally creates a device capable of sending messages to the past.")
            }
        ),
        new(
            new("52034", "52034", "52034", "Дитя ідола", "Oshi no Ko", "tv", 2023, 8.6, 11, "ongoing",
                [], [8, 37, 42], "", "https://cdn.myanimelist.net/images/anime/1812/134736l.jpg", "https://shikimori.one/animes/52034-oshi-no-ko", DateTimeOffset.UtcNow),
            new()
            {
                ["uk"] = ("Дитя ідола", ["Драма", "Надприродне", "Сейнен"], "Погляд на зворотний бік японської індустрії айдолів очима переродженого лікаря."),
                ["ru"] = ("Звёздное дитя", ["Драма", "Сверхъестественное", "Сэйнэн"], "Взгляд на обратную сторону японской индустрии айдолов глазами перерождённого врача."),
                ["en"] = ("Oshi no Ko", ["Drama", "Supernatural", "Seinen"], "A doctor is reborn as the son of his favorite idol and uncovers the dark side of showbiz.")
            }
        )
    ];

    public static List<AnimeItem> Filter(
        string query,
        string kind,
        string status,
        string genre,
        string order,
        int? minScore,
        string year,
        string lang)
    {
        int? genreId = int.TryParse(genre, out var gId) ? gId : null;
        int? yearNum = int.TryParse(year, out var yNum) ? yNum : null;

        var filtered = Seed
            .Select(e => Localize(e, lang))
            .Where(item =>
            {
                if (!string.IsNullOrEmpty(kind) && !string.Equals(item.Kind, kind, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (!string.IsNullOrEmpty(status) && !string.Equals(item.Status, status, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (genreId.HasValue && !item.GenreIds.Contains(genreId.Value))
                    return false;
                if (minScore.HasValue && (item.Score ?? 0) < minScore.Value)
                    return false;
                if (yearNum.HasValue && item.Year != yearNum.Value)
                    return false;
                if (!string.IsNullOrEmpty(query))
                {
                    bool matches = item.Title.Contains(query, StringComparison.OrdinalIgnoreCase)
                        || (item.OriginalTitle?.Contains(query, StringComparison.OrdinalIgnoreCase) ?? false)
                        || item.Genres.Any(g => g.Contains(query, StringComparison.OrdinalIgnoreCase));
                    if (!matches) return false;
                }
                return true;
            });

        filtered = order switch
        {
            "ranked" => filtered.OrderByDescending(i => i.Score ?? 0),
            "aired_on" => filtered.OrderByDescending(i => i.Year ?? 0),
            "name" => filtered.OrderBy(i => i.Title, StringComparer.OrdinalIgnoreCase),
            "episodes" => filtered.OrderByDescending(i => i.Episodes ?? 0),
            _ => filtered
        };

        return filtered.ToList();
    }

    public static AnimeItem? FindById(string id, string lang)
    {
        var match = Seed.FirstOrDefault(e => string.Equals(e.BaseItem.Id, id, StringComparison.OrdinalIgnoreCase));
        return match is null ? null : Localize(match, lang);
    }

    private static AnimeItem Localize(LocalizedAnime entry, string lang)
    {
        var tr = entry.Translations.TryGetValue(lang, out var val) ? val : entry.Translations["uk"];
        return entry.BaseItem with
        {
            Title = tr.Title,
            Genres = tr.Genres,
            Description = tr.Description
        };
    }
}

static class DesktopAppLauncher
{
    public static int PickLocalPort(int preferredPort)
    {
        for (int port = preferredPort; port < preferredPort + 10; port++)
        {
            try
            {
                using var listener = new TcpListener(IPAddress.Loopback, port);
                listener.Start();
                listener.Stop();
                return port;
            }
            catch
            {
                // Port already in use, try next
            }
        }
        return 0;
    }

    public static Process? LaunchAppWindow(string url, int adblockProxyPort = 0)
    {
        var browserPath = FindChromiumBrowserPath();
        if (!string.IsNullOrEmpty(browserPath))
        {
            try
            {
                var profileDir = GetProfileDir();
                Directory.CreateDirectory(profileDir);

                var proxyArg = adblockProxyPort > 0
                    ? $" --proxy-server=\"http://127.0.0.1:{adblockProxyPort}\" --proxy-bypass-list=\"<-loopback>;localhost;127.0.0.1\""
                    : "";
                var args = $"--app=\"{url}\" --user-data-dir=\"{profileDir}\" --new-window --no-first-run --no-default-browser-check --window-size=1360,860{proxyArg}";
                return Process.Start(new ProcessStartInfo
                {
                    FileName = browserPath,
                    Arguments = args,
                    UseShellExecute = false
                });
            }
            catch
            {
                // Fall back to default shell URL launch below
            }
        }

        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch
        {
            // Ignore shell open failure
        }
        return null;
    }


    public static string GetProfileDir()
    {
        return Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SquadovAnime",
            "WebProfile");
    }

    private static string? FindChromiumBrowserPath()
    {
        var pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        var candidates = new[]
        {
            Path.Combine(pf86, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(pf, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(localApp, "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(pf, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(pf86, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(localApp, "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(pf, "BraveSoftware", "Brave-Browser", "Application", "brave.exe"),
            Path.Combine(localApp, "BraveSoftware", "Brave-Browser", "Application", "brave.exe")
        };

        return candidates.FirstOrDefault(File.Exists);
    }
}

static class DesktopAdBlockProxy
{
    private static readonly object LifecycleLock = new();
    private static TcpListener? _listener;
    private static CancellationTokenSource? _cts;
    private static long _blockedCount;

    public static bool IsRunning => _listener is not null;
    public static int Port { get; private set; }

    private static readonly HashSet<string> NeverBlockDomains = new(StringComparer.OrdinalIgnoreCase)
    {
        "localhost",
        "shikimori.one",
        "shikimori.io",
        "aniliberty.top",
        "anilibria.tv",
        "anilibria.top",
        "libria.fun",
        "cdnlibs.org",
        "kodikapi.com",
        "kodik-api.com",
        "kodik.info",
        "kodik.cc",
        "kodik.biz",
        "aniqit.com",
        "aniboom.one",
        "animego.org",
        "animego.me",
        "animevost.org",
        "vost.pw",
        "alloha.tv",
        "jikan.moe",
        "anilist.co",
        "youtube.com",
        "youtube-nocookie.com",
        "youtu.be",
        "googlevideo.com",
        "ytimg.com",
        "ggpht.com",
        "jsdelivr.net",
        "github.com",
        "githubusercontent.com",
        "microsoft.com",
        "msedge.net",
        "chromewebstore.google.com",
        "chrome.google.com",
        "gstatic.com"
    };

    private static readonly string[] BlockedDomains =
    [
        "doubleclick.net",
        "googlesyndication.com",
        "googleadservices.com",
        "adservice.google.com",
        "pagead2.googlesyndication.com",
        "ads.youtube.com",
        "google-analytics.com",
        "googletagmanager.com",
        "adnxs.com",
        "adsrvr.org",
        "adroll.com",
        "amazon-adsystem.com",
        "criteo.com",
        "criteo.net",
        "pubmatic.com",
        "rubiconproject.com",
        "openx.net",
        "casalemedia.com",
        "indexww.com",
        "taboola.com",
        "outbrain.com",
        "mgid.com",
        "adskeeper.com",
        "adskeeper.co.uk",
        "marketgid.com",
        "popads.net",
        "popcash.net",
        "popmyads.com",
        "propellerads.com",
        "propellerclick.com",
        "onclkds.com",
        "adsterra.com",
        "effectivegatecpm.com",
        "highperformanceformat.com",
        "exoclick.com",
        "exosrv.com",
        "realsrv.com",
        "juicyads.com",
        "trafficjunky.com",
        "clickadu.com",
        "hilltopads.net",
        "hilltopads.com",
        "adspyglass.com",
        "pushground.com",
        "evadav.com",
        "galaksion.com",
        "richpush.co",
        "richads.com",
        "an.yandex.ru",
        "mc.yandex.ru",
        "yandexadexchange.net",
        "adfox.ru",
        "ads.vk.com",
        "ad.mail.ru",
        "top-fwz1.mail.ru",
        "admixer.net",
        "admixer.ua",
        "trafmag.com",
        "adtelligent.com",
        "bidswitch.net",
        "smartadserver.com",
        "smaato.net",
        "teads.tv",
        "spotxchange.com",
        "springserve.com",
        "betboom.ru",
        "1xbet.com",
        "1win.pro",
        "mostbet.com",
        "fonbet.ru",
        "melbet.com",
        "pin-up.ua",
        "pin-up.ru",
        "parimatch.com",
        "vulkancasino.ua",
        "cosmolot.ua"
    ];

    private static readonly HashSet<string> BlockedLabels = new(StringComparer.OrdinalIgnoreCase)
    {
        "ads", "adserver", "adservice", "popunder", "clickunder", "vast", "prebid", "adsystem"
    };

    public static object GetStatus(bool desktopMode)
    {
        return new
        {
            desktopMode,
            proxyActive = IsRunning,
            enabled = true,
            blockedCount = Interlocked.Read(ref _blockedCount)
        };
    }

    public static void Start()
    {
        lock (LifecycleLock)
        {
            if (_listener is not null) return;
            try
            {
                var listener = new TcpListener(IPAddress.Loopback, 0);
                listener.Start();
                Port = ((IPEndPoint)listener.LocalEndpoint).Port;
                _listener = listener;
                _cts = new CancellationTokenSource();
                _ = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
            }
            catch
            {
                _listener = null;
                Port = 0;
            }
        }
    }

    public static void Stop()
    {
        lock (LifecycleLock)
        {
            try { _cts?.Cancel(); } catch { }
            try { _listener?.Stop(); } catch { }
            _cts = null;
            _listener = null;
            Port = 0;
        }
    }

    public static bool IsBlockedAdHost(string rawHost)
    {
        if (string.IsNullOrWhiteSpace(rawHost))
            return false;

        var host = rawHost.Trim().Trim('[', ']').TrimEnd('.').ToLowerInvariant();
        if (string.IsNullOrEmpty(host) || host == "localhost" || host == "127.0.0.1" || host == "::1")
            return false;

        foreach (var adDomain in BlockedDomains)
        {
            if (host == adDomain || host.EndsWith("." + adDomain, StringComparison.Ordinal))
                return true;
        }

        foreach (var safeDomain in NeverBlockDomains)
        {
            if (host == safeDomain || host.EndsWith("." + safeDomain, StringComparison.Ordinal))
                return false;
        }

        var parts = host.Split('.', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 2)
        {
            for (int i = 0; i < parts.Length - 1; i++)
            {
                if (BlockedLabels.Contains(parts[i]))
                    return true;
            }
        }

        return false;
    }

    private static async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(ct);
                _ = Task.Run(() => HandleClientAsync(client, ct), ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch
            {
                if (ct.IsCancellationRequested) break;
            }
        }
    }

    private static async Task HandleClientAsync(TcpClient client, CancellationToken ct)
    {
        using (client)
        {
            try
            {
                client.NoDelay = true;
                using var stream = client.GetStream();
                var buffer = new byte[16384];
                int totalRead = 0;
                int headerEnd = -1;

                while (totalRead < buffer.Length)
                {
                    int read = await stream.ReadAsync(buffer.AsMemory(totalRead, buffer.Length - totalRead), ct);
                    if (read <= 0) return;
                    totalRead += read;
                    headerEnd = FindHeaderEnd(buffer, totalRead);
                    if (headerEnd >= 0) break;
                }

                if (headerEnd < 0) return;

                var headerText = Encoding.ASCII.GetString(buffer, 0, headerEnd);
                var lines = headerText.Split(["\r\n"], StringSplitOptions.None);
                if (lines.Length == 0) return;

                var requestParts = lines[0].Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
                if (requestParts.Length < 3) return;

                var method = requestParts[0];
                var target = requestParts[1];
                var version = requestParts[2];

                string host;
                int port;
                bool isConnect = string.Equals(method, "CONNECT", StringComparison.OrdinalIgnoreCase);

                if (isConnect)
                {
                    ParseHostPort(target, 443, out host, out port);
                }
                else if (Uri.TryCreate(target, UriKind.Absolute, out var absUri))
                {
                    host = absUri.Host;
                    port = absUri.Port > 0 ? absUri.Port : (absUri.Scheme == Uri.UriSchemeHttps ? 443 : 80);
                }
                else
                {
                    return;
                }

                if (string.IsNullOrEmpty(host) || port <= 0 || port > 65535)
                    return;

                if (IsBlockedAdHost(host))
                {
                    Interlocked.Increment(ref _blockedCount);
                    var reply = isConnect
                        ? "HTTP/1.1 403 Forbidden\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
                        : "HTTP/1.1 204 No Content\r\nContent-Length: 0\r\nConnection: close\r\n\r\n";
                    var replyBytes = Encoding.ASCII.GetBytes(reply);
                    await stream.WriteAsync(replyBytes, ct);
                    return;
                }

                using var remote = new TcpClient { NoDelay = true };
                using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                connectCts.CancelAfter(TimeSpan.FromSeconds(8));
                await remote.ConnectAsync(host, port, connectCts.Token);
                using var remoteStream = remote.GetStream();

                if (isConnect)
                {
                    var okBytes = Encoding.ASCII.GetBytes("HTTP/1.1 200 Connection Established\r\n\r\n");
                    await stream.WriteAsync(okBytes, ct);
                    int leftover = totalRead - (headerEnd + 4);
                    if (leftover > 0)
                    {
                        await remoteStream.WriteAsync(buffer.AsMemory(headerEnd + 4, leftover), ct);
                    }
                }
                else
                {
                    var rewrittenHeaders = RewriteForwardHttpHeader(method, target, version, lines);
                    var reqHeaderBytes = Encoding.ASCII.GetBytes(rewrittenHeaders);
                    await remoteStream.WriteAsync(reqHeaderBytes, ct);
                    int leftover = totalRead - (headerEnd + 4);
                    if (leftover > 0)
                    {
                        await remoteStream.WriteAsync(buffer.AsMemory(headerEnd + 4, leftover), ct);
                    }
                }

                using var pipeCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var t1 = stream.CopyToAsync(remoteStream, 32768, pipeCts.Token);
                var t2 = remoteStream.CopyToAsync(stream, 32768, pipeCts.Token);
                await Task.WhenAny(t1, t2);
                pipeCts.Cancel();
            }
            catch
            {
                // Ignore client/socket disconnect
            }
        }
    }

    private static int FindHeaderEnd(byte[] buf, int len)
    {
        for (int i = 0; i <= len - 4; i++)
        {
            if (buf[i] == '\r' && buf[i + 1] == '\n' && buf[i + 2] == '\r' && buf[i + 3] == '\n')
                return i;
        }
        return -1;
    }

    private static void ParseHostPort(string target, int defaultPort, out string host, out int port)
    {
        host = "";
        port = defaultPort;
        var trimmed = target.Trim();
        if (trimmed.StartsWith('['))
        {
            var closeIdx = trimmed.IndexOf(']');
            if (closeIdx > 0)
            {
                host = trimmed[1..closeIdx];
                if (closeIdx + 2 < trimmed.Length && trimmed[closeIdx + 1] == ':' &&
                    int.TryParse(trimmed[(closeIdx + 2)..], out var p6))
                {
                    port = p6;
                }
            }
            return;
        }

        var colonIdx = trimmed.LastIndexOf(':');
        if (colonIdx > 0 && int.TryParse(trimmed[(colonIdx + 1)..], out var p4))
        {
            host = trimmed[..colonIdx];
            port = p4;
        }
        else
        {
            host = trimmed;
        }
    }

    private static string RewriteForwardHttpHeader(string method, string target, string version, string[] lines)
    {
        var sb = new StringBuilder();
        var pathAndQuery = Uri.TryCreate(target, UriKind.Absolute, out var u) ? u.PathAndQuery : target;
        sb.Append(method).Append(' ').Append(pathAndQuery).Append(' ').Append(version).Append("\r\n");
        for (int i = 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("Proxy-Connection:", StringComparison.OrdinalIgnoreCase))
                continue;
            sb.Append(lines[i]).Append("\r\n");
        }
        sb.Append("\r\n");
        return sb.ToString();
    }
}

sealed record LocalListNamePayload(string? Name);

sealed record LocalListItemInput(
    string? Id,
    string? Title,
    string? OriginalTitle,
    string? PosterUrl,
    string? Kind,
    int? Year,
    double? Score,
    int? Episodes,
    string? Status,
    string? Note
);

sealed record LocalListItemPatchPayload(string? Note, string? TargetListId);

sealed record LocalListsImportPayload(List<LocalListImportGroup>? Lists, string? Mode);

sealed record LocalListImportGroup(string? Id, string? Name, bool? IsSystem, List<LocalListItemInput>? Items);

sealed class LocalListEntry
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("title")]
    public string Title { get; set; } = "";

    [JsonPropertyName("originalTitle")]
    public string OriginalTitle { get; set; } = "";

    [JsonPropertyName("posterUrl")]
    public string PosterUrl { get; set; } = "";

    [JsonPropertyName("kind")]
    public string Kind { get; set; } = "";

    [JsonPropertyName("year")]
    public int? Year { get; set; }

    [JsonPropertyName("score")]
    public double? Score { get; set; }

    [JsonPropertyName("episodes")]
    public int? Episodes { get; set; }

    [JsonPropertyName("status")]
    public string Status { get; set; } = "";

    [JsonPropertyName("note")]
    public string Note { get; set; } = "";

    [JsonPropertyName("addedAt")]
    public DateTimeOffset AddedAt { get; set; }
}

sealed class LocalAnimeList
{
    [JsonPropertyName("id")]
    public string Id { get; set; } = "";

    [JsonPropertyName("name")]
    public string Name { get; set; } = "";

    [JsonPropertyName("isSystem")]
    public bool IsSystem { get; set; }

    [JsonPropertyName("items")]
    public List<LocalListEntry> Items { get; set; } = [];
}

sealed class LocalListsDatabaseFile
{
    [JsonPropertyName("version")]
    public int Version { get; set; } = 1;

    [JsonPropertyName("updatedAt")]
    public DateTimeOffset UpdatedAt { get; set; } = DateTimeOffset.UtcNow;

    [JsonPropertyName("lists")]
    public List<LocalAnimeList> Lists { get; set; } = [];
}

static class LocalListsStore
{
    private const string CacheKey = "local:lists:db:v1";
    private const string DefaultFileName = "squadov-lists.json";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase
    };

    private static string _primaryPath = "";
    private static string _fallbackPath = "";
    private static string _activePath = "";
    private static string _storageType = "server-data";
    private static bool _isExeFolder;

    private static readonly (string Id, string DefaultName)[] DefaultSystemLists =
    [
        ("watching", "Смотрю"),
        ("planned", "Запланировано"),
        ("completed", "Просмотрено"),
        ("favorites", "Любимое"),
        ("dropped", "Брошено")
    ];

    public static void Configure(IConfiguration config, string contentRootPath, bool isDesktopMode)
    {
        var configuredPath = config["MediaApi:ListsFilePath"];
        var procPath = Environment.ProcessPath;
        var procName = Path.GetFileNameWithoutExtension(procPath ?? "");
        bool isExeProcess = !string.IsNullOrEmpty(procName) &&
                            !procName.Equals("dotnet", StringComparison.OrdinalIgnoreCase);

        if (!string.IsNullOrWhiteSpace(configuredPath))
        {
            _primaryPath = Path.GetFullPath(configuredPath.Trim());
            _fallbackPath = _primaryPath;
            _activePath = _primaryPath;
            _storageType = "custom-path";
            _isExeFolder = false;
            EnsureInitializedSync();
            return;
        }

        if (isExeProcess || isDesktopMode)
        {
            var procDir = isExeProcess ? Path.GetDirectoryName(procPath) : null;
            var exeDir = !string.IsNullOrWhiteSpace(procDir) ? procDir : AppContext.BaseDirectory;
            _primaryPath = Path.Combine(exeDir, DefaultFileName);
            _fallbackPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "SquadovAnime",
                DefaultFileName);
            _activePath = _primaryPath;
            _storageType = "exe-folder";
            _isExeFolder = true;
            EnsureInitializedSync();
            return;
        }

        _primaryPath = Path.Combine(contentRootPath, "data", DefaultFileName);
        _fallbackPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "SquadovAnime",
            DefaultFileName);
        _activePath = _primaryPath;
        _storageType = "server-data";
        _isExeFolder = false;
    }

    public static async Task<object> GetSnapshotAsync(IMemoryCache cache, CancellationToken ct)
    {
        if (cache.TryGetValue(CacheKey, out LocalListsDatabaseFile? cached) && cached is not null)
        {
            return BuildResponse(cached);
        }

        await Gate.WaitAsync(ct);
        try
        {
            var db = await LoadOrCreateLockedAsync(ct);
            cache.Set(CacheKey, CloneDb(db), TimeSpan.FromHours(6));
            return BuildResponse(db);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<(bool Ok, string? Error, object? Snapshot, LocalAnimeList? Created)> CreateCustomListAsync(
        string? rawName,
        IMemoryCache cache,
        CancellationToken ct)
    {
        var cleanName = SanitizeText(rawName, 60);
        if (string.IsNullOrWhiteSpace(cleanName))
        {
            return (false, "Введите название списка", null, null);
        }

        await Gate.WaitAsync(ct);
        try
        {
            var db = await LoadOrCreateLockedAsync(ct);
            if (db.Lists.Any(l => l.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase)))
            {
                return (false, "Список с таким названием уже существует", null, null);
            }

            if (db.Lists.Count >= 40)
            {
                return (false, "Достигнут лимит количества списков (40)", null, null);
            }

            var created = new LocalAnimeList
            {
                Id = $"custom-{Guid.NewGuid():N}"[..15],
                Name = cleanName,
                IsSystem = false,
                Items = []
            };
            db.Lists.Add(created);
            await SaveLockedAsync(db, cache, ct);
            return (true, null, BuildResponse(db), created);
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<(bool Ok, int StatusCode, string? Error, object? Snapshot)> RenameListAsync(
        string listId,
        string? rawName,
        IMemoryCache cache,
        CancellationToken ct)
    {
        var cleanId = SanitizeId(listId);
        var cleanName = SanitizeText(rawName, 60);
        if (string.IsNullOrEmpty(cleanId) || string.IsNullOrWhiteSpace(cleanName))
        {
            return (false, 400, "Некорректные параметры списка", null);
        }

        await Gate.WaitAsync(ct);
        try
        {
            var db = await LoadOrCreateLockedAsync(ct);
            var target = db.Lists.FirstOrDefault(l => l.Id.Equals(cleanId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return (false, 404, "Список не найден", null);
            }

            if (db.Lists.Any(l => !l.Id.Equals(target.Id, StringComparison.OrdinalIgnoreCase) &&
                                  l.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase)))
            {
                return (false, 400, "Список с таким названием уже существует", null);
            }

            target.Name = cleanName;
            await SaveLockedAsync(db, cache, ct);
            return (true, 200, null, BuildResponse(db));
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<(bool Ok, int StatusCode, string? Error, object? Snapshot)> DeleteCustomListAsync(
        string listId,
        IMemoryCache cache,
        CancellationToken ct)
    {
        var cleanId = SanitizeId(listId);
        if (string.IsNullOrEmpty(cleanId))
        {
            return (false, 400, "Некорректный ID списка", null);
        }

        await Gate.WaitAsync(ct);
        try
        {
            var db = await LoadOrCreateLockedAsync(ct);
            var target = db.Lists.FirstOrDefault(l => l.Id.Equals(cleanId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return (false, 404, "Список не найден", null);
            }

            if (target.IsSystem)
            {
                return (false, 400, "Системные списки нельзя удалить", null);
            }

            db.Lists.Remove(target);
            await SaveLockedAsync(db, cache, ct);
            return (true, 200, null, BuildResponse(db));
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<(bool Ok, int StatusCode, string? Error, object? Snapshot)> UpsertItemAsync(
        string listId,
        LocalListItemInput? input,
        IMemoryCache cache,
        CancellationToken ct)
    {
        var cleanListId = SanitizeId(listId);
        var cleanItem = SanitizeItem(input);
        if (string.IsNullOrEmpty(cleanListId) || cleanItem is null)
        {
            return (false, 400, "Некорректные данные аниме или списка", null);
        }

        await Gate.WaitAsync(ct);
        try
        {
            var db = await LoadOrCreateLockedAsync(ct);
            var target = db.Lists.FirstOrDefault(l => l.Id.Equals(cleanListId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return (false, 404, "Список не найден", null);
            }

            var existingIdx = target.Items.FindIndex(x => x.Id.Equals(cleanItem.Id, StringComparison.OrdinalIgnoreCase));
            if (existingIdx >= 0)
            {
                var prev = target.Items[existingIdx];
                cleanItem.AddedAt = prev.AddedAt;
                if (string.IsNullOrWhiteSpace(cleanItem.Note) && input?.Note is null)
                {
                    cleanItem.Note = prev.Note;
                }
                target.Items[existingIdx] = cleanItem;
            }
            else
            {
                target.Items.Insert(0, cleanItem);
            }

            await SaveLockedAsync(db, cache, ct);
            return (true, 200, null, BuildResponse(db));
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<(bool Ok, int StatusCode, string? Error, object? Snapshot)> PatchItemAsync(
        string listId,
        string itemId,
        LocalListItemPatchPayload? patch,
        IMemoryCache cache,
        CancellationToken ct)
    {
        var cleanListId = SanitizeId(listId);
        var cleanItemId = SanitizeId(itemId);
        if (string.IsNullOrEmpty(cleanListId) || string.IsNullOrEmpty(cleanItemId) || patch is null)
        {
            return (false, 400, "Некорректные параметры обновления", null);
        }

        await Gate.WaitAsync(ct);
        try
        {
            var db = await LoadOrCreateLockedAsync(ct);
            var sourceList = db.Lists.FirstOrDefault(l => l.Id.Equals(cleanListId, StringComparison.OrdinalIgnoreCase));
            if (sourceList is null)
            {
                return (false, 404, "Список не найден", null);
            }

            var item = sourceList.Items.FirstOrDefault(x => x.Id.Equals(cleanItemId, StringComparison.OrdinalIgnoreCase));
            if (item is null)
            {
                return (false, 404, "Тайтл не найден в этом списке", null);
            }

            if (patch.Note is not null)
            {
                item.Note = SanitizeText(patch.Note, 240);
            }

            var destId = SanitizeId(patch.TargetListId);
            if (!string.IsNullOrEmpty(destId) && !destId.Equals(sourceList.Id, StringComparison.OrdinalIgnoreCase))
            {
                var destList = db.Lists.FirstOrDefault(l => l.Id.Equals(destId, StringComparison.OrdinalIgnoreCase));
                if (destList is null)
                {
                    return (false, 404, "Целевой список не найден", null);
                }

                sourceList.Items.Remove(item);
                var existingDest = destList.Items.FindIndex(x => x.Id.Equals(item.Id, StringComparison.OrdinalIgnoreCase));
                if (existingDest >= 0)
                {
                    destList.Items[existingDest] = item;
                }
                else
                {
                    destList.Items.Insert(0, item);
                }
            }

            await SaveLockedAsync(db, cache, ct);
            return (true, 200, null, BuildResponse(db));
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<(bool Ok, int StatusCode, string? Error, object? Snapshot)> RemoveItemAsync(
        string listId,
        string itemId,
        IMemoryCache cache,
        CancellationToken ct)
    {
        var cleanListId = SanitizeId(listId);
        var cleanItemId = SanitizeId(itemId);
        if (string.IsNullOrEmpty(cleanListId) || string.IsNullOrEmpty(cleanItemId))
        {
            return (false, 400, "Некорректные параметры удаления", null);
        }

        await Gate.WaitAsync(ct);
        try
        {
            var db = await LoadOrCreateLockedAsync(ct);
            var target = db.Lists.FirstOrDefault(l => l.Id.Equals(cleanListId, StringComparison.OrdinalIgnoreCase));
            if (target is null)
            {
                return (false, 404, "Список не найден", null);
            }

            target.Items.RemoveAll(x => x.Id.Equals(cleanItemId, StringComparison.OrdinalIgnoreCase));
            await SaveLockedAsync(db, cache, ct);
            return (true, 200, null, BuildResponse(db));
        }
        finally
        {
            Gate.Release();
        }
    }

    public static async Task<(bool Ok, string? Error, object? Snapshot)> ImportAsync(
        LocalListsImportPayload? payload,
        IMemoryCache cache,
        CancellationToken ct)
    {
        if (payload?.Lists is null || payload.Lists.Count == 0)
        {
            return (false, "Пустой список для импорта", null);
        }

        bool replaceMode = string.Equals(payload.Mode, "replace", StringComparison.OrdinalIgnoreCase);

        await Gate.WaitAsync(ct);
        try
        {
            var db = replaceMode ? CreateDefaultDatabase() : await LoadOrCreateLockedAsync(ct);
            foreach (var rawGroup in payload.Lists.Take(40))
            {
                var rawId = SanitizeId(rawGroup.Id);
                var cleanName = SanitizeText(rawGroup.Name, 60);
                if (string.IsNullOrWhiteSpace(cleanName) && string.IsNullOrWhiteSpace(rawId))
                    continue;

                LocalAnimeList? target = !string.IsNullOrEmpty(rawId)
                    ? db.Lists.FirstOrDefault(l => l.Id.Equals(rawId, StringComparison.OrdinalIgnoreCase))
                    : db.Lists.FirstOrDefault(l => l.Name.Equals(cleanName, StringComparison.OrdinalIgnoreCase));

                if (target is null)
                {
                    if (db.Lists.Count >= 40) break;
                    var finalName = string.IsNullOrWhiteSpace(cleanName) ? "Импорт" : cleanName;
                    var newId = !string.IsNullOrEmpty(rawId) && rawId.StartsWith("custom-", StringComparison.OrdinalIgnoreCase)
                        ? rawId
                        : $"custom-{Guid.NewGuid():N}"[..15];
                    target = new LocalAnimeList
                    {
                        Id = newId,
                        Name = finalName,
                        IsSystem = false,
                        Items = []
                    };
                    db.Lists.Add(target);
                }
                else if (!string.IsNullOrWhiteSpace(cleanName) && !target.IsSystem)
                {
                    target.Name = cleanName;
                }

                if (rawGroup.Items is null) continue;
                foreach (var rawItem in rawGroup.Items.Take(500))
                {
                    var sanitized = SanitizeItem(rawItem);
                    if (sanitized is null) continue;
                    var idx = target.Items.FindIndex(x => x.Id.Equals(sanitized.Id, StringComparison.OrdinalIgnoreCase));
                    if (idx >= 0) target.Items[idx] = sanitized;
                    else target.Items.Add(sanitized);
                }
            }

            EnsureSystemLists(db);
            await SaveLockedAsync(db, cache, ct);
            return (true, null, BuildResponse(db));
        }
        finally
        {
            Gate.Release();
        }
    }

    private static void EnsureInitializedSync()
    {
        Gate.Wait();
        try
        {
            var path = ResolveExistingPath() ?? _primaryPath;
            if (!File.Exists(path))
            {
                var db = CreateDefaultDatabase();
                WriteAtomicWithFallback(db);
            }
        }
        catch
        {
            // Ignore startup initialization failure
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<LocalListsDatabaseFile> LoadOrCreateLockedAsync(CancellationToken ct)
    {
        var path = ResolveExistingPath();
        if (!string.IsNullOrEmpty(path) && File.Exists(path))
        {
            try
            {
                var json = await File.ReadAllTextAsync(path, ct);
                var parsed = JsonSerializer.Deserialize<LocalListsDatabaseFile>(json, JsonOptions);
                if (parsed is not null)
                {
                    SanitizeDatabaseInPlace(parsed);
                    _activePath = path;
                    return parsed;
                }
            }
            catch
            {
                // Fall back to fresh default database if corrupted
            }
        }

        var fresh = CreateDefaultDatabase();
        await SaveLockedAsync(fresh, null, ct);
        return fresh;
    }

    private static async Task SaveLockedAsync(LocalListsDatabaseFile db, IMemoryCache? cache, CancellationToken ct)
    {
        db.Version = 1;
        db.UpdatedAt = DateTimeOffset.UtcNow;
        SanitizeDatabaseInPlace(db);

        var json = JsonSerializer.Serialize(db, JsonOptions);
        if (!await TryWriteFileAsync(_primaryPath, json, ct))
        {
            if (!string.IsNullOrEmpty(_fallbackPath) &&
                !_fallbackPath.Equals(_primaryPath, StringComparison.OrdinalIgnoreCase) &&
                await TryWriteFileAsync(_fallbackPath, json, ct))
            {
                _activePath = _fallbackPath;
                _storageType = "local-appdata";
                _isExeFolder = false;
            }
        }
        else
        {
            _activePath = _primaryPath;
        }

        cache?.Set(CacheKey, CloneDb(db), TimeSpan.FromHours(6));
    }

    private static void WriteAtomicWithFallback(LocalListsDatabaseFile db)
    {
        db.Version = 1;
        db.UpdatedAt = DateTimeOffset.UtcNow;
        var json = JsonSerializer.Serialize(db, JsonOptions);
        if (TryWriteFileSync(_primaryPath, json))
        {
            _activePath = _primaryPath;
            return;
        }
        if (!string.IsNullOrEmpty(_fallbackPath) && TryWriteFileSync(_fallbackPath, json))
        {
            _activePath = _fallbackPath;
            _storageType = "local-appdata";
            _isExeFolder = false;
        }
    }

    private static bool TryWriteFileSync(string path, string content)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static async Task<bool> TryWriteFileAsync(string path, string content, CancellationToken ct)
    {
        try
        {
            var dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            var tmp = $"{path}.{Guid.NewGuid():N}.tmp";
            await File.WriteAllTextAsync(tmp, content, new UTF8Encoding(false), ct);
            File.Move(tmp, path, overwrite: true);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static string? ResolveExistingPath()
    {
        if (!string.IsNullOrEmpty(_primaryPath) && File.Exists(_primaryPath))
            return _primaryPath;
        if (!string.IsNullOrEmpty(_fallbackPath) && File.Exists(_fallbackPath))
            return _fallbackPath;
        return null;
    }

    private static LocalListsDatabaseFile CreateDefaultDatabase()
    {
        var db = new LocalListsDatabaseFile
        {
            Version = 1,
            UpdatedAt = DateTimeOffset.UtcNow,
            Lists = []
        };
        EnsureSystemLists(db);
        return db;
    }

    private static void EnsureSystemLists(LocalListsDatabaseFile db)
    {
        db.Lists ??= [];
        for (int i = 0; i < DefaultSystemLists.Length; i++)
        {
            var (id, defName) = DefaultSystemLists[i];
            var existing = db.Lists.FirstOrDefault(l => l.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (existing is null)
            {
                db.Lists.Insert(Math.Min(i, db.Lists.Count), new LocalAnimeList
                {
                    Id = id,
                    Name = defName,
                    IsSystem = true,
                    Items = []
                });
            }
            else
            {
                existing.IsSystem = true;
            }
        }
    }

    private static void SanitizeDatabaseInPlace(LocalListsDatabaseFile db)
    {
        EnsureSystemLists(db);
        var cleanLists = new List<LocalAnimeList>();
        var seenListIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var l in db.Lists)
        {
            var id = SanitizeId(l.Id);
            if (string.IsNullOrEmpty(id) || !seenListIds.Add(id)) continue;

            var name = SanitizeText(l.Name, 60);
            if (string.IsNullOrWhiteSpace(name))
            {
                name = DefaultSystemLists.FirstOrDefault(d => d.Id == id).DefaultName ?? "Список";
            }

            var seenItemIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var cleanItems = new List<LocalListEntry>();
            if (l.Items is not null)
            {
                foreach (var it in l.Items.Take(1000))
                {
                    var itemId = SanitizeId(it.Id);
                    if (string.IsNullOrEmpty(itemId) || !seenItemIds.Add(itemId)) continue;
                    cleanItems.Add(new LocalListEntry
                    {
                        Id = itemId,
                        Title = SanitizeText(it.Title, 180),
                        OriginalTitle = SanitizeText(it.OriginalTitle, 180),
                        PosterUrl = SanitizeSafeHttpUrl(it.PosterUrl),
                        Kind = SanitizeText(it.Kind, 24),
                        Year = it.Year is >= 1900 and <= 2100 ? it.Year : null,
                        Score = it.Score is >= 0 and <= 10 ? Math.Round(it.Score.Value, 2) : null,
                        Episodes = it.Episodes is >= 0 and <= 10000 ? it.Episodes : null,
                        Status = SanitizeText(it.Status, 24),
                        Note = SanitizeText(it.Note, 240),
                        AddedAt = it.AddedAt == default ? DateTimeOffset.UtcNow : it.AddedAt
                    });
                }
            }

            cleanLists.Add(new LocalAnimeList
            {
                Id = id,
                Name = name,
                IsSystem = l.IsSystem || DefaultSystemLists.Any(d => d.Id.Equals(id, StringComparison.OrdinalIgnoreCase)),
                Items = cleanItems
            });
        }

        db.Lists = cleanLists;
    }

    private static LocalListEntry? SanitizeItem(LocalListItemInput? input)
    {
        if (input is null) return null;
        var id = SanitizeId(input.Id);
        if (string.IsNullOrEmpty(id)) return null;

        var title = SanitizeText(input.Title, 180);
        var orig = SanitizeText(input.OriginalTitle, 180);
        if (string.IsNullOrEmpty(title)) title = orig;
        if (string.IsNullOrEmpty(title)) return null;

        return new LocalListEntry
        {
            Id = id,
            Title = title,
            OriginalTitle = orig,
            PosterUrl = SanitizeSafeHttpUrl(input.PosterUrl),
            Kind = SanitizeText(input.Kind, 24),
            Year = input.Year is >= 1900 and <= 2100 ? input.Year : null,
            Score = input.Score is >= 0 and <= 10 ? Math.Round(input.Score.Value, 2) : null,
            Episodes = input.Episodes is >= 0 and <= 10000 ? input.Episodes : null,
            Status = SanitizeText(input.Status, 24),
            Note = SanitizeText(input.Note, 240),
            AddedAt = DateTimeOffset.UtcNow
        };
    }

    private static string SanitizeId(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(Math.Min(raw.Length, 48));
        foreach (var ch in raw.Trim())
        {
            if (char.IsLetterOrDigit(ch) || ch == '-' || ch == '_')
            {
                sb.Append(ch);
                if (sb.Length >= 48) break;
            }
        }
        return sb.ToString();
    }

    private static string SanitizeText(string? raw, int maxLen)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var sb = new StringBuilder(Math.Min(raw.Length, maxLen));
        foreach (var ch in raw.Trim())
        {
            if (char.IsControl(ch)) continue;
            sb.Append(ch);
            if (sb.Length >= maxLen) break;
        }
        return sb.ToString().Trim();
    }

    private static string SanitizeSafeHttpUrl(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "";
        var trimmed = raw.Trim();
        if (trimmed.StartsWith("//")) trimmed = "https:" + trimmed;
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)) return "";
        if (!uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase) &&
            !uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase))
        {
            return "";
        }
        return trimmed.Length > 500 ? "" : trimmed;
    }

    private static LocalListsDatabaseFile CloneDb(LocalListsDatabaseFile db)
    {
        return new LocalListsDatabaseFile
        {
            Version = db.Version,
            UpdatedAt = db.UpdatedAt,
            Lists = db.Lists.Select(l => new LocalAnimeList
            {
                Id = l.Id,
                Name = l.Name,
                IsSystem = l.IsSystem,
                Items = l.Items.Select(i => new LocalListEntry
                {
                    Id = i.Id,
                    Title = i.Title,
                    OriginalTitle = i.OriginalTitle,
                    PosterUrl = i.PosterUrl,
                    Kind = i.Kind,
                    Year = i.Year,
                    Score = i.Score,
                    Episodes = i.Episodes,
                    Status = i.Status,
                    Note = i.Note,
                    AddedAt = i.AddedAt
                }).ToList()
            }).ToList()
        };
    }

    private static object BuildResponse(LocalListsDatabaseFile db)
    {
        return new
        {
            ok = true,
            version = db.Version,
            storageType = _storageType,
            fileName = Path.GetFileName(string.IsNullOrEmpty(_activePath) ? DefaultFileName : _activePath),
            isExeFolder = _isExeFolder,
            updatedAt = db.UpdatedAt,
            lists = db.Lists
        };
    }
}
