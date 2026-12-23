# SkladApi — бэкенд склада

ASP.NET Core Web API для приложения «Склад»: клиенты, поставщики, склад,
документы, деньги, аудит, распознавание накладных и настройки LLM.
Данные — в PostgreSQL 17 + pgvector: `sklad_v4_1` (склад, порт DDL `Sklad_v4.1.1`) и `sklad_v1_hr` (кадры / Identity).

## Состав решения

Решение — `SkladX01/SkladX01.sln`:

| Проект | Что внутри |
|--------|------------|
| `SkladApi` | Web API: `Program.cs`, DI, Identity, Swagger, контроллеры |
| `SkladDB` | `SkladContext`, 11 EF-моделей `Sklad_v4.1.1`, `IAuditable`, `ICurrentUserService` |
| `HRDB` | ASP.NET Identity, `ApplicationUser`, `Сотрудник`, `HRContext` (схема — `../db/pg_sklad_v1_hr`) |
| `EmailService` | SMTP-отправка на MailKit, `EmailSettings`, `IEmailSender` |

`HRDB` зависит только от EF Core и Identity; `SkladDB` от Identity не зависит —
текущего пользователя для аудита отдаёт `ICurrentUserService`, реализация
которого живёт в `SkladApi`.

Пакеты: `Npgsql.EntityFrameworkCore.PostgreSQL` 10.0.4,
`Pgvector.EntityFrameworkCore` 0.3.0 + `Pgvector` 0.3.2 (в `SkladDB`/`SkladApi`),
`Microsoft.EntityFrameworkCore` 10.0.16,
`Microsoft.AspNetCore.Identity.EntityFrameworkCore` 10.0.16 (в `HRDB`),
`Dapper` 2.1.100 (в `SkladDB`), `MailKit` 4.18.2 (в `EmailService`),
`Swashbuckle.AspNetCore` 11.0.1, `Microsoft.Extensions.Http.Resilience` 10.11.1
(Polly v8). Версия `dotnet-ef` 10.0.16 закреплена в
`SkladX01/.config/dotnet-tools.json`.

## Запуск

Нужен .NET SDK 10 (`net10.0`) и PostgreSQL 17 с расширением `pgvector`
(локальный стенд — `/mnt/developer/postgres-dev/`, контейнер `x01-postgres-dev`,
порты 5432). Строки подключения **не коммитятся**: `appsettings.json`
в `.gitignore`, реальные значения — в User Secrets; `appsettings.Development.json`
содержит локальные строки на `127.0.0.1:5432` (роль `app_client1`).

```bash
cd SkladNew/SkladX01/SkladApi

# один раз: строки подключения в User Secrets
dotnet user-secrets init
dotnet user-secrets set "ConnectionStrings:SkladDb" \
  "Host=127.0.0.1;Port=5432;Database=sklad_v4_1;Username=app_client1;Password=<пароль>"
dotnet user-secrets set "ConnectionStrings:HRDb" \
  "Host=127.0.0.1;Port=5432;Database=sklad_v1_hr;Username=app_client1;Password=<пароль>"

# сборка и запуск
cd ..
dotnet build
dotnet run --project SkladApi
```

Swagger: <http://localhost:5240/swagger/index.html>.

Если строк подключения нет, приложение падает с понятным сообщением, а не
пытается подключиться к `localhost`.

> Для локального PostgreSQL указывайте `Host=127.0.0.1;Port=5432`. Схема БД
> накатывается скриптами `../db/pg_sklad_v4_1` и `../db/pg_sklad_v1_hr`
> (см. `../README.md` и `/mnt/developer/postgres-dev/README.md`).

## Сборка и тесты

```bash
cd SkladNew/SkladX01
dotnet build SkladX01.sln
dotnet test  SkladX01.sln --no-build
```

Тесты — `SkladApi.Tests` и `ShopApi.Tests`.

Запуск API и быстрые проверки:

```bash
cd SkladNew/SkladX01/SkladApi && dotnet run   # http://localhost:5240
curl -s 'http://localhost:5240/api/clients?sort=id&dir=asc' | head -c 200
curl -s 'http://localhost:5240/api/clients/33/marks'
curl -s 'http://localhost:5240/api/llm/status'

# бенчмарк распознавания: 18 фраз × 3 модели (нужен доступ к Ollama)
python3 /mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/scripts/bench-voice.py
```

## Конфигурация

- `appsettings.json` в `.gitignore`; шаблон всех ключей — `appsettings.example.json`.
- Секции: `ConnectionStrings`, `Ollama`, `DeepSeek`, `AiRouter`,
  `EmbeddingBackfill`, `Whisper`, `EmailSettings`.
- Настройки LLM, заданные из админки, хранятся в `llm-settings.json` (тоже в
  `.gitignore`, может содержать API-ключ). Файл подключается последним и имеет
  наивысший приоритет — перекрывает `appsettings.json`, переменные окружения
  (например, `Ollama__Enabled`) и аргументы командной строки.

## Офлайн-режим и локальная модель (Ollama)

Приложение умеет работать без интернета и без узла Ollama на `ks34`:
PostgreSQL и X-01 Whisper локальные, а распознавание накладных отключается одним флагом.
Векторный поиск номенклатуры живёт отдельно — на своём узле эмбеддингов.

Конфигурация Ollama лежит в `appsettings.json` (секция `Ollama`) и читается
через `IOptionsMonitor<OllamaSettings>`:

```json
"Ollama": {
  "Enabled": true,
  "BaseUrl": "http://10.42.0.100:11434",
  "Model": "gemma4:e4b",
  "TimeoutSeconds": 90
}
```

`Ollama:Enabled` — переключатель **генерации**. При `false`:

- фасады `SwitchableLocalAiProvider` и `SwitchableLocalNodeHealthProbe`
  не вызывают Ollama и не ходят в сеть;
- `POST /api/recognition/parse` отвечает `503`, только если выключены **и**
  локальная, и облачная модель; при выключенной локальной запрос уходит в
  DeepSeek.

Клиенты, поставщики, склад, документы, деньги и аудит работают как обычно.

Выключить модель на этой машине:

```bash
cd SkladNew/SkladX01/SkladApi
dotnet user-secrets set "Ollama:Enabled" "false"
```

Включить обратно (нужен доступный узел Ollama):

```bash
dotnet user-secrets set "Ollama:Enabled" "true"
dotnet user-secrets set "Ollama:BaseUrl" "http://10.42.0.100:11434"
```

Облачный fallback DeepSeek тоже требует интернета, поэтому по умолчанию
выключен (`DeepSeek:Enabled = false`), включается вместе с `DeepSeek:ApiKey`.

