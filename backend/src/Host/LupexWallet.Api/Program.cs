using System.Text;
using LupexWallet.Api;
using LupexWallet.Api.Auth;
using LupexWallet.Api.Auth.Google;
using LupexWallet.Api.Auth.Integration;
using LupexWallet.Api.E2E;
using LupexWallet.Api.Maintenance;
using LupexWallet.Audit.Api;
using LupexWallet.Audit.Infrastructure;
using LupexWallet.BalanceHistory.Api;
using LupexWallet.BalanceHistory.Infrastructure;
using LupexWallet.BuildingBlocks.Infrastructure;
using LupexWallet.Budgeting.Api;
using LupexWallet.Budgeting.Infrastructure;
using LupexWallet.Debts.Api;
using LupexWallet.Debts.Infrastructure;
using LupexWallet.ExchangeRates.Api;
using LupexWallet.ExchangeRates.Infrastructure;
using LupexWallet.Funds.Api;
using LupexWallet.Funds.Infrastructure;
using LupexWallet.Operations.Api;
using LupexWallet.Operations.Infrastructure;
using LupexWallet.Planning.Api;
using LupexWallet.Planning.Infrastructure;
using LupexWallet.ReferenceData.Api;
using LupexWallet.ReferenceData.Infrastructure;
using LupexWallet.Reporting.Api;
using LupexWallet.Reporting.Infrastructure;
using LupexWallet.Wallets.Api;
using LupexWallet.Wallets.Infrastructure;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

var builder = WebApplication.CreateBuilder(args);

// ---- Управляемые часы e2e-стенда (ADR-0020 §1, #116): только Development + E2E:ControllableClock=true; флаг в другом
// окружении — отказ запуска (проверяется первым, до остальной конфигурации).
var e2eClock = E2EClock.IsEnabled(builder.Configuration, builder.Environment);

// ---- Auth (Host — сквозная забота, не DDD-модуль: high-level-architecture.md, §8) ----
builder.Services
    .AddOptions<AuthOptions>()
    .Bind(builder.Configuration.GetSection(AuthOptions.SectionName))
    .ValidateDataAnnotations();

// ---- Auth mode and Google sign-in settings (ADR-0033 §2): fail-closed before anything else is built ----
AuthConfigurationValidator.EnsureValid(builder.Configuration, builder.Environment.IsDevelopment());

if (!builder.Environment.IsDevelopment())
{
    if (string.IsNullOrWhiteSpace(builder.Configuration.GetConnectionString("LupexWallet")))
    {
        throw new InvalidOperationException(
            "ConnectionStrings:LupexWallet обязательна вне Development — задайте через переменную окружения " +
            "ConnectionStrings__LupexWallet или secret manager. См. README.md.");
    }
}

builder.Services.AddSingleton<TokenService>();
builder.Services.AddLupexWalletRateLimiting(builder.Configuration);
// ---- Google sign-in of the owner (ADR-0033): OIDC client, in-memory attempt store, owner policy, GoogleOnly amr check ----
builder.Services.AddGoogleOwnerSignIn();

var jwtSigningKey = builder.Configuration[$"{AuthOptions.SectionName}:JwtSigningKey"] ?? string.Empty;
var jwtIssuer = builder.Configuration[$"{AuthOptions.SectionName}:JwtIssuer"] ?? "LupexWallet";
var jwtAudience = builder.Configuration[$"{AuthOptions.SectionName}:JwtAudience"] ?? "LupexWallet";

// ADR-0034: the default scheme "Bearer" is a policy scheme — `Bearer lwi_…` → integration credentials, anything else →
// the owner's JWT (scheme OwnerJwt). Integrations are disabled by default (Integrations:Enabled).
builder.Services.AddIntegrationAccess(builder.Configuration);
builder.Services
    .AddAuthentication(AuthSchemes.Default)
    .AddIntegrationScheme()
    .AddJwtBearer(AuthSchemes.OwnerJwt, options =>
    {
        options.TokenValidationParameters = new TokenValidationParameters
        {
            AuthenticationType = AuthSchemes.OwnerJwt,
            ValidateIssuer = true,
            ValidIssuer = jwtIssuer,
            ValidateAudience = true,
            ValidAudience = jwtAudience,
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(
                string.IsNullOrEmpty(jwtSigningKey) ? "development-only-placeholder-key-not-secure!!" : jwtSigningKey)),
            ValidateLifetime = true,
            ClockSkew = TimeSpan.FromMinutes(1),
        };
    });
