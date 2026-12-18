using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SkladApi.Dtos;
using SkladDB.Data;
using SkladDB.Models;

namespace SkladApi.Services;

/// <summary>
/// Единая точка правил доступа к контрагентам:
/// администратор может создавать и редактировать всегда;
/// кладовщик может только создавать — по соответствующему флагу из настроек;
/// остальные роли и анонимные запросы доступа не имеют.
/// </summary>
public interface ICounterpartyAccessService
{
    bool IsAuthenticated(ClaimsPrincipal? user);

    bool IsAdmin(ClaimsPrincipal? user);

    Task<ПраваКонтрагентовDto> GetPermissionsAsync(
        ClaimsPrincipal? user,
        CancellationToken cancellationToken = default);

    Task<НастройкиКонтрагентов> GetSettingsAsync(CancellationToken cancellationToken = default);
}

public sealed class CounterpartyAccessService : ICounterpartyAccessService
{
    private readonly SkladContext _context;

    public CounterpartyAccessService(SkladContext context)
    {
        _context = context;
    }

    public bool IsAuthenticated(ClaimsPrincipal? user) =>
        user?.Identity?.IsAuthenticated == true;

    public bool IsAdmin(ClaimsPrincipal? user) =>
        IsAuthenticated(user) && user!.IsInRole(AppRoles.Admin);

    public async Task<ПраваКонтрагентовDto> GetPermissionsAsync(
        ClaimsPrincipal? user,
        CancellationToken cancellationToken = default)
    {
        if (!IsAuthenticated(user))
        {
            return new ПраваКонтрагентовDto();
        }

        if (user!.IsInRole(AppRoles.Admin))
        {
            return new ПраваКонтрагентовDto
            {
                Администратор = true,
                Кладовщик = user.IsInRole(AppRoles.Storekeeper),
                МожноСоздаватьКлиентов = true,
                МожноСоздаватьПоставщиков = true,
                МожноРедактироватьКлиентов = true,
                МожноРедактироватьПоставщиков = true,
            };
        }

        if (user.IsInRole(AppRoles.Storekeeper))
        {
            var settings = await GetSettingsAsync(cancellationToken);

            return new ПраваКонтрагентовDto
            {
                Кладовщик = true,
                МожноСоздаватьКлиентов = settings.РазрешитьКлиентов,
                МожноСоздаватьПоставщиков = settings.РазрешитьПоставщиков,
                МожноРедактироватьКлиентов = false,
                МожноРедактироватьПоставщиков = false,
            };
        }

        return new ПраваКонтрагентовDto();
    }

    public async Task<НастройкиКонтрагентов> GetSettingsAsync(
        CancellationToken cancellationToken = default)
    {
        var settings = await _context.НастройкиКонтрагентов
            .AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == 1, cancellationToken);

        return settings ?? new НастройкиКонтрагентов { Id = 1 };
    }
}
