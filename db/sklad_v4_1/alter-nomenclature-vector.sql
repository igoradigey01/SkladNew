/* Вектор эмбеддинга для семантического поиска по номенклатуре.

   SQL Server 2022: типа VECTOR нет, CAST(binary AS real) запрещён
   («Explicit conversion from data type binary to real is not allowed»),
   поэтому T-SQL-функция косинуса на SUBSTRING/CAST не работает.
   Храним varbinary(4096) = 1024 float * 4 байта (модель bge-m3),
   косинус считаем в C# (SkladApi, GET /api/nomenclature/search).

   Скрипт идемпотентен: создаёт колонку или расширяет её до 4096 байт.
   Старые векторы (3072 байта) после расширения попадают в переиндексацию
   (EmbeddingBackfillService / POST /api/nomenclature/embeddings/rebuild). */

IF COL_LENGTH('dbo.Номенклатура', 'Вектор') IS NULL
    ALTER TABLE dbo.[Номенклатура] ADD [Вектор] varbinary(4096) NULL;
ELSE IF (SELECT [max_length]
         FROM sys.columns
         WHERE [object_id] = OBJECT_ID('dbo.Номенклатура')
           AND [name] = 'Вектор') < 4096
    ALTER TABLE dbo.[Номенклатура] ALTER COLUMN [Вектор] varbinary(4096) NULL;
GO
