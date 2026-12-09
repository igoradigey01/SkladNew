/* PIM-слой витрины (поверх схемы Sklad_v4.1.1).

   Что делает:
     1. Расширяет ТоварВитрины полями публикации, ЧПУ и контента.
     2. Переводит ФотоВитрины с BLOB на относительные пути к файлам.
     3. Добавляет ФотоНоменклатуры (складское фото, 1:1) вместо Номенклатура.Фото.
     4. Добавляет словарь витринных атрибутов и значения по номенклатуре.
     5. Включает публикацию для уже существующих позиций с ПоказыватьВМагазине = 1.

   Скрипт идемпотентен: повторный запуск ничего не ломает.
   BLOB-колонки НЕ удаляются здесь: сначала выполните перенос файлов
   (SkladApi --migrate-media), затем finalize-storefront-pim.sql. */

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
GO

/* ---------------------------------------------------------------------------
   1. ТоварВитрины — публикация и контент
   ------------------------------------------------------------------------- */

IF COL_LENGTH('dbo.ТоварВитрины', 'Опубликован') IS NULL
    ALTER TABLE dbo.[ТоварВитрины]
        ADD [Опубликован] bit NOT NULL
            CONSTRAINT DF_ТоварВитрины_Опубликован DEFAULT (0) WITH VALUES;
GO

IF COL_LENGTH('dbo.ТоварВитрины', 'НазваниеВитрины') IS NULL
    ALTER TABLE dbo.[ТоварВитрины] ADD [НазваниеВитрины] nvarchar(200) NULL;
GO

IF COL_LENGTH('dbo.ТоварВитрины', 'Slug') IS NULL
    ALTER TABLE dbo.[ТоварВитрины] ADD [Slug] nvarchar(160) NULL;
GO

IF COL_LENGTH('dbo.ТоварВитрины', 'КраткоеОписание') IS NULL
    ALTER TABLE dbo.[ТоварВитрины] ADD [КраткоеОписание] nvarchar(500) NULL;
GO

IF COL_LENGTH('dbo.ТоварВитрины', 'ПолноеОписание') IS NULL
    ALTER TABLE dbo.[ТоварВитрины] ADD [ПолноеОписание] nvarchar(4000) NULL;
GO

IF COL_LENGTH('dbo.ТоварВитрины', 'MetaTitle') IS NULL
    ALTER TABLE dbo.[ТоварВитрины] ADD [MetaTitle] nvarchar(200) NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_ТоварВитрины_Slug'
      AND object_id = OBJECT_ID('dbo.ТоварВитрины'))
    CREATE UNIQUE INDEX UX_ТоварВитрины_Slug
        ON dbo.[ТоварВитрины] ([Slug])
        WHERE [Slug] IS NOT NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_ТоварВитрины_Опубликован_Порядок'
      AND object_id = OBJECT_ID('dbo.ТоварВитрины'))
    CREATE INDEX IX_ТоварВитрины_Опубликован_Порядок
        ON dbo.[ТоварВитрины] ([Опубликован], [Порядок]);
GO

/* ---------------------------------------------------------------------------
   2. ФотоВитрины — вместо BLOB храним путь к файлу
   ------------------------------------------------------------------------- */

IF COL_LENGTH('dbo.ФотоВитрины', 'ОтносительныйПуть') IS NULL
    ALTER TABLE dbo.[ФотоВитрины]
        ADD [ОтносительныйПуть] nvarchar(500) NOT NULL
            CONSTRAINT DF_ФотоВитрины_ОтносительныйПуть DEFAULT ('') WITH VALUES;
GO

IF COL_LENGTH('dbo.ФотоВитрины', 'ОригинальноеИмя') IS NULL
    ALTER TABLE dbo.[ФотоВитрины]
        ADD [ОригинальноеИмя] nvarchar(255) NOT NULL
            CONSTRAINT DF_ФотоВитрины_ОригинальноеИмя DEFAULT ('') WITH VALUES;
GO

IF COL_LENGTH('dbo.ФотоВитрины', 'ContentType') IS NULL
    ALTER TABLE dbo.[ФотоВитрины]
        ADD [ContentType] nvarchar(100) NOT NULL
            CONSTRAINT DF_ФотоВитрины_ContentType DEFAULT ('') WITH VALUES;
GO

IF COL_LENGTH('dbo.ФотоВитрины', 'Alt') IS NULL
    ALTER TABLE dbo.[ФотоВитрины] ADD [Alt] nvarchar(300) NULL;
GO

IF COL_LENGTH('dbo.ФотоВитрины', 'ЭтоГлавное') IS NULL
    ALTER TABLE dbo.[ФотоВитрины]
        ADD [ЭтоГлавное] bit NOT NULL
            CONSTRAINT DF_ФотоВитрины_ЭтоГлавное DEFAULT (0) WITH VALUES;
GO

IF COL_LENGTH('dbo.ФотоВитрины', 'ДатаИзменения') IS NULL
    ALTER TABLE dbo.[ФотоВитрины] ADD [ДатаИзменения] datetime NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_ФотоВитрины_Главное'
      AND object_id = OBJECT_ID('dbo.ФотоВитрины'))
    CREATE UNIQUE INDEX UX_ФотоВитрины_Главное
        ON dbo.[ФотоВитрины] ([НоменклатураId])
        WHERE [ЭтоГлавное] = 1;
