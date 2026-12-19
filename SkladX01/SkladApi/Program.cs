using EmailService;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Http.Resilience;
using HRDB.Data;
using HRDB.Models;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Polly;
using SkladApi.Hubs;
using SkladApi.Repositories;
using SkladApi.Services;
using SkladDB.Data;
using SkladDB.Services;

var builder = WebApplication.CreateBuilder(args);

// Настройки LLM из админки: файл перекрывает appsettings.json и перечитывается
// при сохранении (reloadOnChange + принудительный Reload в LlmSettingsStore).
// Подключается последним, поэтому имеет наивысший приоритет: при наличии файла
// переменные окружения (например, Ollama__Enabled) и аргументы командной строки
// НЕ перекроют его значения.
builder.Configuration.AddJsonFile(
    LlmSettingsStore.FileName,
    optional: true,
    reloadOnChange: true);

var skladConnection = RequireConnection(builder.Configuration, "SkladDb");
var hrConnection = RequireConnection(builder.Configuration, "HRDb");

builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, HttpCurrentUserService>();

builder.Services.Configure<EmailSettings>(
    builder.Configuration.GetSection(EmailSettings.SectionName));
builder.Services.Configure<WhisperSettings>(
    builder.Configuration.GetSection(WhisperSettings.SectionName));
builder.Services.AddHttpClient(
    WhisperTranscriber.HttpClientName,
    client => client.Timeout = Timeout.InfiniteTimeSpan);
builder.Services.AddSingleton<IWhisperTranscriber, WhisperTranscriber>();
builder.Services.AddScoped<IEmailSender, EmailSender>();

builder.Services.AddScoped<IКлиентRepository, КлиентRepository>();
builder.Services.AddScoped<IMеткаРасчетRepository, МеткаРасчетRepository>();
builder.Services.AddScoped<IОтпущенныйТоварRepository, ОтпущенныйТоварRepository>();
builder.Services.AddScoped<IПринятыеДеньгиRepository, ПринятыеДеньгиRepository>();
builder.Services.AddScoped<IНоменклатураRepository, НоменклатураRepository>();
builder.Services.AddScoped<IPurchasePriceRepository, PurchasePriceRepository>();
builder.Services.AddScoped<IСправочникиRepository, СправочникиRepository>();
builder.Services.AddScoped<IПоставщикRepository, ПоставщикRepository>();
builder.Services.AddScoped<IСделкаПоставщикаRepository, СделкаПоставщикаRepository>();
builder.Services.AddScoped<IПолученныйТоварRepository, ПолученныйТоварRepository>();
builder.Services.AddScoped<IОтданныеДеньгиRepository, ОтданныеДеньгиRepository>();
builder.Services.AddScoped<IСкладRepository, СкладRepository>();
builder.Services.AddScoped<IRevisionRepository, RevisionRepository>();
builder.Services.AddScoped<IStockRepository, StockRepository>();
builder.Services.AddScoped<IClientVoiceSearchService, ClientVoiceSearchService>();
builder.Services.Configure<DeepSeekSettings>(
    builder.Configuration.GetSection(DeepSeekSettings.SectionName));
builder.Services.Configure<OllamaSettings>(
    builder.Configuration.GetSection(OllamaSettings.SectionName));
builder.Services.Configure<EmbeddingSettings>(
    builder.Configuration.GetSection(EmbeddingSettings.SectionName));
builder.Services.Configure<AiRouterSettings>(
    builder.Configuration.GetSection(AiRouterSettings.SectionName));
builder.Services.Configure<EmbeddingBackfillSettings>(
    builder.Configuration.GetSection(EmbeddingBackfillSettings.SectionName));
// Поддержка простых переменных окружения из инструкции по развёртыванию.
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

builder.Services.Configure<MediaSettings>(
    builder.Configuration.GetSection(MediaSettings.SectionName));
builder.Services.AddSingleton<MediaStorage>();
builder.Services.AddScoped<LegacyMediaMigrator>();

