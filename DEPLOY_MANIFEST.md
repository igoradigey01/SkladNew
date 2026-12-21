# DEPLOY_MANIFEST — x01-platform, контур `03_APP_STACK`

**Канонический файл:** `/mnt/developer/_hubx01/DEPLOY_MANIFEST.md`
**Дубликат:** `/mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/DEPLOY_MANIFEST.md`
**Проверка синхронности:** `diff -q <канон> <дубликат>` — файлы должны совпадать байт-в-байт.

| Параметр | Значение |
|---|---|
| Версия манифеста | **v1.0 (целевая)** |
| Дата | 2026-12-15 |
| Статус | На `10.42.0.100` работает **v0.9 (MS SQL)**; переход на v1.0 **не выполнен** |
| Хост | `10.42.0.100` (`ks34`), Ubuntu 26.04.1 LTS |
| Контур | `03_APP_STACK` |
| Ответственные | Ops-агент — эксплуатация; разработчик — разделы 3–8 при изменении кода |
| Секреты | В манифесте только **имена** переменных. Значения — в `/mnt/data/x01-platform/.env` (chmod 600), в git не попадают |

> **Правило актуализации.** После каждой доработки обновить раздел 18 «Журнал изменений», целевую версию и затронутые таблицы (состав, порты, переменные, образы). Копию в `SkladNew` обновлять тем же изменением; расхождение копий — дефект.

---

## 0. Как читать и обновлять

- **v0.9** — фактическое состояние сервера на 2026-12-15: общий слой на MS SQL, голос выключен.
- **v1.0** — целевое состояние: PostgreSQL 17 + pgvector, X-01 Whisper, Caddy, `SkladApi`/`ShopApi`, витрина SSR.
- **v1.1 / v1.2** — зарезервированные этапы Identity и Mail; пока только рамки, без выдуманных эндпоинтов.
- Если факт на сервере расходится с разделом 3 — **сначала обновить манифест**, затем сервер (или наоборот, одним изменением).
- Никакие пароли, ключи и токены в манифест не записывать. Только `${ИМЯ_ПЕРЕМЕННОЙ}`.

---

## 1. Реестр этапов

| Версия | Этап | Статус | База | Состав |
|---|---|---|---|---|
| **v0.9** | Первичный стенд «Склад + витрина» | архив / откат | `x01-mssql` | Caddy, MS SQL 2022, `client1-sklad-api`, `client1-shop-api`, `client1-shop-ssr` |
| **v1.0** | Склад + витрина на PostgreSQL + X-01 Whisper | **целевая, переход не выполнен** | `x01-postgres` | Caddy, PostgreSQL 17 + pgvector, Whisper, `SkladApi`, `ShopApi`, SSR, Ollama-хост |
| **v1.1** | `[PLANNED]` Identity | план | `db_clientX_hr` | Выделение аутентификации/SSO, маршруты Caddy, работа с кадровой БД |
| **v1.2** | `[PLANNED]` Mail | план | — | Почтовый сервис/воркер, SMTP-настройки и секреты |

### 1.1 Принятые решения по v1.0 (2026-12-15)

| Вопрос | Решение | Где детали |
|---|---|---|
| TLS для голоса | Два сценария: **A** — IP-тест через SSH-туннель на `localhost` (secure context); **B** — публичный домен + авто-SSL Let's Encrypt в Caddy | § 13 |
| `WHISPER__TTL` | **`600`** (10 минут) — компромисс между откликом и VRAM | § 3.1 |
| MS SQL после cutover | Не удалять: `docker stop x01-mssql`, резерв **7 дней** с `.bak` и `mssql-data` для отката | § 9, § 12 |
| Объём текущей правки | Только `DEPLOY_MANIFEST.md` (+ копия); эксплуатационные файлы — в Known drift | § 15 |

---

## 2. Фактическое состояние v0.9 на `10.42.0.100` (2026-12-15)

### 2.1 Контейнеры

| Контейнер | Образ | Порты | Статус |
|---|---|---|---|
| `x01-caddy` | `caddy:2.8-alpine` | `80`, `443`, `443/udp`, `8081` | up |
| `x01-mssql` | `mcr.microsoft.com/mssql/server:2022-latest` | `127.0.0.1:1433` | up, healthy |
| `client1-sklad-api` | `x01-sklad-api:2026-12-13` | `8080` внутри сети | up, healthy |
| `client1-shop-api` | `x01-shop-api:2026-12-13` | `8080` внутри сети | up, healthy |
| `client1-shop-ssr` | `x01-shop-ssr:2026-12-13` | `4000` внутри сети | up, healthy |

Сеть `x01-net` — **external**, создана вручную; в ней 5 контейнеров.

### 2.2 Базы MS SQL

| База | Размер | Назначение |
|---|---|---|
| `Db_Client1` | 144 МБ | склад + витрина |
| `Db_Client1_HR` | 16 МБ | кадры + ASP.NET Identity |
| `master` / `model` / `msdb` / `tempdb` | 6 / 16 / 16 / 72 МБ | системные |

- Каталог данных: `/mnt/data/x01-platform/mssql-data` — **308 МБ**.
- Бэкапы: `/mnt/data/x01-platform/backups/db/2026-12-13/` — `Db_Client1.bak` 3,1 МБ, `Db_Client1_HR.bak` 0,7 МБ.
- Логин `sa` **отключён**. Работают `srv_admin` (sysadmin) и `app_client1` (`db_owner` в обеих базах).

### 2.3 Клиентский слой

- `client1.yml` — строки `Server=x01-mssql,1433;Database=Db_Client1;...`; пароль через `${APP_CLIENT1_PASSWORD}`.
- Из голосовых настроек только `Whisper__Required=false`; **`Whisper__Endpoint` не задан** → эндпоинт распознавания отвечает 503.
- `Ollama__BaseUrl=http://host.docker.internal:11434`, `Embedding__BaseUrl` — тот же, модели `gemma4:e4b` и `bge-m3`.
- `DeepSeek__Enabled=false`, `DEEPSEEK_API_KEY` пуст.
- `Media__StoragePath=/app/storage`, каталог `/mnt/data/x01-platform/storage/client1` (uid 1654, файлов пока нет).
- `llm/llm-settings.json` = `{}`; каталог `0700`, uid 1654 — читается только контейнером. Файл имеет наивысший приоритет и перекрывает env.

### 2.4 Caddy

| Адрес | Маршрут |
|---|---|
| `http://10.42.0.100/` | витрина: `/assets/*` → `dist/shop`, `/media/*` → `storage/client1`, `/api/shop/*` → `client1-shop-api:8080`, остальное → `client1-shop-ssr:4000` |
| `http://10.42.0.100:8081/` | склад/админка: `/media/*`, `/api/*`, `/hubs/*` → `client1-sklad-api:8080`, SPA `dist/admin` с `base href="/"` |

- `dist/admin` 900 КБ, `dist/shop` 760 КБ, `dist/sklad` 4 КБ — **пустой leftover**.
- TLS нет: для IP-адреса Let's Encrypt сертификат не выдаёт.
- `caddy_data` (`x01-platform_caddy_data`) хранит сертификаты; при пересоздании контейнера не удалять.

### 2.5 Артефакты и образы

| Артефакт | Размер | Что внутри (важное) |
|---|---|---|
| `build/apps/sklad-api` | 67 МБ | `Microsoft.Data.SqlClient.dll`, `Microsoft.EntityFrameworkCore.SqlServer.dll`, `Whisper.net.dll`, `ggml-metal.metal` |
| `build/apps/shop-api` | 54 МБ | `Microsoft.Data.SqlClient.dll`, `Microsoft.EntityFrameworkCore.SqlServer.dll` |
| `build/apps/shop-ssr` | 1,6 МБ | Angular SSR, Node 22 |
| `dist/admin` | 900 КБ | SPA склада, `base href="/"` |
| `dist/shop` | 760 КБ | статика витрины |

Образы `x01-sklad-api:2026-12-13`, `x01-shop-api:2026-12-13`, `x01-shop-ssr:2026-12-13` собраны из этих артефактов.

### 2.6 Хост и ресурсы

| Параметр | Значение |
|---|---|
| ОС / ядро | Ubuntu 26.04.1 LTS, `7.0.0-48-generic` |
| Docker / Compose | 29.10.2 / v5.8.1 |
| GPU | NVIDIA GeForce GTX 1080 Ti, 11 264 МиБ, драйвер 580.178.04, runtime `nvidia` доступен |
| RAM / swap | 61 ГиБ / 8 ГиБ |
| Диски | `/` — 31 ГБ свободно; `/mnt/data` — 377 ГБ; `/mnt/ollama-disk` — 66 ГБ |
| Docker Root | `/var/lib/docker` (на `/`), образы ~4 ГБ, build cache ~1,4 ГБ |
| Ollama | 0.40.22, `OLLAMA_MODELS=/mnt/ollama-disk/models`, `OLLAMA_HOST=0.0.0.0:11434`, 157 ГБ моделей; есть `gemma4:e4b`, `bge-m3`, `gemma4:26b` |
| `psql` / `pg_dump` на хосте | отсутствуют — работать через `docker exec` |
| Часовой пояс | хост UTC, контейнеры `TZ=Europe/Moscow` |

### 2.7 Текущий health

`GET http://10.42.0.100:8081/api/health` отдаёт `Microsoft SQL Server 2022` и ошибки `binaryToReal` / `vectorType` — это ожидаемо для v0.9. Витрина и админка отвечают `200`.

---

## 3. Целевой состав v1.0

### 3.1 Общий слой (`docker-compose.base.yml`, хост `10.42.0.100`)

| Сервис | Контейнер | Образ | Порт | Назначение |
|---|---|---|---|---|
| `caddy` | `x01-caddy` | `caddy:2.8-alpine` | `80`, `443`, `443/udp`, `8081` | единый вход, TLS, маршруты клиентов |
| `postgres` | `x01-postgres` | `pgvector/pgvector:pg17` | `127.0.0.1:5432` (опционально) | PostgreSQL 17 + pgvector |
| `whisper` | `x01-whisper` | `fedirz/faster-whisper-server:latest-cuda` | `8000` внутри сети | распознавание речи (OpenAI-совместимый API) |

