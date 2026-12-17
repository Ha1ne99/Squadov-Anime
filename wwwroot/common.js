(() => {
  const STORAGE_PLAYERS_KEY = "squadov_anime_players_v1";
  const STORAGE_LANG_KEY = "squadov_anime_lang_v1";
  const STORAGE_THEME_KEY = "squadov_anime_theme_v1";
  const VALID_THEMES = ["standard", "winter", "sakura", "oled"];

  const I18N = {
    uk: {
      brandSub: "Каталог аніме із бази Shikimori + фільтри та перегляд",
      searchPlaceholder: "Пошук аніме за назвою...",
      searchBtn: "Знайти",
      resetFilters: "Скинути",
      settingsBtn: "⚙ Плеєри",
      filterKindAll: "Будь-який формат",
      filterKindTv: "TV Серіал",
      filterKindMovie: "Фільм",
      filterKindOva: "OVA",
      filterKindOna: "ONA",
      filterKindSpecial: "Спешл",
      filterStatusAll: "Будь-який статус",
      filterStatusReleased: "Вийшло",
      filterStatusOngoing: "Онгоїнг",
      filterStatusAnons: "Анонс",
      filterGenreAll: "Усі жанри",
      filterScoreAll: "Будь-який рейтинг",
      filterYearPh: "Рік (напр. 2023)",
      orderPopularity: "За популярністю",
      orderRanked: "За рейтингом",
      orderAired: "За датою виходу",
      orderName: "За назвою",
      orderEpisodes: "За кількістю серій",
      prevPage: "← Назад",
      nextPage: "Далі →",
      pageWord: "Сторінка",
      backCatalog: "← До каталогу",
      playerHeading: "Зовнішній плеєр",
      playerSub: "Універсальний шаблон watch.html?id=... — озвучка та затримка",
      recheckPing: "↻ Оновити затримку",
      autoFastest: "⚡ Швидкий плеєр",
      addPlayerInline: "+ Додати плеєр / озвучку",
      allVoices: "Усі озвучки",
      seasonLabel: "Сезон:",
      seasonWord: "Сезон",
      episodeWord: "Серія",
      episodesHeading: "Список серій",
      modalTitle: "Налаштування плеєрів та озвучок",
      configuredPlayersTitle: "Підключені джерела",
      noPlayersConfigured: "Джерела ще не додані. Додайте власний сумісний URL-шаблон нижче.",
      addPlayerTitle: "Додати плеєр / озвучку",
      addPlayerSubmit: "Додати джерело",
      pollingSources: "Завантаження бази Shikimori...",
      loadingCatalog: "Завантаження каталогу аніме...",
      loadingTitle: "Завантаження аніме за ID...",
      titleNotFound: "Аніме з таким ID не знайдено.",
      serverError: "Помилка зв'язку з сервером:",
      loadFailed: "Не вдалося завантажити каталог. Перевірте, що сервер запущено.",
      emptyResults: "За вибраними фільтрами нічого не знайдено.",
      cacheChip: "Кеш 5 хв",
      fallbackChip: "Демо-база Shikimori (API недоступне)",
      countSuffix: "тайтлів",
      errorWord: "помилка",
      noPoster: "Немає постеру",
      epShort: "еп.",
      ratingLabel: "Рейтинг",
      yearLabel: "Рік",
      episodesLabel: "Епізодів",
      statusLabel: "Статус",
      kindLabel: "Формат",
      noDesc: "Опис відсутній на Shikimori.",
      loadingDesc: "Завантаження опису...",
      openSource: "Відкрити на Shikimori ↗",
      noIdForTitle: "Немає ID для цього тайтлу",
      notChecked: "Не перевірено",
      pinging: "Пінг...",
      noId: "Немає ID",
      unavailable: "Недоступний",
      needTitleId: "Потрібен ID тайтлу",
      invalidUrl: "Невірний URL",
      checking: "Перевірка...",
      waiting: "Очікування",
      noActivePlayerTitle: "Плеєр не вибрано або не налаштовано",
      noActivePlayerDesc: "Натисніть «+ Додати плеєр», щоб підключити ваш власний HLS (.m3u8), Iframe або HTML5 Video шаблон.",
      telPlayer: "Активний плеєр",
      telTtfb: "Затримка сервера (TTFB)",
      telLoad: "Завантаження фрейма / відео",
      telStatus: "Статус / Протокол",
      telQuality: "Якість / Озвучка",
      telEpisode: "Вибір епізоду",
      measuring: "Вимірювання...",
      loading: "Завантаження...",
      enabled: "Увімкнено",
      disabled: "Вимкнено",
      deleteBtn: "Видалити",
      namePh: "Назва джерела (напр. Мій плеєр)",
      qualityPh: "Якість (напр. 1080p)",
      audioPh: "Студія / озвучка (напр. Укр. озвучка / AniDub)",
      templatePh: "URL шаблон: https://example.com/embed/{shikiId}?title={title}&e={episode}",
      tabMainHls: "AniLiberty (HLS)",
      tabFallbackIframe: "Резервний плеєр (Iframe)",
      qualityLabel: "Якість:",
      externalUnavailable: "Для цього релізу резервний iframe-плеєр недоступний.",
      hlsUnavailable: "Реліз не знайдено в цьому джерелі. Оберіть інший плеєр або офіційний трейлер.",
      resumedAt: "Продовжено з",
      demoManifestBadge: "Локальний демо-маніфест",
      tabTrailer: "Офіційний трейлер (YouTube)",
      trailerUnavailable: "Для цього релізу офіційний трейлер недоступний.",
      studioLabel: "Студія",
      malScoreLabel: "MAL",
      anilistScoreLabel: "AniList",
      episodesMissingNotice: "Серії недоступні",
      releaseNotFoundInSource: "Реліз не знайдено в цьому джерелі. Оберіть інший плеєр або офіційний трейлер.",
      exportJson: "Експорт JSON",
      importJson: "Імпорт JSON",
      importSuccess: "Плеєри успішно імпортовано",
      importError: "Помилка читання JSON файлу плеєрів",
      loadingEpisodes: "Пошук серій та потоків HLS...",
      loadingMetadata: "Оновлення рейтингу й трейлера...",
      localBlocked: "Локальний/заблокований DNS",
      embedReady: "Embed",
      kodikEpisodeInside: "Вибір серії всередині Kodik",
      internalEpisodeInside: "Вибір серії та озвучки всередині плеєра",
      infiniteTimeoutTitle: "Нескінченний таймаут",
      infiniteTimeoutStatus: "Спроба повторного запуску AniLiberty... (спроба #",
      infiniteTimeoutHint: "Швидше за все плеєр недоступний, спробуйте інший плеєр",
      relationsHeading: "Пов'язані матеріали",
      relSequel: "Продовження",
      relPrequel: "Приквели",
      relSpinoff: "Спін-офи та відгалуження",
      relAlternative: "Альтернативні версії та адаптації",
      relSpecials: "Фільми, OVA та спешли",
      relOther: "Інше",
      skipOp: "+85с Опенінг",
      speedLabel: "Швидкість",
      qualityMenuTitle: "Якість",
      loadingAnimeVost: "Пошук серій на AnimeVost...",
      bufferingStream: "Буферизація потоку",
      upscaleLabel: "Апскейл",
      upscaleOff: "Оригінал",
      upscale2k: "2K (1440p)",
      upscale4k: "4K (2160p)",
      voiceLabel: "Озвучка",
      embeddedTracksLabel: "Доріжки потоку",
      playerProvidersLabel: "Перехоплені джерела / озвучки",
      pipLabel: "Міні-вікно (PiP)",
      fullscreenLabel: "Повний екран (F)",
      kindTv: "ТВ-серіал",
      kindMovie: "Фільм",
      kindOva: "OVA",
      kindOna: "ONA",
      kindSpecial: "Спешл",
      statusReleased: "Вийшло",
      statusOngoing: "Онґоїнг",
      statusAnons: "Анонс",
      announcedTitle: "Аніме у статусі «Анонс»",
      announcedNoTrailerDesc: "Тайтл ще не вийшов — озвучок і серій фізично не може бути. Офіційний трейлер поки не знайдено.",
      loadingTrailer: "Пошук офіційного трейлера...",
      themeStandard: "Стандарт",
      themeWinter: "❄ Зима",
      themeSakura: "🌸 Сакура",
      themeOled: "OLED",
      githubTitle: "Репозиторій на GitHub"
    },
    ru: {
      brandSub: "Каталог аниме из базы Shikimori + фильтры и просмотр",
      searchPlaceholder: "Поиск аниме по названию...",
      searchBtn: "Найти",
      resetFilters: "Сбросить",
      settingsBtn: "⚙ Плееры",
      filterKindAll: "Любой формат",
      filterKindTv: "TV Сериал",
      filterKindMovie: "Фильм",
      filterKindOva: "OVA",
      filterKindOna: "ONA",
      filterKindSpecial: "Спешл",
      filterStatusAll: "Любой статус",
      filterStatusReleased: "Вышло",
      filterStatusOngoing: "Онгоинг",
      filterStatusAnons: "Анонс",
      filterGenreAll: "Все жанры",
      filterScoreAll: "Любой рейтинг",
      filterYearPh: "Год (напр. 2023)",
      orderPopularity: "По популярности",
      orderRanked: "По рейтингу",
      orderAired: "По дате выхода",
      orderName: "По названию",
      orderEpisodes: "По числу серий",
      prevPage: "← Назад",
      nextPage: "Вперёд →",
      pageWord: "Страница",
      backCatalog: "← К каталогу",
      playerHeading: "Внешний плеер",
      playerSub: "Универсальный шаблон watch.html?id=... — озвучка и задержка",
      recheckPing: "↻ Обновить задержку",
      autoFastest: "⚡ Быстрый плеер",
      addPlayerInline: "+ Добавить плеер / озвучку",
      allVoices: "Все озвучки",
      seasonLabel: "Сезон:",
      seasonWord: "Сезон",
      episodeWord: "Серия",
      episodesHeading: "Список серий",
      modalTitle: "Настройки плееров и озвучек",
      configuredPlayersTitle: "Подключённые источники",
      noPlayersConfigured: "Источники пока не добавлены. Добавьте свой совместимый URL-шаблон ниже.",
      addPlayerTitle: "Добавить плеер / озвучку",
      addPlayerSubmit: "Добавить источник",
      pollingSources: "Загрузка базы Shikimori...",
      loadingCatalog: "Загрузка каталога аниме...",
      loadingTitle: "Загрузка аниме по ID...",
      titleNotFound: "Аниме с таким ID не найдено.",
      serverError: "Ошибка связи с сервером:",
      loadFailed: "Не удалось загрузить каталог. Проверьте, что сервер запущен.",
      emptyResults: "По выбранным фильтрам ничего не найдено.",
      cacheChip: "Кэш 5 мин",
      fallbackChip: "Демо-база Shikimori (API недоступно)",
      countSuffix: "тайтлов",
      errorWord: "ошибка",
      noPoster: "Нет постера",
      epShort: "эп.",
      ratingLabel: "Рейтинг",
      yearLabel: "Год",
      episodesLabel: "Эпизодов",
      statusLabel: "Статус",
      kindLabel: "Формат",
      noDesc: "Описание отсутствует на Shikimori.",
      loadingDesc: "Загрузка описания...",
      openSource: "Открыть на Shikimori ↗",
      noIdForTitle: "Нет ID для этого тайтла",
      notChecked: "Не проверен",
      pinging: "Пинг...",
      noId: "Нет ID",
      unavailable: "Недоступен",
      needTitleId: "Требуется ID тайтла",
      invalidUrl: "Неверный URL",
      checking: "Проверка...",
      waiting: "Ожидание",
      noActivePlayerTitle: "Плеер не выбран или не настроен",
      noActivePlayerDesc: "Нажмите «+ Добавить плеер», чтобы подключить свой HLS (.m3u8), Iframe или HTML5 Video шаблон.",
      telPlayer: "Активный плеер",
      telTtfb: "Задержка сервера (TTFB)",
      telLoad: "Загрузка фрейма / видео",
      telStatus: "Статус / Протокол",
      telQuality: "Качество / Озвучка",
      telEpisode: "Выбор эпизода",
      measuring: "Измерение...",
      loading: "Загрузка...",
      enabled: "Включён",
      disabled: "Выключен",
      deleteBtn: "Удалить",
      namePh: "Название источника (напр. Мой плеер)",
      qualityPh: "Качество (напр. 1080p)",
      audioPh: "Студия / озвучка (напр. AniDub / Укр. озвучка)",
      templatePh: "URL шаблон: https://example.com/embed/{shikiId}?title={title}&e={episode}",
      tabMainHls: "AniLiberty (HLS)",
      tabFallbackIframe: "Резервный плеер (Iframe)",
      qualityLabel: "Качество:",
      externalUnavailable: "Для этого релиза резервный iframe-плеєр недоступен.",
      hlsUnavailable: "Релиз не найден в этом источнике. Переключитесь на другой плеер или официальный трейлер.",
      resumedAt: "Продолжено с",
      demoManifestBadge: "Локальный демо-манифест",
      tabTrailer: "Официальный трейлер (YouTube)",
      trailerUnavailable: "Для этого релиза официальный трейлер недоступен.",
      studioLabel: "Студия",
      malScoreLabel: "MAL",
      anilistScoreLabel: "AniList",
      episodesMissingNotice: "Серии недоступны",
      releaseNotFoundInSource: "Релиз не найден в этом источнике. Переключитесь на другой плеер или официальный трейлер.",
      exportJson: "Экспорт JSON",
      importJson: "Импорт JSON",
      importSuccess: "Плееры успешно импортированы",
      importError: "Ошибка чтения JSON файла плееров",
      loadingEpisodes: "Поиск серий и потоков HLS...",
      loadingMetadata: "Обновление рейтинга и трейлера...",
      localBlocked: "Локальный/заблокированный DNS",
      embedReady: "Embed",
      kodikEpisodeInside: "Выбор серии внутри Kodik",
      internalEpisodeInside: "Выбор серии и озвучки внутри плеера",
      infiniteTimeoutTitle: "Бесконечный таймаут",
      infiniteTimeoutStatus: "Повторная попытка запуска AniLiberty... (попытка #",
      infiniteTimeoutHint: "Скорее всего плеер недоступен, попробуйте другой плеер",
      relationsHeading: "Связанные материалы",
      relSequel: "Продолжения",
      relPrequel: "Приквелы",
      relSpinoff: "Спин-оффы и ответвления",
      relAlternative: "Альтернативные вселенные / Адаптации",
      relSpecials: "Фильмы, OVA и спешлы",
      relOther: "Прочее",
      skipOp: "+85с Опенинг",
      speedLabel: "Скорость",
      qualityMenuTitle: "Качество",
      loadingAnimeVost: "Поиск серий на AnimeVost...",
      bufferingStream: "Буферизация потока",
      upscaleLabel: "Апскейл",
      upscaleOff: "Оригинал",
      upscale2k: "2K (1440p)",
      upscale4k: "4K (2160p)",
      voiceLabel: "Озвучка",
      embeddedTracksLabel: "Дорожки потока",
      playerProvidersLabel: "Перехваченные источники / озвучки",
      pipLabel: "Картинка в картинке (PiP)",
      fullscreenLabel: "Полный экран (F)",
      kindTv: "ТВ-сериал",
      kindMovie: "Фильм",
      kindOva: "OVA",
      kindOna: "ONA",
      kindSpecial: "Спешл",
      statusReleased: "Вышло",
      statusOngoing: "Онгоинг",
      statusAnons: "Анонс",
      announcedTitle: "Аниме в статусе «Анонс»",
      announcedNoTrailerDesc: "Тайтл ещё не вышел — озвучек и серий физически не может быть. Официальный трейлер пока не найден.",
      loadingTrailer: "Поиск официального трейлера...",
      themeStandard: "Стандарт",
      themeWinter: "❄ Зима",
      themeSakura: "🌸 Сакура",
      themeOled: "OLED",
      githubTitle: "Репозиторий на GitHub"
    },
    en: {
      brandSub: "Shikimori anime catalog + filters & watch template",
      searchPlaceholder: "Search anime by title...",
      searchBtn: "Search",
      resetFilters: "Reset",
      settingsBtn: "⚙ Players",
      filterKindAll: "Any format",
      filterKindTv: "TV Series",
      filterKindMovie: "Movie",
      filterKindOva: "OVA",
      filterKindOna: "ONA",
      filterKindSpecial: "Special",
      filterStatusAll: "Any status",
      filterStatusReleased: "Released",
      filterStatusOngoing: "Ongoing",
      filterStatusAnons: "Announced",
      filterGenreAll: "All genres",
      filterScoreAll: "Any score",
      filterYearPh: "Year (e.g. 2023)",
      orderPopularity: "By popularity",
      orderRanked: "By score",
      orderAired: "By release date",
      orderName: "By title",
      orderEpisodes: "By episodes",
      prevPage: "← Prev",
      nextPage: "Next →",
      pageWord: "Page",
      backCatalog: "← Back to catalog",
      playerHeading: "External Player",
      playerSub: "Universal watch.html?id=... template — audio track & latency",
      recheckPing: "↻ Recheck Latency",
      autoFastest: "⚡ Fastest Player",
      addPlayerInline: "+ Add Player / Dub",
      allVoices: "All audio tracks",
      seasonLabel: "Season:",
      seasonWord: "Season",
      episodeWord: "Episode",
      episodesHeading: "Episodes",
      modalTitle: "Player & Dubbing Sources",
      configuredPlayersTitle: "Configured Sources",
      noPlayersConfigured: "No sources configured yet. Add your own compliant URL template below.",
      addPlayerTitle: "Add Player / Dub",
      addPlayerSubmit: "Add Source",
      pollingSources: "Querying Shikimori...",
      loadingCatalog: "Loading anime catalog...",
      loadingTitle: "Loading anime by ID...",
      titleNotFound: "Anime with this ID was not found.",
      serverError: "Server connection error:",
      loadFailed: "Failed to load catalog. Check that the server is running.",
      emptyResults: "No anime matched the selected filters.",
      cacheChip: "5m cache",
      fallbackChip: "Shikimori demo data (API unreachable)",
      countSuffix: "titles",
      errorWord: "error",
      noPoster: "No poster",
      epShort: "ep.",
      ratingLabel: "Score",
      yearLabel: "Year",
      episodesLabel: "Episodes",
      statusLabel: "Status",
      kindLabel: "Format",
      noDesc: "No description provided on Shikimori.",
      loadingDesc: "Loading description...",
      openSource: "Open on Shikimori ↗",
      noIdForTitle: "Missing ID for this title",
      notChecked: "Unchecked",
      pinging: "Ping...",
      noId: "No ID",
      unavailable: "Offline",
      needTitleId: "Title ID required",
      invalidUrl: "Invalid URL",
      checking: "Checking...",
      waiting: "Waiting",
      noActivePlayerTitle: "No player selected or configured",
      noActivePlayerDesc: "Click \"+ Add Player\" to connect your own HLS (.m3u8), Iframe, or HTML5 Video template.",
      telPlayer: "Active Player",
      telTtfb: "Server Latency (TTFB)",
      telLoad: "Frame / Video Load",
      telStatus: "Status / Protocol",
      telQuality: "Quality / Audio",
      telEpisode: "Selected Episode",
      measuring: "Measuring...",
      loading: "Loading...",
      enabled: "Enabled",
      disabled: "Disabled",
      deleteBtn: "Delete",
      namePh: "Source name",
      qualityPh: "Quality (e.g. 1080p)",
      audioPh: "Studio / Dub (e.g. AniDub / Sub)",
      templatePh: "URL template: https://example.com/embed/{shikiId}?title={title}&e={episode}",
      tabMainHls: "AniLiberty (HLS)",
      tabFallbackIframe: "Fallback Player (Iframe)",
      qualityLabel: "Quality:",
      externalUnavailable: "Fallback iframe player is unavailable for this release.",
      hlsUnavailable: "Release not found in this source. Switch to another player or official trailer.",
      resumedAt: "Resumed at",
      demoManifestBadge: "Local demo manifest",
      tabTrailer: "Official Trailer (YouTube)",
      trailerUnavailable: "Official trailer is unavailable for this release.",
      studioLabel: "Studio",
      malScoreLabel: "MAL",
      anilistScoreLabel: "AniList",
      episodesMissingNotice: "Episodes unavailable",
      releaseNotFoundInSource: "Release not found in this source. Switch to another player or official trailer.",
      exportJson: "Export JSON",
      importJson: "Import JSON",
      importSuccess: "Players imported successfully",
      importError: "Failed to parse players JSON",
      loadingEpisodes: "Fetching episodes and HLS streams...",
      loadingMetadata: "Loading ratings and trailer...",
      localBlocked: "Local/blocked DNS",
      embedReady: "Embed",
      kodikEpisodeInside: "Episode selector inside Kodik",
      internalEpisodeInside: "Episodes & dubs inside player",
      infiniteTimeoutTitle: "Infinite timeout",
      infiniteTimeoutStatus: "Retrying AniLiberty playback... (attempt #",
      infiniteTimeoutHint: "This player is likely unavailable, try another player",
      relationsHeading: "Related Titles",
      relSequel: "Sequels",
      relPrequel: "Prequels",
      relSpinoff: "Spin-offs & Side Stories",
      relAlternative: "Alternative Worlds & Adaptations",
      relSpecials: "Movies, OVA & Specials",
      relOther: "Other",
      skipOp: "+85s Skip OP",
      speedLabel: "Speed",
      qualityMenuTitle: "Quality",
      loadingAnimeVost: "Fetching AnimeVost streams...",
      bufferingStream: "Buffering stream",
      upscaleLabel: "Upscale",
      upscaleOff: "Original",
      upscale2k: "2K (1440p)",
      upscale4k: "4K (2160p)",
      voiceLabel: "Audio / Dub",
      embeddedTracksLabel: "Stream audio tracks",
      playerProvidersLabel: "Intercepted sources / dubs",
      pipLabel: "Picture-in-Picture",
      fullscreenLabel: "Fullscreen (F)",
      kindTv: "TV Series",
      kindMovie: "Movie",
      kindOva: "OVA",
      kindOna: "ONA",
      kindSpecial: "Special",
      statusReleased: "Released",
      statusOngoing: "Ongoing",
      statusAnons: "Announced",
      announcedTitle: "Title Status: Announced",
      announcedNoTrailerDesc: "This anime has not aired yet — dubbed episodes cannot physically exist. No official trailer was found yet.",
      loadingTrailer: "Checking for official trailer...",
      themeStandard: "Default",
      themeWinter: "❄ Winter",
      themeSakura: "🌸 Sakura",
      themeOled: "OLED",
      githubTitle: "GitHub Repository"
    }
  };

  // All built-in demo players removed as requested; users add their own compliant URL templates.
  const DEFAULT_PLAYERS = [];

  function loadLang() {
    const saved = localStorage.getItem(STORAGE_LANG_KEY);
    return saved && I18N[saved] ? saved : "ru";
  }

  function saveLang(lang) {
    localStorage.setItem(STORAGE_LANG_KEY, lang);
  }

  function t(lang, key) {
    return I18N[lang]?.[key] || I18N.ru[key] || key;
  }

  function applyI18nToDom(lang) {
    document.documentElement.lang = lang;
    for (const node of document.querySelectorAll("[data-i18n]")) {
      const key = node.getAttribute("data-i18n");
      if (key) node.textContent = t(lang, key);
    }
    for (const node of document.querySelectorAll("[data-i18n-placeholder]")) {
      const key = node.getAttribute("data-i18n-placeholder");
      if (key) node.placeholder = t(lang, key);
    }
    for (const node of document.querySelectorAll("[data-i18n-title]")) {
      const key = node.getAttribute("data-i18n-title");
      if (key) node.title = t(lang, key);
    }
  }

  function normalizePlayerEntry(p, fallbackIndex = 0) {
    if (!p || typeof p !== "object") return null;
    const name = typeof p.name === "string" ? p.name.trim() : "";
    if (!name) return null;
    const tpl = typeof p.urlTemplate === "string"
      ? p.urlTemplate.trim()
      : (typeof p.template === "string" ? p.template.trim() : "");
    const lang = typeof p.lang === "string" && p.lang.trim()
      ? p.lang.trim().toUpperCase()
      : (typeof p.langTag === "string" && p.langTag.trim() ? p.langTag.trim().toUpperCase() : "RU");
    return {
      id: typeof p.id === "string" && p.id.trim() ? p.id.trim() : `custom-${Date.now()}-${fallbackIndex}`,
      name,
      lang,
      langTag: lang,
      type: typeof p.type === "string" && p.type.trim() ? p.type.trim().toLowerCase() : "iframe",
      playerMode: typeof p.playerMode === "string" && p.playerMode.trim() ? p.playerMode.trim().toLowerCase() : "",
      quality: typeof p.quality === "string" && p.quality.trim() ? p.quality.trim() : "1080p",
      audio: typeof p.audio === "string" && p.audio.trim() ? p.audio.trim() : "",
      urlTemplate: tpl,
      template: tpl,
      enabled: p.enabled !== false
    };
  }

  function loadPlayers() {
    try {
      const raw = localStorage.getItem(STORAGE_PLAYERS_KEY);
      if (raw) {
        const parsed = JSON.parse(raw);
        if (Array.isArray(parsed)) {
          return parsed.map((p, idx) => normalizePlayerEntry(p, idx)).filter(Boolean);
        }
      }
    } catch {
      // ignore corrupted storage
    }
    return structuredClone(DEFAULT_PLAYERS);
  }

  function savePlayers(players) {
    const normalized = (Array.isArray(players) ? players : [])
      .map((p, idx) => normalizePlayerEntry(p, idx))
      .filter(Boolean);
    localStorage.setItem(STORAGE_PLAYERS_KEY, JSON.stringify(normalized));
  }

  function exportPlayersJson(players) {
    const clean = (Array.isArray(players) ? players : [])
      .map((p, idx) => normalizePlayerEntry(p, idx))
      .filter(Boolean)
      .map((p) => ({
        id: p.id,
        name: p.name,
        lang: p.lang,
        type: p.type,
        ...(p.playerMode ? { playerMode: p.playerMode } : {}),
        quality: p.quality,
        audio: p.audio,
        urlTemplate: p.urlTemplate || p.template || "",
        enabled: p.enabled
      }));
    const blob = new Blob([JSON.stringify(clean, null, 2)], { type: "application/json;charset=utf-8" });
    const url = URL.createObjectURL(blob);
    const a = document.createElement("a");
    a.href = url;
    a.download = "squadov-players.json";
    document.body.appendChild(a);
    a.click();
    a.remove();
    URL.revokeObjectURL(url);
  }

  function parseImportedPlayersJson(text) {
    const parsed = JSON.parse(text);
    if (!Array.isArray(parsed)) {
      throw new Error("Expected JSON array");
    }
    return parsed.map((p, idx) => normalizePlayerEntry(p, idx)).filter(Boolean);
  }

  function normalizePosterUrl(url) {
    if (typeof url !== "string") return "";
    const trimmed = url.trim();
    if (!trimmed || trimmed.toLowerCase().includes("missing_")) return "";
    let resolved;
    if (trimmed.startsWith("//")) resolved = `https:${trimmed}`;
    else if (trimmed.startsWith("http://") || trimmed.startsWith("https://")) resolved = trimmed;
    else if (trimmed.startsWith("/")) resolved = `https://shikimori.io${trimmed}`;
    else resolved = `https://shikimori.io/${trimmed}`;

    try {
      const parsed = new URL(resolved);
      if (parsed.hostname === "shikimori.one" || parsed.hostname === "www.shikimori.one") {
        parsed.protocol = "https:";
        parsed.hostname = "shikimori.io";
        return parsed.toString();
      }
      return parsed.toString();
    } catch {
      return resolved;
    }
  }

  function resolvePlayerUrl(player, item, season = 1, episode = 1, meta = null) {
    if (!item || !player) return null;
    const rawTemplate = player.urlTemplate || player.template || "";
    if (!rawTemplate) return null;

    const shikiVal = encodeURIComponent(item.shikimoriId || item.id || "");
    const malVal = encodeURIComponent(meta?.malId || item.malId || item.id || "");
    const kpVal = encodeURIComponent(item.kpId || meta?.kpId || "");
    const imdbVal = encodeURIComponent(item.imdbId || meta?.imdbId || "");
    const titleVal = encodeURIComponent(item.title || item.originalTitle || "");
    const enTitleVal = encodeURIComponent(meta?.titleEnglish || item.originalTitle || item.title || "");

    const replacements = {
      "{id}": encodeURIComponent(item.id || ""),
      "{shikiId}": shikiVal,
      "{shikimori_id}": shikiVal,
      "{malId}": malVal,
      "{mal_id}": malVal,
      "{kpId}": kpVal,
      "{kp_id}": kpVal,
      "{imdbId}": imdbVal,
      "{imdb_id}": imdbVal,
      "{title}": titleVal,
      "{enTitle}": enTitleVal,
      "{season}": String(season),
      "{episode}": String(episode)
    };

    let url = rawTemplate;
    for (const [token, val] of Object.entries(replacements)) {
      url = url.split(token).join(val);
    }
    return url;
  }

  function formatPingBadge(lang, probe) {
    if (!probe) return { cls: "ping-idle", text: t(lang, "notChecked") };
    if (probe.checking) return { cls: "ping-idle", text: t(lang, "pinging") };
    if (probe.noUrl) return { cls: "ping-idle", text: t(lang, "noId") };
    if (!probe.ok) {
      if (probe.blockedPrivate || (probe.error && probe.error.includes("Private or local"))) {
        return { cls: "ping-slow", text: t(lang, "localBlocked") };
      }
      return { cls: "ping-slow", text: probe.error || t(lang, "unavailable") };
    }

    if (probe.latencyMs == null) {
      return { cls: "ping-fast", text: probe.badgeText || t(lang, "embedReady") };
    }

    const ms = probe.latencyMs;
    if (ms < 150) return { cls: "ping-fast", text: `${ms} ms` };
    if (ms < 400) return { cls: "ping-medium", text: `${ms} ms` };
    return { cls: "ping-slow", text: `${ms} ms` };
  }

  async function probeUrl(url, timeoutMs = 4000) {
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    try {
      const resp = await fetch(`/api/probe?url=${encodeURIComponent(url)}`, {
        signal: controller.signal
      });
      return await resp.json();
    } catch (err) {
      if (err?.name === "AbortError") {
        return { ok: false, error: `Timeout (${Math.round(timeoutMs / 1000)}s)`, latencyMs: null };
      }
      throw err;
    } finally {
      clearTimeout(timer);
    }
  }

  async function probeBrowserUrl(url, timeoutMs = 5500) {
    const trimmed = typeof url === "string" ? url.trim() : "";
    const isAllowedTarget = /^https?:\/\//i.test(trimmed) || trimmed.startsWith("/api/");
    if (!isAllowedTarget) {
      return { ok: false, error: "Invalid URL", latencyMs: null };
    }
    const controller = new AbortController();
    const timer = setTimeout(() => controller.abort(), timeoutMs);
    const start = performance.now();
    try {
      await fetch(url, {
        method: "GET",
        mode: "no-cors",
        redirect: "follow",
        cache: "no-store",
        referrerPolicy: "no-referrer",
        signal: controller.signal
      });
      const latencyMs = Math.max(1, Math.round(performance.now() - start));
      const parsed = new URL(url, window.location.origin);
      return {
        ok: true,
        statusCode: 200,
        protocol: parsed.protocol.replace(":", "").toUpperCase(),
        latencyMs,
        browserProbed: true
      };
    } catch (err) {
      if (err?.name === "AbortError") {
        return { ok: false, error: `Timeout (${Math.round(timeoutMs / 1000)}s)`, latencyMs: null };
      }
      return { ok: false, error: "Unreachable", latencyMs: null };
    } finally {
      clearTimeout(timer);
    }
  }

  function saveTitlePreview(item) {
    if (!item || !item.id) return;
    try {
      sessionStorage.setItem(`squadov_anime_preview_v1:${item.id}`, JSON.stringify(item));
    } catch {
      // ignore sessionStorage errors
    }
  }

  function loadTitlePreview(id) {
    if (!id) return null;
    try {
      const raw = sessionStorage.getItem(`squadov_anime_preview_v1:${id}`);
      return raw ? JSON.parse(raw) : null;
    } catch {
      return null;
    }
  }

  function loadWatchDetailsCache(id, lang) {
    if (!id) return null;
    try {
      const raw = sessionStorage.getItem(`squadov_anime_details_v1:${id}:${lang || "ru"}`);
      if (!raw) return null;
      const parsed = JSON.parse(raw);
      if (!parsed || typeof parsed !== "object") return null;
      if (parsed.updatedAt && Date.now() - parsed.updatedAt > 30 * 60 * 1000) return null;
      return parsed;
    } catch {
      return null;
    }
  }

  function saveWatchDetailsCache(id, lang, patch) {
    if (!id || !patch || typeof patch !== "object") return;
    try {
      const key = `squadov_anime_details_v1:${id}:${lang || "ru"}`;
      const prev = loadWatchDetailsCache(id, lang) || {};
      const next = {
        ...prev,
        ...patch,
        item: patch.item ? { ...(prev.item || {}), ...patch.item } : prev.item,
        metadata: patch.metadata ? { ...(prev.metadata || {}), ...patch.metadata } : prev.metadata,
        relations: Array.isArray(patch.relations) && patch.relations.length > 0 ? patch.relations : (prev.relations || []),
        updatedAt: Date.now()
      };
      sessionStorage.setItem(key, JSON.stringify(next));
    } catch {
      // ignore storage errors
    }
  }

  const prefetchedKeys = new Set();
  function prefetchTitleDetails(id, lang = "ru", titleHint = "") {
    if (!id) return;
    const key = `${id}:${lang}`;
    if (prefetchedKeys.has(key)) return;
    prefetchedKeys.add(key);

    fetch(`/api/title?id=${encodeURIComponent(id)}&lang=${encodeURIComponent(lang)}`)
      .then((r) => (r.ok ? r.json().catch(() => null) : null))
      .then((d) => {
        if (d?.item) saveWatchDetailsCache(id, lang, { item: d.item });
      })
      .catch(() => {});

    const relUrl = titleHint
      ? `/api/relations/${encodeURIComponent(id)}?title=${encodeURIComponent(titleHint)}`
      : `/api/relations/${encodeURIComponent(id)}`;
    fetch(relUrl)
      .then((r) => (r.ok ? r.json().catch(() => null) : null))
      .then((d) => {
        if (Array.isArray(d?.relations) && d.relations.length > 0) {
          saveWatchDetailsCache(id, lang, { relations: d.relations });
        }
      })
      .catch(() => {});
  }

  function loadWatchProgress(id) {
    try {
      const raw = localStorage.getItem(`squadov_anime_progress_v1:${id}`);
      if (!raw) return null;
      return JSON.parse(raw);
    } catch {
      return null;
    }
  }

  function saveWatchProgress(id, progress) {
    try {
      localStorage.setItem(`squadov_anime_progress_v1:${id}`, JSON.stringify(progress));
    } catch {
      // ignore storage quota errors
    }
  }

  function loadPlayerPrefs() {
    try {
      const raw = localStorage.getItem("squadov_anime_player_prefs_v1");
      if (raw) {
        const parsed = JSON.parse(raw);
        if (parsed && typeof parsed === "object") {
          return {
            volume: Number.isFinite(parsed.volume) ? Math.min(1, Math.max(0, parsed.volume)) : 1,
            muted: Boolean(parsed.muted),
            playbackRate: Number.isFinite(parsed.playbackRate) ? Math.min(4, Math.max(0.25, parsed.playbackRate)) : 1,
            upscaleMode: ["off", "2k", "4k"].includes(parsed.upscaleMode) ? parsed.upscaleMode : "4k"
          };
        }
      }
    } catch {
      // ignore storage errors
    }
    return { volume: 1, muted: false, playbackRate: 1, upscaleMode: "4k" };
  }

  function savePlayerPrefs(prefs) {
    try {
      localStorage.setItem("squadov_anime_player_prefs_v1", JSON.stringify(prefs));
    } catch {
      // ignore storage errors
    }
  }

  function loadTheme() {
    try {
      const saved = localStorage.getItem(STORAGE_THEME_KEY);
      if (saved && VALID_THEMES.includes(saved)) return saved;
    } catch {
      // ignore
    }
    return "standard";
  }

  function saveTheme(theme) {
    const clean = VALID_THEMES.includes(theme) ? theme : "standard";
    try {
      localStorage.setItem(STORAGE_THEME_KEY, clean);
    } catch {
      // ignore
    }
  }

  function renderThemeParticles(theme) {
    if (!document.body) return;
    let fx = document.getElementById("sfThemeFx");
    if (theme !== "winter" && theme !== "sakura") {
      if (fx) fx.remove();
      return;
    }

    if (!fx) {
      fx = document.createElement("div");
      fx.id = "sfThemeFx";
      fx.className = "sf-theme-fx";
      fx.setAttribute("aria-hidden", "true");
      document.body.appendChild(fx);
    }

    if (fx.dataset.fxTheme === theme) return;
    fx.dataset.fxTheme = theme;
    fx.innerHTML = "";

    const count = theme === "winter" ? 24 : 18;
    const cls = theme === "winter" ? "sf-flake" : "sf-petal";
    for (let i = 0; i < count; i++) {
      const p = document.createElement("span");
      p.className = cls;
      const left = ((i * 37 + 11) % 98) + 1;
      const size = theme === "winter" ? 4 + (i % 5) * 1.6 : 9 + (i % 5) * 2.2;
      const dur = theme === "winter" ? 8 + (i % 6) * 1.8 : 9 + (i % 6) * 2.0;
      const delay = -((i * 1.37) % dur);
      const drift = ((i % 2 === 0 ? 1 : -1) * (18 + (i % 4) * 12));
      p.style.left = `${left}%`;
      p.style.setProperty("--sf-size", `${size}px`);
      p.style.setProperty("--sf-dur", `${dur}s`);
      p.style.setProperty("--sf-delay", `${delay.toFixed(2)}s`);
      p.style.setProperty("--sf-drift", `${drift}px`);
      fx.appendChild(p);
    }
  }

  function applyTheme(theme) {
    const clean = VALID_THEMES.includes(theme) ? theme : "standard";
    document.documentElement.dataset.theme = clean;
    for (const btn of document.querySelectorAll("#themeSwitcher .theme-btn")) {
      btn.classList.toggle("active", btn.dataset.theme === clean);
    }
    renderThemeParticles(clean);
    return clean;
  }

  function initThemeSwitcher() {
    const current = applyTheme(loadTheme());
    const switcher = document.getElementById("themeSwitcher");
    if (switcher && !switcher.dataset.bound) {
      switcher.dataset.bound = "1";
      switcher.addEventListener("click", (e) => {
        const btn = e.target.closest(".theme-btn");
        if (!btn) return;
        const next = btn.dataset.theme;
        if (!VALID_THEMES.includes(next)) return;
        saveTheme(next);
        applyTheme(next);
      });
    }
    return current;
  }

  // Apply saved theme immediately to avoid flash on paint
  applyTheme(loadTheme());
  if (document.readyState === "loading") {
    document.addEventListener("DOMContentLoaded", initThemeSwitcher, { once: true });
  } else {
    initThemeSwitcher();
  }

  window.SFCommon = {
    I18N,
    loadLang,
    saveLang,
    loadTheme,
    saveTheme,
    applyTheme,
    initThemeSwitcher,
    t,
    applyI18nToDom,
    loadPlayers,
    savePlayers,
    normalizePlayerEntry,
    exportPlayersJson,
    parseImportedPlayersJson,
    normalizePosterUrl,
    resolvePlayerUrl,
    formatPingBadge,
    probeUrl,
    probeBrowserUrl,
    saveTitlePreview,
    loadTitlePreview,
    loadWatchProgress,
    saveWatchProgress,
    loadPlayerPrefs,
    savePlayerPrefs,
    loadWatchDetailsCache,
    saveWatchDetailsCache,
    prefetchTitleDetails
  };
})();