### Эмбеддинги (отдельный узел, bge-m3)

Эмбеддинги вынесены в отдельную секцию `Embedding` и отдельный узел Ollama:

```json
"Embedding": {
  "Enabled": true,
  "BaseUrl": "http://bge-m3:11434",
  "Model": "bge-m3",
  "TimeoutSeconds": 30,
  "Dimensions": 1024
}
```

Имя секции — **`Embedding`** (единственное число), как в
`appsettings.Production.json` клиента. `Enabled` и `TimeoutSeconds` можно не
задавать: по умолчанию `true` и `30`.

Они **не зависят от `Ollama:Enabled`**: выключение локальной генерации не
отключает векторный поиск. При `Embedding:Enabled=false` или недоступном узле
фасад `SwitchableEmbeddingService` не ходит в сеть, а `GET /api/nomenclature/search`
и `/candidates` прозрачно уходят в лексический fallback: сначала поиск по всей
фразе, затем по отдельным словам (`шайба`, `цинк`, `10`), ранжирование —
Левенштейн + доля найденных слов. Поэтому строка из накладной («Шайба цинк 10
ГОСТ 11371-78») всё равно получает варианты, а не пустой селект. Фоновый
`EmbeddingBackfillService` при этом пропускает циклы.

Модель `bge-m3` даёт вектор из 1024 чисел (`vector(1024)` в PostgreSQL + pgvector).
Поиск кандидатов идёт через `Pgvector.Vector` и нативный оператор `<=>` (cosine
distance) по HNSW-индексу `IX_Номенклатура_Вектор_HNSW`; в C# векторы передаются
как `Pgvector.Vector`, а покрытие считается по `vector_dims("Вектор")`. При смене
модели или размерности старые векторы перестают попадать в выборку
(`vector_dims <> Embedding:Dimensions`) и пересобираются кнопкой
«Пересобрать векторы» в админке (`POST /api/nomenclature/embeddings/rebuild`)
или фоном. Состояние узла и покрытие — `GET /api/nomenclature/embeddings/status`.

**Деплой (эта машина).** Инфраструктура лежит вне git-репозитория:

| Что | Файл / путь |
|---|---|
| `bge-m3` (dev) | `/mnt/developer/bge-m3/docker-compose.yml` — сеть `shop-network`, порт только на loopback, данные `/mnt/developer/ollama_bge_data` |
| `bge-m3` (прод) | `/mnt/developer/bge-m3/docker-compose.release.yml` — сеть `saas-net`, 8 параллельных запросов, данные `/mnt/data/ollama_bge_data` |
| PostgreSQL (dev) | `/mnt/developer/postgres-dev/docker-compose.yml` — контейнер `x01-postgres-dev` (PostgreSQL 17 + pgvector), базы `sklad_v4_1` / `sklad_v1_hr`, роль `app_client1` |
| MS SQL (источник данных) | `/mnt/developer/mssql-dev/docker-compose.yml` — контейнер `mssql_dev`; используется только для переноса данных |

Модель `bge-m3` уже загружена в том, `ollama pull` после обычного перезапуска не
нужен. Из хоста узел доступен как `http://127.0.0.1:11434`, из контейнеров —
`http://bge-m3:11434` (контейнер API должен быть в `shop-network`).

**Важно для dev:** `llm-settings.json` имеет приоритет над переменными окружения.
Если SkladApi запущен на хосте (`dotnet run`), в `Embedding:BaseUrl` должен быть
`http://127.0.0.1:11434` — имя `bge-m3` с хоста не резолвится. В `llm-settings.json`
такой адрес и записан; после сохранения настроек из админки проверьте поле
«Адрес узла эмбеддингов» — при `http://bge-m3:11434` на хосте `embeddings/status`
покажет `nodeAvailable: false`, и кандидаты будут только лексическими.

PostgreSQL: приложение ходит под ролью `app_client1` (без суперпользователя);
пароль — в `/mnt/developer/postgres-dev/.env`, строка подключения приложения —
**только в user-secrets** (`dotnet user-secrets list`); в
`appsettings.Development.json` её нет, чтобы пароль не попадал в git.
Подробности стенда и переноса данных — `/mnt/developer/postgres-dev/README.md`.

Таймауты генерации берутся из настроек: у Ollama — `AddTimeout(TimeoutSeconds)`,
у DeepSeek — попытка `TimeoutSeconds`, весь запрос с учётом одного ретрая —
`TimeoutSeconds * 2` (диапазон 5–300).

## Управление LLM из админки (API)

Настройки меняются из UI (`Админ → LLM`) и применяются без перезапуска:
`PUT` пишет `llm-settings.json` и перечитывает конфигурацию.

| Метод | Назначение |
|---|---|
| `GET /api/llm/status` | снимок: локальная модель, облако, интернет, `state` |
| `GET /api/llm/settings` | эффективные настройки (API-ключ наружу не отдаётся) |
| `PUT /api/llm/settings` | сохранить настройки и перечитать конфигурацию |
| `POST /api/llm/test` | принудительная проверка связи |

`state` принимает значения `local`, `cloud`, `internet`, `offline`, `disabled`.
Статус кешируется на 10 секунд; интернет проверяется по адресу
`DeepSeek:BaseUrl` (при пустом — по `https://api.deepseek.com`), любой
HTTP-ответ считается признаком доступной сети.

Изменения настроек пишутся в журнал аудита (`EntityType=LlmSettings`,
`Action=Update`), API-ключ в аудит не попадает.

Описание UI-индикатора и страницы «Админ → LLM» — в документации фронтенда
`/mnt/developer/wsv3/README.md`.

## Identity и схема БД

Обе базы управляются SQL-скриптами PostgreSQL, а не EF-миграциями:

```bash
# схема основной БД: таблицы → индексы (включая HNSW) → триггеры → представления
psql -d sklad_v4_1 -f ../db/pg_sklad_v4_1/create-tables.sql
psql -d sklad_v4_1 -f ../db/pg_sklad_v4_1/create-indexes.sql
psql -d sklad_v4_1 -f ../db/pg_sklad_v4_1/create-triggers.sql
psql -d sklad_v4_1 -f ../db/pg_sklad_v4_1/create-views.sql

# схема HR/Identity
psql -d sklad_v1_hr -f ../db/pg_sklad_v1_hr/create-tables.sql
psql -d sklad_v1_hr -f ../db/pg_sklad_v1_hr/create-indexes.sql
psql -d sklad_v1_hr -f ../db/pg_sklad_v1_hr/create-identity-tables.sql
```