`mssql` на время перехода остаётся в base для отката; после приёмки выносится в `docker-compose.mssql-archive.yml` и останавливается.

**Пины образов (index-digest, проверены 2026-12-15):**

| Образ | Digest |
|---|---|
| `pgvector/pgvector:pg17` | `sha256:daa6fb8da6420762abb3c120329cc5718851dc0eedff0e7cfbdbf88f0d3dd5a2` |
| `fedirz/faster-whisper-server:latest-cuda` | `sha256:f736655f783c4fedb6bb3cb83e7d7377c1544c7f4e3c57d88383c2aab457b654` |
| `caddy:2.8-alpine` | `sha256:b95ed06fbc6d74d24a40902090c8cc6086ce7d08ba60a3a7e8e62bf164a9d7bb` |

`latest-cuda` — плавающий тег; для воспроизводимости использовать digest. При обновлении образа менять digest только после проверки на стенде.

**PostgreSQL (`x01-postgres`):**

```yaml
postgres:
  image: pgvector/pgvector:pg17@sha256:daa6fb8da6420762abb3c120329cc5718851dc0eedff0e7cfbdbf88f0d3dd5a2
  container_name: x01-postgres
  restart: unless-stopped
  environment:
    POSTGRES_USER: postgres
    POSTGRES_PASSWORD: ${POSTGRES_PASSWORD}
    POSTGRES_DB: postgres
    POSTGRES_INITDB_ARGS: "--encoding=UTF8 --locale=C.utf8"
    TZ: Europe/Moscow
  command:
    - postgres
    - -c
    - shared_buffers=1GB
    - -c
    - max_connections=100
  volumes:
    - /mnt/data/x01-platform/pg-data:/var/lib/postgresql/data
  ports:
    - "127.0.0.1:5432:5432"      # только localhost; можно не публиковать вовсе
  shm_size: 256mb
  mem_limit: 4g
  healthcheck:
    test: ["CMD-SHELL", "pg_isready -U postgres -d postgres"]
    interval: 10s
    timeout: 5s
    retries: 10
    start_period: 20s
  networks:
    - x01-net
```

- `pg-data` — **bind на `/mnt/data`**, не named volume: Docker Root на `/` (31 ГБ).
- Каталог `pg-data` должен быть доступен uid 999 (postgres); при необходимости `chown 999:999`.
- `POSTGRES_INITDB_ARGS` применяется только при первичной инициализации; при существующем `pg-data` не пересоздаёт кластер.

**Whisper (`x01-whisper`):**

```yaml
whisper:
  image: fedirz/faster-whisper-server:latest-cuda@sha256:f736655f783c4fedb6bb3cb83e7d7377c1544c7f4e3c57d88383c2aab457b654
  container_name: x01-whisper
  restart: unless-stopped
  environment:
    WHISPER__MODEL: Systran/faster-whisper-large-v3
    WHISPER__COMPUTE_TYPE: int8
    WHISPER__INFERENCE_DEVICE: cuda
    WHISPER__TTL: "600"
    TZ: Europe/Moscow
  volumes:
    - /mnt/data/x01-platform/whisper-cache:/root/.cache/huggingface
  deploy:
    resources:
      reservations:
        devices:
          - driver: nvidia
            count: all
            capabilities: [gpu]
  healthcheck:
    test:
      - CMD-SHELL
      - >-
        python3 -c "import urllib.request;
        urllib.request.urlopen('http://127.0.0.1:8000/health', timeout=3)"
    interval: 15s
    timeout: 5s
    retries: 5
    start_period: 60s
  networks:
    - x01-net
```

- Порт наружу **не публикуется**; SkladApi ходит на `http://x01-whisper:8000`.
- `WHISPER__TTL=600` — **принято для v1.0**: при `60` модель выгружается после минуты простоя, и каждый следующий диктант снова ждёт загрузку (~3 ГБ). В dev-конфиге стоит `60`; на стенде — `600`.
- `WHISPER__INFERENCE_DEVICE=cuda` — чтобы не уйти молча в CPU (CPU `large-v3` очень медленный).
- Первый запрос скачивает модель (~3 ГБ) и грузит её; таймаут SkladApi `120 с` может не покрыть скачивание. Перед переключением трафика — прогрев (см. § 9).
- GTX 1080 Ti (CC 6.1) CTranslate2 поддерживает; `int8` через DP4A должен работать. Если на стенде будут ошибки/медленно — fallback `WHISPER__COMPUTE_TYPE=float32` (модель ~6 ГБ, в 11 ГБ помещается).
- На 11 ГБ GPU одновременно живут `large-v3` (~3 ГБ) и `gemma4:e4b` (~5 ГБ). Модель `gemma4:26b` (18,7 ГБ) не помещается и будет вытеснять/тормозить — в проде её не использовать.

**Caddy (`x01-caddy`):**

- Порты: `80`, `443`, `443/udp`, `8081` (пока админка без TLS).
- Тома: `./Caddyfile`, `./clients`, `./dist`, `./storage`, `caddy_data`, `caddy_config`.
- `admin` API не отключать: нужен для `docker exec x01-caddy caddy reload --config /etc/caddy/Caddyfile`.
- `caddy_data` не удалять — там сертификаты.

### 3.2 Клиентский слой (`clients/clientX.yml` + `clients/clientX.caddy`)

| Сервис | Контейнер | Образ | Технология | Назначение |
|---|---|---|---|---|
| `clientX-sklad-api` | same | `x01-sklad-api:${IMAGE_TAG}` | .NET 10, Npgsql | API склада, админка, SignalR `/hubs/*` |
| `clientX-shop-api` | same | `x01-shop-api:${IMAGE_TAG}` | .NET 10, Npgsql | публичное API витрины `/api/shop/*` |
| `clientX-shop-ssr` | same | `x01-shop-ssr:${IMAGE_TAG}` | Angular SSR, **Node 22** | SEO/SSR: готовый HTML, метатеги, статус `404` |

- Все три — `restart: unless-stopped`, сеть `x01-net` (external).
- `clientX-sklad-api`: `mem_limit: 512m`, `DOTNET_GCHeapHardLimit=0x10000000`.
- `clientX-shop-api`: `mem_limit: 384m`, `DOTNET_GCHeapHardLimit=0x10000000`.
- `clientX-shop-ssr`: `mem_limit: 384m`, `NODE_OPTIONS=--max-old-space-size=256`, `depends_on: clientX-shop-api` (внутри одного compose-файла).
- Медиа: `../storage/clientX:/app/storage` (`:ro` для shop-api), владелец uid 1654 (`app` в образе `aspnet:10.0`).
- `../llm/llm-settings.json:/app/llm-settings.json` — файл с наивысшим приоритетом; держать `{}`, если настройки задаются env.

**Ограничение:** `depends_on` не работает между `docker-compose.base.yml` и `clients/clientX.yml` (разные compose-проекты). Порядок запуска — base, затем client; доступность обеспечивают `restart` и ретраи.

### 3.3 Маршруты Caddy

| Сайт | Маршрут | Назначение |
|---|---|---|
| `{{DOMAIN}}` / `https://…` | `/api/shop/*` | `clientX-shop-api:8080` |
| | `/media/*` | `storage/clientX` (кэш 30 дней) |
| | `/assets/*`, `/favicon.ico` | `dist/shop` (кэш 1 день) |
| | остальное | `clientX-shop-ssr:4000` |
| `{{ADMIN_HOST}}` / `https://adm.…` | `/api/*`, `/hubs/*` | `clientX-sklad-api:8080` |
| | `/media/*` | `storage/clientX` |
| | остальное | `dist/admin` + `try_files {path} /index.html` |

Два варианта админки:

- **A. Поддомен** `adm.{{DOMAIN}}` — SPA остаётся с `base href="/"`, пересборка не нужна.
- **B. Путь** `{{DOMAIN}}/admin/*` — SPA пересобрать с `--base-href=/admin/`, иначе ассеты уйдут в 404.

Для IP-стенда без домена TLS нет; для голоса это блокер (см. § 13).

### 3.4 Сеть, каталоги, тома

```text
/mnt/data/x01-platform/
├── docker-compose.base.yml          # caddy + postgres + whisper (+ mssql до приёмки)
├── docker-compose.mssql-archive.yml # архив MS SQL после v1.0
├── Caddyfile
├── clients/
│   ├── clientX.yml
│   └── clientX.caddy
├── db/                              # копия DDL из SkladNew/db
│   ├── pg_sklad_v4_1/
│   └── pg_sklad_v1_hr/
├── migrate/                         # migrate_from_mssql.py, verify_migration.py
├── pg-data/                         # bind, uid 999
├── whisper-cache/                   # bind, кэш HF (~3 ГБ для large-v3)
├── backups/{db,files}/              # pg_dump + tar медиа
├── storage/clientX/                 # медиа, uid 1654
├── dist/{admin,shop}/               # статика
├── build/{apps,images}/             # publish + Dockerfile
├── llm/llm-settings.json            # 0700, uid 1654, обычно {}
└── logs/{backup.log,cron.log}
```

- `x01-net` — **external**: `docker network create x01-net`, если сети нет. `docker compose down` её не удаляет.
- Каталоги `pg-data`, `whisper-cache`, `backups`, `db`, `migrate` создать до первого `up`.
- `pg-data` — на `/mnt/data` (377 ГБ), не в `/var/lib/docker`.
- `whisper-cache` — на `/mnt/data`, не named volume: `large-v3` ~3 ГБ + запас.

---

## 4. Хост-предусловия

