using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authorization;

namespace LupexWallet.Api.Auth.Integration;

/// <summary>Registration of the integration access layer (ADR-0034).</summary>
public static class IntegrationServiceCollectionExtensions
{
    public static IServiceCollection AddIntegrationAccess(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<IntegrationOptions>().Bind(configuration.GetSection(IntegrationOptions.SectionName));
        services.AddSingleton<IntegrationCredentialValidator>();
        services.AddSingleton<IAuthorizationHandler, WalletApiAuthorizationHandler>();
        return services;
    }

    /// <summary>The integration scheme plus the default policy scheme that routes <c>Bearer lwi_…</c> to it.</summary>
    public static AuthenticationBuilder AddIntegrationScheme(this AuthenticationBuilder builder) =>
        builder
            .AddScheme<AuthenticationSchemeOptions, IntegrationAuthenticationHandler>(AuthSchemes.Integration, _ => { })
            .AddPolicyScheme(AuthSchemes.Default, AuthSchemes.Default, options =>
                options.ForwardDefaultSelector = context =>
                    IntegrationToken.HasIntegrationPrefix(IntegrationAuthenticationHandler.ReadBearerToken(context.Request))
                        ? AuthSchemes.Integration
                        : AuthSchemes.OwnerJwt);

    /// <summary>The <see cref="AuthPolicies.WalletApi"/> policy, also used as the default policy (bare RequireAuthorization()).</summary>
    public static IServiceCollection AddWalletApiAuthorization(this IServiceCollection services) =>
        services.AddAuthorization(options =>
        {
            var policy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .AddRequirements(new WalletApiRequirement())
                .Build();
            options.AddPolicy(AuthPolicies.WalletApi, policy);
            options.DefaultPolicy = policy;
        });
}
