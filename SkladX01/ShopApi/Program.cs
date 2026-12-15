using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using ShopApi.Repositories;
using ShopApi.Services;

var builder = WebApplication.CreateBuilder(args);

// Fail fast: без строки подключения магазин бесполезен.
RequireConnection(builder.Configuration, "SkladDb");

var mediaStoragePath = Environment.GetEnvironmentVariable("MEDIA_STORAGE_PATH");
var mediaPublicBaseUrl = Environment.GetEnvironmentVariable("MEDIA_PUBLIC_BASE_URL");

if (!string.IsNullOrWhiteSpace(mediaStoragePath))
{
    builder.Configuration["Media:StoragePath"] = mediaStoragePath;
}

if (!string.IsNullOrWhiteSpace(mediaPublicBaseUrl))
{
    builder.Configuration["Media:PublicBaseUrl"] = mediaPublicBaseUrl;
}

builder.Services.Configure<MediaOptions>(
    builder.Configuration.GetSection(MediaOptions.SectionName));

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddScoped<IShopCatalogRepository, ShopCatalogRepository>();

// Витрина читается отдельным фронтендом (другой origin).
builder.Services.AddCors(options =>
    options.AddDefaultPolicy(policy =>
        policy.AllowAnyOrigin().AllowAnyHeader().AllowAnyMethod()));

var app = builder.Build();

var mediaOptions = app.Services
    .GetRequiredService<Microsoft.Extensions.Options.IOptions<MediaOptions>>()
    .Value;
var mediaRoot = mediaOptions.ResolvePhysicalPath(app.Environment.ContentRootPath);
Directory.CreateDirectory(mediaRoot);

app.UseSwagger();
app.UseSwaggerUI();

// Файлы витрины: имена GUID-овые и не меняются, поэтому кэш immutable.
var contentTypeProvider = new FileExtensionContentTypeProvider();
contentTypeProvider.Mappings[".jpg"] = "image/jpeg";
contentTypeProvider.Mappings[".jpeg"] = "image/jpeg";
contentTypeProvider.Mappings[".png"] = "image/png";
contentTypeProvider.Mappings[".webp"] = "image/webp";

app.UseStaticFiles(new StaticFileOptions
{
    FileProvider = new PhysicalFileProvider(mediaRoot),
    RequestPath = "/media",
    ContentTypeProvider = contentTypeProvider,
    ServeUnknownFileTypes = false,
    OnPrepareResponse = context =>
    {
        context.Context.Response.Headers.CacheControl =
            "public,max-age=31536000,immutable";
    },
});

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
