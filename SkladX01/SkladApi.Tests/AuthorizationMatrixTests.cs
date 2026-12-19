using System.Reflection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Routing;
using SkladApi.Controllers;
using SkladApi.Hubs;
using SkladApi.Services;
using Xunit;

namespace SkladApi.Tests;

/// <summary>
/// Рефлексия по всем действиям SkladApi: каждое действие должно быть явно
/// отнесено к публичному белому списку, staff-ролям или администратору.
/// Новый контроллер/экшен без записи в матрице уронит тест.
/// </summary>
public class AuthorizationMatrixTests
{
    private const string Anonymous = "Anonymous";
    private const string Staff = "Staff";
    private const string Admin = "Admin";

    private static readonly Dictionary<string, string> Expected = new()
    {
        // Публичный белый список.
        ["AuthController.Login"] = Anonymous,
        ["AuthController.Logout"] = Anonymous,
        ["AuthController.Me"] = Anonymous,
        ["HealthController.Get"] = Anonymous,
        ["LlmController.Status"] = Anonymous,

        // Администратор.
        ["AuditController.GetHistory"] = Admin,
        ["LlmController.Settings"] = Admin,
        ["LlmController.Update"] = Admin,
        ["LlmController.Test"] = Admin,
        ["UsersController.GetUsers"] = Admin,
        ["UsersController.CreateUser"] = Admin,
        ["UsersController.ChangeRole"] = Admin,
        ["UsersController.ResetPassword"] = Admin,
        ["UsersController.SetStatus"] = Admin,
        ["CounterpartySettingsController.GetSettings"] = Admin,
        ["CounterpartySettingsController.UpdateSettings"] = Admin,
        ["NomenclatureController.RebuildEmbeddings"] = Admin,
        ["NomenclatureController.Admin"] = Admin,
        ["NomenclatureController.UpdateCard"] = Admin,
        ["NomenclatureController.Update"] = Admin,
        ["NomenclatureController.Create"] = Admin,
        ["NomenclaturePhotoController.Upload"] = Admin,
        ["NomenclaturePhotoController.Delete"] = Admin,
        ["RevisionController.Complete"] = Admin,
        ["ВитринаController.Get"] = Admin,
        ["ВитринаController.Upsert"] = Admin,
        ["ВитринаController.SuggestSlug"] = Admin,
        ["ВитринаController.AddPhotos"] = Admin,
        ["ВитринаController.ReorderPhotos"] = Admin,
        ["ВитринаController.PatchPhoto"] = Admin,
        ["ВитринаController.DeletePhoto"] = Admin,
        ["КатегорииСайтаController.GetAll"] = Admin,
        ["КатегорииСайтаController.GetById"] = Admin,
        ["КатегорииСайтаController.Create"] = Admin,
        ["КатегорииСайтаController.Update"] = Admin,
        ["КатегорииСайтаController.Delete"] = Admin,
        ["КатегорииСайтаController.SetVisibility"] = Admin,
        ["КатегорииСайтаController.Move"] = Admin,
        ["КатегорииСайтаController.UploadImage"] = Admin,
        ["КатегорииСайтаController.DeleteImage"] = Admin,
        ["КатегорииСайтаController.SuggestSlug"] = Admin,
        ["СправочникиController.GetTypes"] = Admin,
        ["СправочникиController.CreateType"] = Admin,
        ["СправочникиController.UpdateType"] = Admin,
        ["СправочникиController.DeactivateType"] = Admin,
        ["СправочникиController.GetGroups"] = Admin,
        ["СправочникиController.CreateGroup"] = Admin,
        ["СправочникиController.UpdateGroup"] = Admin,
        ["СправочникиController.DeleteGroup"] = Admin,
        ["СправочникиController.GetKinds"] = Admin,
        ["СправочникиController.CreateKind"] = Admin,
        ["СправочникиController.UpdateKind"] = Admin,
        ["СправочникиController.DeactivateKind"] = Admin,

        // Администратор или кладовщик.
        ["CounterpartySettingsController.GetPermissions"] = Staff,
        ["NomenclatureController.Get"] = Staff,
        ["NomenclatureController.Search"] = Staff,
        ["NomenclatureController.Candidates"] = Staff,
        ["NomenclatureController.CandidatesBatch"] = Staff,
        ["NomenclatureController.EmbeddingsStatus"] = Staff,
        ["NomenclatureController.QuickSearch"] = Staff,
        ["NomenclatureController.NextCode"] = Staff,
        ["NomenclatureController.LastPrice"] = Staff,
        ["NomenclatureController.References"] = Staff,
        ["NomenclatureController.Card"] = Staff,
        ["NomenclatureController.Characteristics"] = Staff,
        ["NomenclaturePhotoController.Get"] = Staff,
        ["RecognitionController.ParseInvoice"] = Staff,
        ["RecognitionController.Transcribe"] = Staff,
        ["RecognitionController.ParseInvoiceAsync"] = Staff,
        ["RevisionController.GetRevisions"] = Staff,
        ["RevisionController.GetRevision"] = Staff,
        ["RevisionController.CreateRevisions"] = Staff,
        ["RevisionController.AddLine"] = Staff,
        ["RevisionController.UpdateLine"] = Staff,
        ["RevisionController.DeleteLine"] = Staff,
        ["RevisionController.Refresh"] = Staff,
        ["StockController.GetStock"] = Staff,
        ["СкладController.GetWarehouses"] = Staff,

        ["КлиентController.GetClients"] = Staff,
        ["КлиентController.GetClient"] = Staff,
        ["КлиентController.CreateClient"] = Staff,
        ["КлиентController.UpdateClient"] = Staff,
        ["КлиентController.GetClientSummary"] = Staff,
        ["КлиентController.GetClientMarks"] = Staff,
        ["КлиентController.GetDealProducts"] = Staff,
        ["КлиентController.GetDealPayments"] = Staff,
        ["КлиентController.GetInvoiceRows"] = Staff,
        ["КлиентController.UpdateInvoiceRows"] = Staff,
        ["КлиентController.CreateInvoice"] = Staff,
        ["КлиентController.CreatePayment"] = Staff,
        ["КлиентController.UpdatePayment"] = Staff,
        ["КлиентController.DeleteInvoice"] = Staff,
        ["КлиентController.DeletePayment"] = Staff,
        ["КлиентController.CreateDeal"] = Staff,
        ["КлиентController.SearchClientsByVoice"] = Staff,

        ["ПоставщикController.GetSuppliers"] = Staff,
        ["ПоставщикController.GetSupplier"] = Staff,
        ["ПоставщикController.CreateSupplier"] = Staff,
        ["ПоставщикController.UpdateSupplier"] = Staff,
        ["ПоставщикController.GetSupplierSummary"] = Staff,
        ["ПоставщикController.GetSupplierDeals"] = Staff,
        ["ПоставщикController.CreateDeal"] = Staff,
        ["ПоставщикController.GetDealProducts"] = Staff,
        ["ПоставщикController.GetDealPayments"] = Staff,
        ["ПоставщикController.CreateReceipt"] = Staff,
        ["ПоставщикController.CreatePayment"] = Staff,
        ["ПоставщикController.GetReceiptRows"] = Staff,
        ["ПоставщикController.UpdateReceiptRows"] = Staff,
        ["ПоставщикController.UpdatePayment"] = Staff,
        ["ПоставщикController.DeleteReceipt"] = Staff,
        ["ПоставщикController.DeletePayment"] = Staff,
    };

