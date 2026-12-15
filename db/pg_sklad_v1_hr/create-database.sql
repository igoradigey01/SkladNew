/* ============================================================================
   СКЛАД NEW — PostgreSQL 17: кадровая база, создание базы (v1_HR)
   ----------------------------------------------------------------------------
   По умолчанию создаётся база-шаблон db_client1_hr. Имя переопределяется
   psql-переменной:

       psql -v db_name=sklad_v1_hr -f create-database.sql postgres

   Далее, подключившись к созданной базе:

       psql -d db_client1_hr -f create-tables.sql
       psql -d db_client1_hr -f create-indexes.sql
       psql -d db_client1_hr -f create-identity-tables.sql

   В этой базе расширение vector не нужно.
   Скрипт идемпотентен: существующая база не пересоздаётся.
   ========================================================================== */

\set ON_ERROR_STOP on

\if :{?db_name}
\else
    \set db_name db_client1_hr
\endif

SELECT format('CREATE DATABASE %I TEMPLATE template0 ENCODING ''UTF8''', :'db_name')
WHERE NOT EXISTS (SELECT 1 FROM pg_database WHERE datname = :'db_name')
\gexec

\echo 'Кадровая база создана (или уже существовала):' :db_name
