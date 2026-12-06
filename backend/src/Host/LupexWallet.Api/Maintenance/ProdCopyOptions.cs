namespace LupexWallet.Api.Maintenance;

/// <summary>
/// Настройки копирования прод-БД на staging (ADR-0016). Функция существует только там, где
/// <see cref="Enabled"/> = true и задана <see cref="SourceConnectionString"/> — то есть только на
/// staging-стенде (переменные ProdCopy__Enabled, ProdCopy__SourceConnectionString в Railway env staging).
/// В проде переменных нет: эндпоинты не регистрируются вовсе (404), кнопка в UI не показывается.
/// </summary>
public sealed class ProdCopyOptions
{
    public const string SectionName = "ProdCopy";

    /// <summary>Значение RAILWAY_ENVIRONMENT_NAME, при котором функция выключена даже при ошибочной настройке.</summary>
    public const string ProductionEnvironmentName = "production";

    public bool Enabled { get; set; }

    /// <summary>
    /// Строка подключения к прод-БД под пользователем, у которого есть только SELECT
    /// (ADR-0016 §2). Сессия источника дополнительно открывается как READ ONLY.
    /// </summary>
    public string? SourceConnectionString { get; set; }

    public static bool IsAvailable(IConfiguration configuration)
    {
        var options = configuration.GetSection(SectionName).Get<ProdCopyOptions>() ?? new ProdCopyOptions();
        var railwayEnvironment = configuration["RAILWAY_ENVIRONMENT_NAME"];
        return options.Enabled
            && !string.IsNullOrWhiteSpace(options.SourceConnectionString)
            && !string.Equals(railwayEnvironment, ProductionEnvironmentName, StringComparison.OrdinalIgnoreCase);
    }
}