GO

/* ---------------------------------------------------------------------------
   3. ФотоНоменклатуры — складское фото, 1:1
   ------------------------------------------------------------------------- */

IF OBJECT_ID('dbo.ФотоНоменклатуры', 'U') IS NULL
    CREATE TABLE dbo.[ФотоНоменклатуры]
    (
        [НоменклатураId]   int NOT NULL,
        [ОтносительныйПуть] nvarchar(500) NOT NULL,
        [ОригинальноеИмя]  nvarchar(255) NULL,
        [ContentType]      nvarchar(100) NULL,
        [ДатаСоздания]     datetime NOT NULL
            CONSTRAINT DF_ФотоНоменклатуры_ДатаСоздания DEFAULT (GETDATE()),
        [ДатаИзменения]    datetime NULL,

        CONSTRAINT PK_ФотоНоменклатуры PRIMARY KEY CLUSTERED ([НоменклатураId]),
        CONSTRAINT FK_ФотоНоменклатуры_Номенклатура FOREIGN KEY ([НоменклатураId])
            REFERENCES dbo.[Номенклатура] (Id)
            ON UPDATE CASCADE ON DELETE CASCADE
    );
GO

/* ---------------------------------------------------------------------------
   4. Витринные атрибуты
   ------------------------------------------------------------------------- */

IF OBJECT_ID('dbo.ВитринныйАтрибут', 'U') IS NULL
    CREATE TABLE dbo.[ВитринныйАтрибут]
    (
        [Id]                 int IDENTITY(1, 1) NOT NULL,
        [Название]           nvarchar(200) NOT NULL,
        [Код]                nvarchar(100) NOT NULL,
        [ПоказыватьВФильтрах] bit NOT NULL
            CONSTRAINT DF_ВитринныйАтрибут_ПоказыватьВФильтрах DEFAULT (0),
        [Порядок]            int NOT NULL
            CONSTRAINT DF_ВитринныйАтрибут_Порядок DEFAULT (0),
        [ДатаСоздания]       datetime NOT NULL
            CONSTRAINT DF_ВитринныйАтрибут_ДатаСоздания DEFAULT (GETDATE()),

        CONSTRAINT PK_ВитринныйАтрибут PRIMARY KEY CLUSTERED ([Id]),
        CONSTRAINT UQ_ВитринныйАтрибут_Название UNIQUE ([Название]),
        CONSTRAINT UQ_ВитринныйАтрибут_Код UNIQUE ([Код])
    );
GO

IF OBJECT_ID('dbo.ЗначениеВитринногоАтрибута', 'U') IS NULL
    CREATE TABLE dbo.[ЗначениеВитринногоАтрибута]
    (
        [НоменклатураId] int NOT NULL,
        [АтрибутId]      int NOT NULL,
        [Значение]       nvarchar(500) NOT NULL,
        [Порядок]        int NOT NULL
            CONSTRAINT DF_ЗначениеВитринногоАтрибута_Порядок DEFAULT (0),

        CONSTRAINT PK_ЗначениеВитринногоАтрибута
            PRIMARY KEY CLUSTERED ([НоменклатураId], [АтрибутId]),
        CONSTRAINT FK_ЗначениеВитринногоАтрибута_Номенклатура
            FOREIGN KEY ([НоменклатураId])
            REFERENCES dbo.[Номенклатура] (Id)
            ON UPDATE CASCADE ON DELETE CASCADE,
        CONSTRAINT FK_ЗначениеВитринногоАтрибута_Атрибут
            FOREIGN KEY ([АтрибутId])
            REFERENCES dbo.[ВитринныйАтрибут] (Id)
            ON UPDATE CASCADE ON DELETE CASCADE
    );
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_ЗначениеВитринногоАтрибута_Атрибут'
      AND object_id = OBJECT_ID('dbo.ЗначениеВитринногоАтрибута'))
    CREATE INDEX IX_ЗначениеВитринногоАтрибута_Атрибут
        ON dbo.[ЗначениеВитринногоАтрибута] ([АтрибутId], [Значение]);
GO

/* ---------------------------------------------------------------------------
   5. Backfill публикации: существующая витрина не должна опустеть
   ------------------------------------------------------------------------- */

INSERT INTO dbo.[ТоварВитрины] ([НоменклатураId], [Опубликован], [Порядок])
SELECT n.[Id], 1, 0
FROM dbo.[Номенклатура] n
WHERE n.[ПоказыватьВМагазине] = 1
  AND NOT EXISTS (
      SELECT 1 FROM dbo.[ТоварВитрины] t
      WHERE t.[НоменклатураId] = n.[Id]);
GO

UPDATE t
SET t.[Опубликован] = 1
FROM dbo.[ТоварВитрины] t
JOIN dbo.[Номенклатура] n ON n.[Id] = t.[НоменклатураId]
WHERE n.[ПоказыватьВМагазине] = 1;
GO

PRINT 'alter-storefront-pim.sql: схема PIM обновлена.';
GO
