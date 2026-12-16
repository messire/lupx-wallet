using System.Text.Json;
using System.Text.Json.Serialization;
using LupexWallet.Planning.Application;
using LupexWallet.Planning.Domain;
using LupexWallet.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace LupexWallet.IntegrationTests.Planning;

/// <summary>
/// #114 (ADR-0024 §1, §4): «Утвердить» отменено — новых ревизий Approved API больше не создаёт, но ревизии, утверждённые до
/// миграции, остаются читаемой историей, а матрица до S3/S4 сравнивает с последней из них. Тесты базовой линии матрицы
/// воспроизводят такие legacy-данные: снимок определения и раскладки тем же портом, что раньше делал approve, со следующим
/// номером общего счётчика истории (как у плана, утверждённого до миграции и изменённого после неё).
/// </summary>
internal static class LegacyPlanApproval
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() },
    };

    /// <summary>Записывает legacy-ревизию Approved текущего состояния плана; возвращает её номер.</summary>
    public static async Task<int> ApproveAsync(IServiceProvider services, Guid planId, DateTimeOffset approvedAt)
    {
        await using var scope = services.CreateAsyncScope();
        var repository = scope.ServiceProvider.GetRequiredService<IFinancialPlanRepository>();
        var references = scope.ServiceProvider.GetRequiredService<FinancialPlanReferences>();
        var expansion = scope.ServiceProvider.GetRequiredService<LupexWallet.Reporting.Application.FinancialPlanExpansionService>();
        var unitOfWork = scope.ServiceProvider.GetRequiredService<IPlanningUnitOfWork>();

        var plan = await repository.GetForUpdateAsync(new FinancialPlanId(planId), CancellationToken.None)
            ?? throw new InvalidOperationException($"План {planId} не найден.");
        var definition = await references.DefinitionAsync(plan, withSources: true, CancellationToken.None);
        var expanded = await expansion.ExpandAsync(definition, CancellationToken.None);
        var number = plan.NextHistoryNumber();
        repository.AddRevision(FinancialPlanRevision.Approved(
            plan.Id, number, DateOnly.FromDateTime(approvedAt.UtcDateTime), approvedAt,
            JsonSerializer.Serialize(definition, Json), JsonSerializer.Serialize(expanded, Json)));
        await unitOfWork.SaveChangesAsync(CancellationToken.None);
        return number;
    }
}
