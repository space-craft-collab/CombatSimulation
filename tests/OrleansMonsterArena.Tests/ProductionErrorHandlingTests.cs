using System.Net;
using System.Net.Http.Json;
using System.Text;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc;
using Xunit;

namespace OrleansMonsterArena.Tests;

/// <summary>
/// Outside Development, unhandled errors and malformed JSON payloads
/// return RFC 9457 <c>application/problem+json</c> responses instead
/// of empty bodies or leaked exception details.
/// </summary>
/// <param name="azurite">The Table Storage required to boot in Production.</param>
[Collection(IntegrationCollectionDefinition.Name)]
[Trait("Category", TestCategories.Integration)]
public sealed class ProductionErrorHandlingTests(AzuriteFixture azurite) : IClassFixture<AzuriteFixture>
{
    private const string UnreachableSql =
        "Server=127.0.0.1,1;Database=Nowhere;Integrated Security=false;User Id=nobody;Password=none;Connect Timeout=1";

    private static CancellationToken Cancellation => TestContext.Current.CancellationToken;

    [Fact]
    public async Task GetArenas_SqlUnreachableInProduction_Returns500ProblemDetailsWithoutLeak()
    {
        // Arrange
        await using var host = AppHostFixture.CreateFactory(
            UnreachableSql, azurite.ConnectionString, TimeSpan.FromSeconds(15));
        var production = host.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = production.CreateClient();

        // Act
        using var response = await client.GetAsync(new Uri("/arenas", UriKind.Relative), Cancellation);
        var body = await response.Content.ReadAsStringAsync(Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Cancellation);
        Assert.NotNull(problem);
        Assert.Equal(500, problem.Status);
        Assert.DoesNotContain("SqlException", body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("127.0.0.1", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task PostBattle_MalformedJsonInProduction_Returns400ProblemDetails()
    {
        // Arrange
        await using var host = AppHostFixture.CreateFactory(
            UnreachableSql, azurite.ConnectionString, TimeSpan.FromSeconds(15));
        var production = host.WithWebHostBuilder(builder => builder.UseEnvironment("Production"));
        using var client = production.CreateClient();
        using var payload = new StringContent("{not-json", Encoding.UTF8, "application/json");

        // Act
        using var response = await client.PostAsync(TestArenas.VolcanoBattles, payload, Cancellation);

        // Assert
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ProblemDetails>(Cancellation);
        Assert.NotNull(problem);
        Assert.Equal(400, problem.Status);
    }
}