| Проверка | Команда / ожидание |
|---|---|
| Docker / Compose | `docker --version`, `docker compose version` — 29.x / v5.x |
| NVIDIA runtime | `docker info \| grep -i runtime` — есть `nvidia`; `docker run --rm --gpus all nvidia/cuda:12.4.0-base-ubuntu22.04 nvidia-smi` |
| Сеть | `docker network inspect x01-net` — существует; иначе `docker network create x01-net` |
| Каталоги | `pg-data`, `whisper-cache`, `backups`, `db`, `migrate`, `storage/clientX` |
| Права | `pg-data` — uid 999; `storage/clientX` — uid 1654; `.env` — 0600 |
| Диски | `/` ≥ 15 ГБ свободно после `docker system prune`; `/mnt/data` ≥ 20 ГБ; `/mnt/ollama-disk` — модели Ollama |
| Ollama | `systemctl is-active ollama`; `curl 127.0.0.1:11434/api/tags`; модели `gemma4:e4b`, `bge-m3` |
| Порты | 80/443 — вход; 8081 — только LAN/VPN; 11434 — только docker bridge/localhost; 5432/1433 — localhost |
| Firewall | `sudo ufw status` — проверить, что 11434 и 8081 не открыты наружу (на 2026-12-15 не проверено, нужен sudo) |
| Часовой пояс | хост UTC, контейнеры MSK; для единообразия логов зафиксировать (например, `timedatectl set-timezone Europe/Moscow`) |

Перед Pull образов: `docker system prune -f` (build cache ~1,4 ГБ) и `docker pull` с digest из § 3.1. Реестр Docker Hub и HuggingFace с хоста доступны (проверено).

---

## 5. Секреты `.env`

Файл: `/mnt/data/x01-platform/.env` (chmod 600, owner `ks34`). В манифесте — только имена.

| Переменная | Назначение | Статус |
|---|---|---|
| `POSTGRES_PASSWORD` | суперпользователь PostgreSQL | **добавить** (в v0.9 отсутствует) |
| `APP_CLIENTX_PASSWORD` | роль приложения `app_clientX` (для `client1` — `APP_CLIENT1_PASSWORD`) | есть |
| `SRV_ADMIN_PASSWORD` | `srv_admin` MS SQL; нужен только для миграции | есть, архив после v1.0 |
| `MSSQL_SA_PASSWORD` | пароль SA MS SQL (SA отключён) | есть, архив после v1.0 |
| `MSSQL_PID`, `MSSQL_MEMORY_LIMIT_MB` | параметры MS SQL | есть, архив после v1.0 |
| `SRV_BACKUP_PASSWORD` | `srv_backup` MS SQL | есть, архив после v1.0 |
| `CADDY_SITE` | адрес сайта (сейчас `10.42.0.100`) | обновить при домене |
| `DEEPSEEK_API_KEY` | облачный fallback (сейчас пуст, `DeepSeek:Enabled=false`) | опционально |
| `SEED_ADMIN_USERNAME` | логин первого администратора при старте (по умолчанию `admin`) | опционально; только на первый запуск |
| `SEED_ADMIN_PASSWORD` | пароль первого администратора (по умолчанию `admin`); **только в `.env`**, после первого входа сменить/удалить | опционально; секрет |
| `SEED_ADMIN_EMAIL` | email первого администратора | опционально |
| `SEED_MANAGER_USERNAME` | логин первого кладовщика (по умолчанию `manager`) | опционально |
| `SEED_MANAGER_PASSWORD` | пароль первого кладовщика (по умолчанию `manager`); **только в `.env`**, после первого входа сменить/удалить | опционально; секрет |
| `SEED_MANAGER_EMAIL` | email первого кладовщика | опционально |
| `IMAGE_TAG` | тег собираемых образов | рекомендуется добавить |

Правила:

- Пароль `app_clientX` для PostgreSQL можно оставить тем же, что был у `app_client1` в MS SQL; ротация — отдельным шагом с обновлением `.env` и перезапуском API.
- `POSTGRES_PASSWORD` — только для `postgres` внутри контейнера; приложение ходит под `app_clientX`.
- После декоммиссии MS SQL `MSSQL_*` и `SRV_BACKUP_PASSWORD` перенести в `.env.mssql.archive` (не подхватывается compose) и удалить из рабочего `.env`.

---

## 6. Переменные `clients/clientX.yml`

| Переменная | Потребитель | Значение |
|---|---|---|
| `ConnectionStrings__SkladDb` | sklad-api, shop-api | `Host=x01-postgres;Port=5432;Database=db_clientX;Username=app_clientX;Password=${APP_CLIENTX_PASSWORD};Maximum Pool Size=15` |
| `ConnectionStrings__HRDb` | sklad-api | `Host=x01-postgres;Port=5432;Database=db_clientX_hr;Username=app_clientX;Password=${APP_CLIENTX_PASSWORD};Maximum Pool Size=15` |
| `Whisper__Endpoint` | sklad-api | `http://x01-whisper:8000` |
| `Whisper__Model` | sklad-api | `Systran/faster-whisper-large-v3` |
| `Whisper__TimeoutSeconds` | sklad-api | `120` |
| `Whisper__Required` | sklad-api | `false` |
| `Ollama__Enabled` | sklad-api | `true` |
| `Ollama__BaseUrl` | sklad-api | `http://host.docker.internal:11434` |
| `Ollama__Model` | sklad-api | `gemma4:e4b` |
| `Embedding__Enabled` | sklad-api | `true` |
| `Embedding__BaseUrl` | sklad-api | `http://host.docker.internal:11434` |
| `Embedding__Model` | sklad-api | `bge-m3` |
| `Embedding__Dimensions` | sklad-api | `1024` |
| `DeepSeek__Enabled` | sklad-api | `false` |
| `SEED_ADMIN_USERNAME` | sklad-api | `${SEED_ADMIN_USERNAME}` (опционально; по умолчанию `admin`) |
| `SEED_ADMIN_PASSWORD` | sklad-api | `${SEED_ADMIN_PASSWORD}` (опционально, только секрет; по умолчанию `admin` — **сменить на проде**) |
| `SEED_ADMIN_EMAIL` | sklad-api | `${SEED_ADMIN_EMAIL}` (опционально) |
| `SEED_MANAGER_USERNAME` | sklad-api | `${SEED_MANAGER_USERNAME}` (опционально; по умолчанию `manager`) |
| `SEED_MANAGER_PASSWORD` | sklad-api | `${SEED_MANAGER_PASSWORD}` (опционально, только секрет; по умолчанию `manager` — **сменить на проде**) |
| `SEED_MANAGER_EMAIL` | sklad-api | `${SEED_MANAGER_EMAIL}` (опционально) |
| `Media__StoragePath` | sklad-api, shop-api | `/app/storage` |
| `DOTNET_GCHeapHardLimit` | sklad-api, shop-api | `0x10000000` |
| `PORT` | shop-ssr | `4000` |
| `INTERNAL_API_URL` | shop-ssr | `http://clientX-shop-api:8080` |
| `SERVER_ORIGIN` | shop-ssr | собственный адрес SSR-сервера (`http://127.0.0.1:4000` локально или внутренний адрес в сети) |
| `PUBLIC_ORIGIN` | shop-ssr | публичный origin витрины (`https://x01.x-01.ru`): используется для canonical, OpenGraph, JSON-LD, `Sitemap:` в `robots.txt` и абсолютных URL в `sitemap.xml` |
| `SEO_PROFILE_PATH` | shop-ssr | путь к runtime JSON-профилю SEO внутри контейнера (для клиента — `/app/config/seo-profile.json`); если не задан или файл отсутствует — читается встроенный `seo-profile.default.json` |
| `NG_ALLOWED_HOSTS` | shop-ssr | `домен,127.0.0.1,localhost` |
| `NODE_OPTIONS` | shop-ssr | `--max-old-space-size=256` |

Важно:

- **SEO-профиль и публичный origin витрины** настраиваются в runtime — см. § 6.1.
- **`http://docker.internal` не использовать.** Проверено 2026-12-15: имя не резолвится (`NXDOMAIN`) и на хосте, и в контейнере. Рабочий адрес — `http://host.docker.internal:11434` + `extra_hosts: ["host.docker.internal:host-gateway"]` (уже так в `client1.yml`). Если нужно именно `docker.internal`, добавить алиас в `/etc/hosts` контейнера — но это лишняя сущность.
- Npgsql не понимает `TrustServerCertificate`, `Max Pool Size`, `Server=…,1433` из MS SQL-строки. Переписать полностью; `Maximum Pool Size` — правильный ключ.
- `Whisper__Endpoint` без завершающего слэша.
- `Whisper__Required=true` не ставить: без Whisper остальной API должен работать.
- `Embedding__Dimensions=1024` жёстко связано с `bge-m3`; при смене модели меняется и размерность, и DDL `vector(1024)`.

### 6.1 Настройка SEO и специализации витрины под клиента (PUBLIC_ORIGIN + SEO_PROFILE_PATH)

Обязательный порядок при развёртывании нового клиента:

1. **Создать JSON-профиль клиента** в каталоге клиента:
   `/mnt/data/x01-platform/clients/client_<id>/seo-profile.json`.
   Обязательные поля: `brandName`, `nicheTitle`, `nicheDescription`, `schemaOrgType`,
   `footerAboutText`, `platformTagline`; `keywords` — массив ключевых фраз
   (рекомендуется). За основу взять `wsv3/apps/x01/seo-profile.example.json`: в нём
   есть `_readme` (пояснение, т.к. JSON не поддерживает комментарии) и готовые
   пресеты в `examples` для ниш «корпусная мебель на заказ», «ламинат и напольные
   покрытия», «мягкая мебель (диваны/кровати)», «мебельная фурнитура и
   столешницы». Скопировать выбранный пресет в корневые поля файла клиента;
   служебные поля `_readme` и `examples` рантайм игнорирует.
