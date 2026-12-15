/* ============================================================================
   СКЛАД NEW — PostgreSQL 17: триггеры проверки (итоговая схема v4.1.1)
   ----------------------------------------------------------------------------
   Перенесены 7 триггеров из T-SQL (inserted/deleted, THROW 51xxx).
   В PostgreSQL:

     • триггерные функции на PL/pgSQL, по одной на триггер;
     • BEFORE не нужен: T-SQL-триггеры были AFTER и сами откатывали транзакцию;
       в PG исключение в AFTER-триггере прерывает оператор и транзакцию;
     • ERRORCODE — стандартный 'P0001' (raise_exception), исходный T-SQL-код
       (51001…51014) сохранён в тексте MESSAGE: '51001: …';
     • безопасное приведение SQL Server заменено функциями
       fn_try_numeric / fn_try_date: невалидное значение даёт NULL вместо
       исключения;
     • подстановка при NULL, строковые литералы с префиксом, LEN и
       LTRIM(RTRIM()) переведены в COALESCE, обычные строки,
       char_length и btrim.

   Скрипт идемпотентен: CREATE OR REPLACE для функций и триггеров.
   Запуск: psql -d <db_name> -f create-triggers.sql
   ========================================================================== */

/* ---------------------------------------------------------------------------
   Безопасные преобразования (аналог безопасного приведения SQL Server).
   ------------------------------------------------------------------------- */
CREATE OR REPLACE FUNCTION "public"."fn_try_numeric"(text)
RETURNS numeric
LANGUAGE plpgsql
IMMUTABLE
AS $$
BEGIN
    RETURN $1::numeric(18, 3);
EXCEPTION WHEN others THEN
    RETURN NULL;
END;
$$;

CREATE OR REPLACE FUNCTION "public"."fn_try_date"(text)
RETURNS date
LANGUAGE plpgsql
IMMUTABLE
AS $$
BEGIN
    RETURN $1::date;
EXCEPTION WHEN others THEN
    RETURN NULL;
END;
$$;

/* ===========================================================================
   1. ЗНАЧЕНИЕ ПО УМОЛЧАНИЮ ХАРАКТЕРИСТИКИ
   ========================================================================== */
CREATE OR REPLACE FUNCTION "public"."TF_Характеристика_Проверка"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_type text;
    v_def  text := NEW."ЗначениеПоУмолчанию";
BEGIN
    IF v_def IS NULL THEN
        RETURN NEW;
    END IF;

    SELECT t."Название" INTO v_type
    FROM "public"."ТипЗначения" AS t
    WHERE t."Id" = NEW."ТипЗначенияId";

    IF NOT FOUND THEN
        RETURN NEW;  -- ссылочная целостность проверяется внешним ключом
    END IF;

    IF (v_type = 'Text'
        AND NEW."МаксимальнаяДлина" IS NOT NULL
        AND char_length(rtrim(v_def)) > NEW."МаксимальнаяДлина")
    OR (v_type = 'Number' AND "public"."fn_try_numeric"(v_def) IS NULL)
    OR (v_type = 'Number' AND NEW."Минимум" IS NOT NULL
        AND "public"."fn_try_numeric"(v_def) < NEW."Минимум")
    OR (v_type = 'Number' AND NEW."Максимум" IS NOT NULL
        AND "public"."fn_try_numeric"(v_def) > NEW."Максимум")
    OR (v_type = 'Date' AND "public"."fn_try_date"(v_def) IS NULL)
    OR (v_type = 'Date' AND NEW."МинимальнаяДата" IS NOT NULL
        AND "public"."fn_try_date"(v_def) < NEW."МинимальнаяДата")
    OR (v_type = 'Date' AND NEW."МаксимальнаяДата" IS NOT NULL
        AND "public"."fn_try_date"(v_def) > NEW."МаксимальнаяДата")
    OR (v_type = 'Bool'
        AND lower(btrim(v_def)) NOT IN ('0', '1', 'true', 'false', 'да', 'нет'))
    OR (v_type = 'List'
        AND EXISTS (SELECT 1 FROM "public"."СписокЗначений" AS s
                    WHERE s."ХарактеристикаId" = NEW."Id")
        AND NOT EXISTS (SELECT 1 FROM "public"."СписокЗначений" AS s
                        WHERE s."ХарактеристикаId" = NEW."Id"
                          AND s."Значение" = v_def))
    THEN
        RAISE EXCEPTION '51001: Значение по умолчанию не соответствует типу характеристики'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_Характеристика_Проверка"
    AFTER INSERT OR UPDATE ON "public"."Характеристика"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_Характеристика_Проверка"();

