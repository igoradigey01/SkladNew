/* ============================================================================
   СКЛАД NEW — миграция: модуль «Ревизия и Остатки» (вариант B).

   Идемпотентна. Применять к уже развёрнутой БД после базовых create-*.sql
   (для чистой установки те же объекты уже включены в create-*.sql).

   Запуск:
     psql -d <db_name> -v ON_ERROR_STOP=1 -f migrate_revisions_stock.sql
   ========================================================================== */

BEGIN;

CREATE SEQUENCE IF NOT EXISTS "public"."seq_НомерРевизии"
    AS integer START WITH 1 INCREMENT BY 1;

/* --- Ревизия: склад, UETR, комментарий ---------------------------------- */
ALTER TABLE "public"."Ревизия" ADD COLUMN IF NOT EXISTS "СкладId" integer;
ALTER TABLE "public"."Ревизия" ADD COLUMN IF NOT EXISTS "UETR" uuid;
ALTER TABLE "public"."Ревизия" ADD COLUMN IF NOT EXISTS "Comment" varchar(1000);

UPDATE "public"."Ревизия"
SET "СкладId" = (SELECT "Id" FROM "public"."Склад" ORDER BY "Id" LIMIT 1)
WHERE "СкладId" IS NULL;

UPDATE "public"."Ревизия"
SET "UETR" = gen_random_uuid()
WHERE "UETR" IS NULL;

ALTER TABLE "public"."Ревизия"
    ALTER COLUMN "UETR" SET DEFAULT gen_random_uuid(),
    ALTER COLUMN "UETR" SET NOT NULL,
    ALTER COLUMN "СкладId" SET NOT NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'FK_Ревизия_Склад'
          AND conrelid = '"public"."Ревизия"'::regclass)
    THEN
        ALTER TABLE "public"."Ревизия"
            ADD CONSTRAINT "FK_Ревизия_Склад" FOREIGN KEY ("СкладId")
            REFERENCES "public"."Склад" ("Id")
            ON UPDATE CASCADE ON DELETE NO ACTION;
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'UQ_Ревизия_UETR'
          AND conrelid = '"public"."Ревизия"'::regclass)
    THEN
        ALTER TABLE "public"."Ревизия"
            ADD CONSTRAINT "UQ_Ревизия_UETR" UNIQUE ("UETR");
    END IF;
END;
$$;

/* --- Приход / Расход: корректировки Type = 5 без контрагента ------------ */
ALTER TABLE "public"."Приход" ALTER COLUMN "ПоставщикId" DROP NOT NULL;
ALTER TABLE "public"."Расход" ALTER COLUMN "КлиентId" DROP NOT NULL;

DO $$
BEGIN
    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'CK_Приход_Type5'
          AND conrelid = '"public"."Приход"'::regclass)
    THEN
        ALTER TABLE "public"."Приход"
            ADD CONSTRAINT "CK_Приход_Type5" CHECK (
                ("Type" = 5 AND "ПоставщикId" IS NULL AND "КодСделкиПоставщика" IS NULL
                 AND "Price" = 0 AND "Sum" = 0)
             OR ("Type" <> 5 AND "ПоставщикId" IS NOT NULL));
    END IF;

    IF NOT EXISTS (
        SELECT 1 FROM pg_constraint
        WHERE conname = 'CK_Расход_Type5'
          AND conrelid = '"public"."Расход"'::regclass)
    THEN
        ALTER TABLE "public"."Расход"
            ADD CONSTRAINT "CK_Расход_Type5" CHECK (
                ("Type" = 5 AND "КлиентId" IS NULL AND "НакладнаяId" IS NULL
                 AND "Price" = 0 AND "Sum" = 0)
             OR ("Type" <> 5 AND "КлиентId" IS NOT NULL));
    END IF;
END;
$$;

/* --- Индексы ------------------------------------------------------------- */
CREATE UNIQUE INDEX IF NOT EXISTS "UX_Приход_Ревизия"
    ON "public"."Приход" ("UETR", "НоменклатураId")
    WHERE "Type" = 5;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_Расход_Ревизия"
    ON "public"."Расход" ("UETR", "НоменклатураId")
    WHERE "Type" = 5;

CREATE UNIQUE INDEX IF NOT EXISTS "UX_Расхождение_РевизияНом"
    ON "public"."Расхождение" ("КодРевизии", "НоменклатураId")
    WHERE "НоменклатураId" IS NOT NULL;

CREATE INDEX IF NOT EXISTS "IX_Ревизия_ЗакрытыйПериод"
    ON "public"."Ревизия" ("СкладId", "DateEnd" DESC)
    WHERE "Status" = 3;

CREATE INDEX IF NOT EXISTS "IX_Ревизия_СкладСтатус"
    ON "public"."Ревизия" ("СкладId", "Status", "DateEnd" DESC);

