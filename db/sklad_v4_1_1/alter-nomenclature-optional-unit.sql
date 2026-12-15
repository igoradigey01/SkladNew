/* Базовая единица измерения становится необязательной.

   Что делает:
     1. Снимает NOT NULL с dbo.Номенклатура.БазоваяЕдИзмId.
     2. Оставляет FK и индекс без изменений: NULL для FK допустим.

   Зачем: в карточке товара появился вариант «— не выбран —».
   NULL означает «единица ещё не задана»; код SkladApi нормализует
   значения <= 0 в NULL.

   Скрипт идемпотентен: повторный запуск ничего не меняет. */

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
GO

IF EXISTS (
    SELECT 1
    FROM sys.columns
    WHERE object_id = OBJECT_ID(N'dbo.Номенклатура')
      AND name = N'БазоваяЕдИзмId'
      AND is_nullable = 0)
BEGIN
    ALTER TABLE dbo.[Номенклатура]
        ALTER COLUMN [БазоваяЕдИзмId] int NULL;
END
GO
