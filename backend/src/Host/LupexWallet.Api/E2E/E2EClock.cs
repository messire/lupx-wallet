using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace LupexWallet.Api.E2E;

/// <summary>
/// The controllable business date of the e2e stand (ADR-0020 §1, норма от 2026-12-16, #116; review S5, обязательное №5). Only the
/// Development host with <c>E2E:ControllableClock=true</c> (env <c>E2E__ControllableClock=true</c>) gets
/// <see cref="ControllableTimeProvider"/> and the service endpoints <c>PUT/DELETE /api/v1/e2e/clock</c>; the flag in any other
/// environment stops the start (fail fast). Without the flag the clock is <see cref="TimeProvider.System"/> and the endpoints do
/// not exist (404). The endpoints are a tool of the stand, not part of the API contract (not in docs/api/openapi.yaml).
/// </summary>
public static class E2EClock
{
    public const string FlagKey = "E2E:ControllableClock";

    /// <summary>Whether the controllable clock is on; the flag outside Development — <see cref="InvalidOperationException"/>.</summary>
    public static bool IsEnabled(IConfiguration configuration, IHostEnvironment environment)
    {
        if (!configuration.GetValue<bool>(FlagKey))
        {
            return false;
        }

        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException(
                $"{FlagKey}=true допустим только в Development (окружение «{environment.EnvironmentName}»): управляемые часы — " +
                "служебный контур e2e-стенда. Уберите переменную E2E__ControllableClock.");
        }

        return true;
    }

    /// <summary>
    /// Registers the application clock (ADR-0017 §2): <see cref="TimeProvider.System"/>, or — when enabled — one
    /// <see cref="ControllableTimeProvider"/> as both <see cref="TimeProvider"/> and itself.
    /// </summary>
    public static bool AddApplicationClock(this IServiceCollection services, IConfiguration configuration, IHostEnvironment environment)
    {
        if (!IsEnabled(configuration, environment))
        {
            services.AddSingleton(TimeProvider.System);
            return false;
        }

        var clock = new ControllableTimeProvider();
        services.AddSingleton(clock);
        services.AddSingleton<TimeProvider>(clock);
        return true;
    }

    /// <summary><c>PUT /e2e/clock</c> <c>{ "utcNow": "…" }</c> — set «now»; <c>DELETE /e2e/clock</c> — back to the system time.</summary>
    public static void MapE2EClockEndpoints(this IEndpointRouteBuilder api)
    {
        var group = api.MapGroup("/e2e/clock").ExcludeFromDescription();
        group.MapPut(string.Empty, (E2EClockRequest request, ControllableTimeProvider clock) =>
        {
            if (request.UtcNow is not { } utcNow)
            {
                return Results.BadRequest(new { error = "utcNow обязателен" });
            }

            clock.SetUtcNow(utcNow);
            return Results.Ok(new { utcNow = clock.GetUtcNow() });
        });
        group.MapDelete(string.Empty, (ControllableTimeProvider clock) =>
        {
            clock.Reset();
            return Results.NoContent();
        });
    }
}

public sealed record E2EClockRequest(DateTimeOffset? UtcNow);
