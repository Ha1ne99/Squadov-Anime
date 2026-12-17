# Squadov-Anime

Локальный веб-каталог и плеер аниме на **ASP.NET Core (.NET 10 Minimal API)** и **Vanilla JS / HTML / CSS** без сторонних NuGet-пакетов.

> **Copyright (C) Ha1ne99sq**  
> Распространяется на условиях лицензии **GNU General Public License v3.0** — подробности в файле [LICENSE](./LICENSE).

## Возможности

- **Каталог и фильтры** (`Shikimori`): поиск по названию, фильтрация по формату (`TV`, `Movie`, `OVA`, `ONA`, `Special`), статусу (`Вышло`, `Онгоинг`, `Анонс`), жанрам, рейтингу, году и сортировке.
- **Быстрые метаданные и связи**: параллельная подгрузка данных из Shikimori, Jikan и AniList GraphQL с кэшированием в `IMemoryCache` и `sessionStorage`, отдельный эндпоинт `/api/relations/{id}` и предзагрузка при наведении на карточку.
- **Плеер**:
  - Два режима для `AniLiberty (RU)`: **оригинальный HTML5-плеер** и **кастомный 4K-плеер** со стеклянным HUD, WebGL-апскейлером (`2K 1440p` / `4K 2160p`), переключением качества, скоростью воспроизведения до `4x` и горячими клавишами (`Space`, `ArrowLeft`/`ArrowRight`, `ArrowUp`/`ArrowDown`, `M`, `F`, `U`).
  - Подключаемые iframe-источники через [wwwroot/players.json](wwwroot/players.json) (`Kodik`, `Alloha`, `Aniboom`, `AnimeVost`, официальный трейлер YouTube) и пользовательские источники в `localStorage` (экспорт/импорт JSON).
  - Точный подбор сезонов и сюжетных арок, автоматическая блокировка озвучек/серий для аниме со статусом «Анонс» (остаётся только трейлер), прокси `/api/hls-proxy` для CDN с ограничениями CORS.
- **Интерфейс**: 3 языка (`uk`, `ru`, `en`), сохранение прогресса просмотра по сериям и времени в `localStorage`.

## Структура проекта

- `Program.cs` — сервер Minimal API (каталог, метаданные, связи, подбор релизов AniLiberty, прокси-резолверы плееров, `/api/hls-proxy`, `/api/probe`)
- `appsettings.json` — конфигурация источников и разрешённых доменов CDN
- `SquadovFilms.csproj` — файл проекта (.NET 10 Web SDK)
- `run.ps1` — скрипт быстрого запуска на `http://localhost:5050`
- `Logo.png` — логотип/иконка сайта (`/site-logo`)
- `wwwroot/` — статический фронтенд (`index.html`, `watch.html`, `app.js`, `watch.js`, `common.js`, `styles.css`, `players.json`)

## Быстрый старт

Требуется [.NET 10 SDK](https://dotnet.microsoft.com/).

```powershell
# Вариант 1: через скрипт запуска
./run.ps1

# Вариант 2: вручную
dotnet run --urls "http://localhost:5050"
```

После запуска откройте в браузере `http://localhost:5050`.

## Настройка токенов (опционально)

Не записывайте личные токены в отслеживаемый `appsettings.json` перед публикацией в Git. Используйте `dotnet user-secrets` или переменные окружения:

```powershell
$env:MediaApi__KodikToken = "ВАШ_ТОКЕН_KODIK"
$env:MediaApi__AllohaToken = "ВАШ_ТОКЕН_ALLOHA"
dotnet run --urls "http://localhost:5050"
```

## Лицензия

Проект распространяется под лицензией **GNU GPLv3** ([LICENSE](./LICENSE)).