// Ollama: сервисы регистрируются всегда, а включают/выключают их фасады
// (Switchable*), которые читают настройки в момент запроса. Поэтому админка
// может менять флаг и адрес без перезапуска приложения.
builder.Services.AddSingleton<LocalNodeStateTracker>();
builder.Services.AddSingleton<GpuSlotLimiter>();

// Локальный провайдер Ollama: Circuit Breaker + таймаут генерации.
builder.Services.AddHttpClient<OllamaMultimodalProvider>((services, client) =>
{
    var ollama = services.GetRequiredService<IOptionsMonitor<OllamaSettings>>().CurrentValue;

    if (Uri.TryCreate(ollama.BaseUrl, UriKind.Absolute, out var baseUri))
    {
        client.BaseAddress = baseUri;
    }

    // Реальный лимит задаёт resilience-pipeline (AddTimeout), а не HttpClient.
    client.Timeout = Timeout.InfiniteTimeSpan;
})
.AddResilienceHandler("local-ai", (pipeline, context) =>
{
    var ollama = context.ServiceProvider
        .GetRequiredService<IOptionsMonitor<OllamaSettings>>().CurrentValue;
    var timeout = TimeSpan.FromSeconds(Math.Clamp(ollama.TimeoutSeconds, 5, 300));

    pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
    {
        SamplingDuration = TimeSpan.FromSeconds(60),
        FailureRatio = 0.5,
        MinimumThroughput = 2,
        BreakDuration = TimeSpan.FromSeconds(30),
    });
    pipeline.AddTimeout(timeout);
});

builder.Services.AddTransient<ILocalAiProvider, SwitchableLocalAiProvider>();

// Быстрый зонд живости Ollama (600 мс).
builder.Services.AddHttpClient<OllamaHealthProbe>((services, client) =>
{
    var ollama = services.GetRequiredService<IOptionsMonitor<OllamaSettings>>().CurrentValue;

    if (Uri.TryCreate(ollama.BaseUrl, UriKind.Absolute, out var baseUri))
    {
        client.BaseAddress = baseUri;
    }

    client.Timeout = TimeSpan.FromMilliseconds(600);
});

builder.Services.AddTransient<ILocalNodeHealthProbe, SwitchableLocalNodeHealthProbe>();

// Облачный провайдер DeepSeek Flash (vision + JSON Output).
builder.Services.AddHttpClient<DeepSeekMultimodalProvider>((services, client) =>
{
    var deepSeek = services.GetRequiredService<IOptionsMonitor<DeepSeekSettings>>().CurrentValue;

    if (Uri.TryCreate(deepSeek.BaseUrl, UriKind.Absolute, out var baseUri))
    {
        client.BaseAddress = baseUri;
    }

    // Реальные лимиты задаёт resilience-pipeline (Attempt/TotalRequestTimeout).
    client.Timeout = Timeout.InfiniteTimeSpan;
})
.AddResilienceHandler("deepseek", (pipeline, context) =>
{
    var deepSeek = context.ServiceProvider
        .GetRequiredService<IOptionsMonitor<DeepSeekSettings>>().CurrentValue;
    var attempt = TimeSpan.FromSeconds(Math.Clamp(deepSeek.TimeoutSeconds, 5, 300));

    // Попытка: TimeoutSeconds; весь запрос (с учётом одного ретрая) — TimeoutSeconds * 2.
    pipeline.AddTimeout(attempt);
    pipeline.AddCircuitBreaker(new HttpCircuitBreakerStrategyOptions
    {
        SamplingDuration = TimeSpan.FromSeconds(60),
        FailureRatio = 0.5,
        MinimumThroughput = 100,
        BreakDuration = TimeSpan.FromSeconds(5),
    });
    pipeline.AddRetry(new HttpRetryStrategyOptions
    {
        MaxRetryAttempts = 1,
        BackoffType = DelayBackoffType.Exponential,
        UseJitter = true,
    });
    pipeline.AddTimeout(TimeSpan.FromSeconds(Math.Clamp(deepSeek.TimeoutSeconds, 5, 300) * 2));
});