/* ===========================================================================
   2. ЗНАЧЕНИЕ АТРИБУТА У ПОЗИЦИИ
   ========================================================================== */
CREATE OR REPLACE FUNCTION "public"."TF_ЗначХаракт_Проверка"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_type     text;
    v_max_len  integer;
    v_min      numeric(18, 3);
    v_max      numeric(18, 3);
    v_date_min date;
    v_date_max date;
    v_value    text := NEW."Значение";
BEGIN
    SELECT t."Название", h."МаксимальнаяДлина", h."Минимум", h."Максимум",
           h."МинимальнаяДата", h."МаксимальнаяДата"
      INTO v_type, v_max_len, v_min, v_max, v_date_min, v_date_max
    FROM "public"."Характеристика" AS h
    INNER JOIN "public"."ТипЗначения" AS t ON t."Id" = h."ТипЗначенияId"
    WHERE h."Id" = NEW."ХарактеристикаId";

    IF NOT FOUND THEN
        RETURN NEW;  -- ссылочная целостность проверяется внешним ключом
    END IF;

    IF (v_type = 'Text'
        AND v_max_len IS NOT NULL
        AND char_length(rtrim(v_value)) > v_max_len)
    OR (v_type = 'Number' AND "public"."fn_try_numeric"(v_value) IS NULL)
    OR (v_type = 'Number' AND v_min IS NOT NULL
        AND "public"."fn_try_numeric"(v_value) < v_min)
    OR (v_type = 'Number' AND v_max IS NOT NULL
        AND "public"."fn_try_numeric"(v_value) > v_max)
    OR (v_type = 'Date' AND "public"."fn_try_date"(v_value) IS NULL)
    OR (v_type = 'Date' AND v_date_min IS NOT NULL
        AND "public"."fn_try_date"(v_value) < v_date_min)
    OR (v_type = 'Date' AND v_date_max IS NOT NULL
        AND "public"."fn_try_date"(v_value) > v_date_max)
    OR (v_type = 'Bool'
        AND lower(btrim(v_value)) NOT IN ('0', '1', 'true', 'false', 'да', 'нет'))
    OR (v_type = 'List'
        AND NOT EXISTS (SELECT 1 FROM "public"."СписокЗначений" AS s
                        WHERE s."ХарактеристикаId" = NEW."ХарактеристикаId"
                          AND s."Значение" = v_value))
    THEN
        RAISE EXCEPTION '51002: Значение характеристики не соответствует её типу'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_ЗначХаракт_Проверка"
    AFTER INSERT OR UPDATE ON "public"."ЗначениеХарактеристики"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_ЗначХаракт_Проверка"();

/* ===========================================================================
   3. ЗАЩИТА СПИСКА ЗНАЧЕНИЙ
   ========================================================================== */
CREATE OR REPLACE FUNCTION "public"."TF_СписокЗначений_Проверка"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM "public"."Характеристика" AS h
               WHERE h."Id" = OLD."ХарактеристикаId"
                 AND h."ЗначениеПоУмолчанию" = OLD."Значение")
    OR EXISTS (SELECT 1 FROM "public"."ЗначениеХарактеристики" AS z
               WHERE z."ХарактеристикаId" = OLD."ХарактеристикаId"
                 AND z."Значение" = OLD."Значение")
    THEN
        RAISE EXCEPTION '51003: Значение из списка уже используется — удалить его нельзя'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN OLD;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_СписокЗначений_Проверка"
    AFTER DELETE ON "public"."СписокЗначений"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_СписокЗначений_Проверка"();