Старые SQL Server-миграции `HRDB/Data/Migrations` удалены: таблицы Identity
`sklad_v1_hr` созданы скриптом `create-identity-tables.sql` (история
`__EFMigrationsHistory` сохранена). `SkladContext` и `HRContext` работают через
`UseNpgsql(..., o => o.UseVector())`. Скрипты и описание БД — в
`../db/pg_sklad_v4_1`, `../db/pg_sklad_v1_hr` и `../README.md`.

### Аутентификация и права контрагентов

Вход — cookie ASP.NET Identity (`POST /api/auth/login`,
`POST /api/auth/logout`, `GET /api/auth/me`). Роли в `AspNetRoles` создаёт
идемпотентный `db/pg_sklad_v1_hr/migrate_roles.sql`: `Администратор` и
`Кладовщик`. Для `/api/*` анонимный запрос получает `401`, нехватка прав —
`403` (без HTML-редиректа). Публичный белый список строгий: только
`POST /api/auth/login`, `POST /api/auth/logout`, `GET /api/auth/me`,
`GET /api/health` и `GET /api/llm/status`; остальные действия требуют входа.

| Область | Администратор | Кладовщик | Аноним |
|---|---|---|---|
| Клиенты, поставщики, сделки, накладные, приходы, платежи | да | да (редактирование карточек — `403`) | `401` |
| Ревизии и остатки (`/api/revisions`, `/api/stock`) | да | да; завершение ревизии — `403` | `401` |
| Номенклатура (поиск/чтение), распознавание, склады | да | да | `401` |
| Номенклатура: создание/изменение, эмбеддинги, `/admin`, фото | да | `403` | `401` |
| `GET /api/counterparties/permissions` | да | да | `401` |
| `GET/PUT /api/counterparties/settings` | да | `403` | `401` |
| Пользователи, справочники `/api/references`, LLM settings/test | да | `403` | `401` |
| Аудит `/api/audit`, витрина `/api/storefront*` | да | `403` | `401` |
| `AuthController`, `HealthController`, `GET /api/llm/status` | да | да | да |
| SignalR `/hubs/parsing` | да | да | отклоняется |

Для контрагентов действуют дополнительные правила по флагам:

| Действие | Администратор | Кладовщик |
|---|---|---|
| Создать клиента (`POST /api/clients`) | всегда | по флагу `РазрешитьКлиентов` |
| Создать поставщика (`POST /api/suppliers`) | всегда | по флагу `РазрешитьПоставщиков` |
| Редактировать карточки (`PUT`) | всегда | `403` |
| Настройки (`GET/PUT /api/counterparties/settings`) | да | `403` |

За Caddy включены `UseForwardedHeaders` (`X-Forwarded-For/Proto`) — для
корректного HTTPS-редиректа и Secure-cookie; Swagger включается только в
Development. Тест-рефлексия `AuthorizationMatrixTests` проверяет, что каждое
действие контроллера явно отнесено к белому списку, staff или администратору.

Оба флага хранятся в singleton-таблице `НастройкиКонтрагентов` основной БД
(`Id = 1`) и по умолчанию **включены**. Эффективные права для UI отдаёт
`GET /api/counterparties/permissions`. Изменения карточек и настроек пишутся
в `AuditLog` (`Client`, `Supplier`, `CounterpartySettings`; `Create`/`Update`).
Запись карточек идёт через EF Core с проверкой дублей без учёта регистра и
пробелов (`409` по предварительной проверке и по индексам
`UX_*_CI`); ошибки CHECK/длины — `400`.

### Seed ролей и учётных записей при старте

`IdentitySeedService` выполняется при каждом старте `SkladApi` (после
`builder.Build()`, до `app.Run()`) и идемпотентно:

- создаёт роли `Администратор` (`role-administrator`) и `Кладовщик`
  (`role-storekeeper`), если их нет;
- если нет ни одного пользователя с ролью `Администратор` — создаёт `admin`
  с паролем `admin`; логин/пароль/email можно переопределить переменными
  `SEED_ADMIN_USERNAME`, `SEED_ADMIN_PASSWORD`, `SEED_ADMIN_EMAIL`;
- если нет ни одного пользователя с ролью `Кладовщик` — создаёт `manager`
  с паролем `manager`; переопределение — `SEED_MANAGER_USERNAME`,
  `SEED_MANAGER_PASSWORD`, `SEED_MANAGER_EMAIL`;
- повторный запуск не перезаписывает пароли и не создаёт дублей: если
  пользователь с ролью уже есть (даже со сменённым паролем или заблокированный),
  seed ничего не делает;
- ошибки seed (например, невалидный пароль или занятый логин) пишутся в лог
  (`LogError`), старт API не прерывается;
- для новой учётки автоматически создаётся карточка `Сотрудник` в HRDB
  (специальность «Кладовщик» для кладовщика, иначе первая доступная).

Парольная политика Identity задана явно: `RequiredLength = 4`, остальные
требования (цифра, регистр, спецсимвол) отключены. На проде после первого входа
пароли `admin`/`manager` необходимо сменить (или снять пароль seed-переменных
из окружения): `SEED_ADMIN_PASSWORD` и `SEED_MANAGER_PASSWORD` — только в
`.env`/секретах контейнера, в git не попадают.

## Основные группы API

| Маршрут | Назначение |
|---|---|
| `/api/health` | диагностика подключения к PostgreSQL и расширения `vector` |
| `/api/clients` | клиенты, сделки, накладные, платежи, возвраты |
| `/api/suppliers` | поставщики, сделки, приходы, выплаты, возвраты |
| `/api/nomenclature` | номенклатура, поиск, кандидаты, эмбеддинги |
| `/api/references` | справочники: типы, группы, виды номенклатуры |
| `/api/warehouses` | склады |
| `/api/revisions` | ревизии: черновики, ведомость, пересчёт, проведение |
| `/api/stock` | остатки по складам (`Приход − Расход`) |
| `/api/invoice` | разбор продиктованного/введённого текста накладной |
| `/api/recognition` | распознавание накладной по фото и/или аудио |
| `/api/audit` | журнал аудита |
| `/api/storefront` | витрина веб-магазина (номенклатура) |
| `/api/llm` | статус и настройки LLM |
| `/api/auth` | вход/выход/текущий пользователь (cookie Identity) |
| `/api/users` | управление пользователями и ролями HRDB (только администратор) |
| `/api/counterparties` | права пользователя и настройки доступа к контрагентам |

## Маршруты API

### Клиенты и сделки

