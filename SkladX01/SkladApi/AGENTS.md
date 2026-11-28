# SkladApi — шпаргалка для агента

Бэкенд склада: ASP.NET Core Web API (.NET 10), Dapper + EF Core, Identity в `HRDB`.
Полная документация — [`README.md`](README.md) (маршруты, DTO, запуск, LLM).

## Ключевые факты

- API: `http://localhost:5240` (см. `Properties/launchSettings.json`).
- `id` сделки — `Guid` (`Сделка.КодСделки`); в URL параметр называется `dealId`.
- Два поиска номенклатуры: `quick-search` (SQL LIKE, без ИИ) и `candidates` (вектор Ollama + Левенштейн).
- Распознавание: локальная Ollama → облако DeepSeek (`SmartAiRouter`); настройки — секции `Ollama`/`DeepSeek` + `llm-settings.json` (меняются из админки без перезапуска).
- Настройки LLM: `GET/PUT /api/llm/settings`, статус — `GET /api/llm/status`, проба — `POST /api/llm/test`.

## Команды

```bash
cd /mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/SkladX01
dotnet build SkladX01.sln
dotnet test  SkladX01.sln --no-build
dotnet run --project SkladApi   # http://localhost:5240
```

## Не забыть

- Строки подключения — в user-secrets, не в git (`appsettings.json` в `.gitignore`).
- При изменении API обновлять `README.md` (маршруты/DTO) — это источник истины.
