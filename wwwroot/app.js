(() => {
  const C = window.SFCommon;

  const state = {
    lang: C.loadLang(),
    query: "",
    kind: "",
    status: "",
    genre: "",
    minScore: "",
    year: "",
    order: "popularity",
    page: 1,
    items: [],
    genres: [],
    players: C.loadPlayers(),
    lastCatalogResponse: null
  };

  const els = {
    searchForm: document.getElementById("searchForm"),
    searchInput: document.getElementById("searchInput"),
    kindSelect: document.getElementById("kindSelect"),
    statusSelect: document.getElementById("statusSelect"),
    genreSelect: document.getElementById("genreSelect"),
    scoreSelect: document.getElementById("scoreSelect"),
    yearInput: document.getElementById("yearInput"),
    orderSelect: document.getElementById("orderSelect"),
    resetFiltersBtn: document.getElementById("resetFiltersBtn"),
    langSwitcher: document.getElementById("langSwitcher"),
    sourceTelemetry: document.getElementById("sourceTelemetry"),
    catalogGrid: document.getElementById("catalogGrid"),
    prevPageBtn: document.getElementById("prevPageBtn"),
    nextPageBtn: document.getElementById("nextPageBtn"),
    pageIndicator: document.getElementById("pageIndicator"),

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

  function applyLanguage() {
    C.applyI18nToDom(state.lang);
    for (const btn of els.langSwitcher.querySelectorAll(".lang-btn")) {
      btn.classList.toggle("active", btn.dataset.lang === state.lang);
    }
    els.pageIndicator.textContent = `${t("pageWord")} ${state.page}`;
    renderGenreOptions();

    if (state.lastCatalogResponse) {
      renderSourceTelemetry(state.lastCatalogResponse);
    }
    renderSettingsPlayers();
    refreshCatalogListBadges();
    C.renderListsModalContent();
  }

  async function loadGenres() {
    try {
      const resp = await fetch("/api/genres");
      if (!resp.ok) return;
      const data = await resp.json();
      state.genres = data.genres || [];
      renderGenreOptions();
    } catch {
      // ignore; default empty option remains
    }
  }

  function renderGenreOptions() {
    const selected = state.genre;
    els.genreSelect.innerHTML = "";
    const allOpt = document.createElement("option");
    allOpt.value = "";
    allOpt.textContent = t("filterGenreAll");
    els.genreSelect.appendChild(allOpt);

    for (const g of state.genres) {
      const opt = document.createElement("option");
      opt.value = String(g.id);
      opt.textContent = state.lang === "en" ? g.name : (g.russian || g.name);
      els.genreSelect.appendChild(opt);
    }
    els.genreSelect.value = selected;
  }

  async function fetchCatalog() {
    els.sourceTelemetry.textContent = t("pollingSources");
    els.catalogGrid.innerHTML = `<div class="muted">${t("loadingCatalog")}</div>`;

    const params = new URLSearchParams({
      order: state.order,
      page: String(state.page),
      lang: state.lang
    });
    if (state.query) params.set("q", state.query);
    if (state.kind) params.set("kind", state.kind);
    if (state.status) params.set("status", state.status);
    if (state.genre) params.set("genre", state.genre);
    if (state.minScore) params.set("minScore", state.minScore);
    if (state.year) params.set("year", state.year);

    try {
      const resp = await fetch(`/api/catalog?${params.toString()}`);
      if (!resp.ok) throw new Error(`HTTP ${resp.status}`);
      const data = await resp.json();

      state.lastCatalogResponse = data;
      state.items = data.items || [];
      renderSourceTelemetry(data);
      renderCatalog();
    } catch (err) {
      els.sourceTelemetry.textContent = `${t("serverError")} ${err.message}`;
      els.catalogGrid.innerHTML = `<div class="muted">${t("loadFailed")}</div>`;
    }
  }

  function renderSourceTelemetry(data) {
    els.sourceTelemetry.innerHTML = "";

    const src = data.source;
    if (src) {
      const chip = document.createElement("span");
      chip.className = "source-chip";
      const dot = document.createElement("span");
      dot.className = `dot ${src.ok ? (src.latencyMs < 500 ? "dot-green" : "dot-amber") : "dot-red"}`;
      chip.appendChild(dot);

      const text = document.createElement("span");
      text.textContent = src.ok
        ? `${src.Source || src.source}: ${src.count} ${t("countSuffix")} • ${src.latencyMs} ms`
        : `${src.Source || src.source}: ${t("errorWord")} (${src.error || "offline"})`;
      chip.appendChild(text);
      els.sourceTelemetry.appendChild(chip);
    }

    if (data.fromCache) {
      const cacheChip = document.createElement("span");
      cacheChip.className = "source-chip";
      cacheChip.textContent = t("cacheChip");
      els.sourceTelemetry.appendChild(cacheChip);
    }

    if (data.usedFallback) {
      const fbChip = document.createElement("span");
      fbChip.className = "source-chip";
      fbChip.textContent = t("fallbackChip");
      els.sourceTelemetry.appendChild(fbChip);
    }
  }

  function renderCatalog() {
    els.catalogGrid.innerHTML = "";
    els.pageIndicator.textContent = `${t("pageWord")} ${state.page}`;
    els.prevPageBtn.disabled = state.page <= 1;
    els.nextPageBtn.disabled = state.items.length === 0;

    if (state.items.length === 0) {
      const empty = document.createElement("div");
      empty.className = "muted";
      empty.textContent = t("emptyResults");
      els.catalogGrid.appendChild(empty);
      return;
    }

    for (let idx = 0; idx < state.items.length; idx++) {
      const item = state.items[idx];
      const card = document.createElement("a");
      card.className = "card card-link card-animate";
      card.style.setProperty("--stagger-idx", String(Math.min(idx, 20)));
      const linkTitle = item.originalTitle || item.title || "";
      const linkParams = new URLSearchParams({ id: String(item.id) });
      if (linkTitle) linkParams.set("title", linkTitle);
      if (item.kind) linkParams.set("kind", item.kind);
      if (item.year) linkParams.set("year", String(item.year));
      if (item.episodes) linkParams.set("episodes", String(item.episodes));
      if (item.status) linkParams.set("status", item.status);
      card.href = `/watch.html?${linkParams.toString()}`;
      let hoverPrefetchTimer = null;
      card.addEventListener("pointerenter", () => {
        clearTimeout(hoverPrefetchTimer);
        hoverPrefetchTimer = setTimeout(() => {
          C.prefetchTitleDetails(item.id, state.lang, linkTitle);
        }, 70);
      });
      card.addEventListener("pointerleave", () => {
        clearTimeout(hoverPrefetchTimer);
      });
      card.addEventListener("click", () => {
        C.saveTitlePreview(item);
      });

      const posterWrap = document.createElement("div");
      posterWrap.className = "card-poster-wrap";

      const img = document.createElement("img");
      img.className = "card-poster";
      img.loading = "lazy";
      img.referrerPolicy = "no-referrer";
      img.alt = item.title;
      const svgPlaceholder = `data:image/svg+xml;utf8,<svg xmlns='http://www.w3.org/2000/svg' width='300' height='450'><rect width='100%25' height='100%25' fill='%23131a26'/><text x='50%25' y='50%25' fill='%238b9bb4' font-family='sans-serif' font-size='18' text-anchor='middle'>${encodeURIComponent(t("noPoster"))}</text></svg>`;
      const primaryPoster = C.normalizePosterUrl(item.posterUrl);
      const backupPoster = C.normalizePosterUrl(item.fallbackPosterUrl || item.bannerUrl);
      img.src = primaryPoster || backupPoster || svgPlaceholder;
      img.addEventListener("error", () => {
        if (!img.dataset.triedBackup && backupPoster && img.src !== backupPoster) {
          img.dataset.triedBackup = "1";
          img.src = backupPoster;
        } else if (img.src !== svgPlaceholder) {
          img.src = svgPlaceholder;
        }
      });
      posterWrap.appendChild(img);

      if (item.score != null) {
        const scoreBadge = document.createElement("span");
        scoreBadge.className = "card-score";
        scoreBadge.textContent = `★ ${item.score}`;
        posterWrap.appendChild(scoreBadge);
      }

      const kindBadge = document.createElement("span");
      kindBadge.className = "card-source";
      kindBadge.textContent = (item.kind || "TV").toUpperCase();
      posterWrap.appendChild(kindBadge);

      const listBtn = document.createElement("button");
      listBtn.type = "button";
      listBtn.className = "card-list-btn";
      listBtn.dataset.animeId = String(item.id);
      updateCardListButton(listBtn, item.id);
      listBtn.addEventListener("click", (e) => {
        e.preventDefault();
        e.stopPropagation();
        C.openListsModal({ focusItem: item });
      });
      posterWrap.appendChild(listBtn);

      const body = document.createElement("div");
      body.className = "card-body";

      const title = document.createElement("div");
      title.className = "card-title";
      title.textContent = item.title;
      body.appendChild(title);

      const meta = document.createElement("div");
      meta.className = "card-meta";
      const leftMeta = document.createElement("span");
      leftMeta.textContent = item.year ? `${item.year} • ${item.status}` : item.status;
      const rightMeta = document.createElement("span");
      rightMeta.textContent = item.episodes ? `${item.episodes} ${t("epShort")}` : "";
      meta.append(leftMeta, rightMeta);
      body.appendChild(meta);

      card.append(posterWrap, body);
      els.catalogGrid.appendChild(card);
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
      const langLabel = p.lang || p.langTag;
      const tag = langLabel ? `[${langLabel}] ` : "";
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
        renderSettingsPlayers();
      });
      controls.appendChild(toggleBtn);

      const delBtn = document.createElement("button");
      delBtn.type = "button";
      delBtn.className = "btn btn-secondary btn-sm";
      delBtn.textContent = t("deleteBtn");
      delBtn.addEventListener("click", () => {
        state.players = state.players.filter((x) => x.id !== p.id);
        C.savePlayers(state.players);
        renderSettingsPlayers();
      });
      controls.appendChild(delBtn);

      row.append(info, controls);
      els.settingsPlayerList.appendChild(row);
    }
  }

  function applyFilterChange() {
    state.kind = els.kindSelect.value;
    state.status = els.statusSelect.value;
    state.genre = els.genreSelect.value;
    state.minScore = els.scoreSelect.value;
    state.year = els.yearInput.value.trim();
    state.order = els.orderSelect.value;
    state.page = 1;
    fetchCatalog();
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
    fetchCatalog();
  });

  els.searchForm.addEventListener("submit", (e) => {
    e.preventDefault();
    state.query = els.searchInput.value.trim();
    applyFilterChange();
  });

  for (const el of [els.kindSelect, els.statusSelect, els.genreSelect, els.scoreSelect, els.orderSelect]) {
    el.addEventListener("change", applyFilterChange);
  }

  els.yearInput.addEventListener("change", applyFilterChange);

  els.resetFiltersBtn.addEventListener("click", () => {
    els.searchInput.value = "";
    els.kindSelect.value = "";
    els.statusSelect.value = "";
    els.genreSelect.value = "";
    els.scoreSelect.value = "";
    els.yearInput.value = "";
    els.orderSelect.value = "popularity";
    state.query = "";
    applyFilterChange();
  });

  els.prevPageBtn.addEventListener("click", () => {
    if (state.page > 1) {
      state.page -= 1;
      fetchCatalog();
    }
  });

  els.nextPageBtn.addEventListener("click", () => {
    state.page += 1;
    fetchCatalog();
  });

  if (els.openSettingsBtn) els.openSettingsBtn.addEventListener("click", openSettings);
  if (els.closeSettingsBtn) els.closeSettingsBtn.addEventListener("click", closeSettings);
  if (els.settingsModal) {
    els.settingsModal.addEventListener("click", (e) => {
      if (e.target === els.settingsModal) closeSettings();
    });
  }

  if (els.exportPlayersBtn) {
    els.exportPlayersBtn.addEventListener("click", async () => {
      if (state.players.length > 0) {
        C.exportPlayersJson(state.players);
        return;
      }
      const preset = await fetch("/players.json").then((r) => (r.ok ? r.json() : [])).catch(() => []);
      C.exportPlayersJson(preset);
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
        renderSettingsPlayers();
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
    state.players.push({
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
    });
    C.savePlayers(state.players);
    els.addPlayerForm.reset();
    els.newPlayerQuality.value = "1080p";
    if (els.newPlayerLangTag) els.newPlayerLangTag.value = "RU";
    renderSettingsPlayers();
  });

  function updateCardListButton(btn, animeId) {
    if (!btn) return;
    const memberLists = C.getAnimeMembership(animeId);
    const inList = memberLists.length > 0;
    btn.classList.toggle("in-list", inList);
    btn.textContent = inList ? `✓ ${t("inListBadge")} (${memberLists.length})` : t("addToListBtn");
  }

  function refreshCatalogListBadges() {
    for (const btn of els.catalogGrid.querySelectorAll(".card-list-btn")) {
      updateCardListButton(btn, btn.dataset.animeId);
    }
  }

  window.addEventListener("sf:lists-updated", refreshCatalogListBadges);

  applyLanguage();
  loadGenres();
  fetchCatalog();
})();
