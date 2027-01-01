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
            // The default (policy) scheme, not OwnerJwt alone: an integration principal is authenticated and then
            // forbidden (403) instead of being challenged; IsOwner accepts only an OwnerJwt identity (ADR-0034 §2).
            .AddPolicy(AuthPolicies.Owner, policy => policy
                .RequireAuthenticatedUser()
                .RequireAssertion(context => OwnerPrincipal.IsOwner(context.User)));

        services.AddOwnerJwtAuthenticationMethodCheck();
        return services;
    }
}
