/* ============================================================================
   СКЛАД NEW — миграция: настройки доступа к созданию контрагентов
   и регистронезависимая защита от дублей клиентов/поставщиков.

   Идемпотентна. Применять к уже развёрнутой БД после базовых create-*.sql
   (для чистой установки те же объекты уже включены в create-*.sql).

   Файл migrate_counterparty_settings.sql:
     • таблица-синглтон "НастройкиКонтрагентов" (Id = 1), оба флага по
       умолчанию ВКЛЮЧЕНЫ;
     • уникальные функциональные индексы lower(btrim(...)) для
       "Клиент.Псевдоним" и "Поставщик.Название".

   Исторические дубли не ломают миграцию: скрипт выводит отчёт NOTICE, а вместо
   полного уникального индекса создаёт частичный — только для новых записей
   ("Id" > максимального существующего Id). После ручного устранения дублей
   повторный запуск заменит частичный индекс полным.

   Проверка дублей без изменения БД:
     psql -d <db_name> -f preflight_counterparty_duplicates.sql

   Запуск:
     psql -d <db_name> -v ON_ERROR_STOP=1 -f migrate_counterparty_settings.sql
   ========================================================================== */

BEGIN;

/* --- Настройки доступа --------------------------------------------------- */
CREATE TABLE IF NOT EXISTS "public"."НастройкиКонтрагентов"
(
    "Id"                 integer NOT NULL,
    "РазрешитьКлиентов"  boolean NOT NULL DEFAULT true,
    "РазрешитьПоставщиков" boolean NOT NULL DEFAULT true,
    "ДатаСоздания"       timestamptz NOT NULL CONSTRAINT "DF_Аудит_НастрКонтраг_ДатаСоздания" DEFAULT now(),
    "СоздалId"           varchar(450) NULL,
    "ИзменилId"          varchar(450) NULL,
    "ДатаИзменения"      timestamptz NULL,

    CONSTRAINT "PK_НастройкиКонтрагентов" PRIMARY KEY ("Id"),
    CONSTRAINT "CK_НастрКонтрагентов_Синглтон" CHECK ("Id" = 1)
);

INSERT INTO "public"."НастройкиКонтрагентов" ("Id")
VALUES (1)
ON CONFLICT ("Id") DO NOTHING;

/* --- Защита от дублей без учёта регистра и крайних пробелов --------------- */
DO $migration$
DECLARE
    v_table         text;
    v_column        text;
    v_index         text;
    v_duplicate_cnt bigint;
    v_sample        text;
    v_max_id        integer;
    v_index_exists  boolean;
    v_is_partial    boolean;
BEGIN
    FOR v_table, v_column, v_index IN
        SELECT *
        FROM (VALUES
            ('Поставщик', 'Название',  'UX_Поставщик_Название_CI'),
            ('Клиент',    'Псевдоним', 'UX_Клиент_Псевдоним_CI')
        ) AS targets(table_name, column_name, index_name)
    LOOP
        EXECUTE format(
            'SELECT count(*) FROM ('
            '  SELECT 1 FROM %I.%I'
            '  GROUP BY lower(btrim(%I))'
            '  HAVING count(*) > 1'
            ') AS duplicates',
            'public', v_table, v_column)
        INTO v_duplicate_cnt;

        IF v_duplicate_cnt > 0 THEN
            EXECUTE format(
                'SELECT max("Id") FROM %I.%I',
                'public', v_table)
            INTO v_max_id;

            EXECUTE format(
                'SELECT string_agg(format(''%%s (x%%s)'', val, cnt), '', '') '
                'FROM ('
                '  SELECT lower(btrim(%I)) AS val, count(*) AS cnt '
                '  FROM %I.%I '
                '  GROUP BY 1 HAVING count(*) > 1 '
                '  ORDER BY 1 '
                '  LIMIT 20'
                ') AS sample',
                v_column, 'public', v_table)
            INTO v_sample;

            RAISE NOTICE
                'Префлайт %: найдено % групп дублей по lower(btrim(%I)): %. '
                'Будут учтены только новые записи (Id > %).',
                v_table, v_duplicate_cnt, v_column, v_sample, COALESCE(v_max_id, 0);

            SELECT EXISTS (
                SELECT 1
                FROM pg_class AS c
                JOIN pg_namespace AS n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public'
                  AND c.relname = v_index)
            INTO v_index_exists;

            IF NOT v_index_exists THEN
                EXECUTE format(
                    'CREATE UNIQUE INDEX %I ON %I.%I (lower(btrim(%I))) '
                    'WHERE "Id" > %s',
                    v_index, 'public', v_table, v_column, COALESCE(v_max_id, 0));

                RAISE NOTICE
                    'Создан частичный уникальный индекс % (только Id > %).',
                    v_index, COALESCE(v_max_id, 0);
            ELSE
                RAISE NOTICE
                    'Индекс % уже существует — оставляю его без изменений.',
                    v_index;
            END IF;
        ELSE
            SELECT EXISTS (
                SELECT 1
                FROM pg_class AS c
                JOIN pg_namespace AS n ON n.oid = c.relnamespace
                WHERE n.nspname = 'public'
                  AND c.relname = v_index)
            INTO v_index_exists;

            IF v_index_exists THEN
                SELECT (i.indpred IS NOT NULL)
                FROM pg_class AS c
                JOIN pg_namespace AS n ON n.oid = c.relnamespace
                JOIN pg_index AS i ON i.indexrelid = c.oid
                WHERE n.nspname = 'public'
                  AND c.relname = v_index
                INTO v_is_partial;

                IF v_is_partial THEN
                    EXECUTE format('DROP INDEX %I.%I', 'public', v_index);
                    v_index_exists := false;
                    RAISE NOTICE
                        'Дубли % устранены — частичный индекс % удалён.',
                        v_table, v_index;
                END IF;
            END IF;

            IF NOT v_index_exists THEN
                EXECUTE format(
                    'CREATE UNIQUE INDEX %I ON %I.%I (lower(btrim(%I)))',
                    v_index, 'public', v_table, v_column);

                RAISE NOTICE 'Создан полный уникальный индекс %.', v_index;
            END IF;
        END IF;
    END LOOP;
END;
$migration$;

COMMIT;