// The token's `exp` comes from the application clock (TokenService, ADR-0017 §2), so its lifetime is checked against that
// clock too. In Production both clocks are the system one — nothing changes. On the e2e stand the clock can be moved
// (ADR-0020 §1): a token issued under a clock moved back would be expired by the system time, and a token issued before
// the clock was moved forward — by the application time; a token is accepted while it is alive by either clock.
builder.Services.AddOptions<JwtBearerOptions>(AuthSchemes.OwnerJwt)
    .Configure<TimeProvider>((options, timeProvider) =>
        options.TokenValidationParameters.LifetimeValidator = (notBefore, expires, _, parameters) =>
        {
            var systemNow = DateTime.UtcNow;
            var applicationNow = timeProvider.GetUtcNow().UtcDateTime;
            var earliest = systemNow < applicationNow ? systemNow : applicationNow;
            var latest = systemNow < applicationNow ? applicationNow : systemNow;
            return (notBefore is null || notBefore.Value <= latest + parameters.ClockSkew)
                && expires is not null && expires.Value >= earliest - parameters.ClockSkew;
        });
// ADR-0034 §2: policy WalletApi (also the default policy) — owner: everything; integration: allowlist only.
builder.Services.AddWalletApiAuthorization();

// ---- MediatR + сквозные behaviors (high-level-architecture.md, §4) ----
builder.Services.AddMediatR(cfg =>
{
    cfg.RegisterServicesFromAssemblies(ModuleAssemblies.Application.ToArray());

    cfg.AddOpenBehavior(typeof(TransactionBehavior<,>));
    // ADR-0017 §9: запросы-маркеры ISnapshotQuery читают все модули из одного снимка RepeatableRead.
    cfg.AddOpenBehavior(typeof(SnapshotQueryBehavior<,>));
});
// ADR-0017 §2: единые часы приложения; в интеграционных тестах подменяются (LupexWalletApiFactory); на e2e-стенде
// (Development + E2E:ControllableClock) — ControllableTimeProvider (ADR-0020 §1).
builder.Services.AddApplicationClock(builder.Configuration, builder.Environment);
// ADR-0020 §1: единая бизнес-дата (зона из настроек ReferenceData + TimeProvider) для всех модулей и фоновых задач.
builder.Services.AddScoped<LupexWallet.SharedKernel.IBusinessDateProvider, LupexWallet.Api.BusinessDate.BusinessDateProvider>();
builder.Services.AddScoped<IDomainEventDispatcher, MediatRDomainEventDispatcher>();
// ADR-0006: кто выполняет текущую цепочку обработки (User/System) — читают обработчики
// Audit.Infrastructure и фоновые сервисы BalanceHistory/ExchangeRates.
builder.Services.AddScoped<IAuditActorAccessor, AuditActorAccessor>();

// ---- Композиция модулей (ddd-model.md bounded contexts = модули) ----
builder.Services.AddWalletsModule(builder.Configuration);
builder.Services.AddReferenceDataModule(builder.Configuration);
builder.Services.AddOperationsModule(builder.Configuration);
builder.Services.AddBalanceHistoryModule(builder.Configuration);
builder.Services.AddExchangeRatesModule(builder.Configuration);
builder.Services.AddAuditModule(builder.Configuration);
builder.Services.AddReportingModule(builder.Configuration);
builder.Services.AddBudgetingModule(builder.Configuration);

// ---- ADR-0010 modules ----
builder.Services.AddFundsModule(builder.Configuration);
builder.Services.AddDebtsModule(builder.Configuration);
builder.Services.AddPlanningModule(builder.Configuration);

// ---- Копирование прод-БД на staging (ADR-0016): только при ProdCopy:Enabled на стенде ----
builder.Services.AddProdCopy(builder.Configuration);

// ---- CORS: разрешённые origin'ы фронтенда — из конфига: точные (Cors:AllowedOrigins) и шаблоны
// (Cors:AllowedOriginPatterns, `*` = одна DNS-метка — для Vercel Preview, у которых адрес на каждую
// ветку свой), + localhost:4200 в Development. Списки пусты, пока не заданы деплойментом
// (Cors__AllowedOrigins__0, Cors__AllowedOriginPatterns__0 и т.д.) — ADR-0008.
const string FrontendCorsPolicy = "FrontendCors";
var allowedOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? [];
var allowedOriginPatterns = builder.Configuration.GetSection("Cors:AllowedOriginPatterns").Get<string[]>() ?? [];
if (builder.Environment.IsDevelopment())
{
    allowedOrigins = [.. allowedOrigins, "http://localhost:4200"];
}
var corsOriginMatcher = new CorsOriginMatcher(allowedOrigins, allowedOriginPatterns);
builder.Services.AddCors(options =>
{
    options.AddPolicy(FrontendCorsPolicy, policy => policy
        .SetIsOriginAllowed(corsOriginMatcher.IsAllowed)
        .AllowAnyHeader()
        .AllowAnyMethod());
});

