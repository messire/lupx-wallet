using LupexWallet.Api.Auth.Google;

namespace LupexWallet.Api.Auth;

/// <summary>Registration of the owner's Google sign-in (ADR-0033): no database — in-memory single-use store.</summary>
public static class GoogleSignInServiceCollectionExtensions
{
    public static IServiceCollection AddGoogleOwnerSignIn(this IServiceCollection services)
    {
        services.AddHttpClient(GoogleOidcClient.HttpClientName, client => client.Timeout = TimeSpan.FromSeconds(15));
        services.AddSingleton<GoogleOidcClient>();
        services.AddSingleton<GoogleSignInStore>();
        services.AddScoped<GoogleSignInService>();

        services.AddAuthorizationBuilder()
            .AddPolicy(AuthPolicies.Owner, policy => policy
                .AddAuthenticationSchemes(AuthSchemes.OwnerJwt)
                .RequireAuthenticatedUser()
                .RequireAssertion(context => OwnerPrincipal.IsOwner(context.User)));

        services.AddOwnerJwtAuthenticationMethodCheck();
        return services;
    }
}
