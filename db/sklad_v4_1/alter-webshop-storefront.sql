/* Витринный слой веб-магазина (фаза 3).

   ТоварВитрины — оверлей 1:1 к Номенклатуре: SEO-описание, наценка (метаданные,
   цену НЕ меняет), порядок сортировки. ФотоВитрины — дополнительные фото
   (несколько на позицию, порядок задаётся). */

IF OBJECT_ID('dbo.ТоварВитрины', 'U') IS NULL
    CREATE TABLE dbo.[ТоварВитрины]
    (
        [НоменклатураId] int NOT NULL,
        [SeoОписание]    nvarchar(1000) NULL,
        [Наценка]        decimal(18, 2) NULL,
        [Порядок]        int NOT NULL CONSTRAINT DF_ТоварВитрины_Порядок DEFAULT (0),
        [ДатаСоздания]   datetime NOT NULL CONSTRAINT DF_ТоварВитрины_ДатаСоздания DEFAULT (GETDATE()),
        [ДатаИзменения]  datetime NULL,

        CONSTRAINT PK_ТоварВитрины PRIMARY KEY CLUSTERED ([НоменклатураId]),
        CONSTRAINT FK_ТоварВитрины_Номенклатура FOREIGN KEY ([НоменклатураId])
            REFERENCES dbo.[Номенклатура] (Id)
            ON UPDATE CASCADE ON DELETE CASCADE
    );
GO

IF OBJECT_ID('dbo.ФотоВитрины', 'U') IS NULL
    CREATE TABLE dbo.[ФотоВитрины]
    (
        [Id]             int IDENTITY(1, 1) NOT NULL,
        [НоменклатураId] int NOT NULL,
        [Данные]         varbinary(MAX) NOT NULL,
        [Порядок]        int NOT NULL CONSTRAINT DF_ФотоВитрины_Порядок DEFAULT (0),
        [ДатаСоздания]   datetime NOT NULL CONSTRAINT DF_ФотоВитрины_ДатаСоздания DEFAULT (GETDATE()),

        CONSTRAINT PK_ФотоВитрины PRIMARY KEY CLUSTERED ([Id]),
        CONSTRAINT FK_ФотоВитрины_Номенклатура FOREIGN KEY ([НоменклатураId])
            REFERENCES dbo.[Номенклатура] (Id)
            ON UPDATE CASCADE ON DELETE CASCADE
    );
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = 'IX_ФотоВитрины_НоменклатураId')
    CREATE INDEX IX_ФотоВитрины_НоменклатураId
        ON dbo.[ФотоВитрины] ([НоменклатураId], [Порядок]);
GO
