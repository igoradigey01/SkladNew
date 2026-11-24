using SkladApi.Dtos;

namespace SkladApi.Repositories;

/// <summary>CRUD справочников номенклатуры (Тип / Группа / Вид).</summary>
public interface IСправочникиRepository
{
    Task<IReadOnlyList<ТипНоменклатурыDto>> GetTypesAsync();
    Task<int> CreateTypeAsync(string название, string? описание);
    Task<bool> UpdateTypeAsync(int id, string? название, string? описание);
    Task<bool> DeactivateTypeAsync(int id);

    Task<IReadOnlyList<СправочникDto>> GetGroupsAsync();
    Task<int> CreateGroupAsync(string название, int? родительId);
    Task<bool> UpdateGroupAsync(int id, string? название);
    Task DeleteGroupAsync(int id);

    Task<IReadOnlyList<СправочникDto>> GetKindsAsync();
    Task<int> CreateKindAsync(string название, string? описание);
    Task<bool> UpdateKindAsync(int id, string? название, string? описание);
    Task<bool> DeactivateKindAsync(int id);
}