    [Fact]
    public void Every_controller_action_matches_the_authorization_matrix()
    {
        var actions = GetControllerActions();

        Assert.Equal(
            Expected.Keys.OrderBy(key => key),
            actions.Keys.OrderBy(key => key));

        foreach (var (key, action) in actions)
        {
            var expected = Expected[key];
            var allowAnonymous = HasAttribute<AllowAnonymousAttribute>(action.Controller)
                || HasAttribute<AllowAnonymousAttribute>(action.Method);
            var authorizeAttributes = GetAuthorizeAttributes(action);

            if (expected == Anonymous)
            {
                Assert.True(allowAnonymous, $"{key} должен быть в публичном белом списке");
                continue;
            }

            Assert.False(allowAnonymous, $"{key} не должен быть AllowAnonymous");
            Assert.NotEmpty(authorizeAttributes);

            if (expected == Admin)
            {
                Assert.Contains(
                    authorizeAttributes,
                    attr => attr.Roles == AppRoles.Admin);
            }
            else
            {
                Assert.Contains(
                    authorizeAttributes,
                    attr => attr.Roles == AppRoles.AdminOrStorekeeper);
                Assert.DoesNotContain(
                    action.Method.GetCustomAttributes<AuthorizeAttribute>(inherit: true),
                    attr => attr.Roles == AppRoles.Admin);
            }
        }
    }

    [Fact]
    public void Parsing_hub_requires_staff_role()
    {
        var attribute = typeof(ParsingHub)
            .GetCustomAttributes<AuthorizeAttribute>(inherit: true)
            .Single();

        Assert.Equal(AppRoles.AdminOrStorekeeper, attribute.Roles);
    }

    [Fact]
    public void Public_allow_list_is_exactly_the_documented_set()
    {
        var publicKeys = Expected
            .Where(pair => pair.Value == Anonymous)
            .Select(pair => pair.Key)
            .OrderBy(key => key);

        Assert.Equal(
            new[]
            {
                "AuthController.Login",
                "AuthController.Logout",
                "AuthController.Me",
                "HealthController.Get",
                "LlmController.Status",
            },
            publicKeys);
    }

    private static Dictionary<string, (Type Controller, MethodInfo Method)> GetControllerActions()
    {
        var result = new Dictionary<string, (Type Controller, MethodInfo Method)>();

        foreach (var type in typeof(AuditController).Assembly.GetTypes()
                     .Where(type => type.Namespace == "SkladApi.Controllers"
                         && type.IsClass
                         && !type.IsAbstract
                         && type.Name.EndsWith("Controller", StringComparison.Ordinal)))
        {
            foreach (var method in type.GetMethods(
                         BindingFlags.Public
                         | BindingFlags.Instance
                         | BindingFlags.DeclaredOnly))
            {
                if (!method.GetCustomAttributes<HttpMethodAttribute>(inherit: true).Any())
                {
                    continue;
                }

                var key = $"{type.Name}.{method.Name}";

                Assert.False(result.ContainsKey(key), $"Дублирующийся ключ действия: {key}");
                result[key] = (type, method);
            }
        }

        return result;
    }

    private static List<AuthorizeAttribute> GetAuthorizeAttributes(
        (Type Controller, MethodInfo Method) action)
    {
        var attributes = new List<AuthorizeAttribute>();

        attributes.AddRange(
            action.Controller.GetCustomAttributes<AuthorizeAttribute>(inherit: true));
        attributes.AddRange(
            action.Method.GetCustomAttributes<AuthorizeAttribute>(inherit: true));

        return attributes;
    }

    private static bool HasAttribute<T>(MemberInfo member)
        where T : Attribute =>
        member.GetCustomAttributes<T>(inherit: true).Any();
}