```text
GET  /api/clients?phone=&alias=&city=&q=&sort=&dir=&activeOnly=
POST /api/clients                                    { "псевдоним", "фио", "телефон", "город", "пределКредита"?, "активен"? } (201)
GET  /api/clients/{id}
PUT  /api/clients/{id:int}                           то же тело, только администратор (200)
GET  /api/clients/{id}/summary
GET  /api/clients/{id}/marks
POST /api/clients/{id}/marks                         { "номер"?: string, "дата"?: ISO, "комментарий"?: string }
POST /api/clients/{id}/deals                         алиас /marks, тело то же
GET  /api/clients/marks/{dealId:guid}/products
POST /api/clients/marks/{dealId:guid}/products       { "дата"?, "комментарий"?, "строки": [...] }
GET  /api/clients/marks/{dealId:guid}/payments
POST /api/clients/marks/{dealId:guid}/payments       { "сумма", "дата"?, "способОплаты"?, "номерДокумента"?, "комментарий"? }
GET  /api/clients/marks/{dealId:guid}/products/{id:int}/rows
PUT  /api/clients/marks/{dealId:guid}/products/{id:int}   { "строки": [{ "id", "количество", "цена" }] }
PUT  /api/clients/marks/{dealId:guid}/payments/{id:int}   { "сумма": number }
DELETE /api/clients/marks/{dealId:guid}/products/{id:int}
DELETE /api/clients/marks/{dealId:guid}/payments/{id:int}
POST /api/clients/voice-search                       { "rawText": "..." }
```

`id` сделки — **Guid** (`Сделка.КодСделки`), в URL параметр называется `dealId`.
Номер `НомерСделки` (`R-000151`) выдаёт последовательность `seq_НомерСделки`
через DEFAULT — в запросе его не передают. Неизвестный клиент в `POST` даёт 404.

При создании сделки `номер` необязателен: пустое значение или пробелы — номер
выдаёт DEFAULT. Явный номер до 20 символов сохраняется как есть, но форматы
`R-\d{6}` и `P-\d{6}` зарезервированы за автогенерацией — на ручной ввод API
отвечает 400. Дубликат номера (уникальный индекс) — 409, комментарий длиннее
500 символов — 400. Маршруты `/marks` и `/deals` полностью равнозначны.

`GET .../products/{id}/rows` отдаёт строки расходной накладной с `единица`
(сокращение из `dbo.ЕдИзмерения` через `LEFT JOIN`) — поле нужно печатной форме.
Для возвратов (`Type = 6`, номер с префиксом `В-`) количество и сумма приходят
отрицательными, как хранятся в БД; печатная форма приводит их к положительным.

### Поставщики

```text
GET    /api/suppliers?...
POST   /api/suppliers                                { "название", "город"?, "телефон"? } (201)
GET    /api/suppliers/{id:int}
PUT    /api/suppliers/{id:int}                       то же тело, только администратор (200)
GET    /api/suppliers/{id:int}/summary
GET    /api/suppliers/{id:int}/deals
POST   /api/suppliers/{id:int}/deals                { "номер"?: string, "дата"?: ISO, "комментарий"?: string }
GET    /api/suppliers/deals/{dealId:guid}/products
GET    /api/suppliers/deals/{dealId:guid}/payments
POST   /api/suppliers/deals/{dealId:guid}/receipts           приход (dbo.Приход, Type=1; возврат — Type=6, префикс ВП-)
POST   /api/suppliers/deals/{dealId:guid}/payments           выплата (OperationType=2; возврат от поставщика — 1)
GET    /api/suppliers/deals/{dealId:guid}/receipts/{receiptId:guid}/rows
PUT    /api/suppliers/deals/{dealId:guid}/receipts/{receiptId:guid}
PUT    /api/suppliers/deals/{dealId:guid}/payments/{id:int}
DELETE /api/suppliers/deals/{dealId:guid}/receipts/{receiptId:guid}
DELETE /api/suppliers/deals/{dealId:guid}/payments/{id:int}
```

`GET .../receipts/{receiptId}/rows` отдаёт строки прихода с `единица`
(сокращение из `dbo.ЕдИзмерения`) — это поле нужно печатной накладной.
Для возвратных приходов (`Type = 6`) количество и сумма приходят
отрицательными, как хранятся в БД.

`POST /api/suppliers/{id}/deals` создаёт сделку поставщика. Номер `P-000151`
выдаёт последовательность `seq_НомерСделкиПоставщика`; правила для явного номера
те же, что у клиента: до 20 символов, форматы `R-\d{6}` и `P-\d{6}`
зарезервированы (400), дубликат — 409, неизвестный поставщик — 404. Ответ `201`
содержит `id`, `номер`, `долг: 0` и `комментарий`.

### Пользователи и доступ к контрагентам

```text
POST /api/auth/login                                 { "логин": string, "пароль": string } → 200 { id, имя, роли }
POST /api/auth/logout                                выход (cookie), 204
GET  /api/auth/me                                    текущий пользователь { id, имя, роли } или 401
GET  /api/users                                      список пользователей с ролями и блокировкой (только админ)
POST /api/users                                      { "логин", "email"?, "пароль", "роль", "фио"?, "сотрудникId"? } (201)
PUT  /api/users/{id}/role                            { "роль": "Администратор"|"Кладовщик" }
POST /api/users/{id}/reset-password                  { "новыйПароль": string }
PUT  /api/users/{id}/status                          { "заблокирован": boolean }
GET  /api/counterparties/permissions                 права текущего пользователя (401 без входа)
GET  /api/counterparties/settings                    { разрешитьКлиентов, разрешитьПоставщиков } (только админ)
PUT  /api/counterparties/settings                    оба флага обязательны (только админ)
```

`UsersController` закрыт `[Authorize(Roles = "Администратор")]`: без входа
`401`, кладовщику/другой роли — `403`. `id` пользователя — строка
(`AspNetUsers.Id`). Создание (`POST /api/users`) проверяет логин/email/роль,
пароль валидирует `UserManager` (минимум 4 символа), при отсутствии
`сотрудникId` создаёт карточку `Сотрудник` в HRDB (специальность по роли или
первая доступная); если передан `сотрудникId` — привязывает существующего
свободного сотрудника. Дубли логина/email или занятый сотрудник — `409`.

Ограничения смены роли/статуса: нельзя снять роль `Администратор` с самого
себя и с последнего администратора в базе (`400`), нельзя заблокировать самого
себя (`400`). Блокировка выставляет `LockoutEnabled = true` и
`LockoutEnd = now + 100 лет` (новый вход запрещён; security stamp обновляется);
разблокировка сбрасывает `LockoutEnd` и счётчик неудачных попыток.

