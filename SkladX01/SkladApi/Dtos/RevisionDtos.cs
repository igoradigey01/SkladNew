namespace SkladApi.Dtos;

/// <summary>Ревизия в списке.</summary>
public class RevisionListItemDto
{
    public string Code { get; set; } = null!;
    public int Type { get; set; }
    public int Status { get; set; }
    public int СкладId { get; set; }
    public string Склад { get; set; } = null!;
    public DateTime DateStart { get; set; }
    public DateTime DateEnd { get; set; }
    public string? Comment { get; set; }
    public Guid UETR { get; set; }
    public int LinesCount { get; set; }
    public int NonZeroLines { get; set; }
}

/// <summary>Ревизия с позициями.</summary>
public class RevisionDetailDto : RevisionListItemDto
{
    public List<RevisionLineDto> Lines { get; set; } = [];
}

/// <summary>Строка ведомости ревизии.</summary>
public class RevisionLineDto
{
    public int Id { get; set; }
    public int? НоменклатураId { get; set; }
    public string? Код { get; set; }
    public string? Название { get; set; }
    public string Единица { get; set; } = string.Empty;
    public decimal AccountingValue { get; set; }
    public decimal ActualValue { get; set; }
    public decimal Delta { get; set; }
    public string? Comment { get; set; }
}

/// <summary>Позиция остатков склада.</summary>
public class StockRowDto
{
    public int СкладId { get; set; }
    public int НоменклатураId { get; set; }
    public string Код { get; set; } = null!;
    public string Название { get; set; } = null!;
    public string Единица { get; set; } = string.Empty;
    public decimal Остаток { get; set; }
}

/// <summary>Пакетное создание черновиков: один документ на склад.</summary>
public class CreateRevisionsRequest
{
    public List<int> WarehouseIds { get; set; } = [];
    public DateTime? DateEnd { get; set; }
    public string? Comment { get; set; }
}

public class CreateRevisionLineRequest
{
    public int НоменклатураId { get; set; }
    public string? Comment { get; set; }
}

public class UpdateRevisionLineRequest
{
    public decimal? ActualValue { get; set; }
    public string? Comment { get; set; }
}

/// <summary>Итог проведения ревизии.</summary>
public class CompleteRevisionResultDto
{
    public string Code { get; set; } = null!;
    public int Status { get; set; }
    public int ReceiptsCreated { get; set; }
    public int IssuesCreated { get; set; }
    public int ZeroDeltaLines { get; set; }
}

public enum RevisionOperationStatus
{
    Успех,
    РевизияНеНайдена,
    СтрокаНеНайдена,
    НоменклатураНеНайдена,
    Дубль,
    РевизияЗакрыта,
    ОстатокИзменился,
    СкладНеНайден,
}

public sealed record RevisionBatchResult(
    RevisionOperationStatus Status,
    IReadOnlyList<RevisionListItemDto>? Revisions = null,
    int? СкладId = null);

public sealed record RevisionDetailResult(
    RevisionOperationStatus Status,
    RevisionDetailDto? Revision = null,
    string? Message = null,
    string? Code = null);

public sealed record RevisionLineResult(
    RevisionOperationStatus Status,
    RevisionLineDto? Line = null,
    string? Message = null);

public sealed record CompleteRevisionResult(
    RevisionOperationStatus Status,
    CompleteRevisionResultDto? Result = null,
    string? Message = null,
    IReadOnlyList<string>? Details = null);