// ---- API-инфраструктура ----
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new Microsoft.OpenApi.Models.OpenApiInfo { Title = "LupexWallet API", Version = "v1" });
    options.AddSecurityDefinition("Bearer", new Microsoft.OpenApi.Models.OpenApiSecurityScheme
    {
        Type = Microsoft.OpenApi.Models.SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT",
    });
    options.AddSecurityRequirement(new Microsoft.OpenApi.Models.OpenApiSecurityRequirement
    {
        {
            new Microsoft.OpenApi.Models.OpenApiSecurityScheme
            {
                Reference = new Microsoft.OpenApi.Models.OpenApiReference { Type = Microsoft.OpenApi.Models.ReferenceType.SecurityScheme, Id = "Bearer" }
            },
            []
        }
    });
});

var app = builder.Build();

// ---- За обратным прокси (Railway) исходный протокол/хост приходят в заголовках,
// а не в самом запросе — без этого UseHttpsRedirection примет проксированный HTTP
// за нешифрованный и уйдёт в редирект-петлю.
app.UseForwardedHeaders(new ForwardedHeadersOptions
{
    ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
});

// ---- Применение EF Core-миграций всех модулей при старте (каждый — своя схема, ADR-0001) ----
// До этого места ни одна миграция не применялась к реальной БД в продакшен-хосте (только в
// тестах через LupexWalletApiFactory.MigrateAllAsync) — без этого блока приложение падало бы
// на первом же запросе с "relation ... does not exist".
using (var migrationScope = app.Services.CreateScope())
{
    await ModuleDatabases.MigrateAllAsync(migrationScope.ServiceProvider);
}

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI();
}

// /health исключён из HTTPS-редиректа: Railway опрашивает его напрямую по HTTP внутри
// приватной сети, минуя edge-прокси, где не будет X-Forwarded-Proto.
app.UseWhen(
    context => context.Request.Path != "/health",
    branch => branch.UseHttpsRedirection());

app.MapGet("/health", () => Results.Ok(new { status = "ok" }));

app.UseCors(FrontendCorsPolicy);

app.UseAuthentication();
// ADR-0034 §4: the access log wraps rate limit + authorization (denials are logged too); the rate limiter runs after
// the authentication, so it partitions integration requests by the integration id.
app.UseMiddleware<IntegrationAccessLogMiddleware>();
app.UseRateLimiter();
app.UseAuthorization();
app.UseMiddleware<IntegrationRequestMiddleware>();

// Ошибки другого модуля во вложенной команде → тот же ProblemDetails, что у его собственных
// эндпоинтов, а не 500 (docs/api/api-design.md, «Ошибки вложенных команд»).
app.UseModuleExceptionMapping();

// Анонимны только /auth/login, /auth/config и шаги входа через Google (ADR-0033); все остальные требуют Bearer-токен
// (docs/api/api-design.md, §"Аутентификация").
app.MapAuthEndpoints();
app.MapGoogleAuthEndpoints();

// ADR-0034 §2: WalletApi instead of the bare RequireAuthorization() — deny-by-default for integration principals.
var api = app.MapGroup("/api/v1").RequireAuthorization(AuthPolicies.WalletApi);
api.MapWalletsEndpoints();
api.MapReferenceDataEndpoints();
api.MapOperationsEndpoints();
api.MapBalanceHistoryEndpoints();
api.MapExchangeRatesEndpoints();
api.MapAuditEndpoints();
api.MapReportingEndpoints();
api.MapBudgetingEndpoints();

// ---- ADR-0010 modules ----
api.MapFundsEndpoints();
api.MapDebtsEndpoints();
api.MapPlanningEndpoints();

// Служебный контур e2e-стенда (не часть контракта API): только при управляемых часах (ADR-0020 §1, #116).
if (e2eClock)
{
    api.MapE2EClockEndpoints();
}

// ---- ADR-0016: только на staging-стенде, в проде маршрутов нет ----
api.MapProdCopyEndpoints(app.Configuration);

app.Run();

public partial class Program;