Все операции с пользователями пишутся в `AuditLog`: `EntityType = User`,
`EntityId = СотрудникId` (`bigint`), `Action = Create` (создание/seed) или
`Update` (смена роли, сброс пароля, блокировка), в `OldData`/`NewData` —
`userId`, `login`/`userName`, `email`, `roles`/`role`,
`blocked`/`lockoutEnd`, `employeeId`; пароли и `PasswordHash` не пишутся.
`GET /api/audit/user/{сотрудникId}` поддерживается наряду с другими типами.

`ПраваКонтрагентовDto`: `администратор`, `кладовщик`,
`можноСоздаватьКлиентов`, `можноСоздаватьПоставщиков`,
`можноРедактироватьКлиентов`, `можноРедактироватьПоставщиков`.
Карточка возвращается в формате `КлиентDto` / `ПоставщикDto`.
Создание: `201` + `Location`; неверные/пустые поля и длины — `400`;
дубликат без учёта регистра — `409`; нет входа — `401`; нет права — `403`;
`PUT` несуществующего id — `404`. Тела валидируются до записи: псевдоним
≤ 50, ФИО ≤ 200, телефон ≤ 36, город ≤ 100, `пределКредита` 0…`9999999999999999.99`
(не более 2 знаков после запятой), название поставщика ≤ 100; город и
телефон поставщика необязательны (пустое → `null`). Пробелы по краям и
повторяющиеся пробелы нормализуются.

### Ревизии и остатки

Модуль «Ревизия и остатки» (вариант B: 1 ревизия = 1 склад, проведение
создаёт корректирующие движения `Type = 5` с общим `UETR` ревизии).
Остаток всегда равен `SUM(Приход.Quantity) − SUM(Расход.Quantity)` по складу
и номенклатуре.

**Права доступа.** Все эндпоинты `/api/revisions` и `/api/stock` требуют
аутентификации: `[Authorize(Roles = "Администратор,Кладовщик")]`, аноним
получает `401`, неизвестная роль — `403`. Чтение ревизий/остатков, создание
черновика, печать ведомости, ввод фактических данных (`PATCH .../lines/{id}`),
добавление/удаление строки, пересчёт (`POST .../refresh`) доступны обеим
ролям. Завершение (проведение) ревизии и закрытие периода
(`POST /api/revisions/{code}/complete`) имеет дополнительный
`[Authorize(Roles = "Администратор")]`: кладовщик получает `403`, аноним —
`401`. Отдельного удаления ревизии-черновика в API нет; удаление строки
ведомости (`DELETE .../lines/{lineId}`) относится к редактированию черновика
и доступно обеим ролям.

```text
GET    /api/revisions?warehouseId=&status=
GET    /api/revisions/{code}
POST   /api/revisions                               { "warehouseIds": [1,2], "dateEnd"?: "YYYY-MM-DD", "comment"?: string }
POST   /api/revisions/{code}/lines                  { "номенклатураId": 5, "comment"?: string }
PATCH  /api/revisions/{code}/lines/{lineId:int}     { "actualValue": number, "comment"?: string }
DELETE /api/revisions/{code}/lines/{lineId:int}
POST   /api/revisions/{code}/refresh
POST   /api/revisions/{code}/complete

GET    /api/stock?warehouseId=1&q=&includeZero=false
```

- **Создание.** `POST /api/revisions` принимает список `warehouseIds` и создаёт
  по одному черновику на склад (ответ `201` — массив). Код генерируется
  последовательностью `seq_НомерРевизии`: `REV-YYYYMMDD-NNNN` (дата — `DateEnd`).
  `DateStart = DateEnd` (одномоментная ревизия), по умолчанию — сегодня;
  `DateEnd` позже `now() + 1 мин` → `400`, пустой/повторяющийся список складов
  или неизвестный склад → `400`, комментарий длиннее 1000 символов → `400`.
  Черновик заполняет `Расхождение` (`Type = 4`) только позициями с ненулевым
  остатком на `DateEnd` (дата движения трактуется в UTC:
  `("Date" AT TIME ZONE 'UTC')::date`), `ActualValue = AccountingValue`.
- **Статусы:** `1` — черновик, `2` — в работе, `3` — завершена, `4` — отменена.
  Строки и пересчёт доступны только для `1`/`2`; для `3`/`4` — `409`.
- **Ведомость.** `POST .../lines` добавляет позицию с текущим остатком
  (`ActualValue = AccountingValue`); дубль номенклатуры в ревизии → `409`,
  неизвестная номенклатура → `400`. `PATCH` меняет факт и примечание
  (`ActualValue`, `Comment`), `DELETE` удаляет строку; `Delta` вычисляется БД
  как `ActualValue − AccountingValue`.
- **Пересчёт.** `POST .../refresh` заново считает остатки на `DateEnd`,
  обновляет `AccountingValue` существующих строк и добавляет появившиеся
  ненулевые позиции; введённые фактические значения не меняются.
- **Проведение.** `POST .../complete` заново сверяет текущие остатки с
  `AccountingValue`. Если остаток изменился или появилась позиция вне
  ведомости — `409 { "error", "details": [...] }`, нужно вызвать `refresh` и
  проверить факт. Иначе для строк с `Delta ≠ 0` создаются `Приход`
  (`Delta > 0`) или `Расход` (`Delta < 0`, `Quantity = ABS(Delta)`) с
  `Type = 5`, общим `UETR` ревизии, `Date = DateEnd 00:00 UTC`, `Price = Sum = 0`,
  без контрагента/сделки/накладной; ревизия получает `Status = 3`. Повторное
  проведение → `409`. Ответ: `{ code, status, receiptsCreated, issuesCreated,
  zeroDeltaLines }`.
- **Закрытый период.** Триггеры `TR_Приход_ЗакрытыйПериод` /
  `TR_Расход_ЗакрытыйПериод` запрещают INSERT/UPDATE/DELETE движений по складу
  с датой (UTC) не позже `DateEnd` завершённой ревизии (`Status = 3`) — ошибка
  `51015`, API отдаёт `400`. Проводки `Type = 5` незавершённой собственной
  ревизии того же склада пропускаются. Удаление завершённой ревизии с
  проводками блокирует `TR_Ревизия_Удаление` (`51016` → `400`).
- **Остатки.** `GET /api/stock` читает `vw_ОстаткиПоСкладам`, по умолчанию
  скрывает нулевые остатки (`includeZero=true` — показать все), `q` ищет
  `ILIKE` по коду и названию, неизвестный склад → `404`. Закрытые
  (нулевые) остатки прошлых движений не отбрасываются; отрицательный остаток
  возможен, если расходы превысили приходы.
