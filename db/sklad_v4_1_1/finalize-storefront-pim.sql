/* Финализация PIM-слоя: удаление BLOB-колонок.

   Запускать ТОЛЬКО после успешного переноса файлов:
     dotnet run --project SkladApi -- --migrate-media
   и проверки, что новые фото открываются через ShopApi /media/...

   Скрипт идемпотентен. */

SET NOCOUNT ON;
GO

IF COL_LENGTH('dbo.ФотоВитрины', 'Данные') IS NOT NULL
BEGIN
    ALTER TABLE dbo.[ФотоВитрины] DROP COLUMN [Данные];
    PRINT 'ФотоВитрины.Данные удалена.';
END
GO

IF COL_LENGTH('dbo.Номенклатура', 'Фото') IS NOT NULL
BEGIN
    ALTER TABLE dbo.[Номенклатура] DROP COLUMN [Фото];
    PRINT 'Номенклатура.Фото удалена.';
END
GO

PRINT 'finalize-storefront-pim.sql: BLOB-колонки удалены.';
GO
