namespace SkladApi.Services;

/// <summary>Канонические имена ролей ASP.NET Identity.</summary>
public static class AppRoles
{
    public const string Admin = "Администратор";
    public const string Storekeeper = "Кладовщик";

    /// <summary>Роли, которым доступны чтение и черновая работа с ревизиями/остатками.</summary>
    public const string AdminOrStorekeeper = Admin + "," + Storekeeper;
}
