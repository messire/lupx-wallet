namespace LupexWallet.Api.Maintenance;

public sealed record ProdCopyStatus(bool Available);

/// <summary>
/// /api/v1/maintenance/prod-copy (ADR-0016, docs/api/openapi.yaml). Регистрируется только когда
/// <see cref="ProdCopyOptions.IsAvailable"/> — на staging-стенде; в проде маршрутов нет (404).
/// </summary>
public static class ProdCopyEndpoints
{
    public static IServiceCollection AddProdCopy(this IServiceCollection services, IConfiguration configuration)
    {
        if (!ProdCopyOptions.IsAvailable(configuration))
        {
            return services;
        }

        services.Configure<ProdCopyOptions>(configuration.GetSection(ProdCopyOptions.SectionName));
        services.AddSingleton<ProdCopyService>();
        return services;
    }

    public static IEndpointRouteBuilder MapProdCopyEndpoints(this IEndpointRouteBuilder api, IConfiguration configuration)
    {
        if (!ProdCopyOptions.IsAvailable(configuration))
        {
            return api;
        }

        var group = api.MapGroup("/maintenance/prod-copy").WithTags("Maintenance");

        group.MapGet("", () => Results.Ok(new ProdCopyStatus(true)))
            .WithName("getProdCopyStatus")
            .WithOpenApi();

        group.MapPost("", async (ProdCopyService service, CancellationToken cancellationToken) =>
            {
                if (!service.TryStart())
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Копирование уже выполняется",
                        type: "https://lupexwallet/errors/prod-copy-in-progress");
                }

                try
                {
                    // Запрос пользователя не отменяет копирование на полпути: схемы уже удалены.
                    return Results.Ok(await service.RunAsync(CancellationToken.None));
                }
                catch (ProdCopyException ex)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status409Conflict,
                        title: "Копирование невозможно",
                        detail: ex.Message,
                        type: "https://lupexwallet/errors/prod-copy-not-possible");
                }
                catch (Exception ex) when (ex is Npgsql.NpgsqlException or InvalidOperationException)
                {
                    return Results.Problem(
                        statusCode: StatusCodes.Status502BadGateway,
                        title: "Ошибка при копировании",
                        detail: ex.Message,
                        type: "https://lupexwallet/errors/prod-copy-failed");
                }
            })
            .WithName("copyFromProduction")
            .WithOpenApi();

        return api;
    }
}
