(() => {
  const C = window.SFCommon;

  const params = new URLSearchParams(window.location.search);
  const titleId = params.get("id") || "52991";
  const titleParam = params.get("title") || "";
  const kindParam = params.get("kind") || "";
  const yearParam = params.get("year") || "";
  const statusParam = params.get("status") || "";
  const episodesParam = params.get("episodes") || "";
  const urlEpParam = params.get("e");

  const savedProgress = C.loadWatchProgress(titleId);

  const DEFAULT_CONFIG_PLAYERS = [
    { id: "aniliberty-original", name: "AniLiberty (Оригинальный плеер)", lang: "RU", type: "hls", playerMode: "native", enabled: true },
    { id: "aniliberty-hls", name: "AniLiberty (Наш плеер 4K)", lang: "RU", type: "hls", playerMode: "custom", enabled: true },
    { id: "kodik-all", name: "Все озвучки (Kodik)", lang: "RU", type: "iframe", urlTemplate: "/api/player/kodik?shikiId={shikiId}", enabled: true },
    { id: "alloha", name: "Alloha (1080p / Озвучки)", lang: "RU", type: "iframe", urlTemplate: "/api/player/alloha?shikiId={shikiId}&kpId={kpId}&imdbId={imdbId}&title={title}", enabled: true },
    { id: "aniboom", name: "Aniboom (1080p / Озвучки)", lang: "RU", type: "iframe", urlTemplate: "/api/player/aniboom?shikiId={shikiId}&title={title}", enabled: true },
    { id: "animevost-direct", name: "AnimeVost (Прямой поток)", lang: "RU", type: "iframe", urlTemplate: "/api/player/animevost?title={title}", enabled: true },
    { id: "trailer-yt", name: "Трейлер (YouTube)", lang: "SUB", type: "trailer", enabled: true }
  ];

  const state = {
    lang: C.loadLang(),
    configPlayers: structuredClone(DEFAULT_CONFIG_PLAYERS),
    players: C.loadPlayers(),
    item: null,
    media: null,
    mediaLoading: true,
    mediaInFlight: false,
    mediaRetryTimer: null,
    mediaRetryAttempt: 0,
    mediaError: null,
    titleLoading: true,
    metadata: null,
    metadataLoading: true,
    relations: [],
    availability: null,
    availabilityLoaded: false,
    availabilityTitleUsed: "",
    availabilitySeq: 0,
    userSelectedTab: false,
    episodeOrdinal: urlEpParam ? Math.max(1, Number(urlEpParam) || 1) : (savedProgress?.episodeOrdinal || 1),
    activeTab: savedProgress?.activeTab || "aniliberty-original",
    quality: savedProgress?.quality || "1080",
    savedTime: Number(savedProgress?.currentTime) || 0,
    lastSavedWriteAt: 0,
    probeResults: {},
    loadMs: null,
    hlsInstance: null,
    activeVideoEl: null,
    activePlayerCleanup: null,
    playerPrefs: C.loadPlayerPrefs(),
    audioTracks: []
  };

  const els = {
    langSwitcher: document.getElementById("langSwitcher"),
    watchLoading: document.getElementById("watchLoading"),
    watchError: document.getElementById("watchError"),
    watchSection: document.getElementById("watchSection"),
    watchBadges: document.getElementById("watchBadges"),
    watchBanner: document.getElementById("watchBanner"),
    watchBannerImg: document.getElementById("watchBannerImg"),
    watchPoster: document.getElementById("watchPoster"),
    watchTitle: document.getElementById("watchTitle"),
    watchOriginal: document.getElementById("watchOriginal"),
    watchStats: document.getElementById("watchStats"),
    watchGenres: document.getElementById("watchGenres"),
    watchListsBar: document.getElementById("watchListsBar"),
    watchDesc: document.getElementById("watchDesc"),
    watchRelations: document.getElementById("watchRelations"),
    watchIds: document.getElementById("watchIds"),

    resumeBadge: document.getElementById("resumeBadge"),
    recheckPingBtn: document.getElementById("recheckPingBtn"),
    managePlayersInlineBtn: document.getElementById("managePlayersInlineBtn"),
    sourceTabs: document.getElementById("sourceTabs"),
    qualityBar: document.getElementById("qualityBar"),
    qualityPills: document.getElementById("qualityPills"),
    playerViewport: document.getElementById("playerViewport"),
    activeTelemetry: document.getElementById("activeTelemetry"),
    episodesSection: document.getElementById("episodesSection"),
    episodesGrid: document.getElementById("episodesGrid"),

    settingsModal: document.getElementById("settingsModal"),
    openSettingsBtn: document.getElementById("openSettingsBtn"),
    closeSettingsBtn: document.getElementById("closeSettingsBtn"),
    settingsPlayerList: document.getElementById("settingsPlayerList"),
    exportPlayersBtn: document.getElementById("exportPlayersBtn"),
    importPlayersBtn: document.getElementById("importPlayersBtn"),
    importPlayersFile: document.getElementById("importPlayersFile"),
    addPlayerForm: document.getElementById("addPlayerForm"),
    newPlayerName: document.getElementById("newPlayerName"),
    newPlayerType: document.getElementById("newPlayerType"),
    newPlayerLangTag: document.getElementById("newPlayerLangTag"),
    newPlayerQuality: document.getElementById("newPlayerQuality"),
    newPlayerAudio: document.getElementById("newPlayerAudio"),
    newPlayerTemplate: document.getElementById("newPlayerTemplate")
  };

  function t(key) {
    return C.t(state.lang, key);
  }

  function isAnnouncedStatus(statusStr) {
    const s = String(statusStr || "").trim().toLowerCase();
    return s === "anons" || s === "анонс" || s === "announced" ||
      s === "not_yet_released" || s === "not yet aired";
  }

  function isAnnouncedTitle() {
    return isAnnouncedStatus(state.item?.status) || isAnnouncedStatus(state.metadata?.status);
  }

  function enforceAnnouncedState() {
    if (!isAnnouncedTitle()) return false;
    clearAniLibertyRetry();
    state.mediaInFlight = false;
    state.mediaLoading = false;
    state.media = { found: false, episodes: [] };
    return true;
  }

  function clearAniLibertyRetry() {
    if (state.mediaRetryTimer) {
      clearTimeout(state.mediaRetryTimer);
      state.mediaRetryTimer = null;
    }
  }

  function isAniLibertyActive() {
    return getActiveProvider()?.kind === "hls";
  }

  function scheduleAniLibertyRetry(delayMs = 4000) {
    clearAniLibertyRetry();
    if (isAnnouncedTitle()) return;
    if (!isAniLibertyActive()) return;
    if (state.media?.episodes && state.media.episodes.length > 0) return;

    state.mediaRetryTimer = setTimeout(() => {
      state.mediaRetryTimer = null;
      if (!isAnnouncedTitle() && isAniLibertyActive() && (!state.media?.episodes || state.media.episodes.length === 0)) {
        fetchAniLibertyMedia();
      }
    }, delayMs);
  }

  function fetchAniLibertyMedia() {
    if (enforceAnnouncedState()) return;
    if (state.mediaInFlight) return;
    if (state.media?.episodes && state.media.episodes.length > 0) {
      clearAniLibertyRetry();
      return;
    }

    clearAniLibertyRetry();
    state.mediaInFlight = true;
    state.mediaLoading = true;

    const mediaQuery = new URLSearchParams();
    const effectiveTitle = titleParam || state.item?.originalTitle || state.item?.title || "";
    const ruTitle = state.item?.title && !String(state.item.title).startsWith("#") ? String(state.item.title).trim() : "";
    if (effectiveTitle && !String(effectiveTitle).startsWith("#")) mediaQuery.set("title", effectiveTitle);
    if (ruTitle && ruTitle !== effectiveTitle) mediaQuery.set("ruTitle", ruTitle);

    const effectiveKind = kindParam || state.item?.kind;
    if (effectiveKind) mediaQuery.set("kind", effectiveKind);
    const effectiveYear = yearParam || state.item?.year;
    if (effectiveYear) mediaQuery.set("year", String(effectiveYear));
    const effectiveEpisodes = episodesParam || state.item?.episodes;
    if (effectiveEpisodes) mediaQuery.set("episodes", String(effectiveEpisodes));
    const effectiveStatus = statusParam || state.item?.status || state.metadata?.status;
    if (effectiveStatus) mediaQuery.set("status", String(effectiveStatus));

    const mediaUrl = mediaQuery.toString()
      ? `/api/media/${encodeURIComponent(titleId)}?${mediaQuery.toString()}`
      : `/api/media/${encodeURIComponent(titleId)}`;

    fetch(mediaUrl)
      .then(async (mediaResp) => {
        state.mediaInFlight = false;
        state.mediaLoading = false;
        if (mediaResp.ok) {
          const mediaJson = await mediaResp.json();
          state.media = mediaJson;
          if (mediaJson.found === false || !Array.isArray(mediaJson.episodes) || mediaJson.episodes.length === 0) {
            state.mediaError = mediaJson.error || t("releaseNotFoundInSource");
          } else {
            state.mediaError = null;
          }
        } else {
          const errBody = await mediaResp.json().catch(() => ({}));
          state.mediaError = errBody.error || (mediaResp.status === 404 ? t("releaseNotFoundInSource") : `HTTP ${mediaResp.status}`);
        }

        const episodes = state.media?.episodes || [];
        if (episodes.length > 0) {
          state.mediaRetryAttempt = 0;
          clearAniLibertyRetry();
          if (!episodes.some((ep) => ep.ordinal === state.episodeOrdinal)) {
            state.episodeOrdinal = episodes[0].ordinal;
          }
        } else {
          state.mediaRetryAttempt += 1;
        }

        ensureValidActiveTab();
        renderWatchDetails();
        renderEpisodes();
        renderSourceTabs();
        renderQualityBar();
        renderActivePlayer();

        // Background non-blocking latency probes
        probeCurrentSources();

        if (episodes.length === 0 && isAniLibertyActive()) {
          scheduleAniLibertyRetry(4000);
        }
      })
      .catch(() => {
        state.mediaInFlight = false;
        state.mediaLoading = false;
        state.mediaError = t("serverError");
        state.mediaRetryAttempt += 1;
        ensureValidActiveTab();
        renderSourceTabs();
        renderQualityBar();
        renderActivePlayer();

        if (isAniLibertyActive()) {
          scheduleAniLibertyRetry(4000);
        }
      });
  }

  function isValidHttpUrl(url) {
    if (typeof url !== "string" || !url.trim()) return false;
    const trimmed = url.trim();
    if (trimmed.startsWith("//")) return false;
    if (/^https?:\/\//i.test(trimmed)) {
      try {
        const parsed = new URL(trimmed);
        return parsed.protocol === "http:" || parsed.protocol === "https:";
      } catch {
        return false;
      }
    }
    // Allow only explicit /api/... same-origin endpoints (never bare relative paths like /{id}?title=...)
    return trimmed.startsWith("/api/");
  }

  function isRelativeAppUrl(url) {
    if (typeof url !== "string") return false;
    const trimmed = url.trim();
    return trimmed.startsWith("/api/") && !trimmed.startsWith("//");
  }

  function hasValidExternalPlayer() {
    return isValidHttpUrl(state.media?.external_player);
  }

  function hasValidTrailer() {
    return isValidHttpUrl(state.metadata?.trailerEmbedUrl);
  }

  function formatSeconds(sec) {
    const s = Math.max(0, Math.floor(sec));
    const m = Math.floor(s / 60);
    const rem = s % 60;
    return `${String(m).padStart(2, "0")}:${String(rem).padStart(2, "0")}`;
  }

  function persistProgress(currentTimeOverride = null) {
    const currentTime = currentTimeOverride !== null
      ? currentTimeOverride
      : (state.activeVideoEl ? state.activeVideoEl.currentTime : state.savedTime);

    state.savedTime = Number.isFinite(currentTime) ? currentTime : 0;
    C.saveWatchProgress(titleId, {
      episodeOrdinal: state.episodeOrdinal,
      activeTab: state.activeTab,
      quality: state.quality,
      currentTime: Math.round(state.savedTime * 10) / 10,
      updatedAt: Date.now()
    });
  }

  function applyLanguage() {
    C.applyI18nToDom(state.lang);
    for (const btn of els.langSwitcher.querySelectorAll(".lang-btn")) {
      btn.classList.toggle("active", btn.dataset.lang === state.lang);
    }
    if (state.item || state.media) {
      renderWatchDetails();
      renderSourceTabs();
      renderQualityBar();
      renderEpisodes();
      renderActiveTelemetry();
      if (els.playerViewport.querySelector(".player-placeholder-retry")) {
        renderInfiniteTimeoutPlaceholder();
      }
    }
    renderSettingsPlayers();
    C.renderListsModalContent();
  }

  function buildInitialItemFromPreview() {
    const preview = C.loadTitlePreview(titleId);
    if (preview) {
      return {
        ...preview,
        id: String(preview.id || titleId),
        shikimoriId: String(preview.shikimoriId || preview.id || titleId),
        malId: String(preview.malId || preview.id || titleId),
        status: preview.status || statusParam || ""
      };
    }

    return {
      id: titleId,
      shikimoriId: titleId,
      malId: titleId,
      title: titleParam || `#${titleId}`,
      originalTitle: titleParam || "",
      kind: kindParam || "tv",
      year: yearParam ? Number(yearParam) : null,
      score: null,
      episodes: episodesParam ? Number(episodesParam) : null,
      status: statusParam || "",
      genres: [],
      description: "",
      posterUrl: "",
      fallbackPosterUrl: "",
      bannerUrl: "",
      sourceUrl: `https://shikimori.one/animes/${encodeURIComponent(titleId)}`
    };
  }

  function ensureValidActiveTab() {
    const providers = getPlayerProviders();
    if (providers.length === 0) return false;
    const prev = state.activeTab;

    // Map legacy tab aliases ("hls" / "trailer") to current provider IDs
    if (state.activeTab === "hls") {
      const hlsProv = providers.find((p) => p.id === "aniliberty-original") || providers.find((p) => p.kind === "hls");
      if (hlsProv) {
        state.activeTab = hlsProv.id;
        return state.activeTab !== prev;
      }
    }
    if (state.activeTab === "trailer") {
      const trProv = providers.find((p) => p.kind === "trailer");
      if (trProv) {
        state.activeTab = trProv.id;
        return state.activeTab !== prev;
      }
    }

    if (!providers.some((p) => p.id === state.activeTab)) {
      state.activeTab = providers[0].id;
    }
    return state.activeTab !== prev;
  }

  function fetchPlayerAvailability(candidateTitle = "") {
    if (!titleId || String(titleId).trim() === "") return;
    if (isAnnouncedTitle()) return;
    const cleanTitle = candidateTitle && !String(candidateTitle).startsWith("#")
      ? String(candidateTitle).trim()
      : "";
    const seq = ++state.availabilitySeq;
    state.availabilityTitleUsed = cleanTitle;

    const availParams = new URLSearchParams({ shikiId: titleId });
    if (cleanTitle) {
      availParams.set("title", cleanTitle);
    }
    const kpVal = state.item?.kpId || state.metadata?.kpId || "";
    const imdbVal = state.item?.imdbId || state.metadata?.imdbId || "";
    if (kpVal) availParams.set("kpId", String(kpVal));
    if (imdbVal) availParams.set("imdbId", String(imdbVal));
    const stVal = statusParam || state.item?.status || state.metadata?.status || "";
    if (stVal) availParams.set("status", String(stVal));

    fetch(`/api/player/availability?${availParams.toString()}`)
      .then((resp) => {
        if (!resp.ok) return null;
        return resp.json().catch(() => null);
      })
      .then((data) => {
        if (seq !== state.availabilitySeq || !data || typeof data !== "object") return;
        const hasValidShape = typeof data.sources === "object" ||
          Object.keys(data).some((k) => k.startsWith("kodik-") || k === "alloha" || k === "aniboom" || k === "animevost-direct");
        if (!hasValidShape) return;

        state.availability = data;
        state.availabilityLoaded = true;
        const changed = ensureValidActiveTab();
        renderSourceTabs();
        renderEpisodes();
        if (changed || !els.playerViewport.querySelector("iframe, video")) {
          renderQualityBar();
          renderActivePlayer();
        }
        probeCurrentSources();
      })
      .catch(() => {});
  }

  async function loadPlayersConfig() {
    try {
      const resp = await fetch("/players.json");
      if (resp.ok) {
        const list = await resp.json();
        if (Array.isArray(list)) {
          const normalized = list
            .map((p, idx) => C.normalizePlayerEntry(p, idx))
            .filter(Boolean);
          const nextSig = JSON.stringify(normalized);
          const prevSig = JSON.stringify(state.configPlayers);
          if (nextSig !== prevSig) {
            state.configPlayers = normalized;
            const changed = ensureValidActiveTab();
            renderSourceTabs();
            renderQualityBar();
            renderEpisodes();
            if (changed || !els.playerViewport.querySelector("iframe, video")) {
              renderActivePlayer();
            }
            probeCurrentSources();
          }
        }
      }
    } catch {
      // keep default configPlayers
    }
  }

  function loadPageData() {
    // 1. Instant 0ms render from sessionStorage cache / preview / URL params (non-blocking)
    clearAniLibertyRetry();
    const cachedDetails = C.loadWatchDetailsCache(titleId, state.lang);
    const initialItem = buildInitialItemFromPreview();
    state.item = cachedDetails?.item ? { ...initialItem, ...cachedDetails.item } : initialItem;
    state.titleLoading = !(state.item?.description && !String(state.item.description).startsWith("Shikimori ID #"));
    state.media = null;
    state.mediaLoading = true;
    state.mediaInFlight = false;
    state.mediaRetryAttempt = 0;
    state.mediaError = null;
    state.metadata = cachedDetails?.metadata || null;
    state.metadataLoading = !cachedDetails?.metadata;
    state.relations = Array.isArray(cachedDetails?.relations) ? cachedDetails.relations : [];
    state.availability = null;
    state.availabilityLoaded = false;
    state.availabilityTitleUsed = "";

    ensureValidActiveTab();
    document.title = `${state.item.title} — Squadov-Anime`;
    els.watchLoading.classList.add("hidden");
    els.watchError.classList.add("hidden");
    els.watchSection.classList.remove("hidden");

    renderWatchDetails();
    renderEpisodes();
    renderSourceTabs();
    renderQualityBar();
    renderActivePlayer();

    // 2. Load players.json & check real player/dub availability without blocking render
    loadPlayersConfig();
    const initialAvailTitle = (state.item.title && !state.item.title.startsWith("#"))
      ? state.item.title
      : (titleParam || state.item.originalTitle || "");
    fetchPlayerAvailability(initialAvailTitle);

    // 3a. Fast non-blocking Shikimori title details (description & genres, not blocked by Jikan)
    const titleUrl = `/api/title?id=${encodeURIComponent(titleId)}&lang=${encodeURIComponent(state.lang)}`;
    fetch(titleUrl)
      .then((resp) => (resp.ok ? resp.json().catch(() => null) : null))
      .then((titleData) => {
        state.titleLoading = false;
        if (!titleData?.item) {
          renderWatchDetails();
          return;
        }
        state.item = { ...state.item, ...titleData.item };
        C.saveTitlePreview(state.item);
        C.saveWatchDetailsCache(titleId, state.lang, { item: state.item });
        document.title = `${state.item.title} — Squadov-Anime`;
        if (enforceAnnouncedState()) {
          ensureValidActiveTab();
          renderWatchDetails();
          renderSourceTabs();
          renderQualityBar();
          renderEpisodes();
          renderActivePlayer();
          return;
        }
        renderWatchDetails();
        if (state.item.title && !state.item.title.startsWith("#") &&
            state.item.title.trim() !== state.availabilityTitleUsed) {
          fetchPlayerAvailability(state.item.title);
        }
        if ((!state.media?.episodes || state.media.episodes.length === 0) && !state.mediaInFlight && state.mediaRetryAttempt > 0) {
          fetchAniLibertyMedia();
        }
        if (getActiveProvider()?.kind === "custom") {
          const nextUrl = getActiveSourceUrl();
          const currentIframeSrc = els.playerViewport.querySelector("iframe")?.getAttribute("src");
          if (nextUrl && currentIframeSrc !== nextUrl) {
            renderActivePlayer();
          }
        }
      })
      .catch(() => {
        state.titleLoading = false;
        renderWatchDetails();
      });

    // 3b. Fast non-blocking Relations (Shikimori + cached AniList, zero wait on Jikan)
    const relHint = initialAvailTitle || titleParam || "";
    const relUrl = relHint
      ? `/api/relations/${encodeURIComponent(titleId)}?title=${encodeURIComponent(relHint)}`
      : `/api/relations/${encodeURIComponent(titleId)}`;
    fetch(relUrl)
      .then((resp) => (resp.ok ? resp.json().catch(() => null) : null))
      .then((relData) => {
        if (Array.isArray(relData?.relations) && relData.relations.length > 0) {
          state.relations = relData.relations;
          C.saveWatchDetailsCache(titleId, state.lang, { relations: relData.relations });
          renderRelations();
        }
      })
      .catch(() => {});

    // 4. Independent non-blocking Request 1b: Jikan / AniList metadata & official trailer
    const metaUrl = titleParam
      ? `/api/metadata/${encodeURIComponent(titleId)}?title=${encodeURIComponent(titleParam)}`
      : `/api/metadata/${encodeURIComponent(titleId)}`;
    fetch(metaUrl)
      .then((resp) => (resp.ok ? resp.json().catch(() => null) : null))
      .then((metaData) => {
        const hadTrailer = hasValidTrailer();
        state.metadataLoading = false;
        if (metaData) {
          state.metadata = metaData;
          if ((!state.item.title || state.item.title.startsWith("#")) && (metaData.titleEnglish || metaData.titleRomaji)) {
            state.item.title = metaData.titleEnglish || metaData.titleRomaji;
            document.title = `${state.item.title} — Squadov-Anime`;
          }
          if (!state.item.bannerUrl && metaData.bannerUrl) {
            state.item.bannerUrl = metaData.bannerUrl;
          }
          if (!state.item.fallbackPosterUrl && metaData.posterUrl) {
            state.item.fallbackPosterUrl = metaData.posterUrl;
          }
          C.saveWatchDetailsCache(titleId, state.lang, {
            metadata: metaData,
            relations: Array.isArray(metaData.relations) ? metaData.relations : undefined
          });
        }

        const becameAnnounced = enforceAnnouncedState();
        const tabChanged = ensureValidActiveTab();
        renderWatchDetails();
        if (becameAnnounced || tabChanged || (!hadTrailer && hasValidTrailer())) {
          renderSourceTabs();
          renderQualityBar();
          if (becameAnnounced) renderEpisodes();
        }
        if (becameAnnounced || tabChanged || !els.playerViewport.querySelector("iframe, video")) {
          const activeProvAfterMeta = getActiveProvider();
          if (activeProvAfterMeta || becameAnnounced) {
            renderActivePlayer();
          }
        }
      })
      .catch(() => {
        state.metadataLoading = false;
        if (ensureValidActiveTab()) {
          renderSourceTabs();
          renderQualityBar();
          renderActivePlayer();
        }
      });

    // 5. Independent non-blocking Request 2: AniLiberty episodes and HLS streams
    fetchAniLibertyMedia();
  }

  function renderWatchDetails() {
    const item = state.item;
    const meta = state.metadata;
    const mediaTitle = state.media?.name?.main;
    const displayTitle = item?.title && !item.title.startsWith("Демо") ? item.title : (mediaTitle || meta?.titleEnglish || item?.title || `#${titleId}`);

    const bannerUrl = C.normalizePosterUrl(meta?.bannerUrl || item?.bannerUrl || "");
    if (bannerUrl && isValidHttpUrl(bannerUrl)) {
      els.watchBannerImg.src = bannerUrl;
      els.watchBannerImg.alt = displayTitle;
      els.watchBanner.classList.remove("hidden");
    } else {
      els.watchBanner.classList.add("hidden");
      els.watchBannerImg.removeAttribute("src");
    }

    const posterPrimary = C.normalizePosterUrl(item?.posterUrl);
    const posterBackup = C.normalizePosterUrl(meta?.posterUrl || item?.fallbackPosterUrl || bannerUrl);
    els.watchPoster.referrerPolicy = "no-referrer";
    els.watchPoster.onerror = () => {
      if (!els.watchPoster.dataset.triedBackup && posterBackup && els.watchPoster.src !== posterBackup) {
        els.watchPoster.dataset.triedBackup = "1";
        els.watchPoster.src = posterBackup;
      }
    };
    delete els.watchPoster.dataset.triedBackup;
    els.watchPoster.src = posterPrimary || posterBackup || "";
    els.watchPoster.alt = displayTitle;
    els.watchTitle.textContent = displayTitle;

    const origParts = [];
    if (item?.originalTitle && item.originalTitle !== displayTitle) origParts.push(item.originalTitle);
    if (meta?.titleJapanese && !origParts.includes(meta.titleJapanese)) origParts.push(meta.titleJapanese);
    els.watchOriginal.textContent = origParts.join(" • ");

    const rawDesc = item?.description && !String(item.description).startsWith("Shikimori ID #")
      ? String(item.description).trim()
      : "";
    const fallbackDesc = meta?.description ? String(meta.description).trim() : "";
    const resolvedDesc = rawDesc || fallbackDesc;
    els.watchDesc.textContent = resolvedDesc || ((state.titleLoading || state.metadataLoading) ? t("loadingDesc") : t("noDesc"));

    els.watchBadges.innerHTML = "";
    const b1 = document.createElement("span");
    b1.className = "badge badge-blue";
    b1.textContent = "Shikimori";
    els.watchBadges.appendChild(b1);

    const kindVal = item?.kind || meta?.format;
    if (kindVal) {
      const b2 = document.createElement("span");
      b2.className = "badge";
      b2.textContent = String(kindVal).toUpperCase();
      els.watchBadges.appendChild(b2);
    }

    if (meta?.sources?.jikan) {
      const bMal = document.createElement("span");
      bMal.className = "badge";
      bMal.textContent = "Jikan / MAL";
      els.watchBadges.appendChild(bMal);
    }

    if (meta?.sources?.anilist) {
      const bAl = document.createElement("span");
      bAl.className = "badge";
      bAl.textContent = "AniList";
      els.watchBadges.appendChild(bAl);
    }

    if (state.media?.demo) {
      const bDemo = document.createElement("span");
      bDemo.className = "badge";
      bDemo.textContent = t("demoManifestBadge");
      els.watchBadges.appendChild(bDemo);
    }

    els.watchStats.innerHTML = "";
    const epCount = state.media?.episodes?.length || item?.episodes || meta?.episodes;
    const statusText = item?.status || meta?.status;
    const statsParts = [
      item?.score != null ? `★ ${t("ratingLabel")}: ${item.score}` : null,
      meta?.malScore != null ? `${t("malScoreLabel")}: ${meta.malScore}` : null,
      meta?.anilistScore != null ? `${t("anilistScoreLabel")}: ${meta.anilistScore}%` : null,
      meta?.studio ? `${t("studioLabel")}: ${meta.studio}` : null,
      (item?.year || meta?.year) ? `${t("yearLabel")}: ${item?.year || meta?.year}` : null,
      epCount ? `${t("episodesLabel")}: ${epCount}` : null,
      statusText ? `${t("statusLabel")}: ${statusText}` : null
    ].filter(Boolean);
    const animateStats = !els.watchStats.dataset.animatedOnce && statsParts.length > 0;
    statsParts.forEach((st, idx) => {
      const span = document.createElement("span");
      if (animateStats) {
        span.className = "sf-pop-in";
        span.style.setProperty("--stagger-idx", String(Math.min(idx, 10)));
      }
      span.textContent = st;
      els.watchStats.appendChild(span);
    });
    if (animateStats) els.watchStats.dataset.animatedOnce = "1";

    const animateGenres = !els.watchGenres.dataset.animatedOnce && (item?.genres?.length || 0) > 0;
    els.watchGenres.innerHTML = "";
    (item?.genres || []).forEach((g, idx) => {
      const gp = document.createElement("span");
      gp.className = animateGenres ? "genre-pill sf-pop-in" : "genre-pill";
      if (animateGenres) gp.style.setProperty("--stagger-idx", String(Math.min(idx, 12)));
      gp.textContent = g;
      els.watchGenres.appendChild(gp);
    });
    if (animateGenres) els.watchGenres.dataset.animatedOnce = "1";

    els.watchIds.innerHTML = "";
    const s1 = document.createElement("span");
    s1.textContent = `ID: #${titleId}`;
    els.watchIds.appendChild(s1);
    if (meta?.malId) {
      const malSpan = document.createElement("span");
      malSpan.textContent = `MAL: #${meta.malId}`;
      els.watchIds.appendChild(malSpan);
    }
    if (meta?.anilistId) {
      const alSpan = document.createElement("span");
      alSpan.textContent = `AniList: #${meta.anilistId}`;
      els.watchIds.appendChild(alSpan);
    }
    if (item?.sourceUrl) {
      const link = document.createElement("a");
      link.href = item.sourceUrl;
      link.target = "_blank";
      link.rel = "noopener noreferrer";
      link.textContent = t("openSource");
      els.watchIds.appendChild(link);
    }

    renderRelations();
    renderWatchListsBar();
  }

  function buildWatchListPayload() {
    const item = state.item || {};
    const meta = state.metadata || {};
    return {
      id: String(titleId),
      title: item.title || titleParam || meta.titleEnglish || meta.titleRomaji || `#${titleId}`,
      originalTitle: item.originalTitle || meta.titleRomaji || titleParam || "",
      posterUrl: C.normalizePosterUrl(item.posterUrl || meta.coverImage || ""),
      kind: item.kind || kindParam || "",
      year: item.year ?? (yearParam ? Number(yearParam) : null),
      score: item.score ?? meta.malScore ?? null,
      episodes: item.episodes ?? (episodesParam ? Number(episodesParam) : null),
      status: item.status || meta.status || statusParam || ""
    };
  }

  function renderWatchListsBar() {
    const bar = els.watchListsBar;
    if (!bar) return;
    const lists = C.getListsData()?.lists || [];
    if (lists.length === 0) return;

    const memberSet = new Set(C.getAnimeMembership(titleId));
    const sig = `${state.lang}|${titleId}|${lists.map((l) => `${l.id}:${l.name}:${memberSet.has(l.id) ? 1 : 0}`).join(",")}`;
    if (bar.dataset.listsSig === sig) return;
    bar.dataset.listsSig = sig;

    bar.innerHTML = "";
    const label = document.createElement("span");
    label.className = "watch-lists-label muted";
    label.textContent = t("inListsLabel");
    bar.appendChild(label);

    for (const list of lists) {
      const btn = document.createElement("button");
      btn.type = "button";
      const active = memberSet.has(list.id);
      btn.className = `btn btn-sm ${active ? "btn-primary" : "btn-secondary"} watch-list-pill`;
      btn.textContent = `${active ? "✓" : "+"} ${list.name}`;
      btn.addEventListener("click", async () => {
        btn.disabled = true;
        try {
          await C.toggleAnimeInList(list.id, buildWatchListPayload());
        } catch {
          // ignore error, UI stays consistent
        } finally {
          btn.disabled = false;
        }
      });
      bar.appendChild(btn);
    }

    const customBtn = document.createElement("button");
    customBtn.type = "button";
    customBtn.className = "btn btn-sm btn-secondary watch-list-manage-btn";
    customBtn.textContent = t("newListQuickBtn");
    customBtn.addEventListener("click", () => {
      C.openListsModal({ focusItem: buildWatchListPayload() });
    });
    bar.appendChild(customBtn);
  }

  window.addEventListener("sf:lists-updated", renderWatchListsBar);

  function renderRelations() {
    if (!els.watchRelations) return;
    const fastList = Array.isArray(state.relations) ? state.relations : [];
    const metaList = Array.isArray(state.metadata?.relations) ? state.metadata.relations : [];
    const seenIds = new Set();
    const relations = [];
    for (const r of [...fastList, ...metaList]) {
      if (!r || !r.id || seenIds.has(String(r.id))) continue;
      seenIds.add(String(r.id));
      relations.push(r);
    }

    if (relations.length === 0) {
      els.watchRelations.dataset.relationsSig = "";
      els.watchRelations.innerHTML = "";
      els.watchRelations.classList.add("hidden");
      return;
    }

    const sig = `${state.lang}|${relations.map((r) => `${r.id}:${r.title}:${r.posterUrl || ""}`).join(",")}`;
    if (els.watchRelations.dataset.relationsSig === sig) {
      els.watchRelations.classList.remove("hidden");
      return;
    }
    els.watchRelations.dataset.relationsSig = sig;

    const categories = [
      { key: "sequel", title: t("relSequel") },
      { key: "prequel", title: t("relPrequel") },
      { key: "spinoff", title: t("relSpinoff") },
      { key: "alternative", title: t("relAlternative") },
      { key: "specials", title: t("relSpecials") },
      { key: "other", title: t("relOther") }
    ];

    const grouped = new Map();
    for (const c of categories) grouped.set(c.key, []);
    for (const rel of relations) {
      if (!rel || !rel.id) continue;
      const bucket = grouped.has(rel.relationKey) ? rel.relationKey : "other";
      grouped.get(bucket).push(rel);
    }

    els.watchRelations.innerHTML = "";
    const heading = document.createElement("h3");
    heading.className = "watch-relations-heading";
    heading.textContent = t("relationsHeading");
    els.watchRelations.appendChild(heading);

    let renderedCount = 0;
    for (const cat of categories) {
      const items = grouped.get(cat.key) || [];
      if (items.length === 0) continue;
      renderedCount += items.length;

      const groupEl = document.createElement("div");
      groupEl.className = "relations-group";

      const groupTitle = document.createElement("div");
      groupTitle.className = "relations-group-title";
      groupTitle.textContent = cat.title;
      groupEl.appendChild(groupTitle);

      const listEl = document.createElement("div");
      listEl.className = "relations-list";

      let relIdx = 0;
      for (const rel of items) {
        const q = new URLSearchParams({ id: rel.id });
        if (rel.title) q.set("title", rel.title);
        if (rel.kind) q.set("kind", rel.kind);
        if (rel.year) q.set("year", String(rel.year));

        const card = document.createElement("a");
        card.className = "relation-card";
        card.style.setProperty("--stagger-idx", String(Math.min(relIdx++, 12)));
        card.href = `/watch.html?${q.toString()}`;
        let relHoverTimer = null;
        card.addEventListener("pointerenter", () => {
          clearTimeout(relHoverTimer);
          relHoverTimer = setTimeout(() => {
            C.prefetchTitleDetails(rel.id, state.lang, rel.originalTitle || rel.title || "");
          }, 70);
        });
        card.addEventListener("pointerleave", () => clearTimeout(relHoverTimer));
        card.addEventListener("click", () => {
          C.saveTitlePreview({
            id: rel.id,
            shikimoriId: rel.id,
            malId: rel.id,
            title: rel.title,
            originalTitle: rel.originalTitle || "",
            kind: rel.kind || "tv",
            year: rel.year || null,
            posterUrl: C.normalizePosterUrl(rel.posterUrl || ""),
            sourceUrl: `https://shikimori.one/animes/${encodeURIComponent(rel.id)}`
          });
        });

        const img = document.createElement("img");
        img.className = "relation-poster";
        img.alt = rel.title;
        img.loading = "lazy";
        img.referrerPolicy = "no-referrer";
        const normalizedPoster = C.normalizePosterUrl(rel.posterUrl || "");
        if (normalizedPoster) img.src = normalizedPoster;

        const info = document.createElement("div");
        info.className = "relation-info";

        const titleEl = document.createElement("div");
        titleEl.className = "relation-title";
        titleEl.textContent = rel.title;

        const metaParts = [
          rel.relation,
          rel.kind ? String(rel.kind).toUpperCase() : null,
          rel.year ? String(rel.year) : null
        ].filter(Boolean);
        const metaEl = document.createElement("div");
        metaEl.className = "relation-meta";
        metaEl.textContent = metaParts.join(" • ");

        info.append(titleEl, metaEl);
        card.append(img, info);
        listEl.appendChild(card);
      }

      groupEl.appendChild(listEl);
      els.watchRelations.appendChild(groupEl);
    }

    els.watchRelations.classList.toggle("hidden", renderedCount === 0);
  }

  function getCurrentEpisode() {
    const episodes = state.media?.episodes || [];
    return episodes.find((ep) => ep.ordinal === state.episodeOrdinal) || episodes[0] || null;
  }

  function getAvailableQualities(episode) {
    if (!episode) return [];
    const list = [];
    if (episode.hls_1080) list.push({ key: "1080", label: "1080p", url: episode.hls_1080 });
    if (episode.hls_720) list.push({ key: "720", label: "720p", url: episode.hls_720 });
    if (episode.hls_480) list.push({ key: "480", label: "480p", url: episode.hls_480 });
    return list;
  }

  function getEnabledPlayers() {
    return state.players.filter((p) => p.enabled);
  }

  function getSourceAvailabilityFlag(sourceId) {
    if (!state.availabilityLoaded || !state.availability) return null;

    const sourcesMap = state.availability.sources;
    if (sourcesMap && Object.prototype.hasOwnProperty.call(sourcesMap, sourceId)) {
      const info = sourcesMap[sourceId];
      if (info && typeof info.available === "boolean") {
        return info.available;
      }
      return null;
    }

    if (Object.prototype.hasOwnProperty.call(state.availability, sourceId)) {
      const val = state.availability[sourceId];
      if (typeof val === "boolean") return val;
      if (val && typeof val === "object" && typeof val.available === "boolean") {
        return val.available;
      }
    }
    return null;
  }

  function isConfigPlayerAvailable(cfg) {
    if (!cfg || !cfg.enabled) return false;

    // Announced anime cannot have any episodes or dubbed balancers — only trailer at maximum
    if (isAnnouncedTitle()) {
      return cfg.type === "trailer";
    }

    // Always keep AniLiberty tabs visible even when episodes are not found yet
    if (cfg.type === "hls" || cfg.id === "aniliberty-original" || cfg.id === "aniliberty-hls") {
      return true;
    }

    const availFlag = getSourceAvailabilityFlag(cfg.id);
    if (availFlag === false) {
      return false;
    }

    return true;
  }

  function getPlayerProviders() {
    const providers = [];
    const announcedOnly = isAnnouncedTitle();

    for (const cfg of state.configPlayers) {
      if (!isConfigPlayerAvailable(cfg)) continue;
      if (announcedOnly && cfg.type !== "trailer") continue;
      const langPrefix = cfg.lang ? `[${cfg.lang}] ` : "";

      if (cfg.type === "hls") {
        providers.push({
          id: cfg.id,
          kind: "hls",
          label: `${langPrefix}${cfg.name}`,
          probeKey: cfg.id,
          source: cfg
        });
      } else if (cfg.type === "trailer") {
        if (hasValidTrailer()) {
          providers.push({
            id: cfg.id,
            kind: "trailer",
            label: `${langPrefix}${cfg.name}`,
            probeKey: cfg.id,
            source: cfg
          });
        }
      } else if (cfg.urlTemplate || cfg.template) {
        providers.push({
          id: cfg.id,
          kind: "custom",
          custom: cfg,
          label: `${langPrefix}${cfg.name}`,
          probeKey: cfg.id,
          source: cfg
        });
      }
    }

    if (announcedOnly) {
      return providers;
    }

    if (hasValidExternalPlayer()) {
      providers.push({
        id: "iframe",
        kind: "iframe",
        label: t("tabFallbackIframe"),
        probeKey: "iframe"
      });
    }

    for (const p of getEnabledPlayers()) {
      const lang = p.lang || p.langTag;
      const tag = lang ? `[${lang}] ` : "";
      const sub = [p.audio, p.quality].filter(Boolean).join(" • ");
      providers.push({
        id: p.id,
        kind: "custom",
        custom: p,
        label: sub ? `${tag}${p.name} (${sub})` : `${tag}${p.name}`,
        probeKey: p.id
      });
    }

    return providers;
  }

  function getActiveProvider() {
    const providers = getPlayerProviders();
    return providers.find((p) => p.id === state.activeTab) || providers[0] || null;
  }

  function getActiveSourceUrl() {
    const provider = getActiveProvider();
    if (!provider) return null;

    if (provider.kind === "hls") {
      const ep = getCurrentEpisode();
      const quals = getAvailableQualities(ep);
      const chosen = quals.find((q) => q.key === state.quality) || quals[0];
      return chosen && isValidHttpUrl(chosen.url) ? chosen.url : null;
    }
    if (provider.kind === "iframe") {
      return hasValidExternalPlayer() ? state.media.external_player.trim() : null;
    }
    if (provider.kind === "trailer") {
      return hasValidTrailer() ? state.metadata.trailerEmbedUrl.trim() : null;
    }
    if (provider.kind === "custom" && provider.custom) {
      return C.resolvePlayerUrl(provider.custom, state.item, 1, state.episodeOrdinal, state.metadata);
    }
    return null;
  }

  function renderSourceTabs() {
    const tabs = getPlayerProviders();
    const sig = tabs.map((t) => `${t.id}\t${t.label}`).join("\n");

    // Avoid rebuilding the whole tab strip when only ping badges update (prevents UI flicker)
    if (els.sourceTabs.dataset.tabsSig === sig) {
      for (const btn of els.sourceTabs.querySelectorAll(".source-tab-btn")) {
        const tabId = btn.dataset.providerId;
        const tab = tabs.find((t) => t.id === tabId);
        if (!tab) continue;
        btn.classList.toggle("active", state.activeTab === tab.id);
        const probe = state.probeResults[tab.probeKey];
        const existingPing = btn.querySelector(".ping-pill");
        if (probe) {
          const ping = C.formatPingBadge(state.lang, probe);
          const pingSpan = existingPing || document.createElement("span");
          pingSpan.className = `ping-pill ${ping.cls}`;
          pingSpan.textContent = ping.text;
          if (!existingPing) btn.appendChild(pingSpan);
        } else if (existingPing) {
          existingPing.remove();
        }
      }
      return;
    }

    els.sourceTabs.dataset.tabsSig = sig;
    els.sourceTabs.innerHTML = "";

    tabs.forEach((tab, idx) => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.dataset.providerId = tab.id;
      btn.className = `source-tab-btn ${state.activeTab === tab.id ? "active" : ""}`;
      btn.style.setProperty("--stagger-idx", String(Math.min(idx, 10)));

      const nameSpan = document.createElement("span");
      nameSpan.textContent = tab.label;
      btn.appendChild(nameSpan);

      const probe = state.probeResults[tab.probeKey];
      if (probe) {
        const ping = C.formatPingBadge(state.lang, probe);
        const pingSpan = document.createElement("span");
        pingSpan.className = `ping-pill ${ping.cls}`;
        pingSpan.textContent = ping.text;
        btn.appendChild(pingSpan);
      }

      btn.addEventListener("click", () => {
        if (state.activeTab === tab.id) return;
        persistProgress();
        state.userSelectedTab = true;
        state.activeTab = tab.id;
        state.loadMs = null;
        persistProgress();
        renderSourceTabs();
        renderQualityBar();
        renderEpisodes();
        renderActivePlayer();
        if (tab.kind === "hls" && (!state.media?.episodes || state.media.episodes.length === 0)) {
          fetchAniLibertyMedia();
        } else {
          clearAniLibertyRetry();
        }
      });

      els.sourceTabs.appendChild(btn);
    });
  }

  function renderQualityBar() {
    const provider = getActiveProvider();
    if (!provider || provider.kind !== "hls") {
      els.qualityBar.classList.add("hidden");
      return;
    }

    const ep = getCurrentEpisode();
    const quals = getAvailableQualities(ep);
    if (quals.length === 0) {
      els.qualityBar.classList.add("hidden");
      return;
    }

    if (!quals.some((q) => q.key === state.quality)) {
      state.quality = quals[0].key;
    }

    els.qualityBar.classList.remove("hidden");
    els.qualityPills.innerHTML = "";

    for (const q of quals) {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = `quality-btn ${state.quality === q.key ? "active" : ""}`;
      btn.textContent = q.label;
      btn.addEventListener("click", () => {
        if (state.quality === q.key) return;
        // Preserve currentTime across quality switch
        if (state.activeVideoEl) {
          state.savedTime = state.activeVideoEl.currentTime || state.savedTime;
        }
        state.quality = q.key;
        persistProgress(state.savedTime);
        renderQualityBar();
        renderActivePlayer(true);
      });
      els.qualityPills.appendChild(btn);
    }
  }

  function isKodikProvider(provider) {
    if (!provider) return false;
    const id = String(provider.id || "");
    const tpl = String(provider.custom?.urlTemplate || provider.custom?.template || "");
    return id === "kodik-all" || id.startsWith("kodik-") || tpl.includes("/api/player/kodik");
  }

  function isAllohaOrAniboomProvider(provider) {
    if (!provider) return false;
    const id = String(provider.id || "");
    const tpl = String(provider.custom?.urlTemplate || provider.custom?.template || "");
    return id === "alloha" || id === "aniboom" ||
      tpl.includes("/api/player/alloha") || tpl.includes("/api/player/aniboom");
  }

  function hasInternalEpisodeSelector(provider) {
    return isKodikProvider(provider) || isAllohaOrAniboomProvider(provider);
  }

  function renderEpisodes() {
    if (isAnnouncedTitle() || hasInternalEpisodeSelector(getActiveProvider())) {
      els.episodesSection.classList.add("hidden");
      return;
    }

    const episodes = state.media?.episodes || [];
    if (episodes.length === 0) {
      els.episodesSection.classList.add("hidden");
      return;
    }

    els.episodesSection.classList.remove("hidden");
    els.episodesGrid.innerHTML = "";

    episodes.forEach((ep, idx) => {
      const btn = document.createElement("button");
      btn.type = "button";
      btn.className = `ep-btn ${state.episodeOrdinal === ep.ordinal ? "active" : ""}`;
      btn.style.setProperty("--stagger-idx", String(Math.min(idx, 24)));
      btn.textContent = `${t("episodeWord")} ${ep.ordinal}`;
      btn.addEventListener("click", () => {
        if (state.episodeOrdinal === ep.ordinal) return;
        state.episodeOrdinal = ep.ordinal;
        state.savedTime = 0;
        state.loadMs = null;
        els.resumeBadge.classList.add("hidden");
        persistProgress(0);
        syncUrlEpisode();
        renderEpisodes();
        renderQualityBar();
        renderActivePlayer();
        probeCurrentSources();
      });
      els.episodesGrid.appendChild(btn);
    });
  }

  function syncUrlEpisode() {
    const nextUrl = new URL(window.location.href);
    nextUrl.searchParams.set("id", titleId);
    nextUrl.searchParams.set("e", String(state.episodeOrdinal));
    window.history.replaceState({}, "", nextUrl.toString());
  }

  function destroyHls() {
    if (state.activePlayerCleanup) {
      try {
        state.activePlayerCleanup();
      } catch {
        // ignore cleanup error
      }
      state.activePlayerCleanup = null;
    }
    if (state.hlsInstance) {
      state.hlsInstance.destroy();
      state.hlsInstance = null;
    }
    state.activeVideoEl = null;
    state.audioTracks = [];
  }

  function createAnimeWebGLUpscaler(video, canvas, onCorsTaint, onStatusChange) {
    let mode = state.playerPrefs?.upscaleMode || "4k";
    let gl = null;
    let program = null;
    let tex = null;
    let uTexelLoc = null;
    let uSharpLoc = null;
    let rafId = null;
    let rvfcId = null;
    let destroyed = false;
    let cssFallback = false;
    let corsRetried = false;
    let glActiveReported = false;

    const VS_SRC = `
      attribute vec2 aPos;
      varying vec2 vTex;
      void main() {
        gl_Position = vec4(aPos, 0.0, 1.0);
        vTex = vec2(aPos.x * 0.5 + 0.5, 0.5 - aPos.y * 0.5);
      }
    `;

    // 9-tap Bilateral De-block + Edge-Adaptive Anime Line Reconstruction & CAS Sharpening Shader
    const FS_SRC = `
      #ifdef GL_FRAGMENT_PRECISION_HIGH
      precision highp float;
      #else
      precision mediump float;
      #endif
      uniform sampler2D uTex;
      uniform vec2 uTexel;
      uniform float uSharp;
      varying vec2 vTex;

      float luma(vec3 c) {
        return dot(c, vec3(0.299, 0.587, 0.114));
      }

      void main() {
        vec3 c  = texture2D(uTex, vTex).rgb;
        if (uSharp <= 0.001) {
          gl_FragColor = vec4(c, 1.0);
          return;
        }

        vec3 n  = texture2D(uTex, vTex + vec2(0.0, -uTexel.y)).rgb;
        vec3 s  = texture2D(uTex, vTex + vec2(0.0,  uTexel.y)).rgb;
        vec3 e  = texture2D(uTex, vTex + vec2( uTexel.x, 0.0)).rgb;
        vec3 w  = texture2D(uTex, vTex + vec2(-uTexel.x, 0.0)).rgb;
        vec3 nw = texture2D(uTex, vTex + vec2(-uTexel.x, -uTexel.y)).rgb;
        vec3 ne = texture2D(uTex, vTex + vec2( uTexel.x, -uTexel.y)).rgb;
        vec3 sw = texture2D(uTex, vTex + vec2(-uTexel.x,  uTexel.y)).rgb;
        vec3 se = texture2D(uTex, vTex + vec2( uTexel.x,  uTexel.y)).rgb;

        vec3 mn = min(c, min(min(min(n, s), min(e, w)), min(min(nw, ne), min(sw, se))));
        vec3 mx = max(c, max(max(max(n, s), max(e, w)), max(max(nw, ne), max(sw, se))));

        // Smooth out subtle low-bitrate compression block noise in flat cel-shaded areas
        float localSpan = luma(mx - mn);
        vec3 avg = (c * 2.0 + n + s + e + w) / 6.0;
        float deblockMix = smoothstep(0.08, 0.015, localSpan) * 0.42;
        vec3 base = mix(c, avg, deblockMix);

        // Edge-directed Contrast Adaptive Sharpening (9-tap weighted unsharp + anti-ringing clamp)
        vec3 blur9 = (n + s + e + w) * 0.16 + (nw + ne + sw + se) * 0.09;
        vec3 highFreq = base - blur9;
        vec3 amp = clamp(min(mn, 1.0 - mx) / max(mx, vec3(0.001)), 0.0, 1.0);
        float adaptiveGain = (0.85 + 0.95 * uSharp);
        vec3 sharp = base + highFreq * (adaptiveGain * (0.45 + 0.55 * sqrt(amp)));

        // Anime line-art crispness: lightly thin & darken sharp cel outlines without halos
        float lc = luma(sharp);
        float edge = clamp((localSpan - 0.08) * 3.2, 0.0, 1.0);
        sharp -= vec3(edge * 0.085 * uSharp * step(lc, 0.42));

        // Clamp against overshoot ringing + gentle cel vibrance polish
        vec3 clamped = clamp(sharp, mn - vec3(0.04 * uSharp), mx + vec3(0.04 * uSharp));
        float outLuma = luma(clamped);
        vec3 polished = mix(vec3(outLuma), clamped, 1.0 + 0.07 * uSharp);
        gl_FragColor = vec4(clamp(polished, 0.0, 1.0), 1.0);
      }
    `;

    function initGl() {
      if (gl || cssFallback || destroyed) return Boolean(gl);
      try {
        gl = canvas.getContext("webgl", { alpha: false, antialias: true, powerPreference: "high-performance" });
        if (!gl) {
          cssFallback = true;
          return false;
        }
        const compile = (type, src) => {
          const sh = gl.createShader(type);
          gl.shaderSource(sh, src);
          gl.compileShader(sh);
          if (!gl.getShaderParameter(sh, gl.COMPILE_STATUS)) {
            gl.deleteShader(sh);
            return null;
          }
          return sh;
        };
        const vs = compile(gl.VERTEX_SHADER, VS_SRC);
        const fs = compile(gl.FRAGMENT_SHADER, FS_SRC);
        if (!vs || !fs) {
          cssFallback = true;
          return false;
        }
        program = gl.createProgram();
        gl.attachShader(program, vs);
        gl.attachShader(program, fs);
        gl.linkProgram(program);
        gl.useProgram(program);

        const buf = gl.createBuffer();
        gl.bindBuffer(gl.ARRAY_BUFFER, buf);
        gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1, 1, 1]), gl.STATIC_DRAW);
        const aPos = gl.getAttribLocation(program, "aPos");
        gl.enableVertexAttribArray(aPos);
        gl.vertexAttribPointer(aPos, 2, gl.FLOAT, false, 0, 0);

        tex = gl.createTexture();
        gl.bindTexture(gl.TEXTURE_2D, tex);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_S, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_WRAP_T, gl.CLAMP_TO_EDGE);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR);
        gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);

        uTexelLoc = gl.getUniformLocation(program, "uTexel");
        uSharpLoc = gl.getUniformLocation(program, "uSharp");
        return true;
      } catch {
        cssFallback = true;
        return false;
      }
    }

    function updateCanvasDimensions() {
      if (!video.videoWidth || !video.videoHeight) return;
      const targetH = mode === "4k" ? 2160 : (mode === "2k" ? 1440 : video.videoHeight);
      const scale = Math.max(1, targetH / video.videoHeight);
      const maxTex = gl ? (gl.getParameter(gl.MAX_TEXTURE_SIZE) || 4096) : 4096;
      const vpDims = gl ? gl.getParameter(gl.MAX_VIEWPORT_DIMS) : null;
      const maxVp = vpDims && vpDims[0] ? vpDims[0] : 4096;
      const maxDim = Math.min(4096, maxTex, maxVp);
      let targetW = Math.round(video.videoWidth * scale);
      let outH = Math.round(video.videoHeight * scale);
      if (targetW > maxDim) {
        const ratio = maxDim / targetW;
        targetW = maxDim;
        outH = Math.round(outH * ratio);
      }
      if (outH > maxDim) {
        const ratio = maxDim / outH;
        outH = maxDim;
        targetW = Math.round(targetW * ratio);
      }
      if (canvas.width !== targetW || canvas.height !== outH) {
        canvas.width = targetW;
        canvas.height = outH;
      }
    }

    function renderFrame() {
      if (destroyed || mode === "off" || cssFallback) return;
      if (video.readyState < 2 || !video.videoWidth || !video.videoHeight) return;
      if (!initGl()) {
        if (cssFallback) {
          canvas.classList.add("hidden");
          video.closest(".sf-player")?.classList.add("sf-css-upscale");
          onStatusChange?.({ backend: "css", mode });
        }
        return;
      }

      updateCanvasDimensions();
      try {
        gl.viewport(0, 0, canvas.width, canvas.height);
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, tex);
        gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, video);
        gl.uniform2f(uTexelLoc, 0.78 / video.videoWidth, 0.78 / video.videoHeight);
        gl.uniform1f(uSharpLoc, mode === "4k" ? 1.15 : 0.75);
        gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
        if (!glActiveReported) {
          glActiveReported = true;
          onStatusChange?.({ backend: "webgl", mode, width: canvas.width, height: canvas.height });
        }
      } catch (err) {
        if (err?.name === "SecurityError" && !corsRetried && typeof onCorsTaint === "function") {
          corsRetried = true;
          onCorsTaint();
          return;
        }
        cssFallback = true;
        canvas.classList.add("hidden");
        video.closest(".sf-player")?.classList.add("sf-css-upscale");
        onStatusChange?.({ backend: "css", mode });
      }
    }

    function stopLoop() {
      if (rafId !== null) {
        cancelAnimationFrame(rafId);
        rafId = null;
      }
      if (rvfcId !== null && typeof video.cancelVideoFrameCallback === "function") {
        video.cancelVideoFrameCallback(rvfcId);
        rvfcId = null;
      }
    }

    function scheduleLoop() {
      stopLoop();
      if (destroyed || mode === "off" || cssFallback) return;

      renderFrame();
      if (video.paused || video.ended) return;

      if (typeof video.requestVideoFrameCallback === "function") {
        const tick = () => {
          rvfcId = null;
          if (destroyed || mode === "off" || cssFallback) return;
          renderFrame();
          if (!video.paused && !video.ended) {
            rvfcId = video.requestVideoFrameCallback(tick);
          }
        };
        rvfcId = video.requestVideoFrameCallback(tick);
      } else {
        const tick = () => {
          rafId = null;
          if (destroyed || mode === "off" || cssFallback) return;
          renderFrame();
          if (!video.paused && !video.ended) {
            rafId = requestAnimationFrame(tick);
          }
        };
        rafId = requestAnimationFrame(tick);
      }
    }

    function setMode(nextMode) {
      mode = ["off", "2k", "4k"].includes(nextMode) ? nextMode : "4k";
      glActiveReported = false;
      const root = video.closest(".sf-player");
      if (mode === "off") {
        stopLoop();
        canvas.classList.add("hidden");
        root?.classList.remove("sf-css-upscale");
        onStatusChange?.({ backend: "off", mode });
      } else if (cssFallback) {
        canvas.classList.add("hidden");
        root?.classList.add("sf-css-upscale");
        onStatusChange?.({ backend: "css", mode });
      } else {
        canvas.classList.remove("hidden");
        root?.classList.remove("sf-css-upscale");
        scheduleLoop();
      }
    }

    video.addEventListener("play", scheduleLoop);
    video.addEventListener("seeked", renderFrame);
    video.addEventListener("loadeddata", () => {
      if (mode !== "off") scheduleLoop();
    });
    video.addEventListener("timeupdate", () => {
      if (mode !== "off" && !cssFallback && rvfcId === null && rafId === null) {
        renderFrame();
      }
    });

    setMode(mode);

    return {
      setMode,
      getMode: () => mode,
      destroy: () => {
        destroyed = true;
        stopLoop();
        if (gl) {
          try {
            gl.getExtension("WEBGL_lose_context")?.loseContext();
          } catch {
            // ignore
          }
          gl = null;
        }
      }
    };
  }

  function svgIcon(pathD, viewBox = "0 0 24 24") {
    const svg = document.createElementNS("http://www.w3.org/2000/svg", "svg");
    svg.setAttribute("viewBox", viewBox);
    const p = document.createElementNS("http://www.w3.org/2000/svg", "path");
    p.setAttribute("d", pathD);
    svg.appendChild(p);
    return svg;
  }

  function createCustomAnimePlayer(provider, streamUrl, resumeTargetSec, autoPlayOnSwitch) {
    const ICON_PLAY = "M8 5.14v14l11-7-11-7z";
    const ICON_PAUSE = "M6 5h4v14H6V5zm8 0h4v14h-4V5z";
    const ICON_VOL = "M3 9v6h4l5 5V4L7 9H3zm13.5 3c0-1.77-1.02-3.29-2.5-4.03v8.05c1.48-.73 2.5-2.25 2.5-4.02zM14 3.23v2.06c2.89.86 5 3.54 5 6.71s-2.11 5.85-5 6.71v2.06c4.01-.91 7-4.49 7-8.77s-2.99-7.86-7-8.77z";
    const ICON_MUTE = "M16.5 12c0-1.77-1.02-3.29-2.5-4.03v2.21l2.45 2.45c.03-.2.05-.41.05-.63zm2.5 0c0 .94-.2 1.82-.54 2.64l1.51 1.51C20.63 14.91 21 13.5 21 12c0-4.28-2.99-7.86-7-8.77v2.06c2.89.86 5 3.54 5 6.71zM4.27 3L3 4.27 7.73 9H3v6h4l5 5v-6.73l4.25 4.25c-.67.52-1.42.93-2.25 1.18v2.06c1.38-.31 2.63-.95 3.69-1.81L19.73 21 21 19.73l-9-9L4.27 3zM12 4L9.91 6.09 12 8.18V4z";
    const ICON_FS = "M7 14H5v5h5v-2H7v-3zm-2-4h2V7h3V5H5v5zm12 7h-3v2h5v-5h-2v3zM14 5v2h3v3h2V5h-5z";
    const ICON_EXIT_FS = "M5 16h3v3h2v-5H5v2zm3-8H5v2h5V5H8v3zm6 11h2v-3h3v-2h-5v5zm2-11V5h-2v5h5V8h-3z";
    const ICON_BACK10 = "M12 5V1L7 6l5 5V7c3.31 0 6 2.69 6 6s-2.69 6-6 6-6-2.69-6-6H4c0 4.42 3.58 8 8 8s8-3.58 8-8-3.58-8-8-8z";
    const ICON_FWD10 = "M12 5V1l5 5-5 5V7c-3.31 0-6 2.69-6 6s2.69 6 6 6 6-2.69 6-6h2c0 4.42-3.58 8-8 8s-8-3.58-8-8 3.58-8 8-8z";
    const ICON_PIP = "M19 7h-8v6h8V7zm2-4H3c-1.1 0-2 .9-2 2v14c0 1.1.9 2 2 2h18c1.1 0 2-.9 2-2V5c0-1.1-.9-2-2-2zm0 16H3V5h18v14z";

    const root = document.createElement("div");
    root.className = "sf-player sf-paused";
    root.tabIndex = 0;

    const video = document.createElement("video");
    video.controls = false;
    video.playsInline = true;
    video.preload = "auto";
    if (provider?.kind === "hls" || provider?.custom?.type === "hls" || isRelativeAppUrl(streamUrl)) {
      video.crossOrigin = "anonymous";
    }
    video.volume = state.playerPrefs.volume ?? 1;
    video.muted = Boolean(state.playerPrefs.muted);
    video.playbackRate = state.playerPrefs.playbackRate ?? 1;

    const canvas = document.createElement("canvas");
    canvas.className = "sf-upscale-canvas hidden";

    const bufferOverlay = createBufferOverlay(`${t("bufferingStream")} (${state.quality}p)...`);

    const centerPlayBtn = document.createElement("button");
    centerPlayBtn.type = "button";
    centerPlayBtn.className = "sf-center-play";
    centerPlayBtn.setAttribute("aria-label", "Play");
    centerPlayBtn.appendChild(svgIcon(ICON_PLAY));

    const flashLeft = document.createElement("div");
    flashLeft.className = "sf-seek-flash left";
    flashLeft.textContent = "-10с";
    const flashRight = document.createElement("div");
    flashRight.className = "sf-seek-flash right";
    flashRight.textContent = "+10с";
    const flashCenter = document.createElement("div");
    flashCenter.className = "sf-seek-flash center";

    const showFlash = (el, text) => {
      if (text) el.textContent = text;
      el.classList.add("is-visible");
      clearTimeout(el._timer);
      el._timer = setTimeout(() => el.classList.remove("is-visible"), 520);
    };

    // Top Floating HUD
    const hudTop = document.createElement("div");
    hudTop.className = "sf-hud-top";
    const topLeft = document.createElement("div");
    topLeft.className = "sf-hud-top-left";
    const hudTitle = document.createElement("span");
    hudTitle.className = "sf-hud-title";
    hudTitle.textContent = state.item?.title || "Anime";
    const hudEpPill = document.createElement("span");
    hudEpPill.className = "sf-hud-pill";
    hudEpPill.textContent = `${t("episodeWord")} ${state.episodeOrdinal}`;
    const hudDubPill = document.createElement("span");
    hudDubPill.className = "sf-hud-pill";
    const updateDubPillText = () => {
      const dubName = provider?.label || t("tabMainHls");
      hudDubPill.textContent = `${t("voiceLabel")}: ${dubName}`;
    };
    updateDubPillText();
    topLeft.append(hudTitle, hudEpPill, hudDubPill);

    const topRight = document.createElement("div");
    topRight.className = "sf-hud-top-right";
    const upscaleTopPill = document.createElement("button");
    upscaleTopPill.type = "button";
    upscaleTopPill.className = "sf-hud-pill sf-upscale-badge";
    let upscaleStatus = { backend: "init", mode: state.playerPrefs.upscaleMode || "4k" };
    const formatUpscaleLabel = (m) => m === "4k" ? "4K • 2160p" : (m === "2k" ? "2K • 1440p" : t("upscaleOff"));
    const syncUpscaleBadges = (mode) => {
      upscaleTopPill.dataset.mode = mode;
      const engineTag = mode !== "off" && upscaleStatus.backend === "webgl"
        ? (upscaleStatus.width ? ` GPU (${upscaleStatus.width}×${upscaleStatus.height})` : " GPU")
        : (mode !== "off" && upscaleStatus.backend === "css" ? " CSS" : "");
      upscaleTopPill.textContent = mode === "off"
        ? `${t("upscaleLabel")}: ${t("upscaleOff")}`
        : `${t("upscaleLabel")}: ${formatUpscaleLabel(mode)}${engineTag}`;
      if (upscaleBtn) {
        upscaleBtn.textContent = mode === "off" ? `${t("upscaleLabel")}: 1080p` : formatUpscaleLabel(mode);
      }
      renderActiveTelemetry();
    };
    topRight.appendChild(upscaleTopPill);

    if (document.pictureInPictureEnabled) {
      const pipBtn = document.createElement("button");
      pipBtn.type = "button";
      pipBtn.className = "sf-ctrl-btn";
      pipBtn.title = t("pipLabel");
      pipBtn.appendChild(svgIcon(ICON_PIP));
      pipBtn.addEventListener("click", (e) => {
        e.stopPropagation();
        if (document.pictureInPictureElement) {
          document.exitPictureInPicture().catch(() => {});
        } else {
          video.requestPictureInPicture().catch(() => {});
        }
      });
      topRight.appendChild(pipBtn);
    }

    hudTop.append(topLeft, topRight);

    // Bottom Glass Dock
    const hudBottom = document.createElement("div");
    hudBottom.className = "sf-hud-bottom";

    // Scrub timeline
    const progressWrap = document.createElement("div");
    progressWrap.className = "sf-progress-wrap";
    const progressTrack = document.createElement("div");
    progressTrack.className = "sf-progress-track";
    const progressBuffered = document.createElement("div");
    progressBuffered.className = "sf-progress-buffered";
    const progressFill = document.createElement("div");
    progressFill.className = "sf-progress-fill";
    const progressThumb = document.createElement("div");
    progressThumb.className = "sf-progress-thumb";
    const progressTooltip = document.createElement("div");
    progressTooltip.className = "sf-progress-tooltip";
    progressTrack.append(progressBuffered, progressFill, progressThumb);
    progressWrap.append(progressTrack, progressTooltip);

    const calcScrubPct = (clientX) => {
      const rect = progressTrack.getBoundingClientRect();
      if (!rect.width) return 0;
      return Math.min(1, Math.max(0, (clientX - rect.left) / rect.width));
    };

    let draggingScrub = false;
    progressWrap.addEventListener("pointerdown", (e) => {
      e.stopPropagation();
      draggingScrub = true;
      progressWrap.setPointerCapture(e.pointerId);
      const pct = calcScrubPct(e.clientX);
      if (Number.isFinite(video.duration) && video.duration > 0) {
        video.currentTime = pct * video.duration;
      }
    });
    progressWrap.addEventListener("pointermove", (e) => {
      const pct = calcScrubPct(e.clientX);
      progressTooltip.style.left = `${pct * 100}%`;
      if (Number.isFinite(video.duration) && video.duration > 0) {
        progressTooltip.textContent = formatSeconds(pct * video.duration);
        progressTooltip.classList.add("is-visible");
        if (draggingScrub) {
          video.currentTime = pct * video.duration;
        }
      }
    });
    progressWrap.addEventListener("pointerup", () => { draggingScrub = false; });
    progressWrap.addEventListener("pointerleave", () => {
      draggingScrub = false;
      progressTooltip.classList.remove("is-visible");
    });

    // Controls Row
    const controlsRow = document.createElement("div");
    controlsRow.className = "sf-controls-row";
    const controlsLeft = document.createElement("div");
    controlsLeft.className = "sf-controls-left";
    const controlsRight = document.createElement("div");
    controlsRight.className = "sf-controls-right";

    const togglePlay = () => {
      if (video.paused || video.ended) {
        video.play().catch(() => {});
      } else {
        video.pause();
      }
    };

    const playBtn = document.createElement("button");
    playBtn.type = "button";
    playBtn.className = "sf-ctrl-btn";
    const renderPlayIcon = () => {
      const isPaused = video.paused || video.ended;
      root.classList.toggle("sf-paused", isPaused);
      playBtn.replaceChildren(svgIcon(isPaused ? ICON_PLAY : ICON_PAUSE));
    };
    renderPlayIcon();
    playBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      togglePlay();
    });

    const back10Btn = document.createElement("button");
    back10Btn.type = "button";
    back10Btn.className = "sf-ctrl-btn";
    back10Btn.title = "-10с";
    back10Btn.appendChild(svgIcon(ICON_BACK10));
    back10Btn.addEventListener("click", (e) => {
      e.stopPropagation();
      video.currentTime = Math.max(0, video.currentTime - 10);
      showFlash(flashLeft, "-10с");
    });

    const fwd10Btn = document.createElement("button");
    fwd10Btn.type = "button";
    fwd10Btn.className = "sf-ctrl-btn";
    fwd10Btn.title = "+10с";
    fwd10Btn.appendChild(svgIcon(ICON_FWD10));
    fwd10Btn.addEventListener("click", (e) => {
      e.stopPropagation();
      const target = video.currentTime + 10;
      video.currentTime = Number.isFinite(video.duration) ? Math.min(video.duration, target) : target;
      showFlash(flashRight, "+10с");
    });

    const volWrap = document.createElement("div");
    volWrap.className = "sf-vol-wrap";
    const muteBtn = document.createElement("button");
    muteBtn.type = "button";
    muteBtn.className = "sf-ctrl-btn";
    const volSlider = document.createElement("input");
    volSlider.type = "range";
    volSlider.min = "0";
    volSlider.max = "1";
    volSlider.step = "0.02";
    volSlider.value = String(video.muted ? 0 : video.volume);
    volSlider.className = "sf-vol-slider";

    const savePrefs = (patch) => {
      state.playerPrefs = { ...state.playerPrefs, ...patch };
      C.savePlayerPrefs(state.playerPrefs);
    };

    const syncVolUi = () => {
      const isMuted = video.muted || video.volume === 0;
      muteBtn.replaceChildren(svgIcon(isMuted ? ICON_MUTE : ICON_VOL));
      volSlider.value = String(isMuted ? 0 : video.volume);
    };
    syncVolUi();

    muteBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      video.muted = !video.muted;
      if (!video.muted && video.volume === 0) video.volume = 0.8;
      savePrefs({ muted: video.muted, volume: video.volume });
      syncVolUi();
    });
    volSlider.addEventListener("input", (e) => {
      e.stopPropagation();
      const v = Number(volSlider.value);
      video.volume = v;
      video.muted = v === 0;
      savePrefs({ volume: v, muted: video.muted });
      syncVolUi();
    });
    volSlider.addEventListener("click", (e) => e.stopPropagation());
    volWrap.append(muteBtn, volSlider);

    const timecode = document.createElement("span");
    timecode.className = "sf-timecode";
    timecode.textContent = "00:00 / 00:00";

    controlsLeft.append(playBtn, back10Btn, fwd10Btn, volWrap, timecode);

    // Menus helper
    let openMenuEl = null;
    const closeMenus = () => {
      if (openMenuEl) {
        openMenuEl.remove();
        openMenuEl = null;
      }
      root.classList.remove("sf-menu-open");
    };

    const openMenu = (anchorWrap, buildItems) => {
      const wasSame = openMenuEl && openMenuEl.parentElement === anchorWrap;
      closeMenus();
      if (wasSame) return;

      const pop = document.createElement("div");
      pop.className = "sf-menu-popover";
      pop.addEventListener("click", (e) => e.stopPropagation());
      buildItems(pop);
      anchorWrap.appendChild(pop);
      openMenuEl = pop;
      root.classList.add("sf-menu-open");
    };

    // 2. 2K / 4K Upscale Menu
    const upscaleWrap = document.createElement("div");
    upscaleWrap.className = "sf-menu-wrap";
    var upscaleBtn = document.createElement("button");
    upscaleBtn.type = "button";
    upscaleBtn.className = "sf-pill-btn";
    upscaleWrap.appendChild(upscaleBtn);

    const setUpscaleMode = (nextMode) => {
      savePrefs({ upscaleMode: nextMode });
      upscaler?.setMode(nextMode);
      syncUpscaleBadges(nextMode);
      showFlash(flashCenter, `${t("upscaleLabel")}: ${formatUpscaleLabel(nextMode)}`);
    };

    upscaleTopPill.addEventListener("click", (e) => {
      e.stopPropagation();
      const order = ["off", "2k", "4k"];
      const idx = order.indexOf(state.playerPrefs.upscaleMode || "4k");
      setUpscaleMode(order[(idx + 1) % order.length]);
    });

    upscaleBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      openMenu(upscaleWrap, (pop) => {
        const hdr = document.createElement("div");
        hdr.className = "sf-menu-section-title";
        hdr.textContent = t("upscaleLabel");
        pop.appendChild(hdr);
        const options = [
          { key: "off", label: t("upscaleOff") },
          { key: "2k", label: t("upscale2k") },
          { key: "4k", label: t("upscale4k") }
        ];
        for (const opt of options) {
          const item = document.createElement("button");
          item.type = "button";
          item.className = `sf-menu-item ${(state.playerPrefs.upscaleMode || "4k") === opt.key ? "active" : ""}`;
          item.textContent = opt.label;
          item.addEventListener("click", () => {
            setUpscaleMode(opt.key);
            closeMenus();
          });
          pop.appendChild(item);
        }
      });
    });

    // 3. Quality Menu
    const qualityWrap = document.createElement("div");
    qualityWrap.className = "sf-menu-wrap";
    const qualityBtn = document.createElement("button");
    qualityBtn.type = "button";
    qualityBtn.className = "sf-pill-btn";
    qualityBtn.textContent = `${state.quality}p`;
    qualityWrap.appendChild(qualityBtn);

    const quals = getAvailableQualities(getCurrentEpisode());
    if (quals.length <= 1) {
      qualityWrap.classList.add("hidden");
    } else {
      qualityBtn.addEventListener("click", (e) => {
        e.stopPropagation();
        openMenu(qualityWrap, (pop) => {
          const hdr = document.createElement("div");
          hdr.className = "sf-menu-section-title";
          hdr.textContent = t("qualityMenuTitle");
          pop.appendChild(hdr);
          for (const q of getAvailableQualities(getCurrentEpisode())) {
            const item = document.createElement("button");
            item.type = "button";
            item.className = `sf-menu-item ${state.quality === q.key ? "active" : ""}`;
            item.textContent = q.label;
            item.addEventListener("click", () => {
              closeMenus();
              if (state.quality === q.key) return;
              state.savedTime = video.currentTime || state.savedTime;
              state.quality = q.key;
              persistProgress(state.savedTime);
              renderQualityBar();
              renderActivePlayer(true);
            });
            pop.appendChild(item);
          }
        });
      });
    }

    // 4. Playback Speed Menu
    const speedWrap = document.createElement("div");
    speedWrap.className = "sf-menu-wrap";
    const speedBtn = document.createElement("button");
    speedBtn.type = "button";
    speedBtn.className = "sf-pill-btn";
    speedBtn.textContent = `${video.playbackRate}x`;
    speedWrap.appendChild(speedBtn);

    speedBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      openMenu(speedWrap, (pop) => {
        const hdr = document.createElement("div");
        hdr.className = "sf-menu-section-title";
        hdr.textContent = t("speedLabel");
        pop.appendChild(hdr);
        for (const rate of [0.5, 0.75, 1, 1.25, 1.5, 1.75, 2, 2.5, 3, 3.5, 4]) {
          const item = document.createElement("button");
          item.type = "button";
          item.className = `sf-menu-item ${video.playbackRate === rate ? "active" : ""}`;
          item.textContent = `${rate}x`;
          item.addEventListener("click", () => {
            video.playbackRate = rate;
            speedBtn.textContent = `${rate}x`;
            savePrefs({ playbackRate: rate });
            closeMenus();
          });
          pop.appendChild(item);
        }
      });
    });

    // 5. Fullscreen button
    const fsBtn = document.createElement("button");
    fsBtn.type = "button";
    fsBtn.className = "sf-ctrl-btn";
    fsBtn.title = t("fullscreenLabel");
    const syncFsIcon = () => {
      const isFs = document.fullscreenElement === root;
      fsBtn.replaceChildren(svgIcon(isFs ? ICON_EXIT_FS : ICON_FS));
    };
    syncFsIcon();

    const toggleFullscreen = () => {
      if (document.fullscreenElement === root) {
        document.exitFullscreen().catch(() => {});
      } else {
        root.requestFullscreen().catch(() => {});
      }
    };
    fsBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      toggleFullscreen();
    });

    controlsRight.append(upscaleWrap, qualityWrap, speedWrap, fsBtn);
    controlsRow.append(controlsLeft, controlsRight);
    hudBottom.append(progressWrap, controlsRow);

    root.append(video, canvas, bufferOverlay, centerPlayBtn, flashLeft, flashRight, flashCenter, hudTop, hudBottom);

    // WebGL 2K/4K upscaler initialized after root contains video+canvas
    let onCorsUpgradeFn = null;
    const upscaler = createAnimeWebGLUpscaler(
      video,
      canvas,
      () => {
        if (typeof onCorsUpgradeFn === "function") onCorsUpgradeFn();
      },
      (status) => {
        upscaleStatus = status || { backend: "init", mode: state.playerPrefs.upscaleMode || "4k" };
        syncUpscaleBadges(upscaleStatus.mode || state.playerPrefs.upscaleMode || "4k");
      }
    );
    syncUpscaleBadges(state.playerPrefs.upscaleMode || "4k");

    // Idle auto-hide logic
    let idleTimer = null;
    const wakeHud = () => {
      root.classList.remove("sf-idle");
      clearTimeout(idleTimer);
      idleTimer = setTimeout(() => {
        if (!video.paused && !video.ended && !openMenuEl) {
          root.classList.add("sf-idle");
        }
      }, 2500);
    };

    root.addEventListener("pointermove", wakeHud);
    root.addEventListener("pointerdown", wakeHud);
    root.addEventListener("mouseleave", () => {
      if (!video.paused && !video.ended && !openMenuEl) {
        root.classList.add("sf-idle");
      }
    });

    centerPlayBtn.addEventListener("click", (e) => {
      e.stopPropagation();
      togglePlay();
    });

    let clickTimer = null;
    root.addEventListener("click", (e) => {
      if (openMenuEl) {
        closeMenus();
        return;
      }
      if (e.target.closest(".sf-hud-bottom") || e.target.closest(".sf-hud-top")) return;
      clearTimeout(clickTimer);
      clickTimer = setTimeout(() => togglePlay(), 180);
    });

    root.addEventListener("dblclick", (e) => {
      if (e.target.closest(".sf-hud-bottom") || e.target.closest(".sf-hud-top")) return;
      clearTimeout(clickTimer);
      const rect = root.getBoundingClientRect();
      const relX = (e.clientX - rect.left) / (rect.width || 1);
      if (relX < 0.28) {
        video.currentTime = Math.max(0, video.currentTime - 10);
        showFlash(flashLeft, "-10с");
      } else if (relX > 0.72) {
        const target = video.currentTime + 10;
        video.currentTime = Number.isFinite(video.duration) ? Math.min(video.duration, target) : target;
        showFlash(flashRight, "+10с");
      } else {
        toggleFullscreen();
      }
    });

    const onVideoProgressUpdate = () => {
      const dur = Number.isFinite(video.duration) && video.duration > 0 ? video.duration : 0;
      const cur = Number.isFinite(video.currentTime) ? video.currentTime : 0;
      const pct = dur > 0 ? Math.min(100, (cur / dur) * 100) : 0;
      progressFill.style.width = `${pct}%`;
      progressThumb.style.left = `${pct}%`;
      timecode.textContent = `${formatSeconds(cur)} / ${formatSeconds(dur)}`;
      if (dur > 0 && video.buffered.length > 0) {
        const bufEnd = video.buffered.end(video.buffered.length - 1);
        progressBuffered.style.width = `${Math.min(100, (bufEnd / dur) * 100)}%`;
      }
    };

    video.addEventListener("play", () => { renderPlayIcon(); wakeHud(); });
    video.addEventListener("pause", () => { renderPlayIcon(); wakeHud(); });
    video.addEventListener("ended", () => { renderPlayIcon(); wakeHud(); });
    video.addEventListener("timeupdate", onVideoProgressUpdate);
    video.addEventListener("progress", onVideoProgressUpdate);
    video.addEventListener("durationchange", onVideoProgressUpdate);

    const onDocClick = (e) => {
      if (!root.contains(e.target)) closeMenus();
    };
    const onFsChange = () => syncFsIcon();
    const onKeyDown = (e) => {
      if (e.target && ["INPUT", "TEXTAREA", "SELECT"].includes(e.target.tagName)) return;
      if (!document.body.contains(root)) return;
      if (e.code === "Space" || e.code === "KeyK") {
        e.preventDefault();
        togglePlay();
        showFlash(flashCenter, video.paused ? "❚❚" : "▶");
      } else if (e.code === "ArrowLeft" || e.code === "KeyJ") {
        e.preventDefault();
        const delta = e.shiftKey ? 5 : 10;
        video.currentTime = Math.max(0, video.currentTime - delta);
        showFlash(flashLeft, `-${delta}с`);
      } else if (e.code === "ArrowRight" || e.code === "KeyL") {
        e.preventDefault();
        const delta = e.shiftKey ? 5 : 10;
        const target = video.currentTime + delta;
        video.currentTime = Number.isFinite(video.duration) ? Math.min(video.duration, target) : target;
        showFlash(flashRight, `+${delta}с`);
      } else if (e.code === "ArrowUp") {
        e.preventDefault();
        video.volume = Math.min(1, Math.round((video.volume + 0.05) * 100) / 100);
        video.muted = false;
        savePrefs({ volume: video.volume, muted: false });
        syncVolUi();
        showFlash(flashCenter, `${Math.round(video.volume * 100)}%`);
      } else if (e.code === "ArrowDown") {
        e.preventDefault();
        video.volume = Math.max(0, Math.round((video.volume - 0.05) * 100) / 100);
        video.muted = video.volume === 0;
        savePrefs({ volume: video.volume, muted: video.muted });
        syncVolUi();
        showFlash(flashCenter, `${Math.round(video.volume * 100)}%`);
      } else if (e.code === "KeyM") {
        e.preventDefault();
        muteBtn.click();
        showFlash(flashCenter, video.muted ? "Mute" : `${Math.round(video.volume * 100)}%`);
      } else if (e.code === "KeyF") {
        e.preventDefault();
        toggleFullscreen();
      } else if (e.code === "KeyU") {
        e.preventDefault();
        upscaleTopPill.click();
      }
    };

    document.addEventListener("click", onDocClick);
    document.addEventListener("fullscreenchange", onFsChange);
    document.addEventListener("keydown", onKeyDown);

    state.activePlayerCleanup = () => {
      clearTimeout(idleTimer);
      clearTimeout(clickTimer);
      closeMenus();
      document.removeEventListener("click", onDocClick);
      document.removeEventListener("fullscreenchange", onFsChange);
      document.removeEventListener("keydown", onKeyDown);
      upscaler.destroy();
    };

    return {
      root,
      video,
      bufferOverlay,
      setCorsUpgradeHandler: (fn) => { onCorsUpgradeFn = fn; },
      syncLanguage: () => {
        hudEpPill.textContent = `${t("episodeWord")} ${state.episodeOrdinal}`;
        fsBtn.title = t("fullscreenLabel");
        updateDubPillText();
        syncUpscaleBadges(state.playerPrefs.upscaleMode || "4k");
      }
    };
  }

  function createBufferOverlay(labelText) {
    const overlay = document.createElement("div");
    overlay.className = "player-buffer-overlay";
    const spinner = document.createElement("div");
    spinner.className = "sf-retry-spinner";
    spinner.setAttribute("aria-hidden", "true");
    const label = document.createElement("span");
    label.className = "player-buffer-label";
    label.textContent = labelText;
    overlay.append(spinner, label);
    return overlay;
  }

  function attachVideoLifecycle(video, resumeTargetSec, autoPlayOnSwitch, bufferOverlay = null) {
    state.activeVideoEl = video;
    const startTime = performance.now();

    const setBuffering = (active, customText = null) => {
      if (!bufferOverlay) return;
      if (customText) {
        const lbl = bufferOverlay.querySelector(".player-buffer-label");
        if (lbl) lbl.textContent = customText;
      }
      bufferOverlay.classList.toggle("is-hidden", !active);
    };

    setBuffering(true, `${t("bufferingStream")} (${state.quality}p)...`);

    video.addEventListener("loadedmetadata", () => {
      if (resumeTargetSec > 1 && (!Number.isFinite(video.duration) || resumeTargetSec < video.duration - 1)) {
        video.currentTime = resumeTargetSec;
        els.resumeBadge.textContent = `${t("resumedAt")} ${formatSeconds(resumeTargetSec)}`;
        els.resumeBadge.classList.remove("hidden");
      }
    }, { once: true });

    video.addEventListener("loadeddata", () => {
      state.loadMs = Math.round(performance.now() - startTime);
      setBuffering(false);
      renderActiveTelemetry();
      if (autoPlayOnSwitch) {
        video.play().catch(() => {});
      }
    }, { once: true });

    video.addEventListener("canplay", () => setBuffering(false));
    video.addEventListener("playing", () => setBuffering(false));
    video.addEventListener("seeked", () => setBuffering(false));
    video.addEventListener("waiting", () => setBuffering(true, `${t("bufferingStream")} (${state.quality}p)...`));
    video.addEventListener("stalled", () => setBuffering(true, `${t("bufferingStream")} (${state.quality}p)...`));
    video.addEventListener("seeking", () => setBuffering(true));
    video.addEventListener("error", () => setBuffering(false));

    video.addEventListener("timeupdate", () => {
      const now = Date.now();
      if (now - state.lastSavedWriteAt >= 2000) {
        state.lastSavedWriteAt = now;
        persistProgress(video.currentTime);
      }
    });

    video.addEventListener("pause", () => {
      persistProgress(video.currentTime);
    });

    return { setBuffering };
  }

  function createPlayerIframe(url, providerId = "") {
    const startTime = performance.now();
    const iframe = document.createElement("iframe");
    iframe.src = url;
    if (providerId) {
      iframe.dataset.providerId = providerId;
    }
    iframe.setAttribute("allowfullscreen", "");
    iframe.allowFullscreen = true;
    iframe.allow = "autoplay; fullscreen; accelerometer; clipboard-write; encrypted-media; gyroscope; picture-in-picture";
    iframe.referrerPolicy = "strict-origin-when-cross-origin";
    iframe.addEventListener("load", () => {
      state.loadMs = Math.round(performance.now() - startTime);
      renderActiveTelemetry();
    });
    return iframe;
  }

  function shouldPreferHlsProxy(url) {
    if (!isValidHttpUrl(url) || isRelativeAppUrl(url) || String(url).includes("/api/hls-proxy")) {
      return false;
    }
    try {
      const host = new URL(url, window.location.origin).hostname.toLowerCase();
      return host === "solodcdn.com" || host.endsWith(".solodcdn.com");
    } catch {
      return false;
    }
  }

  function mountHlsPlayer(video, rawUrl, resumeTarget, autoPlayOnSwitch, bufferOverlay = null) {
    const { setBuffering } = attachVideoLifecycle(video, resumeTarget, autoPlayOnSwitch, bufferOverlay);
    const initialUrl = shouldPreferHlsProxy(rawUrl)
      ? `/api/hls-proxy?url=${encodeURIComponent(rawUrl)}`
      : rawUrl;
    let recoveredMedia = false;

    const loadStream = (streamUrl, allowProxyFallback) => {
      if (window.Hls && window.Hls.isSupported()) {
        if (state.hlsInstance) {
          state.hlsInstance.destroy();
          state.hlsInstance = null;
        }
        const hls = new window.Hls({
          enableWorker: true,
          lowLatencyMode: false,
          startLevel: -1,
          capLevelToPlayerSize: false,
          abrEwmaDefaultEstimate: 25000000,
          abrBandWidthFactor: 0.98,
          abrBandWidthUpFactor: 0.92,
          testBandwidth: false,
          startFragPrefetch: true,
          maxBufferLength: 30,
          maxMaxBufferLength: 60,
          maxBufferSize: 120 * 1000 * 1000,
          fragLoadingTimeOut: 45000,
          fragLoadingMaxRetry: 3,
          fragLoadingRetryDelay: 1000,
          manifestLoadingTimeOut: 15000,
          levelLoadingTimeOut: 20000
        });
        hls.on(window.Hls.Events.MANIFEST_PARSED, (_e, data) => {
          const levels = Array.isArray(data?.levels) ? data.levels : [];
          if (levels.length > 1) {
            const desiredHeight = Number(state.quality) || 1080;
            let bestIdx = 0;
            let bestScore = -1;
            levels.forEach((lvl, idx) => {
              const h = Number(lvl?.height) || 0;
              const br = Number(lvl?.bitrate) || 0;
              const heightMatch = desiredHeight >= 1080
                ? h
                : (h <= desiredHeight ? h * 2 : desiredHeight - Math.abs(h - desiredHeight));
              const score = heightMatch * 100000000 + br;
              if (score > bestScore) {
                bestScore = score;
                bestIdx = idx;
              }
            });
            hls.startLevel = bestIdx;
            hls.currentLevel = bestIdx;
            hls.loadLevel = bestIdx;
            hls.nextLevel = bestIdx;
          }
        });
        hls.on(window.Hls.Events.FRAG_LOADING, () => {
          if (video.readyState < 3) {
            setBuffering(true, `${t("bufferingStream")} (${state.quality}p)...`);
          }
        });
        hls.on(window.Hls.Events.FRAG_BUFFERED, () => {
          if (video.readyState >= 2) {
            setBuffering(false);
          }
        });
        hls.on(window.Hls.Events.AUDIO_TRACKS_UPDATED, (_e, data) => {
          state.audioTracks = Array.isArray(data?.audioTracks) ? data.audioTracks : [];
        });
        hls.on(window.Hls.Events.ERROR, (_event, data) => {
          if (!data || !data.fatal) return;

          if (data.type === window.Hls.ErrorTypes.MEDIA_ERROR && !recoveredMedia) {
            recoveredMedia = true;
            hls.recoverMediaError();
            return;
          }

          if (data.type === window.Hls.ErrorTypes.NETWORK_ERROR &&
              allowProxyFallback &&
              !video.dataset.usedCorsProxy &&
              isValidHttpUrl(rawUrl) &&
              !isRelativeAppUrl(rawUrl) &&
              !String(rawUrl).includes("/api/hls-proxy")) {
            video.dataset.usedCorsProxy = "1";
            setBuffering(true, `${t("bufferingStream")} (${state.quality}p)...`);
            loadStream(`/api/hls-proxy?url=${encodeURIComponent(rawUrl)}`, false);
            return;
          }

          setBuffering(false);
        });
        hls.loadSource(streamUrl);
        hls.attachMedia(video);
        state.hlsInstance = hls;
      } else {
        video.src = streamUrl;
      }
    };

    loadStream(initialUrl, initialUrl === rawUrl);
  }

  function isIframeProvider(provider) {
    if (!provider) return false;
    return provider.kind === "iframe" ||
      provider.kind === "trailer" ||
      (provider.kind === "custom" && provider.custom?.type !== "hls" && provider.custom?.type !== "video");
  }

  function isNativeHlsProvider(provider) {
    if (!provider) return false;
    return provider.id === "aniliberty-original" ||
      provider.source?.playerMode === "native" ||
      provider.custom?.playerMode === "native";
  }

  function renderActivePlayer(autoPlayOnSwitch = false) {
    const provider = getActiveProvider();
    const url = getActiveSourceUrl();
    const resumeTarget = state.savedTime;

    // Never unmount/remount an already active iframe or video with the same provider and URL
    // (prevents NS_BINDING_ABORTED when background fetches finish).
    if (provider && url) {
      if (isIframeProvider(provider)) {
        const existingIframe = els.playerViewport.querySelector("iframe");
        if (existingIframe &&
            existingIframe.dataset.providerId === provider.id &&
            existingIframe.getAttribute("src") === url) {
          renderActiveTelemetry();
          return;
        }
      } else if (state.activeVideoEl &&
                 els.playerViewport.dataset.activeProviderId === provider.id &&
                 els.playerViewport.dataset.activeUrl === url) {
        renderActiveTelemetry();
        return;
      }
    }

    destroyHls();
    els.playerViewport.innerHTML = "";
    els.playerViewport.dataset.activeProviderId = provider ? provider.id : "";
    els.playerViewport.dataset.activeUrl = url || "";

    if (!provider) {
      if (isAnnouncedTitle()) {
        if (state.metadataLoading) {
          renderPlaceholder(t("tabTrailer"), t("loadingTrailer"), { spinner: true });
        } else {
          renderPlaceholder(t("announcedTitle"), t("announcedNoTrailerDesc"));
        }
      } else {
        renderPlaceholder(t("noActivePlayerTitle"), t("noActivePlayerDesc"));
      }
      renderActiveTelemetry();
      return;
    }

    if (provider.kind === "hls") {
      if (!url) {
        if (state.mediaLoading && state.mediaRetryAttempt === 0) {
          renderPlaceholder(provider.label || t("tabMainHls"), t("loadingEpisodes"), { spinner: true });
        } else {
          renderInfiniteTimeoutPlaceholder();
          scheduleAniLibertyRetry(4000);
        }
        renderActiveTelemetry();
        return;
      }

      clearAniLibertyRetry();

      if (isNativeHlsProvider(provider)) {
        const nativeWrap = document.createElement("div");
        nativeWrap.className = "sf-native-player-wrap";
        const video = document.createElement("video");
        video.controls = true;
        video.playsInline = true;
        video.preload = "auto";
        video.volume = state.playerPrefs.volume ?? 1;
        video.muted = Boolean(state.playerPrefs.muted);
        video.playbackRate = state.playerPrefs.playbackRate ?? 1;
        video.addEventListener("volumechange", () => {
          state.playerPrefs = { ...state.playerPrefs, volume: video.volume, muted: video.muted };
          C.savePlayerPrefs(state.playerPrefs);
        });
        video.addEventListener("ratechange", () => {
          state.playerPrefs = { ...state.playerPrefs, playbackRate: video.playbackRate };
          C.savePlayerPrefs(state.playerPrefs);
        });
        const bufOverlay = createBufferOverlay(`${t("bufferingStream")} (${state.quality}p)...`);
        nativeWrap.append(video, bufOverlay);
        els.playerViewport.appendChild(nativeWrap);
        mountHlsPlayer(video, url, resumeTarget, autoPlayOnSwitch, bufOverlay);
      } else {
        const playerUi = createCustomAnimePlayer(provider, url, resumeTarget, autoPlayOnSwitch);
        els.playerViewport.appendChild(playerUi.root);
        playerUi.setCorsUpgradeHandler(() => {
          if (!playerUi.video.dataset.usedCorsProxy && isValidHttpUrl(url) && !isRelativeAppUrl(url)) {
            playerUi.video.dataset.usedCorsProxy = "1";
            mountHlsPlayer(playerUi.video, `/api/hls-proxy?url=${encodeURIComponent(url)}`, playerUi.video.currentTime || resumeTarget, !playerUi.video.paused, playerUi.bufferOverlay);
          }
        });
        mountHlsPlayer(playerUi.video, url, resumeTarget, autoPlayOnSwitch, playerUi.bufferOverlay);
      }

      renderActiveTelemetry();
      return;
    }

    if (provider.kind === "iframe") {
      if (!url) {
        renderPlaceholder(t("tabFallbackIframe"), t("externalUnavailable"));
        renderActiveTelemetry();
        return;
      }

      els.playerViewport.appendChild(createPlayerIframe(url, provider.id));
      renderActiveTelemetry();
      return;
    }

    if (provider.kind === "trailer") {
      if (!url) {
        renderPlaceholder(t("tabTrailer"), t("trailerUnavailable"));
        renderActiveTelemetry();
        return;
      }

      els.playerViewport.appendChild(createPlayerIframe(url, provider.id));
      renderActiveTelemetry();
      return;
    }

    // Custom template provider (from players.json or localStorage)
    const custom = provider.custom;
    if (!custom || !url) {
      renderPlaceholder(t("noActivePlayerTitle"), t("noActivePlayerDesc"));
      renderActiveTelemetry();
      return;
    }

    if (custom.type === "hls") {
      const playerUi = createCustomAnimePlayer(provider, url, resumeTarget, autoPlayOnSwitch);
      els.playerViewport.appendChild(playerUi.root);
      playerUi.setCorsUpgradeHandler(() => {
        if (!playerUi.video.dataset.usedCorsProxy && isValidHttpUrl(url) && !isRelativeAppUrl(url)) {
          playerUi.video.dataset.usedCorsProxy = "1";
          mountHlsPlayer(playerUi.video, `/api/hls-proxy?url=${encodeURIComponent(url)}`, playerUi.video.currentTime || resumeTarget, !playerUi.video.paused, playerUi.bufferOverlay);
        }
      });
      mountHlsPlayer(playerUi.video, url, resumeTarget, autoPlayOnSwitch, playerUi.bufferOverlay);
    } else if (custom.type === "video") {
      const playerUi = createCustomAnimePlayer(provider, url, resumeTarget, autoPlayOnSwitch);
      els.playerViewport.appendChild(playerUi.root);
      playerUi.video.src = url;
      attachVideoLifecycle(playerUi.video, resumeTarget, autoPlayOnSwitch, playerUi.bufferOverlay);
    } else {
      els.playerViewport.appendChild(createPlayerIframe(url, provider.id));
    }

    renderActiveTelemetry();
  }

  function renderInfiniteTimeoutPlaceholder() {
    const attemptNum = Math.max(1, state.mediaRetryAttempt);
    const statusText = `${t("infiniteTimeoutStatus")}${attemptNum})`;
    const existing = els.playerViewport.querySelector(".player-placeholder-retry");
    if (existing) {
      const h3El = existing.querySelector("h3");
      const statusEl = existing.querySelector(".retry-status-line");
      const hintEl = existing.querySelector(".retry-small-hint");
      if (h3El) h3El.textContent = t("infiniteTimeoutTitle");
      if (statusEl) statusEl.textContent = statusText;
      if (hintEl) hintEl.textContent = t("infiniteTimeoutHint");
      return;
    }

    const box = document.createElement("div");
    box.className = "player-placeholder player-placeholder-retry";

    const spinner = document.createElement("div");
    spinner.className = "sf-retry-spinner";
    spinner.setAttribute("aria-hidden", "true");

    const h3 = document.createElement("h3");
    h3.textContent = t("infiniteTimeoutTitle");

    const status = document.createElement("p");
    status.className = "muted retry-status-line";
    status.textContent = statusText;

    const hint = document.createElement("p");
    hint.className = "retry-small-hint";
    hint.textContent = t("infiniteTimeoutHint");

    box.append(spinner, h3, status, hint);
    els.playerViewport.appendChild(box);
  }

  function renderPlaceholder(heading, text, opts = {}) {
    const box = document.createElement("div");
    box.className = "player-placeholder";
    if (opts.spinner) {
      const spinner = document.createElement("div");
      spinner.className = "sf-retry-spinner";
      spinner.setAttribute("aria-hidden", "true");
      box.appendChild(spinner);
    }
    const h3 = document.createElement("h3");
    h3.textContent = heading;
    const p = document.createElement("p");
    p.className = "muted";
    p.textContent = text;
    box.append(h3, p);
    els.playerViewport.appendChild(box);
  }

  function probeCurrentSources() {
    const ep = getCurrentEpisode();
    const quals = getAvailableQualities(ep);
    const hlsRaw = (quals.find((q) => q.key === state.quality) || quals[0])?.url || null;
    const hlsUrl = isValidHttpUrl(hlsRaw) ? hlsRaw.trim() : null;
    const iframeUrl = hasValidExternalPlayer() ? state.media.external_player.trim() : null;

    const providers = getPlayerProviders();
    const targets = [];

    for (const prov of providers) {
      if (prov.kind === "hls") {
        targets.push({ key: prov.probeKey, url: hlsUrl, mode: "server" });
      } else if (prov.kind === "iframe") {
        if (iframeUrl) targets.push({ key: prov.probeKey, url: iframeUrl, mode: "browser" });
      } else if (prov.kind === "trailer") {
        state.probeResults[prov.probeKey] = {
          ok: true,
          statusCode: 200,
          protocol: "HTTPS",
          latencyMs: null,
          badgeText: "YouTube"
        };
      } else if (prov.kind === "custom" && prov.custom) {
        const resolved = C.resolvePlayerUrl(prov.custom, state.item, 1, state.episodeOrdinal, state.metadata);
        const mode = prov.custom.type === "iframe" ? "browser" : "server";
        targets.push({ key: prov.probeKey, url: resolved, mode });
      }
    }

    for (const trg of targets) {
      if (!trg.url) {
        state.probeResults[trg.key] = { ok: false, error: t("unavailable") };
      } else if (!isValidHttpUrl(trg.url)) {
        state.probeResults[trg.key] = { ok: false, error: t("invalidUrl") };
      } else if (trg.mode === "browser" && isRelativeAppUrl(trg.url)) {
        // Same-origin proxied iframe (/api/player/...): skip premature fetch probe so clicking loads immediately
        state.probeResults[trg.key] = {
          ok: true,
          statusCode: 200,
          protocol: window.location.protocol.replace(":", "").toUpperCase(),
          latencyMs: null,
          badgeText: "Iframe",
          browserProbed: true
        };
      } else {
        state.probeResults[trg.key] = { checking: true };
      }
    }
    renderSourceTabs();
    renderActiveTelemetry();

    // Non-blocking background probes (4s for streams, 5.5s with redirects for external iframes)
    for (const trg of targets) {
      if (!trg.url || !isValidHttpUrl(trg.url)) continue;
      if (trg.mode === "browser" && isRelativeAppUrl(trg.url)) continue;

      const probePromise = trg.mode === "browser"
        ? C.probeBrowserUrl(trg.url, 5500)
        : C.probeUrl(trg.url, 4000).then((res) =>
            res && res.blockedPrivate ? C.probeBrowserUrl(trg.url, 5500) : res
          );

      probePromise
        .then((res) => {
          state.probeResults[trg.key] = res;
        })
        .catch((err) => {
          state.probeResults[trg.key] = { ok: false, error: err.message, latencyMs: null };
        })
        .finally(() => {
          renderSourceTabs();
          if (state.activeTab === trg.key) {
            renderActiveTelemetry();
          }
        });
    }
  }

  function renderActiveTelemetry() {
    els.activeTelemetry.innerHTML = "";
    const provider = getActiveProvider();
    const url = getActiveSourceUrl();
    const probeKey = provider ? provider.probeKey : state.activeTab;
    const probe = state.probeResults[probeKey];

    let host = "—";
    try {
      if (url) host = new URL(url, window.location.origin).host;
    } catch {
      // ignore
    }

    const upMode = isNativeHlsProvider(provider) ? "off" : (state.playerPrefs?.upscaleMode || "4k");
    const upTag = upMode === "4k" ? " • 4K GPU" : (upMode === "2k" ? " • 2K GPU" : "");
    let playerLabel = provider ? provider.label : t("tabMainHls");
    let qualityLabel = `${state.quality}p • HLS${upTag}`;
    if (provider?.kind === "iframe") {
      qualityLabel = "Embed • Iframe";
    } else if (provider?.kind === "trailer") {
      qualityLabel = "YouTube • Embed";
    } else if (provider?.kind === "custom" && provider.custom) {
      qualityLabel = `${provider.custom.quality || "HD"} • ${provider.custom.audio || provider.custom.lang || "Embed"}${upTag}`;
    }

    const statusText = probe?.ok
      ? (probe.browserProbed ? `Online (Browser) • ${probe.protocol}` : `Online • HTTP ${probe.statusCode} • ${probe.protocol}`)
      : (probe?.error || t("checking"));

    const loadValue = state.loadMs != null
      ? `${state.loadMs} ms`
      : (els.playerViewport.querySelector("iframe, video") ? t("loading") : "—");
    const metrics = [
      { label: t("telPlayer"), value: `${playerLabel} (${host})` },
      { label: t("telTtfb"), value: probe?.latencyMs != null ? `${probe.latencyMs} ms` : (probe?.checking ? t("measuring") : "—") },
      { label: t("telLoad"), value: loadValue },
      { label: t("telStatus"), value: statusText },
      { label: t("telQuality"), value: qualityLabel },
      {
        label: t("telEpisode"),
        value: isKodikProvider(provider)
          ? t("kodikEpisodeInside")
          : (isAllohaOrAniboomProvider(provider) ? t("internalEpisodeInside") : `${t("episodeWord")} ${state.episodeOrdinal}`)
      }
    ];

    const shouldAnimateTelemetry = els.activeTelemetry.dataset.animatedOnce !== "1";
    metrics.forEach((m, idx) => {
      const box = document.createElement("div");
      box.className = shouldAnimateTelemetry ? "telemetry-item sf-stagger-enter" : "telemetry-item";
      if (shouldAnimateTelemetry) box.style.setProperty("--stagger-idx", String(idx));
      const lbl = document.createElement("div");
      lbl.className = "telemetry-label";
      lbl.textContent = m.label;
      const val = document.createElement("div");
      val.className = "telemetry-value";
      val.textContent = m.value;
      box.append(lbl, val);
      els.activeTelemetry.appendChild(box);
    });
    if (shouldAnimateTelemetry) {
      els.activeTelemetry.dataset.animatedOnce = "1";
    }
  }

  function openSettings() {
    renderSettingsPlayers();
    els.settingsModal.classList.remove("hidden");
  }

  function closeSettings() {
    els.settingsModal.classList.add("hidden");
  }

  function renderSettingsPlayers() {
    els.settingsPlayerList.innerHTML = "";
    if (state.players.length === 0) {
      const empty = document.createElement("div");
      empty.className = "muted";
      empty.textContent = t("noPlayersConfigured");
      els.settingsPlayerList.appendChild(empty);
      return;
    }

    for (const p of state.players) {
      const row = document.createElement("div");
      row.className = "custom-player-row";

      const info = document.createElement("div");
      const title = document.createElement("strong");
      const lang = p.lang || p.langTag;
      const tag = lang ? `[${lang}] ` : "";
      const tplText = p.urlTemplate || p.template || "";
      title.textContent = `${tag}${p.name} (${p.type}, ${p.quality}${p.audio ? `, ${p.audio}` : ""})`;
      const tpl = document.createElement("div");
      tpl.className = "muted";
      tpl.textContent = tplText;
      info.append(title, tpl);

      const controls = document.createElement("div");
      controls.className = "inline-row";

      const toggleBtn = document.createElement("button");
      toggleBtn.type = "button";
      toggleBtn.className = "btn btn-secondary btn-sm";
      toggleBtn.textContent = p.enabled ? t("enabled") : t("disabled");
      toggleBtn.addEventListener("click", () => {
        p.enabled = !p.enabled;
        C.savePlayers(state.players);
        if (!p.enabled && state.activeTab === p.id) {
          state.activeTab = "hls";
          ensureValidActiveTab();
        }
        renderSettingsPlayers();
        renderSourceTabs();
        renderQualityBar();
        renderActivePlayer();
      });
      controls.appendChild(toggleBtn);

      const delBtn = document.createElement("button");
      delBtn.type = "button";
      delBtn.className = "btn btn-secondary btn-sm";
      delBtn.textContent = t("deleteBtn");
      delBtn.addEventListener("click", () => {
        state.players = state.players.filter((x) => x.id !== p.id);
        C.savePlayers(state.players);
        if (state.activeTab === p.id) {
          state.activeTab = "hls";
          ensureValidActiveTab();
        }
        renderSettingsPlayers();
        renderSourceTabs();
        renderQualityBar();
        renderActivePlayer();
      });
      controls.appendChild(delBtn);

      row.append(info, controls);
      els.settingsPlayerList.appendChild(row);
    }
  }

  // Event wiring
  els.langSwitcher.addEventListener("click", (e) => {
    const btn = e.target.closest(".lang-btn");
    if (!btn) return;
    const nextLang = btn.dataset.lang;
    if (!nextLang || !C.I18N[nextLang] || nextLang === state.lang) return;
    state.lang = nextLang;
    C.saveLang(nextLang);
    applyLanguage();
    loadPageData();
  });

  if (els.recheckPingBtn) els.recheckPingBtn.addEventListener("click", () => probeCurrentSources());
  if (els.managePlayersInlineBtn) els.managePlayersInlineBtn.addEventListener("click", openSettings);
  if (els.openSettingsBtn) els.openSettingsBtn.addEventListener("click", openSettings);
  if (els.closeSettingsBtn) els.closeSettingsBtn.addEventListener("click", closeSettings);
  if (els.settingsModal) {
    els.settingsModal.addEventListener("click", (e) => {
      if (e.target === els.settingsModal) closeSettings();
    });
  }

  if (els.exportPlayersBtn) {
    els.exportPlayersBtn.addEventListener("click", () => {
      const dataToExport = state.players.length > 0 ? state.players : state.configPlayers;
      C.exportPlayersJson(dataToExport);
    });
  }

  if (els.importPlayersBtn && els.importPlayersFile) {
    els.importPlayersBtn.addEventListener("click", () => {
      els.importPlayersFile.click();
    });
    els.importPlayersFile.addEventListener("change", async (e) => {
      const file = e.target.files?.[0];
      if (!file) return;
      try {
        const text = await file.text();
        const imported = C.parseImportedPlayersJson(text);
        if (imported.length === 0) throw new Error("Empty");
        state.players = imported;
        C.savePlayers(state.players);
        ensureValidActiveTab();
        renderSettingsPlayers();
        renderSourceTabs();
        renderQualityBar();
        renderActivePlayer();
        probeCurrentSources();
        alert(t("importSuccess"));
      } catch {
        alert(t("importError"));
      } finally {
        els.importPlayersFile.value = "";
      }
    });
  }

  els.addPlayerForm.addEventListener("submit", (e) => {
    e.preventDefault();
    const name = els.newPlayerName.value.trim();
    const template = els.newPlayerTemplate.value.trim();
    if (!name || !template) return;

    const lang = els.newPlayerLangTag ? els.newPlayerLangTag.value : "RU";
    const added = {
      id: `custom-${Date.now()}`,
      name,
      type: els.newPlayerType.value,
      lang,
      langTag: lang,
      quality: els.newPlayerQuality.value.trim() || "1080p",
      audio: els.newPlayerAudio.value.trim() || "Оригинал",
      urlTemplate: template,
      template,
      enabled: true
    };
    state.players.push(added);
    state.userSelectedTab = true;
    state.activeTab = added.id;
    C.savePlayers(state.players);
    els.addPlayerForm.reset();
    els.newPlayerQuality.value = "1080p";
    if (els.newPlayerLangTag) els.newPlayerLangTag.value = "RU";
    renderSettingsPlayers();
    renderSourceTabs();
    renderQualityBar();
    renderActivePlayer();
    probeCurrentSources();
  });

  window.addEventListener("beforeunload", () => {
    persistProgress();
  });

  applyLanguage();
  loadPageData();
})();
