using System.Net;
using System.Net.Http.Json;
using AccessFlow.Contracts;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;

namespace AccessFlow.IntegrationTests;

public sealed class ApiWorkflowTests(AccessFlowApiFactory factory) : IClassFixture<AccessFlowApiFactory>
{
    [Fact]
    public async Task HealthEndpointIsPublic()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/health");
        var health = await response.Content.ReadFromJsonAsync<HealthResponse>();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("healthy", health?.Status);
    }

    [Fact]
    public async Task StaffCanLoginAndReadRiskDashboard()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-AccessFlow-Request", "integration-test");

        var loginResponse = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            DemoDataSeeder.AdminEmail,
            DemoDataSeeder.DemoPassword));
        var dashboardResponse = await client.GetAsync("/api/dashboard");
        var dashboard = await dashboardResponse.Content.ReadFromJsonAsync<DashboardResponse>();
        var modelStatus = await client.GetFromJsonAsync<ModelStatusResponse>("/api/model/status");

        Assert.Equal(HttpStatusCode.OK, loginResponse.StatusCode);
        Assert.Equal(HttpStatusCode.OK, dashboardResponse.StatusCode);
        Assert.NotNull(dashboard);
        Assert.NotEmpty(dashboard.Appointments);
        Assert.Contains(dashboard.Appointments, appointment => appointment.RiskLevel == "High");
        Assert.All(dashboard.Appointments, appointment => Assert.Equal("baseline-logistic-v1", appointment.ModelVersion));
        Assert.False(modelStatus?.Available);
        Assert.Equal("In-process deterministic fallback", modelStatus?.ServingMode);
        Assert.Equal(3, dashboard.Metrics.ActiveWaitlist);
    }

    [Fact]
    public async Task DashboardRejectsAnonymousRequests()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }
}

public sealed class AccessFlowApiFactory : WebApplicationFactory<Program>
{
    private readonly SqliteConnection _connection = new("Data Source=:memory:");

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        _connection.Open();
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?> { ["ModelInference:BaseUrl"] = "http://127.0.0.1:1/" }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AccessFlowDbContext>>();
            services.AddDbContext<AccessFlowDbContext>(options => options.UseSqlite(_connection));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing) _connection.Dispose();
    }
}
