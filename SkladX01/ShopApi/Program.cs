using ShopApi.Repositories;

var builder = WebApplication.CreateBuilder(args);

// Fail fast: без строки подключения магазин бесполезен.
RequireConnection(builder.Configuration, "SkladDb");

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddScoped<IShopCatalogRepository, ShopCatalogRepository>();

// Витрина читается отдельным фронтендом (другой origin).
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseCors();
app.MapControllers();

app.Run();

static string RequireConnection(IConfiguration configuration, string name)
{
    var value = configuration.GetConnectionString(name);

    if (string.IsNullOrWhiteSpace(value))
    {
        throw new InvalidOperationException(
            $"Строка подключения '{name}' не задана. " +
            "Задайте её через dotnet user-secrets или переменные окружения.");
    }

    return value;
}