2. **Смонтировать профиль в контейнер `x01-ssr`** (в текущем compose — сервис
   `clientX-shop-ssr` / `x01-shop-ssr`) как `/app/config/seo-profile.json`, задать
   `SEO_PROFILE_PATH=/app/config/seo-profile.json` и публичный `PUBLIC_ORIGIN`:

   ```yaml
   x01-shop-ssr: # контейнер SSR (x01-ssr)
     environment:
       - PUBLIC_ORIGIN=https://client.example
       - SEO_PROFILE_PATH=/app/config/seo-profile.json
     volumes:
       - ../clients/client_<id>/seo-profile.json:/app/config/seo-profile.json:ro
   ```

   Путь `../clients/...` указан относительно `/mnt/data/x01-platform`; если compose
   лежит в другом каталоге, использовать путь относительно файла compose или
   абсолютный. **Пересборка образа не требуется:** профиль читается при старте и
   перечитывается по `mtime`; после замены файла достаточно перезапустить или
   пересоздать контейнер SSR.
3. **Проверить после запуска:**
   - `curl -s https://<домен>/api/seo-profile` возвращает профиль клиента;
   - `curl -s https://<домен>/` содержит `brandName`/`nicheTitle` в `<title>`,
     `<h1>`, подвале и нужный `schemaOrgType` в JSON-LD;
   - `curl -s https://<домен>/robots.txt` и `/sitemap.xml` отдают `200`, а URL
     внутри начинаются с `PUBLIC_ORIGIN`.

Переменные и ограничения:

- **`PUBLIC_ORIGIN`** — публичный origin витрины со схемой и доменом
  (`https://client.example`, без завершающего `/`). Обязателен в production:
  используется для `canonical`, OpenGraph, JSON-LD, `Sitemap:` в `robots.txt` и
  `<loc>` в `sitemap.xml`. При смене домена обновить и перезапустить SSR.
- **`SEO_PROFILE_PATH`** — путь к JSON-профилю внутри контейнера
  (`/app/config/seo-profile.json`). Если переменная не задана, файл отсутствует или
  содержит битый JSON — витрина использует встроенный `seo-profile.default.json`
  (корпусная мебель, `FurnitureStore`).
- **Caddy витрины** должен направлять `/api/seo-profile` в SSR (текущая схема:
  `/api/shop/*` → `clientX-shop-api`, остальное → `clientX-shop-ssr`).
- **`server.ts`** читает `SEO_PROFILE_PATH` и отдаёт профиль также через
  `GET /api/seo-profile` для клиентского роутинга Angular.

Шпаргалка `schemaOrgType` для типовых ниш:

| Ниша | `schemaOrgType` |
|---|---|
| Корпусная мебель, мебель на заказ, диваны и кровати | `FurnitureStore` |
| Ламинат, напольные покрытия, товары для дома | `HomeGoodsStore` |
| Мебельная фурнитура, комплектующие, столешницы | `HardwareStore` |

---

## 7. Базы: DDL, роли, миграция MS SQL → PG

### 7.1 DDL

Источник — `SkladNew/db/pg_sklad_v4_1/` и `SkladNew/db/pg_sklad_v1_hr/`. На сервер копировать в `/mnt/data/x01-platform/db/`.

Порядок (скрипты psql-специфичные: `\gexec`, `\if` — запускать через `psql`, не через EF/DBeaver):

```bash
cd /mnt/data/x01-platform

# основная база
docker exec -i x01-postgres psql -U postgres -v ON_ERROR_STOP=1 \
  -v db_name=db_client1 -f - < db/pg_sklad_v4_1/create-database.sql
docker exec -i x01-postgres psql -U postgres -d db_client1 -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v4_1/create-tables.sql
docker exec -i x01-postgres psql -U postgres -d db_client1 -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v4_1/create-indexes.sql
docker exec -i x01-postgres psql -U postgres -d db_client1 -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v4_1/create-triggers.sql
docker exec -i x01-postgres psql -U postgres -d db_client1 -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v4_1/create-views.sql

# кадровая база
docker exec -i x01-postgres psql -U postgres -v ON_ERROR_STOP=1 \
  -v db_name=db_client1_hr -f - < db/pg_sklad_v1_hr/create-database.sql
docker exec -i x01-postgres psql -U postgres -d db_client1_hr -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v1_hr/create-tables.sql
docker exec -i x01-postgres psql -U postgres -d db_client1_hr -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v1_hr/create-indexes.sql
docker exec -i x01-postgres psql -U postgres -d db_client1_hr -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v1_hr/create-identity-tables.sql
```

- `create-database.sql` идемпотентен, по умолчанию создаёт `db_client1` / `db_client1_hr` (имя переопределяется `-v db_name`).
- `create-tables.sql` основной базы рассчитан на **чистую** базу (без `IF NOT EXISTS`); повторно не запускать на непустой схеме. Изменения модуля ревизий и остатков уже включены в `create-*.sql` (чистая база).
- `CREATE EXTENSION vector` требует суперпользователя — выполняется здесь под `postgres`.
- Схема — `public`, не `dbo`.
- **Уже развёрнутая БД** (dev `sklad_v4_1` или ранее созданный `db_client1`): применить идемпотентную миграцию `migrate_revisions_stock.sql` — колонки `Ревизия.СкладId/UETR/Comment`, `seq_НомерРевизии`, nullable `Приход.ПоставщикId` / `Расход.КлиентId` с CHECK `Type = 5`, индексы, триггеры закрытого периода `51015`/`51016`, `vw_ОстаткиПоСкладам`, backfill исторических `REV-AUD-A0..A4` на склад 1:

```bash
docker exec -i x01-postgres psql -U postgres -d db_client1 -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v4_1/migrate_revisions_stock.sql
```

- **Доступ к контрагентам (2026-12-18).** В `create-*.sql` уже включены таблица
  `НастройкиКонтрагентов` и CI-индексы (итого 28 таблиц, 60 индексов). Для
  уже развёрнутой БД сначала выполнить read-only префлайт дублей, затем
  идемпотентную миграцию:

```bash
docker exec -i x01-postgres psql -U postgres -d db_client1 -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v4_1/preflight_counterparty_duplicates.sql
docker exec -i x01-postgres psql -U postgres -d db_client1 -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v4_1/migrate_counterparty_settings.sql
docker exec -i x01-postgres psql -U postgres -d db_client1_hr -v ON_ERROR_STOP=1 \
  -f - < db/pg_sklad_v1_hr/migrate_roles.sql
```

  `migrate_counterparty_settings.sql` создаёт singleton-таблицу
  `НастройкиКонтрагентов` (`Id = 1`: `РазрешитьКлиентов`,
  `РазрешитьПоставщиков`, по умолчанию **`true`**) и функциональные уникальные
  индексы `UX_Клиент_Псевдоним_CI` / `UX_Поставщик_Название_CI` по
  `lower(btrim(...))`. При исторических дублях миграция не падает: выводит
  `NOTICE` и делает частичный индекс для новых записей (`Id > max(Id)`);
  после ручного разбора дублей повторный запуск заменяет его полным.
  `migrate_roles.sql` создаёт в `AspNetRoles` роли `Администратор` и
  `Кладовщик`; учётные записи и назначение ролей (`AspNetUserRoles`) — отдельно,
  пароли в git не кладём.
  **Замечание (2026-12-18):** при старте `SkladApi` `IdentitySeedService`
  идемпотентно проверяет роли и создаёт учётные записи по умолчанию
  `admin`/`admin` и `manager`/`manager`, если нет пользователей с
  соответствующей ролью (переопределение — `SEED_ADMIN_*` / `SEED_MANAGER_*`).
  Новых DDL-миграций нет: `Сотрудник` для новых учёток создаётся приложением
  автоматически. Парольная политика Identity: минимум 4 символа (остальные
  требования отключены).

  **Порядок выката доработки «контрагенты»:** бэкап обеих БД (§ 11) →
  префлайт и `migrate_counterparty_settings.sql`, `migrate_roles.sql` →
  сборка/деплой `SkladApi` и перезапуск `clientX-sklad-api` →
  сборка/деплой `dist/admin` (`nx run skladX01_v0:build --skip-nx-cache`) →
  smoke § 10 (переключатели, `403` кладовщику при выключенном флаге,
  `409` на дубль, записи в `AuditLog`).

### 7.2 Роль приложения и права

`deploy.sh`/`init-clients.sh` из `/mnt/developer/postgres-dev` — эталон, но **dev-скрипты не запускать на проде как есть**: они используют `docker-compose.yml`, `x01-postgres-dev` и имена `sklad_v4_1`/`sklad_v1_hr`. Либо скопировать и переопределить:

```bash
CONTAINER=x01-postgres \
DB_ROOT=/mnt/data/x01-platform/db \
DB_V4=db_client1 DB_HR=db_client1_hr \
APP_DATABASES="db_client1 db_client1_hr" \
./init-clients.sh          # читает POSTGRES_PASSWORD и APP_CLIENT1_PASSWORD из .env
```

Либо выполнить эквивалент вручную:

```sql
CREATE ROLE app_client1 LOGIN PASSWORD '…';
GRANT CONNECT ON DATABASE db_client1 TO app_client1;
\c db_client1
GRANT USAGE, CREATE ON SCHEMA public TO app_client1;
GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO app_client1;
GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO app_client1;
GRANT EXECUTE ON ALL FUNCTIONS IN SCHEMA public TO app_client1;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO app_client1;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO app_client1;
ALTER DEFAULT PRIVILEGES FOR ROLE postgres IN SCHEMA public
  GRANT EXECUTE ON FUNCTIONS TO app_client1;
```

Повторить для `db_client1_hr`. `CREATE` на схеме не обязателен для рантайма (`Database.Migrate()` в коде нет), но `init-clients.sh` его выдаёт — не расширять без необходимости.

Новая последовательность `seq_НомерРевизии` покрывается `GRANT USAGE, SELECT ON ALL SEQUENCES`; триггерные функции ревизий (`TF_Движение_ЗакрытыйПериод`, `TF_Ревизия_Удаление`) — `GRANT EXECUTE ON ALL FUNCTIONS`.

### 7.3 Миграция данных MS SQL → PG

Инструменты: `/mnt/developer/postgres-dev/migrate_from_mssql.py` и `verify_migration.py`. На сервере Python-зависимостей нет; запускать в отдельном контейнере на `x01-net` (или поставить venv).