/* ===========================================================================
   4. ВЗАИМОРАСЧЁТЫ
   ========================================================================== */

/* Накладная и сделка должны принадлежать одному клиенту. */
CREATE OR REPLACE FUNCTION "public"."TF_НакладнаяРасход_Проверка"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF EXISTS (SELECT 1 FROM "public"."Сделка" AS s
               WHERE s."КодСделки" = NEW."КодСделки"
                 AND s."КлиентId" <> NEW."КлиентId")
    THEN
        RAISE EXCEPTION '51010: Клиент накладной не совпадает с клиентом сделки'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_НакладнаяРасход_Проверка"
    AFTER INSERT OR UPDATE ON "public"."НакладнаяРасход"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_НакладнаяРасход_Проверка"();

/* Строка расхода должна совпадать со своей шапкой: клиент и UETR. */
CREATE OR REPLACE FUNCTION "public"."TF_Расход_Проверка"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF NEW."НакладнаяId" IS NOT NULL
       AND EXISTS (SELECT 1 FROM "public"."НакладнаяРасход" AS n
                   WHERE n."Id" = NEW."НакладнаяId"
                     AND (n."КлиентId" <> NEW."КлиентId"
                          OR n."UETR" <> NEW."UETR"))
    THEN
        RAISE EXCEPTION '51011: Строка расхода не совпадает с шапкой накладной (клиент или UETR)'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_Расход_Проверка"
    AFTER INSERT OR UPDATE ON "public"."Расход"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_Расход_Проверка"();

/* Платёж по сделке клиента и выплата по сделке поставщика. */
CREATE OR REPLACE FUNCTION "public"."TF_Деньги_Проверка"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF NEW."КодСделки" IS NOT NULL
       AND EXISTS (SELECT 1 FROM "public"."Сделка" AS s
                   WHERE s."КодСделки" = NEW."КодСделки"
                     AND (NEW."CounterpartyType" <> 1
                          OR NEW."CounterpartyId" IS NULL
                          OR NEW."CounterpartyId" <> s."КлиентId"
                          OR NEW."OperationType" NOT IN (1, 2, 4)))
    THEN
        RAISE EXCEPTION '51012: Платёж по сделке должен быть клиентским и ссылаться на клиента сделки'
            USING ERRCODE = 'P0001';
    END IF;

    IF NEW."КодСделкиПоставщика" IS NOT NULL
       AND EXISTS (SELECT 1 FROM "public"."СделкаПоставщика" AS s
                   WHERE s."КодСделки" = NEW."КодСделкиПоставщика"
                     AND (NEW."CounterpartyType" <> 2
                          OR NEW."CounterpartyId" IS NULL
                          OR NEW."CounterpartyId" <> s."ПоставщикId"
                          OR NEW."OperationType" NOT IN (1, 2, 4)))
    THEN
        RAISE EXCEPTION '51014: Выплата по сделке поставщика должна ссылаться на этого поставщика'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_Деньги_Проверка"
    AFTER INSERT OR UPDATE ON "public"."Деньги"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_Деньги_Проверка"();

/* Приход по сделке поставщика: тот же поставщик, тип 1 или 6. */
CREATE OR REPLACE FUNCTION "public"."TF_Приход_Проверка"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF NEW."КодСделкиПоставщика" IS NOT NULL
       AND EXISTS (SELECT 1 FROM "public"."СделкаПоставщика" AS s
                   WHERE s."КодСделки" = NEW."КодСделкиПоставщика"
                     AND (s."ПоставщикId" <> NEW."ПоставщикId"
                          OR NEW."Type" NOT IN (1, 6)))
    THEN
        RAISE EXCEPTION '51013: Приход не совпадает со сделкой поставщика (поставщик или тип)'
            USING ERRCODE = 'P0001';
    END IF;

    RETURN NEW;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_Приход_Проверка"
    AFTER INSERT OR UPDATE ON "public"."Приход"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_Приход_Проверка"();
