/* Тип номенклатуры становится справочником; Категория объединяется с Типом.

   Было: Номенклатура.ТипId (int 1/2/3, захардкожен) + справочник КатегорияНоменклатуры
   (Товар/Материал/Услуга — дублировал Тип). Стало: справочник ТипНоменклатуры,
   FK Номенклатура.ТипId -> ТипНоменклатуры, Категория удалена. */

-- 1. Справочник типов номенклатуры
IF OBJECT_ID('dbo.ТипНоменклатуры', 'U') IS NULL
BEGIN
    CREATE TABLE dbo.[ТипНоменклатуры]
    (
        [Id]           int IDENTITY(1, 1) NOT NULL,
        [Название]     nvarchar(50) NOT NULL,
        [Описание]     nvarchar(500) NULL,
        [Активен]      bit NOT NULL CONSTRAINT DF_ТипНоменклатуры_Активен DEFAULT (1),
        [ДатаСоздания] datetime NOT NULL CONSTRAINT DF_ТипНоменклатуры_ДатаСоздания DEFAULT (GETDATE()),

        CONSTRAINT PK_ТипНоменклатуры PRIMARY KEY CLUSTERED ([Id]),
        CONSTRAINT UQ_ТипНоменклатуры_Название UNIQUE ([Название])
    );

    SET IDENTITY_INSERT dbo.[ТипНоменклатуры] ON;
    INSERT INTO dbo.[ТипНоменклатуры] ([Id], [Название], [Описание]) VALUES
        (1, N'Товар',           N'готовая продукция и материалы на складе'),
        (2, N'Услуга',          N'доставка, сборка, распил'),
        (3, N'Работа',          N'изготовление на заказ'),
        (4, N'Набор (комплект)', N'комплект из нескольких позиций'),
        (5, N'Тара',            N'упаковка, возвратная тара');
    SET IDENTITY_INSERT dbo.[ТипНоменклатуры] OFF;
END
GO

-- 2. Снять жёсткий CHECK на тип (теперь справочник, 5 значений)
IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = 'CK_Номенклатура_Тип' AND parent_object_id = OBJECT_ID('dbo.Номенклатура'))
    ALTER TABLE dbo.[Номенклатура] DROP CONSTRAINT CK_Номенклатура_Тип;
GO

-- 2.1 FK Номенклатура.ТипId -> ТипНоменклатуры
IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Номенклатура_ТипНоменклатуры')
    ALTER TABLE dbo.[Номенклатура]
        ADD CONSTRAINT FK_Номенклатура_ТипНоменклатуры FOREIGN KEY ([ТипId])
        REFERENCES dbo.[ТипНоменклатуры] ([Id]) ON UPDATE CASCADE ON DELETE NO ACTION;
GO

-- 3. Убрать Категорию (индекс, FK, колонку, таблицу)
IF EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Номенклатура_Группа' AND object_id = OBJECT_ID('dbo.Номенклатура'))
    DROP INDEX IX_Номенклатура_Группа ON dbo.[Номенклатура];
GO

IF EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = 'FK_Номенклатура_Категория')
    ALTER TABLE dbo.[Номенклатура] DROP CONSTRAINT FK_Номенклатура_Категория;
GO

IF COL_LENGTH('dbo.Номенклатура', 'КатегорияId') IS NOT NULL
    ALTER TABLE dbo.[Номенклатура] DROP COLUMN [КатегорияId];
GO

-- Пересоздать индекс только по группе (без Категории)
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_Номенклатура_Группа' AND object_id = OBJECT_ID('dbo.Номенклатура'))
    CREATE NONCLUSTERED INDEX IX_Номенклатура_Группа
        ON dbo.[Номенклатура] ([ГруппаId]);
GO

IF OBJECT_ID('dbo.КатегорияНоменклатуры', 'U') IS NOT NULL
    DROP TABLE dbo.[КатегорияНоменклатуры];
GO