- **Миграция БД.** Изменения схемы (колонки `Ревизия.СкладId`/`UETR`/`Comment`,
  nullable контрагенты, CHECK `Type = 5`, индексы, триггеры `51015`/`51016`,
  `vw_ОстаткиПоСкладам`, backfill исторических `REV-AUD-A0..A4` на склад 1)
  для уже развёрнутой базы применяются идемпотентным
  `db/pg_sklad_v4_1/migrate_revisions_stock.sql`; в `create-*.sql` они уже
  включены. Печать ведомости — на фронтенде (`revision-sheet`).

### Номенклатура и справочники

```text
GET  /api/nomenclature?q=&limit=                       активная номенклатура
GET  /api/nomenclature/quick-search?q=&limit=          SQL LIKE, без Ollama
GET  /api/nomenclature/references
GET  /api/nomenclature/next-code                       следующий свободный код НМ-00042
GET  /api/nomenclature/{id:int}                        полная карточка для админки
PUT  /api/nomenclature/{id:int}                        полное сохранение карточки + характеристики
GET  /api/nomenclature/{id:int}/photo                  ссылка на складское фото
POST /api/nomenclature/{id:int}/photo                  загрузка/замена складского фото
DELETE /api/nomenclature/{id:int}/photo                удаление складского фото
GET  /api/nomenclature/admin?статусВитрины=            список + статусы витрины
GET  /api/nomenclature/{id:int}/last-price?supplierId= последняя закупка: свой поставщик → любой → карточка
GET  /api/nomenclature/kinds/{видId:int}/characteristics
GET  /api/nomenclature/candidates?q=&limit=            косинус Ollama + Левенштейн
POST /api/nomenclature/candidates/batch                кандидаты сразу для N позиций
POST /api/nomenclature                                 создание (400 — валидация, 409 — дубль кода)
POST /api/nomenclature/embeddings/rebuild              пересчёт векторов
GET  /api/references/{types|groups|kinds}
```

Два разных поиска номенклатуры: **клавиатура** → `quick-search` (LIKE по
`Код/Артикул/Название`, `LIMIT 15`, без ИИ); **голос** → `candidates` (вектор +
Левенштейн для опечаток и синонимов).

### Прочее

```text
GET  /api/health
GET  /api/audit/{entityType}/{entityId}?limit=50       invoice | payment | supplier-invoice | supplier-payment | llm
POST /api/recognition/parse                             multipart: image и/или text (+ audio — устаревший канал)
POST /api/recognition/parse-async                       multipart: image + text + connectionId → 202 { jobId }; SignalR /hubs/parsing
GET  /api/warehouses
GET  /api/storefront/categories                         плоский список в порядке дерева (уровни, счётчики)
GET  /api/storefront/categories/{id:int}                одна категория
POST /api/storefront/categories                         создать корневую/дочернюю (409 — slug или группа заняты)
PUT  /api/storefront/categories/{id:int}                изменить (цикл родителя → 400)
DELETE /api/storefront/categories/{id:int}              только без детей и товаров (иначе 409)
PATCH /api/storefront/categories/{id:int}/visibility    показывать/скрыть
PATCH /api/storefront/categories/{id:int}/move          {"направление":"вверх"|"вниз"}, нормализация порядка
POST /api/storefront/categories/{id:int}/image          обложка категории (multipart file)
DELETE /api/storefront/categories/{id:int}/image        удалить обложку и файл
GET  /api/storefront/categories/slug-suggestion?title=&excludeId=  уникальный slug категории
GET  /api/storefront/products/{id:int}                  витринное представление (+ категория и автокатегория)
PUT  /api/storefront/products/{id:int}                  публикация, ЧПУ, тексты, SEO, атрибуты, категория
GET  /api/storefront/slug-suggestion?title=&excludeId=  уникальный slug
POST /api/storefront/products/{id:int}/photos           загрузка нескольких фото
PUT  /api/storefront/products/{id:int}/photos/order     порядок и главное фото
PATCH /api/storefront/photos/{photoId:int}              alt / главное / порядок
DELETE /api/storefront/photos/{photoId:int}             удалить фото и файл
GET/PUT /api/llm/...                                   см. «Управление LLM из админки»
```

### Витринные категории

Схема: `db/sklad_v4_1_1/alter-web-categories.sql` — таблица
`dbo.КатегорииСайта` (дерево, независимое от складских групп) и
`ТоварВитрины.КатегорияСайтаId`.

- Складская группа → категория: `КатегорииСайта.СкладскаяГруппаId`
  (уникально; занятая группа → `409`). Товар привязывается явно через
  `категорияСайтаId` в `PUT /api/storefront/products/{id}`; `null` —
  автоматически по группе.
- Ответ товара содержит `категорияСайтаId`, `автоКатегорияId`,
  `автоКатегорияНазвание`, `эффективнаяКатегорияНазвание`.
- Удаление категории блокируется, если есть дочерние категории или любые
  товары (явные и автоматические) → `409`.
- `Порядок` пересортировывается обменом с соседом и нормализуется `0..n-1`.

### PIM витрины

Схема: `db/sklad_v4_1_1/alter-storefront-pim.sql` (расширяет `ТоварВитрины`,
переводит `ФотоВитрины` на пути, добавляет `ФотоНоменклатуры`,
`ВитринныйАтрибут`, `ЗначениеВитринногоАтрибута` и включает публикацию
существующих товаров с `ПоказыватьВМагазине = 1`).

Порядок миграции:

```bash
# 1. Схема
sqlcmd -i db/sklad_v4_1_1/alter-storefront-pim.sql

# 2. Перенос старых BLOB (если они есть)
cd SkladX01/SkladApi
dotnet run -- --migrate-media

# 3. После проверки — удалить BLOB-колонки
sqlcmd -i ../../db/sklad_v4_1_1/finalize-storefront-pim.sql
```

Настройки медиа (те же у `ShopApi`):

```json
"Media": {
  "StoragePath": "../media",
  "PublicBaseUrl": "http://localhost:5250",
  "MaxFileBytes": 8388608,
  "MaxPhotosPerProduct": 10
}
```

Файлы лежат в `SkladX01/media`: `products/{id}/{guid}.{ext}`,
`warehouse/{id}/{guid}.{ext}`. В БД — только относительный путь.
Публичная раздача — `ShopApi` по `/media/...`.

Правила:

- slug генерируется на бэкенде транслитом; явный конфликт — `409` +
  `suggestedSlug`;