builder.Services.AddTransient<ICloudAiProvider>(
    services => services.GetRequiredService<DeepSeekMultimodalProvider>());

builder.Services.AddScoped<SmartAiRouter>();
builder.Services.AddScoped<IMultimodalRecognitionService, MultimodalRecognitionService>();

// Асинхронная очередь тяжёлых файлов + SignalR-пуш результата.
builder.Services.AddSignalR();
builder.Services.AddSingleton<ParsingJobQueue>();
builder.Services.AddHostedService<ParsingQueueWorker>();

builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
builder.Services.AddScoped<IEmployeeContext, EmployeeContext>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<ICounterpartyAccessService, CounterpartyAccessService>();
builder.Services.AddScoped<ICounterpartyService, CounterpartyService>();
builder.Services.AddScoped<EmployeeCardService>();
builder.Services.AddScoped<IUserAdminService, UserAdminService>();
builder.Services.AddScoped<IdentitySeedService>();

// Настройки LLM из админки и единый статус для индикатора в шапке.
builder.Services.AddSingleton<ILlmSettingsStore, LlmSettingsStore>();
builder.Services.AddSingleton<LlmStatusService>();

builder.Services.AddHttpClient<OllamaEmbeddingService>((services, client) =>
{
    var embeddings = services
        .GetRequiredService<IOptionsMonitor<EmbeddingSettings>>().CurrentValue;

    if (Uri.TryCreate(embeddings.BaseUrl, UriKind.Absolute, out var baseUri))
    {
        client.BaseAddress = baseUri;
    }

    client.Timeout = TimeSpan.FromSeconds(Math.Clamp(embeddings.TimeoutSeconds, 5, 300));
});
builder.Services.AddTransient<IEmbeddingService, SwitchableEmbeddingService>();

builder.Services.AddHttpClient<EmbeddingsHealthProbe>((services, client) =>
{
    var embeddings = services
        .GetRequiredService<IOptionsMonitor<EmbeddingSettings>>().CurrentValue;

    if (Uri.TryCreate(embeddings.BaseUrl, UriKind.Absolute, out var baseUri))
    {
        client.BaseAddress = baseUri;
    }

    client.Timeout = TimeSpan.FromMilliseconds(600);
});

builder.Services.AddTransient<IEmbeddingsHealthProbe, SwitchableEmbeddingsHealthProbe>();

builder.Services.AddHttpClient("ollama", (services, client) =>
{
    var ollama = services.GetRequiredService<IOptionsMonitor<OllamaSettings>>().CurrentValue;
    client.Timeout = TimeSpan.FromSeconds(ollama.TimeoutSeconds);
});

// Backfill эмбеддингов: hosted всегда, но при выключенной модели цикл пропускается.
builder.Services.AddHostedService<EmbeddingBackfillService>();

builder.Services.AddHttpClient("deepseek", (services, client) =>
{
    var deepSeek = services.GetRequiredService<IOptionsMonitor<DeepSeekSettings>>().CurrentValue;

    if (Uri.TryCreate(deepSeek.BaseUrl, UriKind.Absolute, out var baseUri))
    {
        client.BaseAddress = baseUri;
    }

    client.Timeout = TimeSpan.FromSeconds(deepSeek.TimeoutSeconds);
});

// Проверка интернета для индикатора: любой HTTP-ответ = сеть доступна.
builder.Services.AddHttpClient("internet", client =>
{
    client.Timeout = TimeSpan.FromSeconds(5);
});

builder.Services.AddDbContext<HRContext>(options =>
    options.UseNpgsql(hrConnection, o => o.UseVector()));

builder.Services.AddDbContext<SkladContext>(options =>
    options.UseNpgsql(skladConnection, o => o.UseVector()));

builder.Services.AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        options.SignIn.RequireConfirmedAccount = false;
        options.User.RequireUniqueEmail = false;

        // Удобные складские пароли и дефолтные admin/manager: минимум 4 символа,
        // остальные требования Identity отключены.
        options.Password.RequiredLength = 4;
        options.Password.RequireDigit = false;
        options.Password.RequireLowercase = false;
        options.Password.RequireUppercase = false;
        options.Password.RequireNonAlphanumeric = false;
    })
    .AddEntityFrameworkStores<HRContext>()
    .AddDefaultTokenProviders();

