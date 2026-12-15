/* ============================================================================
   СКЛАД NEW — PostgreSQL 17 + pgvector: создание базы (итоговая схема v4.1.1)
   ----------------------------------------------------------------------------
   По умолчанию создаётся база-шаблон db_client1. Имя можно переопределить
   psql-переменной:

       psql -v db_name=sklad_v4_1 -f create-database.sql postgres

   ENCODING 'UTF8', TEMPLATE template0. Расширение vector и все объекты
   создаются отдельными скриптами (create-tables.sql и далее) — их нужно
   запускать, подключившись к созданной базе:

       psql -d db_client1 -f create-tables.sql
       psql -d db_client1 -f create-indexes.sql
       psql -d db_client1 -f create-triggers.sql
       psql -d db_client1 -f create-views.sql

   ВАЖНО: CREATE EXTENSION vector выполняет create-tables.sql и требует
   суперпользователя (или предустановленного расширения на managed PG).
   Если приложение ходит под отдельной ролью, выдайте ей права после
   создания схемы, например:

       GRANT CONNECT ON DATABASE db_client1 TO sklad_app;
       \c db_client1
       GRANT USAGE ON SCHEMA public TO sklad_app;
       GRANT SELECT, INSERT, UPDATE, DELETE ON ALL TABLES IN SCHEMA public TO sklad_app;
       GRANT USAGE, SELECT ON ALL SEQUENCES IN SCHEMA public TO sklad_app;

   Скрипт идемпотентен: существующая база не пересоздаётся.
   ========================================================================== */

\set ON_ERROR_STOP on

\if :{?db_name}
\else
    \set db_name db_client1
\endif

SELECT format('CREATE DATABASE %I TEMPLATE template0 ENCODING ''UTF8''', :'db_name')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'db_name')
\gexec

\echo 'База создана (или уже существовала):' :db_name