- публикация без фото разрешена, но в списке показывается «Без фото»;
- базовая единица необязательна: `базоваяЕдИзмId = null` означает «не задана»
  (в UI — «— не выбран —»); значения `<= 0` нормализуются в `null`;
- сменить или очистить базовую единицу нельзя, если по позиции есть
  приход/расход (`400`);
- `PUT /api/nomenclature/{id}` сохраняет карточку и характеристики одной
  транзакцией и позволяет очищать необязательные поля (в отличие от `PATCH`).

Текст с клавиатуры и фото разбирает один и тот же `POST /api/recognition/parse`
(локальная модель → DeepSeek). Серверного сопоставления с номенклатурой нет:
`productId` в ответе не приходит, страница сама подбирает кандидатов через
`/api/nomenclature/candidates/batch`, товар подтверждает человек. Старый
`POST /api/invoice/parse-voice` с авто-сопоставлением удалён.

## DTO и JSON

Ключи приходят в camelCase, кириллица сохраняется:

| DTO | Поля в JSON |
|---|---|
| `КлиентDto` | `id`, `псевдоним`, `фио`, `телефон`, `город`, `пределКредита`, `активен` |
| `СохранитьКлиентаDto` | `псевдоним`, `фио`, `телефон`, `город`, `пределКредита` (по умолчанию 10000), `активен` (по умолчанию true) |
| `СохранитьПоставщикаDto` | `название`, `город`?, `телефон`? |
| `НастройкиКонтрагентовDto` | `разрешитьКлиентов`, `разрешитьПоставщиков` (по умолчанию true) |
| `ПраваКонтрагентовDto` | `администратор`, `кладовщик`, `можноСоздаватьКлиентов`, `можноСоздаватьПоставщиков`, `можноРедактироватьКлиентов`, `можноРедактироватьПоставщиков` |
| `ПользовательDto` | `id`, `имя`, `роли` |
| `ПользовательAdminDto` | `id`, `логин`, `имя`, `email`, `роли`, `заблокирован`, `блокировкаДо`, `сотрудникId`, `датаСоздания` |
| `СоздатьПользователяDto` | `логин`, `email`?, `пароль`, `роль`, `фио`?, `сотрудникId`? |
| `СменитьРольDto` / `СброситьПарольDto` / `ИзменитьСтатусDto` | `роль` / `новыйПароль` / `заблокирован` |
| `КлиентSummaryDto` | `клиентId`, `псевдоним`, `пределКредита`, `активен`, `сделок`, `активныхСделок`, `отгружено`, `оплачено`, `долг`, `переплата`, `превышенЛимит` |
| `МеткаРасчетDto` | `id` (Guid-строка), `номер`, `долг`, `комментарий` |
| `ОтпущенныйТоварDto` | `id`, `номер`, `дата`, `сумма`, `сделкаId` |
| `ПринятыеДеньгиDto` | `id`, `дата`, `сумма`, `сделкаId` |
| `СтрокаНакладнойDto` | `id`, `номенклатураId`, `номенклатура`, `единица`, `количество`, `цена`, `сумма` |
| `СтрокаПриходаDto` | `id`, `номенклатураId`, `номенклатура`, `единица`, `количество`, `цена`, `сумма` |
| `RevisionListItemDto` | `code`, `type`, `status`, `складId`, `склад`, `dateStart`, `dateEnd`, `comment`, `uetr`, `linesCount`, `nonZeroLines` |
| `RevisionDetailDto` | то же + `lines`: `id`, `номенклатураId`, `код`, `название`, `единица`, `accountingValue`, `actualValue`, `delta`, `comment` |
| `StockRowDto` | `складId`, `номенклатураId`, `код`, `название`, `единица`, `остаток` |

## Приёмка накладной по фото и тексту

`POST /api/recognition/parse` (`multipart/form-data`):

- `image` — JPEG/PNG/WebP/GIF/BMP до 15 МБ, `text` — до 4000 символов «что
  фактически приняли», `audio` — необязательный устаревший канал (WAV 16 кГц,
  моно, 16 бит до 10 МБ; webm/opus → 415). Нужен хотя бы один из `image`/`text`.
- Если `text` передан — он идёт в разбор как есть, Whisper не вызывается; если
  текста нет, а аудио есть — речь расшифровывает внешний X-01 Whisper через
  HTTP (`Whisper:Endpoint`; пустой адрес — 503).
- Картинку и текст разбирает `Ollama:Model` (`gemma4:e4b`); схема ответа —
  ` JSON Schema.md`, всё передаётся в `format`, `think: false`.
- Ответ — шапка документа (`document_number`, `document_date`, `supplier_name`,
  `general_comment`) и `items[]` с `name` / `unit` / `price` / `qty_doc` /
  `qty_fact` / `is_extra` / `item_comment` (snake_case, `ParsedDocumentDto`).
- `qty_fact` считает модель: нет упоминания → `qty_doc`; другое число из текста
  → расхождение в `item_comment`; товар не с фото → `qty_doc = 0`, `is_extra = true`.
- Коды: 400 — нет ни фото, ни текста или текст длиннее 4000; 413 — размер;
  415 — формат; 502 — Ollama или невалидный JSON; 503 — нет модели Whisper
  (только аудиоканал) или модель отключена; 504 — таймаут.

### Голосовой ввод: X-01 Whisper

Распознавание речи вынесено из процесса API в отдельный контейнер
`x01-whisper-dev` (`fedirz/faster-whisper-server`, OpenAI-совместимый API).
В `SkladApi` нет ни `Whisper.net`, ни `ggml-*.bin`, ни нативных `.so`.

`POST /api/recognition/transcribe` (`multipart/form-data`):

- `audio` — WAV 16 кГц, моно, 16 бит до 10 МБ; webm/opus → 415;
- ответ `{ "text": "..." }` (пустая строка, если VAD отбросил тишину);
- коды: 400 — нет аудио; 413 — размер; 415 — формат; 502 — сервер распознавания
  вернул ошибку или недоступен; 503 — не задан `Whisper:Endpoint`; 504 — таймаут.

Настройки (секция `Whisper` в `appsettings.json`):

```json
"Whisper": {
  "Endpoint": "http://127.0.0.1:8010",
  "Model": "Systran/faster-whisper-small",
  "TimeoutSeconds": 120,
  "Required": false
}
```

- `Endpoint` — базовый адрес контейнера; пусто → голосовые запросы отвечают 503,
  остальной API работает.
- `Model` — имя модели в поле `model`; сервер загружает её по требованию и
  выгружает после простоя (`WHISPER__TTL`).