**Обязательные отличия от dev:**

| Параметр | Dev | Стенд `ks34` |
|---|---|---|
| Источник MS SQL | `Sklad_v4.1.1`, `Sklad_v1_HR` | `Db_Client1`, `Db_Client1_HR` |
| Приёмник PG | `sklad_v4_1`, `sklad_v1_hr` | `db_client1`, `db_client1_hr` |
| Хост MS SQL | `127.0.0.1:1433` (`mssql_dev`) | `x01-mssql:1433` (из сети `x01-net`) |
| Хост PG | `127.0.0.1:5432` (`x01-postgres-dev`) | `x01-postgres:5432` |
| Логин MS SQL | `app_sklad01` / `sa` | **`sa` отключён**; `srv_admin` или `app_client1` |
| Пароль для скрипта | `APP_SKLAD01_PASSWORD` | передать пароль `srv_admin` или `app_client1` в `APP_SKLAD01_PASSWORD` |

`connect_ms()` для любого не-`sa` пользователя читает **`APP_SKLAD01_PASSWORD`** — это особенность скрипта, не имя роли. Для `srv_admin`:

```bash
cd /mnt/data/x01-platform
set -a; . ./.env; set +a

docker run --rm --network x01-net \
  -v /mnt/data/x01-platform/migrate:/work -w /work \
  -e MSSQL_HOST=x01-mssql -e MSSQL_PORT=1433 \
  -e MSSQL_USER=srv_admin \
  -e APP_SKLAD01_PASSWORD="$SRV_ADMIN_PASSWORD" \
  -e MSSQL_DB_MAIN=Db_Client1 -e MSSQL_DB_HR=Db_Client1_HR \
  -e PGHOST=x01-postgres -e PGPORT=5432 -e PGUSER=postgres \
  -e POSTGRES_PASSWORD="$POSTGRES_PASSWORD" \
  -e PG_DB_MAIN=db_client1 -e PG_DB_HR=db_client1_hr \
  python:3.12-slim bash -lc \
  "pip install --no-cache-dir pymssql 'psycopg[binary]' && \
   python migrate_from_mssql.py --db all && \
   python verify_migration.py"
```

Перед запуском:

1. **Остановить** `client1-sklad-api` и `client1-shop-api` (скрипт делает `TRUNCATE ... RESTART IDENTITY CASCADE`).
2. Снять свежий MS SQL `.bak` и проверить его (`RESTORE VERIFYONLY` под `srv_admin`).
3. Убедиться, что DDL уже накатан и схемы пустые.
4. Проверить доступность `x01-mssql:1433` и `x01-postgres:5432` из контейнера миграции.

Что делает скрипт: конвертирует `BIT → bool`, `DATETIME/DATETIME2 → timestamptz (UTC)`, `UNIQUEIDENTIFIER → uuid`, `VARBINARY(4096) → vector(1024)`; грузит в топологическом порядке FK; два self-FK (`ГруппаНоменклатуры`, `КатегорииСайта`) — в два шага; отключает пользовательские триггеры на время заливки; синхронизирует identity-последовательности и `seq_НомерСделки*`. Повторный запуск идемпотентен: чистит целевые таблицы и заливает заново.

**Совместимость с 28-табличной схемой:** `НастройкиКонтрагентов` — PG-only таблица, скрипт не требует её наличия в MS SQL и не очищает singleton-строку; в `verify_migration.py` она проверяется отдельно (`Id = 1`, boolean-флаги). Новые PG-only колонки `Ревизия.СкладId/UETR/Comment` обрабатываются автоматически: `СкладId` заполняется первым складом (таблица `Склад` уже загружена по FK), `UETR` получает `DEFAULT gen_random_uuid()`, `Comment` — `NULL`; хеши и сверка используют только общие колонки, а `verify` отдельно проверяет заполненность/уникальность `UETR` и наличие `СкладId`. Обновлённые `migrate_from_mssql.py` и `verify_migration.py` лежат в `/mnt/developer/postgres-dev/`; перед запуском на сервере скопировать их в `/mnt/data/x01-platform/migrate/`.

### 7.4 Сверка

`verify_migration.py` проверяет:

- количество строк по 27 таблицам из MS SQL и 10 таблицам HR; PG-only `НастройкиКонтрагентов` и новые колонки `Ревизия` проверяются отдельно;
- построчный SHA-256 по общим колонкам;
- контрольные суммы финансов/остатков и представлений;
- min/max дат (перевод в UTC);
- непустые `vector(1024)` и совпадение выборки векторов;
- работоспособность HNSW-поиска;
- синхронизацию identity, `seq_НомерСделки*` и стартовое состояние `seq_НомерРевизии`;
- отсутствие FK-сирот.

Дополнительно — проверка регистрозависимых UNIQUE (MSSQL был `CI`):

```sql
-- повторить для каждой текстовой UNIQUE-колонки: Склад.Название, Номенклатура.Код и т.п.
SELECT lower("Название"), count(*) FROM "Склад"
GROUP BY 1 HAVING count(*) > 1;
```

Если найдутся дубли, отличающиеся только регистром, миграция упадёт на UNIQUE или поведение поиска изменится. Решение — нормализовать данные до заливки; на dev-данных дублей не было.

### 7.5 Ограничения и риски

- **Окно миграции.** API остановлены; витрина при этом отдаёт 502 — согласовать окно.
- **`sa` отключён** — не использовать `MSSQL_SA_PASSWORD` для миграции; `srv_admin`/`app_client1`.
- **Коллация `C.utf8`** — регистрозависима, в отличие от `Cyrillic_General_CI_AS`. Поиск в приложении уже использует `ILIKE`/`lower()`; уникальность текстовых полей — проверить (§ 7.4).
- **Часовой пояс.** `DATETIME` переводится в UTC; отображение — по `TZ` контейнера. Не смешивать локальное и UTC в отчётах.
- **Последовательности.** После миграции проверить `setval` для `seq_НомерСделки`, `seq_НомерСделкиПоставщика`, `seq_НомерРевизии` и identity; иначе новые номера начнутся с 1.
- **Закрытый период ревизий.** После `migrate_revisions_stock.sql` исторические `REV-AUD-A*` (`Status = 3`) закрывают склад 1 по `2024-01-20`: любые INSERT/UPDATE/DELETE по `Приход`/`Расход` склада 1 с датой (UTC) ≤ `2024-01-20` отклоняются триггером (`51015` → API `400`). Новые завершённые ревизии закрывают свой склад по `DateEnd`. Для служебной правки/удаления старых движений триггеры отключаются только в транзакции под суперпользователем; удаление завершённой ревизии с проводками `Type = 5` блокирует `TR_Ревизия_Удаление` (`51016`).
- **`__EFMigrationsHistory`.** DDL вставляет 2 строки; миграция должна оставить их согласованными с `AspNet*`.
- **Векторы.** Если в источнике есть пустые/битые `VARBINARY`, `verify` покажет; при необходимости — backfill эмбеддингов через `bge-m3`.

---

## 8. Сборка артефактов и образов

### 8.1 Backend

```bash
cd /mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/SkladX01
dotnet publish SkladApi/SkladApi.csproj -c Release -o /tmp/x01pub/sklad-api
dotnet publish ShopApi/ShopApi.csproj   -c Release -o /tmp/x01pub/shop-api
```

Обязательно:

- **не копировать** `Models/`, `appsettings*.json`, `llm-settings.json`;
- **не применять** старый тримминг `runtimes/` «кроме unix/linux-x64» — он был нужен для `Microsoft.Data.SqlClient`, которого больше нет; правило из RUNBOOK §6.1 устарело;
- в publish не должно быть `Whisper.net*`, `ggml-*`, `Microsoft.Data.SqlClient*`, `Microsoft.EntityFrameworkCore.SqlServer*`.

Гейт перед отправкой:

```bash
find /tmp/x01pub/sklad-api -iname '*whisper*' -o -iname 'ggml*' \
  -o -iname 'Microsoft.Data.SqlClient*' \
  -o -iname 'Microsoft.EntityFrameworkCore.SqlServer*'
# вывод должен быть пустым
```

### 8.2 Frontend

```bash
cd /mnt/developer/wsv3
npx nx build skladX01_v0 --skip-nx-cache          # SPA админки
npx nx build x01 --configuration production --skip-nx-cache   # витрина SSR
```

- SPA: `dist/apps/skladX01_v0/browser/` → `dist/admin/`; `base href="/"` (для поддомена) или пересборка с `--base-href=/admin/` (для пути).
- Витрина: `dist/apps/x01/browser/` → `build/apps/shop-ssr/browser/` и `dist/shop/`; `dist/apps/x01/server/` → `build/apps/shop-ssr/server/`.

### 8.3 Образы

```bash
cd /mnt/data/x01-platform
TAG=${IMAGE_TAG:-$(date +%F)}
docker build -f build/images/sklad-api/Dockerfile -t x01-sklad-api:$TAG -t x01-sklad-api:latest build/apps/sklad-api
docker build -f build/images/shop-api/Dockerfile  -t x01-shop-api:$TAG  -t x01-shop-api:latest  build/apps/shop-api
docker build -f build/images/shop-ssr/Dockerfile  -t x01-shop-ssr:$TAG  -t x01-shop-ssr:latest  build/apps/shop-ssr
```

- `Dockerfile` держать вне контекста (`build/images/…`), иначе `rsync --delete` их удалит.
- Тег образа — immutable (`YYYY-MM-DD` или `git-<sha>`); `latest` — только удобство. В `clientX.yml` подставлять `${IMAGE_TAG}`.
- `appsettings.example.json` в publish — исключить из образа (не нужен в рантайме).

---

## 9. Порядок cutover v0.9 → v1.0