// Для API не отдаём HTML-редирект на страницу входа: анонимный запрос — 401,
// нехватка прав — 403.
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Events.OnRedirectToLogin = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };

    options.Events.OnRedirectToAccessDenied = context =>
    {
        if (context.Request.Path.StartsWithSegments("/api"))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            return Task.CompletedTask;
        }

        context.Response.Redirect(context.RedirectUri);
        return Task.CompletedTask;
    };
});

// SkladApi работает за Caddy: без ForwardedHeaders приложение видит HTTP
// и не выставляет Secure-cookie Identity при HTTPS на прокси.
builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders =
        ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

builder.Services.AddAuthorization();
builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen();

builder.Services.AddExceptionHandler<GlobalExceptionHandler>();
builder.Services.AddProblemDetails();

var app = builder.Build();

if (args.Any(arg => string.Equals(arg, "--migrate-media", StringComparison.OrdinalIgnoreCase)))
{
    using var scope = app.Services.CreateScope();
    await scope.ServiceProvider
        .GetRequiredService<LegacyMediaMigrator>()
        .RunAsync(CancellationToken.None);
    return;
}

// Идемпотентный seed ролей и учётных записей по умолчанию (admin/manager).
// Ошибки seed логируются внутри сервиса и не прерывают старт API.
using (var seedScope = app.Services.CreateScope())
{
    await seedScope.ServiceProvider
        .GetRequiredService<IdentitySeedService>()
        .SeedAsync();
}

WarnIfWhisperMissing(app);
LogLlmMode(app);

app.UseForwardedHeaders();
app.UseExceptionHandler();

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();
app.MapHub<ParsingHub>("/hubs/parsing");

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

static void WarnIfWhisperMissing(WebApplication app)
{
    var transcriber = app.Services.GetRequiredService<IWhisperTranscriber>();

    if (transcriber.IsConfigured)
    {
        app.Logger.LogInformation(
            "Whisper: сервер {Endpoint}, модель {Model}, таймаут {Timeout} с.",
            transcriber.Endpoint,
            transcriber.Model,
            app.Configuration.GetValue<int>("Whisper:TimeoutSeconds"));

        return;
    }

    var message =
        "Сервер распознавания речи не настроен: задайте Whisper:Endpoint " +
        "(например, http://127.0.0.1:8010). Голосовой ввод через X-01 Whisper " +
        "и поле audio в /api/recognition/parse будут отвечать 503.";

    if (app.Configuration.GetValue<bool>("Whisper:Required"))
    {
        throw new InvalidOperationException(message);
    }

    app.Logger.LogWarning("{Message}", message);
}

static void LogLlmMode(WebApplication app)
{
    var local = app.Configuration.GetSection(OllamaSettings.SectionName);
    var embeddings = app.Configuration
        .GetSection(EmbeddingSettings.SectionName)
        .Get<EmbeddingSettings>() ?? new EmbeddingSettings();
    var cloud = app.Configuration.GetSection(DeepSeekSettings.SectionName);

    app.Logger.LogInformation(
        "LLM: Ollama={LocalEnabled} ({LocalUrl}), облако={CloudEnabled} ({CloudUrl}), " +
        "эмбеддинги={EmbeddingsEnabled} ({EmbeddingsUrl}, {EmbeddingsModel}, {Dimensions}D). " +
        "Настройки из админки хранятся в {File} и применяются без перезапуска.",
        local.GetValue<bool>(nameof(OllamaSettings.Enabled)),
        local[nameof(OllamaSettings.BaseUrl)],
        cloud.GetValue<bool>(nameof(DeepSeekSettings.Enabled)),
        cloud[nameof(DeepSeekSettings.BaseUrl)],
        embeddings.Enabled,
        embeddings.BaseUrl,
        embeddings.Model,
        embeddings.Dimensions,
        LlmSettingsStore.FileName);
}
