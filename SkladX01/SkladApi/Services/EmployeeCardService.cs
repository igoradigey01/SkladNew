using HRDB.Data;
using HRDB.Models;
using Microsoft.EntityFrameworkCore;

namespace SkladApi.Services;

/// <summary>
/// Подбор и создание карточки <see cref="Сотрудник"/> для учётной записи.
/// ASP.NET Identity-пользователь в HRDB обязан быть привязан к сотруднику
/// (NOT NULL + уникальный индекс по СотрудникId).
/// </summary>
public sealed class EmployeeCardService
{
    private readonly HRContext _hrContext;

    public EmployeeCardService(HRContext hrContext)
    {
        _hrContext = hrContext;
    }

    public Task<Сотрудник?> FindAsync(int employeeId, CancellationToken cancellationToken = default) =>
        _hrContext.Сотрудники.FirstOrDefaultAsync(x => x.Id == employeeId, cancellationToken);

    public Task<bool> IsTakenAsync(int employeeId, CancellationToken cancellationToken = default) =>
        _hrContext.Users.AnyAsync(x => x.СотрудникId == employeeId, cancellationToken);

    /// <summary>
    /// Создаёт карточку сотрудника с именем <paramref name="name"/>.
    /// Специальность подбирается по роли (для кладовщика — «Кладовщик»),
    /// иначе берётся первая доступная. Если справочник специальностей пуст —
    /// возвращает null.
    /// </summary>
    public async Task<Сотрудник?> CreateAsync(
        string name,
        string role,
        CancellationToken cancellationToken = default)
    {
        var specialtyId = await ResolveSpecialtyIdAsync(role, cancellationToken);

        if (specialtyId is null)
        {
            return null;
        }

        var employee = new Сотрудник
        {
            Имя = name,
            СпециальностьId = specialtyId.Value,
        };

        _hrContext.Сотрудники.Add(employee);
        await _hrContext.SaveChangesAsync(cancellationToken);
        return employee;
    }

    public async Task DeleteAsync(
        Сотрудник employee,
        CancellationToken cancellationToken = default)
    {
        _hrContext.Сотрудники.Remove(employee);
        await _hrContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<int?> ResolveSpecialtyIdAsync(
        string role,
        CancellationToken cancellationToken)
    {
        if (role == AppRoles.Storekeeper)
        {
            var storekeeper = await _hrContext.Специальности
                .AsNoTracking()
                .FirstOrDefaultAsync(x => x.Название == "Кладовщик", cancellationToken);

            if (storekeeper is not null)
            {
                return storekeeper.Id;
            }
        }

        return await _hrContext.Специальности
            .AsNoTracking()
            .OrderBy(x => x.Id)
            .Select(x => (int?)x.Id)
            .FirstOrDefaultAsync(cancellationToken);
    }
}
