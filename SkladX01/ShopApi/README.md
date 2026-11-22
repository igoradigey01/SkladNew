# ShopApi — витрина веб-магазина (фаза 2)

Отдельный ASP.NET Core-проект (`net10.0`), который отдаёт каталог витрины **только на чтение**
из `SkladDB` (эталон номенклатуры). Никаких записей, авторизации и `ShopDB` — всё это
осталось в старом `WebApi` и не портировано.

## Что отдаёт

Показываются только активные позиции с флагом витрины:

```sql
WHERE [Активен] = 1 AND [ПоказыватьВМагазине] = 1
```

| Endpoint | Назначение |
|---|---|
| `GET /api/shop/categories` | дерево `ГруппаНоменклатуры` + `КатегорияНоменклатуры` |
| `GET /api/shop/products?categoryId=&groupId=&q=&limit=` | позиции витрины (цена `ЦенаПродажная`, ед. `ЕдИзмерения`) |
| `GET /api/shop/products/{id}` | карточка позиции (404, если не витрина) |
| `GET /api/shop/products/{id}/photo` | изображение (`Фото`), 404 если нет |

Swagger: `http://localhost:5250/swagger` (в Development).

## Запуск

```bash
export NUGET_PACKAGES=/mnt/developer/.nuget/packages
export NUGET_HTTP_CACHE_PATH=/mnt/developer/.nuget/http-cache
cd .../SkladX01/ShopApi
dotnet run          # http://localhost:5250
```

## Строка подключения (user-secrets)

Строка подключения **не хранится в git**. Ключ: `ConnectionStrings:SkladDb`.

Задаётся один раз на машину (значение — реальная строка, не в репозиторий):

```bash
cd .../SkladX01/ShopApi
dotnet user-secrets set "ConnectionStrings:SkladDb" \
  "Server=HOST,PORT;Database=ИМЯ_БД;User Id=USER;Password=***;TrustServerCertificate=True"
```

Шаблон ключа (без секрета) — в `appsettings.json`:

```json
{ "ConnectionStrings": { "SkladDb": "" } }
```

## Примечания

- CORS открыт (`AllowAnyOrigin`) — витрина будет отдельным фронтендом (фаза 5).
- Авторизации нет — публичное чтение.
- Заказы (`OrderDB`) и витринные поля (SEO/наценка/категория витрины) — фазы 4 и 3.