1. **Freeze.** Остановить `client1-sklad-api` и `client1-shop-api`; предупредить пользователей.
2. **Бэкап MS SQL.** Свежий `BACKUP DATABASE ... WITH CHECKSUM, COMPRESSION` + `RESTORE VERIFYONLY` под `srv_admin`; сохранить в `backups/db/<дата>/`.
3. **Архив данных MS SQL.** `mssql-data` (308 МБ) — в `/mnt/data/x01-platform/backups/mssql-<дата>.tar.gz` или оставить bind до приёмки.
4. **Хост.** `docker network create x01-net` (если нет), создать каталоги, `chown 999:999 pg-data`, `chown 1654:1654 storage/clientX`, добавить `POSTGRES_PASSWORD` в `.env`, `docker system prune -f`, `docker pull` с digest.
5. **Base.** Добавить `postgres` и `whisper` в `docker-compose.base.yml` (mssql пока оставить), `docker compose --env-file .env -f docker-compose.base.yml up -d postgres whisper`; дождаться `healthy`.
6. **DDL.** Скопировать `db/` и `migrate/`; выполнить § 7.1; создать роль и права § 7.2. Для уже существующей базы (не чистый cutover) дополнительно применить `migrate_revisions_stock.sql`.
7. **Миграция.** Выполнить § 7.3; `verify_migration.py` § 7.4; проверить последовательности (включая `seq_НомерРевизии`) и дубли.
8. **Артефакты.** Пересобрать backend/frontend § 8; прогнать гейт `find`; `rsync` на сервер.
9. **Образы.** Собрать с `${IMAGE_TAG}`; обновить `clients/client1.yml` (Npgsql-строки, `Whisper__*`, `IMAGE_TAG`); `docker compose --env-file .env -f clients/client1.yml up -d`.
10. **Smoke** § 10; убедиться, что `/api/health` показывает PostgreSQL и `whisper.available=true`.
11. **TLS/голос** § 13; проверить `getUserMedia` с машины оператора по HTTPS (или через `localhost`-туннель).
12. **Бэкап PG.** Обновить `backup.sh` и cron § 11; сделать первый `pg_dump` и проверить `pg_restore --list`.
13. **Приёмка и резерв MS SQL.** После стабильной работы **остановить `x01-mssql` (`docker stop x01-mssql`) и держать 7 дней** вместе со свежим `.bak` и каталогом `mssql-data` — это окно отката `v1.0 → v0.9`. Контейнер и данные **не удалять**; сервис вынести в `docker-compose.mssql-archive.yml`, чтобы `docker compose up` его не поднимал. По истечении 7 дней — решение об удалении образа/данных и чистке `MSSQL_*` из `.env`.
14. **Документация.** Эксплуатационные файлы (`RUNBOOK.md`, `templates/`, `ADD_CLIENT_SKILL.md`, `docs/help/deploy.md`) в этой итерации **не меняются** — перечень и объём правок в § 15 «Known drift»; обновляет Ops-агент `03_APP_STACK`.

**Прогрев Whisper перед шагом 10:**

```bash
# если порт не публикуется — временно пробросить 127.0.0.1:8010:8000 или выполнить из контейнера
curl -s -m 600 -F file=@sample.wav \
  -F model=Systran/faster-whisper-large-v3 \
  -F language=ru -F response_format=json \
  -F vad_filter=true -F temperature=0 \
  http://127.0.0.1:8010/v1/audio/transcriptions
```

Первый запрос может занять минуты (скачивание ~3 ГБ + загрузка). После прогрева — вернуть таймаут 120 с.

---

## 10. Smoke-проверки

| Проверка | Ожидание |
|---|---|
| `docker ps` | `x01-postgres`, `x01-whisper` — `healthy`; клиентские — `healthy` |
| `curl :8081/api/health` | `db` содержит `PostgreSQL`, `whisper.configured=true`, `whisper.available=true` |
| `curl :8081/api/llm/status` | `local.available=true`, `state=local`, модель `gemma4:e4b` |
| `curl ':8081/api/stock?warehouseId=1'` без cookie | `401`; с cookie staff — `200`, массив остатков (`складId`, `номенклатураId`, `код`, `название`, `единица`, `остаток`) |
| `curl :8081/api/revisions` без cookie | `401`; с cookie staff — `200`, исторические `REV-AUD-A0..A4` с `складId=1` |
| Открыть `/revisions` и `/stock` в UI | без входа — редирект на `/login?returnUrl=...`; после входа staff страницы загружаются; «Печать ведомости» открывает `revision-sheet`; закрытый склад по дате даёт `400` с текстом `51015` |
| Публичный белый список API | `POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`, `GET /api/health`, `GET /api/llm/status` — доступны без входа (`me` — `401` без cookie); остальные `/api/*` анонимно — `401` (например `/api/clients`, `/api/nomenclature/quick-search`, `/api/warehouses`, `/api/audit/invoice/1`, `/api/references/types`, `/api/storefront/categories`, `/api/llm/settings`) |
| Публичные страницы SPA | `GET /login` и `GET /help` открываются без входа; `/clients`, `/stock`, `/admin/users` без входа — редирект на `/login?returnUrl=...` |
| Вход и меню по ролям | после входа кладовщик видит «Клиенты/Поставщики/Ревизии/Остатки/Справка» без меню «Админ»; администратор видит полное меню; после выхода — возврат на `/login` |
| `curl :8081/api/counterparties/permissions` без cookie | `401`; после входа админом — все права `true`; кладовщиком — `можноРедактировать* = false` |
| Админ в `/admin/counterparties` | два переключателя сохраняются (`PUT .../settings`), пишутся в `AuditLog` |
| Кладовщик: `POST /api/clients` / `POST /api/suppliers` | `201` при включённом флаге, `403` при выключенном; `PUT` — всегда `403` |
| `POST` дубля контрагента (другой регистр/пробелы) | `409`, запись не создана |
| Первый старт API без пользователей | созданы роли и `admin`/`admin`, `manager`/`manager` (или из `SEED_*`), вход под ними `200`; повторный рестарт — дублей и перезаписи паролей нет |
| `GET :8081/api/users`, `/api/references/types`, `/api/audit/invoice/1`, `/api/storefront/categories` админом / кладовщиком | `200` / `403`; `PUT /api/llm/settings`, `POST /api/llm/test` кладовщиком — `403`, анонимом — `401` |
| `PUT /api/clients/{id}` кладовщиком / админом | кладовщик `403`; админ `200` (создание по флагу — `201`) |
| `POST :8081/api/recognition/transcribe` анонимом / staff | аноним `401`; staff: `200 {"text":""}` на тишине, `400` без файла, `415` на webm |
| `/admin/users`: создание, роль, пароль, блокировка | `POST /api/users` `201`; `PUT .../role` и `.../status`, `POST .../reset-password` `200`; запреты себя/последнего админа `400`; операции в `AuditLog` (`EntityType=User`) |
| `/api/revisions` и `/api/stock` анонимом / кладовщиком / админом | аноним `401`; кладовщик и админ: `GET /api/revisions`, `GET /api/stock?warehouseId=1` → `200`, создание черновика, `PATCH .../lines/{id}`, `POST .../refresh` → `201/200`; неизвестная роль `403` |
| `POST /api/revisions/{code}/complete` | админ `200`; кладовщик `403`; аноним `401`; в UI `/revisions/:code` у кладовщика кнопка «Завершить ревизию» `disabled` с подсказкой «Завершение ревизии и закрытие периода доступно только администратору» |
| Безопасность prod | **сменить дефолтные пароли `admin`/`manager`** через `/admin/users` или задать свои `SEED_*`; после первого входа убрать `SEED_ADMIN_PASSWORD`/`SEED_MANAGER_PASSWORD` из окружения |
| `curl http://10.42.0.100/` | `200`, SSR-HTML |
| `curl http://10.42.0.100/no-such-page` | `404` (не `200`) |
| `curl http://10.42.0.100:8081/` | `200`, SPA |
| `getent hosts x01-whisper` из `client1-sklad-api` | резолвится |
| `find` по publish § 8.1 | пусто |
| `pg_dump` + `pg_restore --list` | дамп читается, список объектов непустой |
| Голос с операторской машины | браузерный/серверный режим по HTTPS |

---

## 11. Бэкап и восстановление (PostgreSQL)

Cron (пользователь `ks34`): `17 3 * * * /mnt/data/x01-platform/backup.sh >> logs/cron.log 2>&1`.

Новый `backup.sh` (вместо MS SQL-версии):

```bash
#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")"
set -a; . ./.env; set +a
: "${POSTGRES_PASSWORD:?нет POSTGRES_PASSWORD}"
STAMP=$(date +%F)
DB_DIR="backups/db/$STAMP"; FILES_DIR="backups/files/$STAMP"
mkdir -p "$DB_DIR" "$FILES_DIR"
for db in db_client1 db_client1_hr; do
  docker exec -e PGPASSWORD="$POSTGRES_PASSWORD" x01-postgres \
    pg_dump -U postgres -Fc -d "$db" > "$DB_DIR/$db.dump"
  docker exec -i -e PGPASSWORD="$POSTGRES_PASSWORD" x01-postgres \
    pg_restore --list < "$DB_DIR/$db.dump" > /dev/null
  sha256sum "$DB_DIR/$db.dump" >> "$DB_DIR/SHA256SUMS"
done
tar -czf "$FILES_DIR/storage-client1.tar.gz" -C storage client1
find backups/db -maxdepth 1 -type d -name '20??-??-??' -mtime +7 -exec rm -rf {} + 2>/dev/null || true
find backups/files -maxdepth 1 -type d -name '20??-??-??' -mtime +7 -exec rm -rf {} + 2>/dev/null || true
```

- `pg_dump` и `pg_restore` — внутри контейнера (на хосте клиентов нет).
- `pg_restore --list` — минимальная проверка читаемости дампа.
- Медиа — tar `storage/client1`; владелец после распаковки — 1654.
- Ротация — 7 дней; при необходимости увеличить.
- `backups/db` больше не принадлежит uid 10001 (это было для MS SQL); каталоги создаёт `ks34`.

**Восстановление:**

