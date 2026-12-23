namespace SkladApi.Services;

/// <summary>
/// Канонические значения AuditLog.EntityType. В URL принимаются короткие
/// английские имена (invoice/payment), в базе хранятся эти константы.
/// </summary>
public static class AuditEntityTypes
{
    public const string Invoice = "Invoice";
    public const string Payment = "Payment";
    public const string SupplierInvoice = "SupplierInvoice";
    public const string SupplierPayment = "SupplierPayment";
    public const string LlmSettings = "LlmSettings";
    public const string Client = "Client";
    public const string Supplier = "Supplier";
    public const string CounterpartySettings = "CounterpartySettings";
    public const string User = "User";

    public static string? Normalize(string? entityType) =>
        entityType?.Trim().ToLowerInvariant() switch
        {
            "invoice" or "накладная" => Invoice,
            "payment" or "платеж" or "платёж" => Payment,
            "supplier-invoice" or "приход" => SupplierInvoice,
            "supplier-payment" or "выплата" => SupplierPayment,
            "llm" or "llm-settings" or "настройки llm" => LlmSettings,
            "client" or "клиент" => Client,
            "supplier" or "поставщик" => Supplier,
            "counterparty-settings" or "настройки контрагентов" => CounterpartySettings,
            "user" or "users" or "пользователь" or "пользователи" => User,
            _ => null,
        };
}

/// <summary>Действия, которые пишутся в AuditLog.</summary>
public static class AuditActions
{
    public const string Create = "Create";
    public const string Update = "Update";
    public const string Delete = "Delete";
}
