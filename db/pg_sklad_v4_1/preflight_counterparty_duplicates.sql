/* ============================================================================
   СКЛАД NEW — префлайт-проверка дублей контрагентов перед миграцией
   migrate_counterparty_settings.sql.

   Только чтение. Показывает существующие группы дублей по
   lower(btrim(...)): поставщики по названию, клиенты по псевдониму.
   Пустой результат — дублей нет, миграция создаст полные уникальные индексы.
   Непустой результат — миграция не упадёт, а создаст частичные индексы для
   новых записей; дубли нужно разобрать вручную.

   Запуск:
     psql -d <db_name> -v ON_ERROR_STOP=1 -f preflight_counterparty_duplicates.sql
   ========================================================================== */

\echo '=== Поставщик: дубли по lower(btrim("Название")) ==='
SELECT lower(btrim("Название")) AS "НормализованноеНазвание",
       count(*) AS "Количество",
       array_agg("Id" ORDER BY "Id") AS "Id",
       array_agg("Название" ORDER BY "Id") AS "Названия"
FROM "public"."Поставщик"
GROUP BY lower(btrim("Название"))
HAVING count(*) > 1
ORDER BY lower(btrim("Название"));

\echo '=== Клиент: дубли по lower(btrim("Псевдоним")) ==='
SELECT lower(btrim("Псевдоним")) AS "НормализованныйПсевдоним",
       count(*) AS "Количество",
       array_agg("Id" ORDER BY "Id") AS "Id",
       array_agg("Псевдоним" ORDER BY "Id") AS "Псевдонимы"
FROM "public"."Клиент"
GROUP BY lower(btrim("Псевдоним"))
HAVING count(*) > 1
ORDER BY lower(btrim("Псевдоним"));
