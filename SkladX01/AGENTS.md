# SkladX01 — шпаргалка для агента (решение и БД)

Решение .NET 10 `SkladX01.sln`: `SkladApi`, `ShopApi`, `SkladDB`, `HRDB`, `EmailService`.
Полная документация (схемы БД, версии, развёртывание) — [`README.md`](README.md).

## Ключевые факты

- База склада: `Sklad_v4.1.1` (копия `Sklad-v4.1` + поля аудита); кадры/Identity — `Sklad_v1_HR`.
- SQL-скрипты: `../db/sklad_v4_1` (текущая рабочая версия), остальные версии — `../db/sklad_v*`.
- Документация компонентов: `SkladApi/README.md`, `ShopApi/README.md`, `EmailService/README.md`; фронтенд — `/mnt/developer/wsv3/README.md`.

## Команды

```bash
cd /mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/SkladX01
dotnet build SkladX01.sln
dotnet test  SkladX01.sln --no-build
```
