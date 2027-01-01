using System.Globalization;
using System.Net.Http.Headers;
using System.Text;
using LupexWallet.Api.Auth.Integration;
using LupexWallet.IntegrationTests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Npgsql;

namespace LupexWallet.IntegrationTests.Auth;

/// <summary>One configured integration credential of a test host; <see cref="Token"/> is what the client sends.</summary>
public sealed record TestIntegrationClient(
    string Id, string Name, string Token, string SecretSha256, string[] Scopes, DateTimeOffset ExpiresAt, bool Enabled = true)
{
    public static TestIntegrationClient Create(
        string id, string[] scopes, string name = "WalletChatGPT", DateTimeOffset? expiresAt = null, bool enabled = true)
    {
        var (token, hash) = IntegrationToken.Generate(id);
        return new TestIntegrationClient(id, name, token, hash, scopes, expiresAt ?? new DateTimeOffset(2100, 1, 1, 0, 0, 0, TimeSpan.Zero), enabled);
    }
}

/// <summary>
/// Test hosts with integration credentials (ADR-0034): the collection host plus the Integrations:* settings, as an
/// operator would set them in Railway variables (Integrations__Clients__0__Id …). Same database and clock as the
/// collection host.
/// </summary>
public static class IntegrationAccessTestSupport
{
    public static WebApplicationFactory<Program> HostWith(
        ApiTestFixture fixture, IReadOnlyList<TestIntegrationClient> clients, bool enabled = true, int? permitLimit = null,
        Action<IWebHostBuilder>? configure = null) =>
        fixture.Factory.WithWebHostBuilder(builder =>
        {
            builder.UseSetting("Integrations:Enabled", enabled ? "true" : "false");
            for (var i = 0; i < clients.Count; i++)
            {
                var client = clients[i];
                var prefix = $"Integrations:Clients:{i}:";
                builder.UseSetting(prefix + "Id", client.Id);
                builder.UseSetting(prefix + "Name", client.Name);
                builder.UseSetting(prefix + "SecretSha256", client.SecretSha256);
                builder.UseSetting(prefix + "ExpiresAt", client.ExpiresAt.ToString("O", CultureInfo.InvariantCulture));
                builder.UseSetting(prefix + "Enabled", client.Enabled ? "true" : "false");
                for (var s = 0; s < client.Scopes.Length; s++)
                {
                    builder.UseSetting(prefix + $"Scopes:{s}", client.Scopes[s]);
                }
            }

            builder.UseSetting("Integrations:RateLimit:PermitLimit", (permitLimit ?? 10_000).ToString(CultureInfo.InvariantCulture));
            builder.UseSetting("Integrations:RateLimit:WindowSeconds", "60");
            configure?.Invoke(builder);
        });

    public static HttpClient ClientWithToken(this WebApplicationFactory<Program> host, string token)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return client;
    }

    private static readonly string[] FingerprintSchemas =
        ["wallets", "reference_data", "operations", "balance_history", "exchange_rates", "budgeting", "funds", "debts", "planning", "audit"];

    /// <summary>MD5 of the content of every table of the business schemas and the audit — any write changes it.</summary>
    public static async Task<string> DatabaseFingerprintAsync(this ApiTestFixture fixture)
    {
        await using var connection = new NpgsqlConnection(fixture.ConnectionString);
        await connection.OpenAsync();
        var tables = new List<(string Schema, string Table)>();
        await using (var list = connection.CreateCommand())
        {
            list.CommandText =
                "SELECT table_schema, table_name FROM information_schema.tables WHERE table_type = 'BASE TABLE' " +
                "AND table_schema = ANY(@schemas) ORDER BY table_schema, table_name";
            list.Parameters.AddWithValue("schemas", FingerprintSchemas);
            await using var reader = await list.ExecuteReaderAsync();
            while (await reader.ReadAsync())
            {
                tables.Add((reader.GetString(0), reader.GetString(1)));
            }
        }

        var builder = new StringBuilder();
        foreach (var (schema, table) in tables)
        {
            await using var command = connection.CreateCommand();
            command.CommandText =
                $"SELECT count(*)::text || ':' || coalesce(md5(string_agg(t::text, '|' ORDER BY t::text)), '') FROM \"{schema}\".\"{table}\" t";
            builder.Append(schema).Append('.').Append(table).Append('=').Append(await command.ExecuteScalarAsync()).Append(';');
        }

        return builder.ToString();
    }
}