```bash
# в отдельную базу, без остановки API
docker exec -e PGPASSWORD="$POSTGRES_PASSWORD" x01-postgres \
  createdb -U postgres -T template0 db_client1_restore
docker exec -i -e PGPASSWORD="$POSTGRES_PASSWORD" x01-postgres \
  pg_restore -U postgres -d db_client1_restore --no-owner < backups/db/<дата>/db_client1.dump
# проверить counts/представления, затем переключить приложение на restore-базу
# или (при остановленных API) pg_restore --clean --if-exists в рабочую базу
```

- `pg_restore --clean --if-exists` в рабочую базу — только при остановленных API.
- После восстановления проверить гранты `app_client1` (дамп с `--no-owner` сохраняет ACL; при необходимости повторить § 7.2).
- Медиа: `tar -xzf backups/files/<дата>/storage-client1.tar.gz -C storage/`, затем `chown -R 1654:1654 storage/client1`.

---

## 12. Откат v1.0 → v0.9

**Окно отката — 7 дней.** MS SQL не удаляется: после cutover `x01-mssql` останавливается (`docker stop x01-mssql`), контейнер, `mssql-data` и свежий `.bak` сохраняются. По истечении 7 дней — отдельное решение об удалении.

Сохранить до приёмки:

- образы `x01-sklad-api:2026-12-13`, `x01-shop-api:2026-12-13`, `x01-shop-ssr:2026-12-13`;
- `clients/client1.yml.bak.2026-12-13-112922` (и текущую копию перед правкой);
- `x01-mssql` + `mssql-data` + свежий `.bak`;
- старый `Caddyfile`/`client1.caddy`.

Порядок:

```bash
cd /mnt/data/x01-platform
docker compose --env-file .env -f clients/client1.yml down
# вернуть clients/client1.yml из бэкапа (MS SQL-строки и старые теги)
docker compose --env-file .env -f docker-compose.base.yml up -d mssql
docker compose --env-file .env -f clients/client1.yml up -d
# проверить /api/health (MS SQL) и витрину
```

- PostgreSQL/Whisper можно остановить, `pg-data` — сохранить или удалить (данные v0.9 не нужны).
- Cron вернуть на MS SQL-версию `backup.sh` (или отключить PG-бэкап).
- После отката зафиксировать причину в журнале § 18.

---

## 13. TLS и голосовой ввод (secure context)

**Факт:** админка сейчас `http://10.42.0.100:8081`. `getUserMedia` и Web Speech API требуют secure context; на LAN-IP браузер не даст микрофон. Режим `auto` упадёт в браузерном канале, а фолбэк на серверный тоже упрётся в `getUserMedia`. **Без HTTPS голос не работает ни в одном режиме.**

**Принято для v1.0 — два сценария (оба фиксируются в манифесте):**

| Сценарий | Когда | Как |
|---|---|---|
| **A. IP-тест без домена** | сейчас, до подключения домена | SSH-туннель на `localhost`: `ssh -L 8081:127.0.0.1:8081 ks34@10.42.0.100`, открыть `http://localhost:8081`. Браузер считает `localhost` secure context — микрофон работает. Туннель только для проверки, не для рабочих мест склада. |
| **B. Домен** | после подключения домена | Публичный домен + авто-SSL Let's Encrypt в Caddy. Админка — поддомен `adm.{{DOMAIN}}` (SPA с `base href="/"`), витрина — `{{DOMAIN}}`. Порты 80/443 должны быть доступны из интернета. |

Запасные варианты (не основные; допустимы, если нет публичного домена/80):

- `tls internal` + установка корневого сертификата Caddy на машины операторов;
- DNS-01 с кастомным образом Caddy и API-токеном DNS;
- Chrome-флаг `#unsafely-treat-insecure-origin-as-secure` — только для разовой отладки, не для продакшена.

Дополнительно:

- `caddy_data` хранит сертификаты; при пересоздании не удалять.
- После правки глобальных опций Caddy — `docker compose ... restart caddy`; после правки `clients/*.caddy` — `docker exec x01-caddy caddy reload --config /etc/caddy/Caddyfile`.
- `UseForwardedHeaders` (`X-Forwarded-For/Proto`) уже включён в `SkladApi` перед `UseHttpsRedirection`/аутентификацией — за Caddy приложение видит `https` и выставляет Secure-cookie; порт 8081 при этом должен быть закрыт снаружи (только прокси).
- `SERVER_ORIGIN`/`PUBLIC_ORIGIN`/`NG_ALLOWED_HOSTS` у SSR обновить на `https://…` при смене адреса, иначе абсолютные ссылки и проверка `Host` сломаются.

---

## 14. Безопасность и сеть

| Риск | Что делать |
|---|---|
| Ollama `0.0.0.0:11434` без аутентификации | ограничить firewall: разрешить `127.0.0.1` и `172.18.0.0/16` (docker bridge), закрыть LAN/WAN |
| Админка `:8081` по HTTP | перевести на HTTPS (поддомен) и закрыть 8081 снаружи; пароли не должны ходить открытым текстом |
| Дефолтные `admin`/`admin`, `manager`/`manager` | **обязательно сменить на проде** после первого входа (или задать свои `SEED_ADMIN_*`/`SEED_MANAGER_*`); не оставлять дефолтные пароли |
| Swagger в Production | отключён в `Program.cs` (`UseSwagger`/`UseSwaggerUI` только при `IsDevelopment`); проверить, что `/swagger` в prod отвечает `404` |
| `ShopApi` CORS `AllowAnyOrigin` | ограничить доменом витрины, если появятся чувствительные методы |
| MS SQL `1433` | уже только `127.0.0.1`; после декоммиссии закрыть |
| `.env` | 0600, owner `ks34`, не в git |
| `llm-settings.json` | 0700, uid 1654; не публиковать |
| Плавающий `latest-cuda` | пиновать digest; обновлять осознанно |
| UFW | проверить `sudo ufw status`; на 2026-12-15 не проверено |

---

## 15. Known drift — расхождения документации (обновить)

В итерации 2026-12-15 меняется **только этот манифест**. Перечисленные ниже файлы
по-прежнему описывают MS SQL / локальный Whisper и **не трогались**. Их обновляет
Ops-агент контура `03_APP_STACK` при выкатке на `10.42.0.100`.

| Файл | Что устарело |
|---|---|
| `_hubx01/RUNBOOK.md` | §4 publish с `Models/`, тримминг `runtimes/unix`; §5 `BACKUP`/`RESTORE`; §6.1, §6.4; §7 диагностика; §8 откат — всё MS SQL |
| `_hubx01/templates/client.yml.template` | строки `Server=x01-mssql,1433`, нет `Whisper__Endpoint` |
| `_hubx01/templates/client.caddy.template.*` | проверить маршруты/порты, IP-режим |
| `_hubx01/ADD_CLIENT_SKILL.md` | создание БД/логинов/бэкапов MS SQL (`DENY VIEW ANY DATABASE`, `srv_backup`) |
| `SkladNew/docs/help/deploy.md` | `Models/ggml-base.bin`, `Whisper:ModelPath` |
| `SkladNew/SkladX01/README.md` | обновлён (PG + Whisper), проверить ссылки на MS SQL |
| `dist/sklad` | пустой leftover — удалить |
| `build/apps/*/appsettings.example.json` | не должен попадать в runtime-образ |
| `x01-platform/*` | не в git; источник истины только на сервере — завести `deploy/` в репозитории |

---

## 16. `[PLANNED]` Этап Identity (v1.1)

- **Уже есть:** таблицы `AspNet*` и `__EFMigrationsHistory` в `db_clientX_hr` (10 таблиц, 8 FK, 22 индекса, 2 записи миграций); `SkladApi` использует `HRContext` + ASP.NET Identity.
- **Сделано в рамках доработки контрагентов (2026-12-18):** минимальный cookie-вход ASP.NET Identity (`POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`), роли `Администратор`/`Кладовщик` (`db/pg_sklad_v1_hr/migrate_roles.sql`), для `/api/*` без HTML-редиректов (`401`/`403`); права на создание/редактирование контрагентов и настройки доступа. Полноценный SSO/OIDC — по-прежнему в плане v1.1.
- **Сделано в доработке пользователей (2026-12-18):** `IdentitySeedService` при старте создаёт роли и учётные записи по умолчанию `admin`/`admin`, `manager`/`manager` (переопределение `SEED_ADMIN_*`/`SEED_MANAGER_*`, идемпотентно, без перезаписи паролей), парольная политика `RequiredLength=4`; `UsersController` (`[Authorize(Roles="Администратор")]`): `GET/POST /api/users`, `PUT /api/users/{id}/role`, `POST /api/users/{id}/reset-password`, `PUT /api/users/{id}/status`, запреты снятия роли с себя/последнего админа и самоблокировки (`400`), аудит `EntityType=User`; UI `/admin/users` (таблица, создание, сброс пароля, переключатели роли/статуса) и справка `/help#users`.
- **Сделано в доработке прав ревизий (2026-12-18):** `/api/revisions` и `/api/stock` закрыты `[Authorize(Roles="Администратор,Кладовщик")]` (`401` аноним, `403` неизвестная роль); `POST /api/revisions/{code}/complete` — только `Администратор` (`403` кладовщику); черновики, ввод факта, строки, пересчёт и печать доступны обеим ролям. В UI `/revisions/:code` у кладовщика кнопка «Завершить ревизию» `disabled` с подсказкой; справка `/help#revisions` и README обновлены. DDL/переменных окружения не менялось — требуется только пересборка/деплой `SkladApi` и `dist/admin`.
- **Сделано в доработке строгой авторизации (2026-12-19):** весь `SkladApi` закрыт ролями, публичный белый список — только `AuthController` (`login`/`logout`/`me`), `HealthController`, `GET /api/llm/status`; `AuditController` — только `Администратор`; операционные контроллеры (`КлиентController`, `ПоставщикController`, `NomenclatureController` чтение/поиск, `RecognitionController`, `СкладController`, `RevisionController`, `StockController`, `CounterpartySettingsController.permissions`, SignalR `/hubs/parsing`) — staff (`Администратор`/`Кладовщик`); админские действия (запись номенклатуры, эмбеддинги, фото, справочники, LLM settings/test, витрина/категории, пользователи, настройки контрагентов, завершение ревизии) — `403` кладовщику. Добавлены `AuthorizationMatrixTests` (рефлексия по всем действиям), фронтенд `authGuard`/`adminGuard`, `401`-интерцептор с `returnUrl`, скрытие меню по ролям; обновлены README/справка/манифест. `migrate_from_mssql.py`/`verify_migration.py` совместимы с 28-табличной схемой (`НастройкиКонтрагентов` и PG-only поля `Ревизия`).
- **План:** вынести аутентификацию/SSO в отдельный сервис (или OIDC-провайдер), добавить маршруты в Caddy (`/auth/*` или поддомен), определить схему токенов/куки, миграцию пользователей.
- **Не делать:** повторно создавать `db_clientX_hr` и Identity-таблицы; они уже есть.
- **Предусловия:** TLS (куки/токены), решение по SSO, обновление `clientX.yml` и Caddy.

