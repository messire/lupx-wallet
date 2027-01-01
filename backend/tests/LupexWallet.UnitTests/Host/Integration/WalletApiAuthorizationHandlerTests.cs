using System.Security.Claims;
using FluentAssertions;
using LupexWallet.Api.Auth;
using LupexWallet.Api.Auth.Integration;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Xunit;

namespace LupexWallet.UnitTests.Host.Integration;

/// <summary>ADR-0034 §2–§3: owner — every endpoint; integration — allowlisted operation, method and scope only.</summary>
public sealed class WalletApiAuthorizationHandlerTests
{
    private static ClaimsPrincipal Owner(string authenticationType = AuthSchemes.OwnerJwt, string subject = "lupex-wallet-user") =>
        new(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, subject)], authenticationType));

    private static ClaimsPrincipal Integration(params string[] scopes) =>
        new(new ClaimsIdentity(
            [
                new Claim(IntegrationClaims.Subject, "integration:chatgpt"),
                new Claim(IntegrationClaims.IntegrationId, "chatgpt"),
                new Claim(IntegrationClaims.IntegrationName, "WalletChatGPT"),
                .. scopes.Select(s => new Claim(IntegrationClaims.Scope, s)),
            ],
            AuthSchemes.Integration));

    private static async Task<bool> AuthorizeAsync(
        ClaimsPrincipal user, string? endpointName, string endpointMethod = "GET", string requestMethod = "GET", string? route = null)
    {
        var http = new DefaultHttpContext { User = user };
        http.Request.Method = requestMethod;
        var metadata = new List<object> { new HttpMethodMetadata([endpointMethod]) };
        if (endpointName is not null)
        {
            metadata.Add(new EndpointNameMetadata(endpointName));
        }

        // Real endpoints of the /api/v1 group carry a trailing '/' and route constraints in RawText.
        var template = route ?? (IntegrationAllowlist.Find(endpointName)?.Route is { } listed
            ? listed.Replace("{walletId}", "{walletId:guid}") + "/"
            : "/api/v1/other");
        http.SetEndpoint(new Microsoft.AspNetCore.Routing.RouteEndpoint(
            _ => Task.CompletedTask, Microsoft.AspNetCore.Routing.Patterns.RoutePatternFactory.Parse(template), 0,
            new EndpointMetadataCollection(metadata), endpointName));
        var requirement = new WalletApiRequirement();
        var context = new AuthorizationHandlerContext([requirement], user, http);
        await new WalletApiAuthorizationHandler().HandleAsync(context);
        return context.HasSucceeded;
    }

    [Theory]
    [InlineData("getUserSettings")]
    [InlineData("copyFromProduction")]
    [InlineData(null)]
    public async Task The_owner_is_allowed_everywhere(string? endpoint) =>
        (await AuthorizeAsync(Owner(), endpoint, "POST", "POST")).Should().BeTrue();

    [Fact]
    public async Task A_jwt_of_another_scheme_or_subject_is_not_the_owner()
    {
        (await AuthorizeAsync(Owner(authenticationType: "Other"), "listWallets")).Should().BeFalse();
        (await AuthorizeAsync(Owner(subject: "someone"), "listWallets")).Should().BeFalse();
    }

    [Fact]
    public async Task A_read_integration_is_allowed_only_on_allowlisted_gets()
    {
        (await AuthorizeAsync(Integration(IntegrationScopes.Read), "listWallets")).Should().BeTrue();
        (await AuthorizeAsync(Integration(IntegrationScopes.Read), "getUserSettings")).Should().BeFalse();
        (await AuthorizeAsync(Integration(IntegrationScopes.Read), null)).Should().BeFalse("an endpoint without a name is owner-only");
        (await AuthorizeAsync(Integration(IntegrationScopes.Read), "listWallets", "POST", "POST")).Should().BeFalse();
        (await AuthorizeAsync(Integration(IntegrationScopes.Read), "listWallets", "GET", "HEAD")).Should().BeFalse();
    }

    [Fact]
    public async Task An_allowlisted_name_on_another_route_is_denied()
    {
        (await AuthorizeAsync(Integration(IntegrationScopes.Read), "listOperations", route: "/api/v1/operations/export")).Should().BeFalse();
        (await AuthorizeAsync(Integration(IntegrationScopes.Read), "getWallet", route: "/api/v1/wallets/{walletId:guid}")).Should().BeTrue();
    }

    [Fact]
    public async Task An_integration_without_the_read_scope_gets_neither_reads_nor_owner_routes()
    {
        (await AuthorizeAsync(Integration("other"), "listWallets")).Should().BeFalse();
        (await AuthorizeAsync(Integration("other"), "createOperation", "POST", "POST")).Should().BeFalse();
    }

    [Fact]
    public async Task An_integration_carrying_the_owner_subject_claim_is_still_not_the_owner()
    {
        var user = Integration(IntegrationScopes.Read);
        ((ClaimsIdentity)user.Identity!).AddClaim(new Claim(ClaimTypes.NameIdentifier, "lupex-wallet-user"));

        WalletApiAuthorizationHandler.IsOwner(user).Should().BeFalse();
        (await AuthorizeAsync(user, "getUserSettings")).Should().BeFalse();
    }
}
