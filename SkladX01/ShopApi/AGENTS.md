# ShopApi — шпаргалка для агента

Витрина веб-магазина: read-only каталог из `SkladDB` (.NET 10). Записей, авторизации
и `ShopDB` нет. Полная документация — [`README.md`](README.md).

## Ключевые факты

- Порт: `http://localhost:5250` (Swagger — `/swagger`).
- Эндпоинты: `/api/shop/categories`, `/api/shop/products`, `/api/shop/products/{id}`, `/api/shop/products/{id}/photo`.
- Строка подключения — `ConnectionStrings:SkladDb` (user-secrets, не в git).

## Команды

```bash
cd /mnt/developer/VS_Prodject/my_Sclad_v1/SkladNew/SkladX01
dotnet run --project ShopApi   # http://localhost:5250
```