/* --- Триггер закрытого периода ------------------------------------------ */
CREATE OR REPLACE FUNCTION "public"."TF_Движение_ЗакрытыйПериод"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
DECLARE
    v_row       jsonb;
    v_rows      jsonb;
    v_склад_id  integer;
    v_дата      date;
    v_тип       integer;
    v_uetr      uuid;
    v_code      text;
    v_date_end  date;
    v_склад     text;
BEGIN
    IF TG_OP = 'INSERT' THEN
        v_rows := jsonb_build_array(to_jsonb(NEW));
    ELSIF TG_OP = 'DELETE' THEN
        v_rows := jsonb_build_array(to_jsonb(OLD));
    ELSE
        v_rows := jsonb_build_array(to_jsonb(OLD), to_jsonb(NEW));
    END IF;

    FOR v_row IN SELECT value FROM jsonb_array_elements(v_rows)
    LOOP
        IF v_row IS NULL THEN
            CONTINUE;
        END IF;

        v_склад_id := (v_row->>'СкладId')::integer;
        v_дата := ((v_row->>'Date')::timestamptz AT TIME ZONE 'UTC')::date;
        v_тип := (v_row->>'Type')::integer;
        v_uetr := (v_row->>'UETR')::uuid;

        -- Проводки ещё не завершённой собственной ревизии разрешены.
        IF v_тип = 5 AND EXISTS (
            SELECT 1 FROM "public"."Ревизия" AS r
            WHERE r."UETR" = v_uetr
              AND r."СкладId" = v_склад_id
              AND r."Status" IN (1, 2))
        THEN
            CONTINUE;
        END IF;

        SELECT r."Code", r."DateEnd", s."Название"
          INTO v_code, v_date_end, v_склад
        FROM "public"."Ревизия" AS r
        INNER JOIN "public"."Склад" AS s ON s."Id" = r."СкладId"
        WHERE r."СкладId" = v_склад_id
          AND r."Status" = 3
          AND v_дата <= r."DateEnd"
        ORDER BY r."DateEnd" DESC
        LIMIT 1;

        IF FOUND THEN
            RAISE EXCEPTION '51015: Склад «%» закрыт ревизией % по дату %',
                v_склад, v_code, to_char(v_date_end, 'YYYY-MM-DD')
                USING ERRCODE = 'P0001';
        END IF;
    END LOOP;

    RETURN CASE WHEN TG_OP = 'DELETE' THEN OLD ELSE NEW END;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_Приход_ЗакрытыйПериод"
    BEFORE INSERT OR UPDATE OR DELETE ON "public"."Приход"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_Движение_ЗакрытыйПериод"();

CREATE OR REPLACE TRIGGER "TR_Расход_ЗакрытыйПериод"
    BEFORE INSERT OR UPDATE OR DELETE ON "public"."Расход"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_Движение_ЗакрытыйПериод"();

CREATE OR REPLACE FUNCTION "public"."TF_Ревизия_Удаление"()
RETURNS trigger
LANGUAGE plpgsql
AS $$
BEGIN
    IF OLD."Status" = 3 AND (
        EXISTS (SELECT 1 FROM "public"."Приход" AS p
                WHERE p."Type" = 5 AND p."UETR" = OLD."UETR")
        OR EXISTS (SELECT 1 FROM "public"."Расход" AS r
                   WHERE r."Type" = 5 AND r."UETR" = OLD."UETR"))
    THEN
        RAISE EXCEPTION '51016: Нельзя удалить завершённую ревизию % с проводками', OLD."Code"
            USING ERRCODE = 'P0001';
    END IF;

    RETURN OLD;
END;
$$;

CREATE OR REPLACE TRIGGER "TR_Ревизия_Удаление"
    BEFORE DELETE ON "public"."Ревизия"
    FOR EACH ROW
    EXECUTE FUNCTION "public"."TF_Ревизия_Удаление"();

/* --- Представление остатков --------------------------------------------- */
DROP VIEW IF EXISTS "public"."vw_ОстаткиПоСкладам";
CREATE VIEW "public"."vw_ОстаткиПоСкладам"
AS
WITH "движения" AS
(
    SELECT  p."СкладId",
            p."НоменклатураId",
            p."Quantity"
    FROM    "public"."Приход" AS p

    UNION ALL

    SELECT  r."СкладId",
            r."НоменклатураId",
            -r."Quantity"
    FROM    "public"."Расход" AS r
)
SELECT  d."СкладId",
        d."НоменклатураId",
        sum(d."Quantity")::numeric(18, 3) AS "Quantity"
FROM    "движения" AS d
GROUP BY d."СкладId", d."НоменклатураId";

COMMIT;
