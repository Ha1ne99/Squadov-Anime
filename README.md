<div align="center">
  <img src="./Logo.png" width="84" height="84" alt="Squadov-Anime Logo" />
  <h1>Squadov-Anime</h1>
  <p>Быстрый каталог и веб-плеер аниме на <b>ASP.NET Core (.NET 10 Minimal API)</b> и <b>Vanilla JS</b> без сторонних NuGet-пакетов.</p>

  <p>
    <img src="https://img.shields.io/badge/.NET-10.0-512BD4?logo=dotnet&logoColor=white" alt=".NET 10" />
    <img src="https://img.shields.io/badge/Docker-GHCR-2496ED?logo=docker&logoColor=white" alt="Docker GHCR" />
    <a href="https://github.com/Ha1ne99/Squadov-Anime/actions/workflows/docker.yml"><img src="https://github.com/Ha1ne99/Squadov-Anime/actions/workflows/docker.yml/badge.svg" alt="Docker Build" /></a>
    <a href="./LICENSE"><img src="https://img.shields.io/badge/License-GPLv3-blue.svg" alt="License: GPL v3" /></a>
  </p>
</div>

---

## Возможности

- **Каталог и фильтры (`Shikimori`):** поиск по названию, фильтрация по формату (`TV`, `Movie`, `OVA`, `ONA`, `Special`), статусу (`Вышло`, `Онгоинг`, `Анонс`), жанрам, рейтингу, году и сортировке.
- **Быстрые метаданные и связи:** параллельная подгрузка данных из **Shikimori**, **Jikan** и **AniList GraphQL** с кэшированием в `IMemoryCache` / `sessionStorage`, отдельным эндпоинтом `/api/relations/{id}` и предзагрузкой при наведении на карточку.
- **Плееры и озвучки:**
  - **AniLiberty (RU) в двух вариантах:** оригинальный HTML5-плеер и кастомный 4K-плеер с WebGL-апскейлером (**2K 1440p / 4K 2160p**), выбором качества и скоростью до **4x**.
  - **Внешние балансеры и трейлеры:** `Kodik`, `Alloha`, `Aniboom`, `AnimeVost`, официальный трейлер YouTube (через [wwwroot/players.json](wwwroot/players.json)), плюс пользовательские источники в `localStorage` с экспортом/импортом JSON.
  - **Точный подбор релизов:** корректное различие сезонов и сюжетных арок, автоматическая блокировка озвучек/серий для аниме со статусом **«Анонс»** (остаётся только трейлер), серверный `/api/hls-proxy` для потоков без CORS.
- **Темы и интерфейс:**
  - **4 темы оформления:** `Стандарт`, `❄ Зима` (снег и новогодние шапочки), `🌸 Сакура` (лепестки) и `OLED` (чисто чёрная).
  - **3 языка интерфейса:** `RU`, `UA`, `EN`.
  - Сохранение прогресса просмотра (серия, время, качество, громкость, режим апскейла) в `localStorage`.

---

## Горячие клавиши кастомного плеера

| Клавиша | Действие |
| --- | --- |
| `Space` / `K` | Пауза / Воспроизведение |
| `ArrowLeft` / `J` | Перемотка назад (`-10с`, с `Shift` `-5с`) |
| `ArrowRight` / `L` | Перемотка вперёд (`+10с`, с `Shift` `+5с`) |
| `ArrowUp` / `ArrowDown` | Громкость `+5%` / `-5%` |
| `M` | Включить / выключить звук |
| `F` | Полноэкранный режим |
| `U` | Переключить апскейл (`Оригинал → 2K → 4K`) |

---

## Быстрый старт

### Вариант 1 — Docker (готовый образ с GHCR)

Образ автоматически собирается через GitHub Actions и доступен по адресу `ghcr.io/ha1ne99/squadov-anime:latest`:

```bash
docker run -d \
  --name squadov-anime \
  -p 5050:8080 \
  --restart unless-stopped \
  ghcr.io/ha1ne99/squadov-anime:latest
```

Либо через `docker-compose.yml`:

```yaml
services:
  squadov-anime:
    image: ghcr.io/ha1ne99/squadov-anime:latest
    container_name: squadov-anime
    restart: unless-stopped
    ports:
      - "5050:8080"
    environment:
      - ASPNETCORE_HTTP_PORTS=8080
      - MediaApi__KodikToken=
      - MediaApi__AllohaToken=
```

После запуска откройте `http://localhost:5050` (или IP/домен вашего сервера).

### Вариант 2 — Локально на ПК (.NET 10 SDK)

Требуется [.NET 10 SDK](https://dotnet.microsoft.com/).

```powershell
# Через готовый скрипт
./run.ps1

# Или вручную
dotnet run --urls "http://localhost:5050"
```

---

## Конфигурация (опционально)

Не записывайте личные токены в отслеживаемый `appsettings.json` — передавайте их через переменные окружения или `dotnet user-secrets`:

| Переменная | Назначение |
| --- | --- |
| `MediaApi__KodikToken` | Собственный токен Kodik (если пусто — подбирается автоматически через `KodikTokensRepoUrl`) |
| `MediaApi__AllohaToken` | Токен балансера Alloha (если пусто — вкладка Alloha скрыта) |
| `ASPNETCORE_HTTP_PORTS` | Порт сервера внутри контейнера (по умолчанию `8080` в Docker) |

---

## Структура проекта

```text
├── Program.cs                  # Minimal API (каталог, метаданные, связи, плееры, /api/hls-proxy)
├── appsettings.json            # Конфигурация API и разрешённых доменов CDN
├── SquadovFilms.csproj         # Проект .NET 10 Web SDK
├── Dockerfile                  # Multi-stage сборка образа (.NET 10 Alpine)
├── .github/workflows/docker.yml# Автосборка и публикация в GHCR
├── run.ps1                     # Локальный запуск на http://localhost:5050
├── Logo.png                    # Логотип / фавикон (/site-logo)
└── wwwroot/
    ├── index.html              # Главная страница каталога
    ├── watch.html              # Страница просмотра и плеера
    ├── app.js                  # Логика каталога и фильтров
    ├── watch.js                # Логика плеера, 2K/4K WebGL-апскейла и эпизодов
    ├── common.js               # Локализация (RU/UA/EN), темы, кэш и утилиты
    ├── styles.css              # Стили и темы (Стандарт, Зима, Сакура, OLED)
    └── players.json            # Список встроенных источников плеера
```

---

## Лицензия

**Copyright © Ha1ne99sq**  
Проект распространяется под лицензией **GNU General Public License v3.0 (GPLv3)** — подробнее в [LICENSE](./LICENSE).