## 17. `[PLANNED]` Этап Mail (v1.2)

- **Уже есть:** проект `SkladX01/EmailService`, настройки `EmailSettings` в конфигурации.
- **План:** почтовый сервис/воркер, SMTP-хост/порт/логин, секреты в `.env`, очередь/ретраи, шаблоны писем, Caddy-маршрут при необходимости.
- **Не выдумывать** эндпоинты и имена переменных до реализации; фиксировать по факту.

---

## 18. Журнал изменений

| Дата | Версия | Изменение |
|---|---|---|
| 2026-12-13 | v0.9 | Первичный стенд на MS SQL: Caddy, `x01-mssql`, три контейнера client1, бэкап, cron |
| 2026-12-15 | v1.0 (манифест) | Зафиксирован целевой состав PG + Whisper; аудит стенда; выявлены блокеры: HTTPS для голоса, пересборка артефактов, миграция, бэкап PG, `POSTGRES_PASSWORD`, `x01-net` external, `docker.internal` → `host.docker.internal` |
| 2026-12-15 | v1.0 (решения) | Принято: TLS — два сценария (SSH-туннель на `localhost` для IP-теста; публичный домен + Let's Encrypt для продакшена); `WHISPER__TTL=600`; MS SQL после cutover — `docker stop` и резерв 7 дней (`.bak` + `mssql-data`); в этой итерации меняется только `DEPLOY_MANIFEST.md`, эксплуатационные файлы — в Known drift |
| 2026-12-18 | v1.0 (ревизии) | Модуль «Ревизия и остатки» (вариант B): идемпотентная миграция `migrate_revisions_stock.sql` (склад в ревизии, `UETR`, `seq_НомерРевизии`, nullable контрагенты и CHECK `Type = 5`, индексы, триггеры закрытого периода `51015`/`51016`, `vw_ОстаткиПоСкладам`, backfill `REV-AUD-A0..A4` на склад 1); API `/api/revisions` и `/api/stock`; UI `skladX01_v0` (`/revisions`, `/revisions/:code`, `/stock`) и печать `revision-sheet`; тесты backend/frontend; документация обновлена |
| 2026-12-18 | v1.0 (справка, `wsv3`) | Справка по операциям в `/help`: `7af6014` — поставщики и ссылки `/help#suppliers`; `958c3ee` — клиенты, сводка и ссылки `/help#clients` (ранее `7752c6e` — ревизии/остатки) |
| 2026-12-18 | v1.0 (контрагенты, `SkladNew`) | `efaf1c1`: миграции `migrate_counterparty_settings.sql` (+ read-only `preflight_counterparty_duplicates.sql`) и `migrate_roles.sql`; `create-tables.sql`/`create-indexes.sql` (28 таблиц, 60 индексов); API: `POST/PUT /api/clients`, `POST/PUT /api/suppliers` (админ всегда, кладовщик — только `POST` по флагу, `PUT` только админ; `409` на дубли `lower(btrim(...))`), `GET/PUT /api/counterparties/settings`, `GET /api/counterparties/permissions`, `POST /api/auth/login|logout`, `GET /api/auth/me`; аудит `Create/Update`; тесты `CounterpartyEndpointTests`; README обновлены |
| 2026-12-18 | v1.0 (контрагенты, `wsv3`) | `e1b5c6d`: страницы `/login`, `/admin/counterparties` (два переключателя «Разрешить кладовщику создавать поставщиков/клиентов»), кнопки «Новый клиент»/«Новый поставщик» и модальные формы, «Редактировать» в карточках только админу, скрытие кнопок по `/api/counterparties/permissions`, обработка `400/401/403/409`, тесты и README; справка `/help` обновлена |
| 2026-12-18 | v1.0 (пользователи, `SkladNew`) | `35d232c`: `IdentitySeedService` (роли, `admin`/`admin`, `manager`/`manager`, переопределение `SEED_ADMIN_*`/`SEED_MANAGER_*`, идемпотентность, `LogError` без падения старта), `IdentityOptions.Password` (минимум 4, остальные требования off), `EmployeeCardService` (авто-`Сотрудник`, опциональный `СотрудникId`), `UsersController`/`UserAdminService` (`/api/users`, смена роли, сброс пароля, блокировка через `LockoutEnd`), запреты self/last-admin (`400`), аудит `EntityType=User` с `EntityId=СотрудникId`; тесты `UserAdminTests`; README обновлены. **На проде сменить дефолтные пароли `admin`/`manager`** |
| 2026-12-18 | v1.0 (пользователи, `wsv3`) | `312aa08`: `/admin/users` (таблица, создание через `POST /api/users`, модальный сброс пароля, переключатели роли/статуса, запрет действий над собой), пункт «Пользователи» в меню только администратору, сервис `users.service.ts`, стили и тесты, справка `/help#users`, README |
| 2026-12-18 | v1.0 (права ревизий, `SkladNew`) | `5ef28de`: `RevisionController` и `StockController` — `[Authorize(Roles="Администратор,Кладовщик")]`, явные проверки staff (`401`/`403`), `Complete` — `[Authorize(Roles="Администратор")]` (`403` кладовщику, сообщение о закрытии периода); `AppRoles.AdminOrStorekeeper`; матрица прав и рефлексия атрибутов в `RevisionEndpointTests` (аноним/кладовщик/админ/неизвестная роль); README |
| 2026-12-18 | v1.0 (права ревизий, `wsv3`) | `8b2bf13`: `revision-page` проверяет роль через `AuthService`; кнопка «Завершить ревизию» у кладовщика `disabled` с подсказкой «Завершение ревизии и закрытие периода доступно только администратору», guard в `complete()`; обработка `401` на страницах ревизий/остатков (`accessErrorMessage`); справка `/help#revisions` о ролях, тесты (`revision-page`, `revisions-page`, `stock-page`, `help`) и README |
| 2026-12-19 | v1.0 (строгая авторизация, `SkladNew`) | `56439b7`: закрыты все контроллеры и SignalR-хаб по матрице: публичный белый список (`AuthController`, `HealthController`, `GET /api/llm/status`), staff-роли для склада/ревизий/контрагентов/номенклатуры/распознавания, только администратор для аудита, LLM, справочников, витрины, записи номенклатуры и фото; `AuthorizationMatrixTests` (298 тестов); `UseForwardedHeaders` за Caddy, Swagger только Development; README обновлён |
| 2026-12-19 | v1.0 (строгая авторизация, `wsv3`) | `4b9b915`: `AuthStateService`, `AuthService.ensureLoaded()`, `authGuard`/`adminGuard`, `401`-интерцептор с `returnUrl` и проверкой внутреннего пути, скрытие рабочих ссылок без входа и всего меню «Админ» без роли администратора; публичны только `/login` и `/help`; тесты guard/interceptor/меню/справки; README обновлён |
| 2026-12-19 | v1.0 (миграция PG) | `migrate_from_mssql.py`/`verify_migration.py` обновлены под 28 таблиц: PG-only `НастройкиКонтрагентов` (singleton `Id=1`) и колонки `Ревизия.СкладId/UETR/Comment`, хеши по общим колонкам, проверка `seq_НомерРевизии`; скрипты синхронизированы с `/mnt/developer/postgres-dev/` (копировать на сервер в `/mnt/data/x01-platform/migrate/`) |
| 2026-12-21 | v1.0 (SEO, `wsv3`) | Витрина `x01`: title/description/OpenGraph/canonical, JSON-LD (`Organization`/`FurnitureStore`, `SoftwareApplication`, `Product`/`Offer`), SSR-маршруты `/robots.txt` и динамический `/sitemap.xml`, runtime-профиль ниши `SEO_PROFILE_PATH` (`seo-profile.default.json`, `seo-profile.example.json`) и `GET /api/seo-profile`; `skladX01_v0`: `noindex, nofollow`, `robots.txt`, описание платформы на `/login`; манифест дополнен `PUBLIC_ORIGIN` и `SEO_PROFILE_PATH` |
| 2026-12-21 | v1.0 (SEO-профиль клиента) | Шаблон `wsv3/apps/x01/seo-profile.example.json` с примерами для корпусной мебели, ламината, мягкой мебели, фурнитуры/столешниц; в манифест добавлен § 6.1 «Настройка SEO и специализации витрины под клиента (PUBLIC_ORIGIN + SEO_PROFILE_PATH)»: путь `/mnt/data/x01-platform/clients/client_<id>/seo-profile.json`, монтирование в `x01-ssr` как `/app/config/seo-profile.json`, шпаргалка `schemaOrgType` |
| — | v1.0 (переход) | Ожидает выполнения § 9; после приёмки обновить статус и § 2 |
| — | v1.1 | `[PLANNED]` Identity |
| — | v1.2 | `[PLANNED]` Mail |

---

**Проверка копий:**

```bash
diff -q /mnt/developer/_hubx01/DEPLOY_MANIFEST.md \
        /mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/DEPLOY_MANIFEST.md
sha256sum /mnt/developer/_hubx01/DEPLOY_MANIFEST.md \
          /mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/DEPLOY_MANIFEST.md
```
