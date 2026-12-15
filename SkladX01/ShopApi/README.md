# ShopApi — витрина веб-магазина

Отдельный ASP.NET Core-проект (`net10.0`), который отдаёт **публичный каталог**
из `SkladDB` и раздаёт файлы изображений из общей папки `Media:StoragePath`.
Запись витринного контента — в `SkladApi` (админка), здесь только чтение.

## Что отдаёт

Показываются только активные и опубликованные позиции:

```sql
WHERE n."Активен" = true
  AND n."ПоказыватьВМагазине" = true
  AND t."Опубликован" = true
```

| Endpoint | Назначение |
|---|---|
| `GET /api/shop/categories` | дерево `КатегорииСайта` (только видимые) |
| `GET /api/shop/categories/{slugOrId}` | категория: дети и хлебные крошки |
| `GET /api/shop/products?groupId=&categoryId=&categorySlug=&q=&limit=&offset=` | список с главным фото |
| `GET /api/shop/products/{id:int}` | карточка по id |
| `GET /api/shop/products/by-slug/{slug}` | карточка по ЧПУ |
| `GET /api/shop/products/{id:int}/photos` | фото позиции |
| `POST /api/shop/cart/validate` | актуальные цены и наличие для корзины (read-only) |
| `/media/...` | статика из `Media:StoragePath` |

Дерево категорий — витринное (`"КатегорииСайта"` в PostgreSQL), не складские группы.
Счётчик `количествоТоваров` суммируется по поддереву; видимость наследуется
(скрытая категория скрывает детей). `categoryId` / `categorySlug` фильтруют
товары с учётом подкатегорий; эффективная категория товара —
`COALESCE(ТоварВитрины.КатегорияСайтаId, категория по СкладскаяГруппаId)`.
Карточка товара отдаёт `категорияId`, `категория`, `категорияSlug`.

Карточка содержит эффективные значения: `НазваниеВитрины → Название`,
`КраткоеОписание → КраткоеНазвание`, `ПолноеОписание → Описание`,
`MetaTitle`, `SeoОписание` как `MetaDescription`, фото и атрибуты.
Если у товара нет фото витрины, используется складское фото из
`ФотоНоменклатуры`.

## Медиа

Файлы лежат вне БД. Путь по умолчанию — `../media` от content root проекта:

```json
"Media": {
  "StoragePath": "../media",
  "PublicBaseUrl": "http://localhost:5250",
  "MaxFileBytes": 8388608,
  "MaxPhotosPerProduct": 10
}
```

- Относительный `StoragePath` считается от `ContentRootPath`.
- Для продакшена задайте абсолютный путь через `Media__StoragePath` или
  `MEDIA_STORAGE_PATH`.
- `ShopApi` раздаёт папку по `/media` с `Cache-Control: immutable`.
- `SkladApi` пишет туда же файлы `products/{id}/{guid}.{ext}` и
  `warehouse/{id}/{guid}.{ext}`.

## Запуск

```bash
export NUGET_PACKAGES=/mnt/developer/.nuget/packages
export NUGET_HTTP_CACHE_PATH=/mnt/developer/.nuget/http-cache
cd .../SkladX01/ShopApi
dotnet run          # http://localhost:5250
```

Swagger: `http://localhost:5250/swagger`.

## Строка подключения (user-secrets)

Ключ: `ConnectionStrings:SkladDb` (PostgreSQL 17 + pgvector, база `sklad_v4_1`).
Локальное значение есть в `appsettings.Development.json`; для других окружений
задайте User Secrets:

```bash
cd .../SkladX01/ShopApi
dotnet user-secrets set "ConnectionStrings:SkladDb" \
  "Host=127.0.0.1;Port=5432;Database=sklad_v4_1;Username=app_client1;Password=***"
```

ShopApi читает БД через Dapper + `Npgsql` (идентификаторы в двойных кавычках,
`ILIKE` для поиска, `LEFT JOIN LATERAL` вместо `OUTER APPLY`).

## Примечания

- CORS открыт (`AllowAnyOrigin`) — витрина работает с отдельного origin.
- Авторизации нет: публичное чтение.
- Запись витрины, загрузка фото и публикация — только в `SkladApi`.
- Гостевой приём заказов — следующий этап; сейчас витрина умеет только
  клиентскую корзину в браузере.
