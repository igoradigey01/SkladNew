/* ============================================================================
   СКЛАД NEW — миграция: роли приложения для ASP.NET Identity.

   Идемпотентна. Создаёт роли "Администратор" и "Кладовщик" в AspNetRoles.
   Пользователей и пароли скрипт не создаёт: учётные записи и назначение
   ролей выполняются отдельно (AspNetUserRoles).

   Запуск:
     psql -d <db_name> -v ON_ERROR_STOP=1 -f migrate_roles.sql
   ========================================================================== */

BEGIN;

INSERT INTO "public"."AspNetRoles" ("Id", "Name", "NormalizedName", "ConcurrencyStamp")
SELECT 'role-administrator', 'Администратор', upper('Администратор'), gen_random_uuid()::text
WHERE NOT EXISTS (
    SELECT 1 FROM "public"."AspNetRoles"
    WHERE "NormalizedName" = upper('Администратор')
);

INSERT INTO "public"."AspNetRoles" ("Id", "Name", "NormalizedName", "ConcurrencyStamp")
SELECT 'role-storekeeper', 'Кладовщик', upper('Кладовщик'), gen_random_uuid()::text
WHERE NOT EXISTS (
    SELECT 1 FROM "public"."AspNetRoles"
    WHERE "NormalizedName" = upper('Кладовщик')
);

COMMIT;