- `TimeoutSeconds` — 120: холодная загрузка small-модели занимает до ~85 с.
- `Required: true` — приложение не стартует без заданного `Endpoint`.
- `GET /api/health` возвращает блок
  `whisper: { configured, available, model, endpoint }`; проба `/health`
  контейнера кэшируется на 10 с, чтобы health не висел при лежащем сервере.

Клиент (`WhisperTranscriber`) отправляет `file`, `model`, `language=ru`,
`response_format=json`, `vad_filter=true`, `temperature=0`. `vad_filter`
обязателен: без него Whisper «додумывает» текст на тишине.

## Технические ограничения ИИ (Ollama, Whisper, фото)

Каждый пункт — причина уже случившегося дефекта; проверять до правки кода
распознавания, эмбеддингов и работы с изображениями.

**Формат ответа модели**

- В `format` передаётся **JSON Schema**, а не `format: "json"`. Без схемы модель
  отдаёт один объект вместо массива или теряет шапку документа, и разбор молча
  возвращает пустой результат. Union-типы `["string","null"]` Ollama 0.40.13
  принимает.
- `think: false` для `gemma4`: без флага модель тратит ~2450 символов на блок
  рассуждений (7.6 с вместо 2–6 с).
- Промты (`парсер.md`, `Whisper.md`) и схема (` JSON Schema.md`) **продублированы
  в коде** — `Services/RecognitionPrompts.cs`. Сервер не читает `_hubx01`, поэтому
  правка спеки в хабе требует синхронной правки кода.

**Голос**

- `WhisperTranscriber` — **HTTP-клиент** (`IHttpClientFactory`, именованный
  `whisper`, `Timeout.InfiniteTimeSpan` на `HttpClient`; таймаут запроса задаёт
  `Whisper:TimeoutSeconds`). Модель и нативные библиотеки живут в контейнере
  `x01-whisper-dev`; в `SkladApi` их больше нет.
- Холодная загрузка модели в контейнере — до ~85 с, прогретый запрос — доли
  секунды. Таймаут меньше 120 с роняет первый запрос после простоя.
- Ollama `/api/chat` **игнорирует** поле `audio` («no audio was provided») —
  голос без Whisper не распознаётся.
- Сервер принимает только WAV PCM 16 кГц, моно, 16 бит (`WavFormat`). Браузерный
  `MediaRecorder` отдаёт webm/opus, `ffmpeg` на сервере нет → 415 с просьбой
  сконвертировать. Конвертация живёт на клиенте (`wsv3`, `shared/wav-encoder.ts`).
- Без `vad_filter=true` модель галлюцинирует на тишине (выдаёт посторонний
  текст); с VAD — пустая строка.

**Изображения**

- `SixLabors.ImageSharp` **не использовать**: 4.x требует коммерческую лицензию
  и роняет `dotnet build -c Release`, 3.1.12 идёт с уязвимостями (NU1902/NU1903).
  Декодирование не нужно — формат проверяется по сигнатуре (`ImageSignature`:
  JPEG, PNG, WebP, GIF, BMP), HEIC/HEIF → 415.

**Сопоставление с номенклатурой**

- Порог Левенштейна — **75%**. При 50% ложные срабатывания («балка 100х100» →
  «болт…100»).
- Если числа есть и в названии, и в номенклатуре, но не пересекаются — кандидат
  отбрасывается (иначе «гвозди 2,5х50» → «Гвозди 50»).
- Числа извлекать регуляркой `\d+`: «4.2х75» → 4, 2, 75, а не 4275.
- Модель путает размер с количеством («шайба 10, 100 штук» → qty=10) — лечится
  few-shot примерами в промте, не кодом. В JSON-режиме модель может вернуть
  `null` вместо `qty_doc`/`qty_fact` (текст без числа) —
  `RecognitionDocumentParser` считает это нулём, а страница подставляет
  количество 1, чтобы строку можно было сохранить.
- `candidates` — один запрос на позицию: нативный поиск `<=>` по HNSW-индексу
  в PostgreSQL. Для накладной используйте `POST /candidates/batch`: один вызов
  эмбеддингов (`/api/embed` принимает массив) и отдельный `<=>`-поиск на каждую
  позицию; лимит — 100 позиций, пустые запросы отбрасываются. Фронт режет
  документ на пачки по 100 строк, поэтому накладная крупнее лимита не теряет
  кандидатов целиком.
- Цена в приходе: распознанная из накладной не перезаписывается; если она 0 —
  `GET /api/nomenclature/{id}/last-price` (свой поставщик → любой → карточка).
  Возвраты (`Type = 6`), нулевые цены и количества не учитываются.
- Качество `candidates` зависит от заполненной колонки `"Вектор"`
  (`POST /api/nomenclature/embeddings/rebuild`); новые позиции получают вектор
  в `Create` и добираются `EmbeddingBackfillService`.
- Размерность вектора задаётся `Embedding:Dimensions` и должна совпадать с
  моделью (`bge-m3` = 1024). `OllamaEmbeddingService` проверяет длину ответа и
  падает с понятной ошибкой, если модель вернула другое число измерений.
  При смене модели — пересобрать векторы кнопкой в админке или дождаться
  `EmbeddingBackfillService`: старые векторы отсекаются по `vector_dims`.
- Колонка `"Вектор"` — `vector(1024)` (pgvector) с HNSW-индексом
  `IX_Номенклатура_Вектор_HNSW` (`vector_cosine_ops`); DDL —
  `db/pg_sklad_v4_1/create-tables.sql` и `create-indexes.sql`.

**Коды ошибок**

- Ошибки PostgreSQL маппятся по SQLSTATE: `23505` (уникальность) → `409`,
  `23503`/`23514` (FK/CHECK) → `400`/`409`, `22001` (длинное значение) → `400`,
  `P0001` (триггеры `51xxx`) → `400`; прочие `NpgsqlException` → `503`.
- Локальная модель недоступна → `502` (не 500). Модель выключена
  (`Ollama:Enabled=false`) → `503` с понятным текстом.
- Узел эмбеддингов недоступен → `502`, сервис эмбеддингов выключен
  (`Embedding:Enabled=false`) → `503`.

## Чего в проекте нет

- эндпоинтов создания/изменения клиента, JWT/логина, CORS в `SkladApi`;
- полей статуса (`draft`, «изменено») в DTO;
- сохранения результата распознавания: эндпоинт только возвращает позиции.

## Документация

- Схемы БД, версии и развёртывание — `../README.md`.
- Витрина веб-магазина — `SkladX01/ShopApi/README.md`.
- Фронтенд — `/mnt/developer/wsv3/README.md`.
