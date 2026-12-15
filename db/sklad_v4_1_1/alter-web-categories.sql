/* Витринное дерево категорий (поверх PIM-слоя Sklad_v4.1.1).

   Что делает:
     1. Создаёт dbo.КатегорииСайта — отдельное от складской классификации
        дерево категорий интернет-магазина.
     2. Добавляет ТоварВитрины.КатегорияСайтаId — явную привязку товара.

   Эффективная категория товара:
     COALESCE(КатегорияСайтаId, категория_по_складской_группе).
   Явная привязка имеет приоритет.

   Скрипт идемпотентен: повторный запуск ничего не ломает. */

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
   1. Категории сайта
   ------------------------------------------------------------------------- */

IF OBJECT_ID('dbo.[КатегорииСайта]', 'U') IS NULL
    CREATE TABLE dbo.[КатегорииСайта]
    (
        [Id]              int IDENTITY(1, 1) NOT NULL,
        [РодительId]      int NULL,
        [Название]        nvarchar(150) NOT NULL,
        [Slug]            nvarchar(160) NOT NULL,
        [ОбложкаПуть]     nvarchar(500) NULL,
        [Порядок]         int NOT NULL
            CONSTRAINT DF_КатегорииСайта_Порядок DEFAULT (0),
        [Показывать]      bit NOT NULL
            CONSTRAINT DF_КатегорииСайта_Показывать DEFAULT (1),
        [СкладскаяГруппаId] int NULL,
        [MetaTitle]       nvarchar(200) NULL,
        [MetaDescription] nvarchar(500) NULL,
        [СоздалId]        nvarchar(450) NULL,
        [ИзменилId]       nvarchar(450) NULL,
        [ДатаСоздания]    datetime2 NOT NULL
            CONSTRAINT DF_КатегорииСайта_ДатаСоздания DEFAULT (SYSUTCDATETIME()),
        [ДатаИзменения]   datetime2 NULL,

        CONSTRAINT PK_КатегорииСайта PRIMARY KEY CLUSTERED ([Id]),
        CONSTRAINT CK_КатегорииСайта_NotSelf
            CHECK ([РодительId] IS NULL OR [РодительId] <> [Id]),
        CONSTRAINT FK_КатегорииСайта_Родитель FOREIGN KEY ([РодительId])
            REFERENCES dbo.[КатегорииСайта] ([Id]),
        CONSTRAINT FK_КатегорииСайта_СкладскаяГруппа
            FOREIGN KEY ([СкладскаяГруппаId])
            REFERENCES dbo.[ГруппаНоменклатуры] ([Id])
    );
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_КатегорииСайта_Slug'
      AND object_id = OBJECT_ID('dbo.[КатегорииСайта]'))
    CREATE UNIQUE INDEX UX_КатегорииСайта_Slug
        ON dbo.[КатегорииСайта] ([Slug]);
GO

/* Одна складская группа — максимум одна витринная категория. */
IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'UX_КатегорииСайта_СкладскаяГруппа'
      AND object_id = OBJECT_ID('dbo.[КатегорииСайта]'))
    CREATE UNIQUE INDEX UX_КатегорииСайта_СкладскаяГруппа
        ON dbo.[КатегорииСайта] ([СкладскаяГруппаId])
        WHERE [СкладскаяГруппаId] IS NOT NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_КатегорииСайта_Родитель_Порядок'
      AND object_id = OBJECT_ID('dbo.[КатегорииСайта]'))
    CREATE INDEX IX_КатегорииСайта_Родитель_Порядок
        ON dbo.[КатегорииСайта] ([РодительId], [Порядок]);
GO

/* ---------------------------------------------------------------------------
   2. Явная привязка товара к витринной категории
   ------------------------------------------------------------------------- */

IF COL_LENGTH('dbo.[ТоварВитрины]', 'КатегорияСайтаId') IS NULL
    ALTER TABLE dbo.[ТоварВитрины] ADD [КатегорияСайтаId] int NULL;
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.indexes
    WHERE name = 'IX_ТоварВитрины_КатегорияСайтаId'
      AND object_id = OBJECT_ID('dbo.[ТоварВитрины]'))
    CREATE INDEX IX_ТоварВитрины_КатегорияСайтаId
        ON dbo.[ТоварВитрины] ([КатегорияСайтаId]);
GO

IF NOT EXISTS (
    SELECT 1 FROM sys.foreign_keys
    WHERE name = 'FK_ТоварВитрины_КатегорииСайта'
      AND parent_object_id = OBJECT_ID('dbo.[ТоварВитрины]'))
    ALTER TABLE dbo.[ТоварВитрины]
        ADD CONSTRAINT FK_ТоварВитрины_КатегорииСайта
            FOREIGN KEY ([КатегорияСайтаId])
            REFERENCES dbo.[КатегорииСайта] ([Id]);
GO

PRINT 'alter-web-categories.sql: витринное дерево категорий создано.';
GO
