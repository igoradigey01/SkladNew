using SkladApi.Dtos;

namespace SkladApi.Repositories;

public interface IНоменклатураRepository
{
    Task<IReadOnlyList<НоменклатураDto>> GetActiveAsync();

    /// <summary>Добавляет колонку [Вектор], если её ещё нет.</summary>
    Task EnsureVectorColumnAsync();

    /// <summary>Активные позиции без сохранённого вектора.</summary>
    Task<IReadOnlyList<НоменклатураВекторDto>> GetWithoutVectorAsync();

    /// <summary>Активные позиции с сохранённым вектором.</summary>
    Task<IReadOnlyList<НоменклатураВекторDto>> GetWithVectorAsync();

    /// <summary>Сколько активных позиций имеют вектор ожидаемого размера.</summary>
    Task<(int Total, int WithVector)> GetVectorStatsAsync();

    Task UpdateVectorAsync(int id, byte[] vector);

    /// <summary>Быстрый поиск по Код/Артикул/Название для ввода в документ.</summary>
    Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAsync(string query, int limit);

    /// <summary>
    /// Поиск по любому из слов запроса (OR): лексический fallback для распознанных
    /// названий, когда целая фраза не находится (узел эмбеддингов недоступен).
    /// </summary>
    Task<IReadOnlyList<НоменклатураQuickDto>> QuickSearchAnyAsync(
        IReadOnlyList<string> terms, int limit);

    /// <summary>Следующий свободный код вида НМ-00042 (по максимальному существующему).</summary>
    Task<string> GetNextCodeAsync();

    /// <summary>Справочники для быстрого создания: группы, виды, категории, единицы.</summary>
    Task<НоменклатураReferencesDto> GetReferencesAsync();

    /// <summary>Характеристики вида номенклатуры со списками допустимых значений.</summary>
    Task<IReadOnlyList<ХарактеристикаВидаDto>> GetCharacteristicsAsync(int видId);

    /// <summary>Строки «Карточки товара» для админки с фильтрами.</summary>
    Task<IReadOnlyList<НоменклатураАдминDto>> SearchAdminAsync(
        string? q, int? типId, int? группаId, int? видId, int? единицаId,
        DateTime? датаС, DateTime? датаПо, int limit,
        string? статусВитрины = null) =>
        Task.FromResult<IReadOnlyList<НоменклатураАдминDto>>([]);

    /// <summary>Полная карточка номенклатуры для админки.</summary>
    Task<НоменклатураКарточкаDto?> GetCardAsync(int id) =>
        Task.FromResult<НоменклатураКарточкаDto?>(null);

    /// <summary>Полное сохранение карточки и характеристик (PUT).</summary>
    Task<bool> UpdateCardAsync(int id, ОбновитьНоменклатуруКарточкуDto request) =>
        Task.FromResult(false);

    /// <summary>Есть ли по позиции движения прихода/расхода.</summary>
    Task<bool> HasMovementsAsync(int id) => Task.FromResult(false);

    /// <summary>Частичное обновление полей номенклатуры (PATCH).</summary>
    Task<bool> UpdateAsync(int id, ИзменитьНоменклатуруDto request) =>
        Task.FromResult(false);

    /// <summary>Создаёт позицию и значения характеристик в одной транзакции.</summary>
    Task<int> CreateAsync(СоздатьНоменклатуруRequest request);
}
