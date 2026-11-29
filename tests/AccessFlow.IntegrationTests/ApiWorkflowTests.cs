using System.Net;
using System.Net.Http.Json;
using AccessFlow.Contracts;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Configuration;
using Npgsql;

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
        Assert.Equal(6, dashboard.Metrics.ActiveWaitlist);
    }

    [Fact]
    public async Task DashboardRejectsAnonymousRequests()
    {
        using var client = factory.CreateClient();

        var response = await client.GetAsync("/api/dashboard");

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
    }

    [Fact]
    public async Task EmptyCredentialsAreRejectedWithoutADataLeak()
    {
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-AccessFlow-Request", "integration-test");

        var response = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(string.Empty, string.Empty));
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.Contains("Email or password is incorrect", body, StringComparison.Ordinal);
    }
}

public sealed class AppointmentLifecycleTests(AccessFlowApiFactory factory) : IClassFixture<AccessFlowApiFactory>
{
    [Fact]
    public async Task StaffCanCheckInAndCompleteAnEligibleVisit()
    {
        using var client = await CreateStaffClientAsync();
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");
        var appointment = dashboard!.Appointments.First(item =>
            item.StartsAtUtc <= DateTimeOffset.UtcNow.AddHours(4)
            && item.Status is "Scheduled" or "Confirmed");

        var checkIn = await client.PostAsync($"/api/appointments/{appointment.Id}/check-in", null);
        var complete = await client.PostAsync($"/api/appointments/{appointment.Id}/complete", null);
        var refreshed = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");

        Assert.Equal(HttpStatusCode.OK, checkIn.StatusCode);
        Assert.Equal(HttpStatusCode.OK, complete.StatusCode);
        Assert.Equal("Completed", refreshed!.Appointments.Single(item => item.Id == appointment.Id).Status);
    }

    [Fact]
    public async Task StaffCannotMarkAFutureVisitAsNoShow()
    {
        using var client = await CreateStaffClientAsync();
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");
        var appointment = dashboard!.Appointments.First(item =>
            item.StartsAtUtc > DateTimeOffset.UtcNow
            && item.Status is "Scheduled" or "Confirmed");

        var response = await client.PostAsync($"/api/appointments/{appointment.Id}/no-show", null);

        Assert.Equal(HttpStatusCode.Conflict, response.StatusCode);
    }

    [Fact]
    public async Task StaffCanCreateAndRescheduleAScoredAppointment()
    {
        using var client = await CreateStaffClientAsync();
        var provider = (await client.GetFromJsonAsync<List<ProviderResponse>>("/api/providers"))!.First();
        var visitType = (await client.GetFromJsonAsync<List<VisitTypeResponse>>("/api/visit-types"))!.First();
        var initialStart = DateTimeOffset.UtcNow.AddDays(6);
        var create = await client.PostAsJsonAsync("/api/appointments", new CreateAppointmentRequest(
            provider.Id,
            visitType.Id,
            initialStart,
            "Integration Patient",
            "integration.patient@example.test",
            null));
        var appointment = await create.Content.ReadFromJsonAsync<AppointmentResponse>();

        var reschedule = await client.PostAsJsonAsync(
            $"/api/appointments/{appointment!.Id}/reschedule",
            new RescheduleAppointmentRequest(initialStart.AddHours(2)));
        var dashboard = await client.GetFromJsonAsync<DashboardResponse>("/api/dashboard");
        var refreshed = dashboard!.Appointments.Single(item => item.Id == appointment.Id);

        Assert.Equal(HttpStatusCode.Created, create.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reschedule.StatusCode);
        Assert.Equal("Scheduled", refreshed.Status);
        Assert.Equal("baseline-logistic-v1", refreshed.ModelVersion);
        Assert.InRange(refreshed.RiskProbability, 0, 1);
    }

    private async Task<HttpClient> CreateStaffClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-AccessFlow-Request", "integration-test");
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            DemoDataSeeder.AdminEmail,
            DemoDataSeeder.DemoPassword));
        login.EnsureSuccessStatusCode();
        return client;
    }
}

public sealed class AppointmentConcurrencyTests(AccessFlowApiFactory factory) : IClassFixture<AccessFlowApiFactory>
{
    [Fact]
    public async Task PostgreSqlAtomicallyRejectsConcurrentOverlappingBookings()
    {
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-AccessFlow-Request", "integration-test");
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            DemoDataSeeder.AdminEmail,
            DemoDataSeeder.DemoPassword));
        login.EnsureSuccessStatusCode();

        var provider = (await client.GetFromJsonAsync<List<ProviderResponse>>("/api/providers"))!.First();
        var visitType = (await client.GetFromJsonAsync<List<VisitTypeResponse>>("/api/visit-types"))!.First();
        var firstStart = DateTimeOffset.UtcNow.AddDays(12);
        var requests = Enumerable.Range(0, 8).Select(index => client.PostAsJsonAsync(
            "/api/appointments",
            new CreateAppointmentRequest(
                provider.Id,
                visitType.Id,
                firstStart.AddMinutes(index * 2),
                $"Concurrency Patient {index}",
                $"concurrency.patient.{index}@example.test",
                null)));

        var responses = await Task.WhenAll(requests);

        Assert.Single(responses, response => response.StatusCode == HttpStatusCode.Created);
        Assert.Equal(7, responses.Count(response => response.StatusCode == HttpStatusCode.Conflict));
        Assert.DoesNotContain(responses, response => response.StatusCode == HttpStatusCode.InternalServerError);
        foreach (var response in responses) response.Dispose();
    }
}

public sealed class SessionRevocationTests(AccessFlowApiFactory factory) : IClassFixture<AccessFlowApiFactory>
{
    [Fact]
    public async Task RevokingAnotherSessionInvalidatesItsAuthenticationCookie()
    {
        using var firstClient = await CreateStaffClientAsync();
        using var secondClient = await CreateStaffClientAsync();
        var sessions = await firstClient.GetFromJsonAsync<List<SessionResponse>>("/api/auth/sessions");
        var otherSession = sessions!
            .Where(session => !session.IsCurrent)
            .MaxBy(session => session.CreatedAtUtc)!;

        var revoke = await firstClient.DeleteAsync($"/api/auth/sessions/{otherSession.Id}");
        var rejected = await secondClient.GetAsync("/api/auth/me");

        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, rejected.StatusCode);
    }

    private async Task<HttpClient> CreateStaffClientAsync()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-AccessFlow-Request", "integration-test");
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            DemoDataSeeder.AdminEmail,
            DemoDataSeeder.DemoPassword));
        login.EnsureSuccessStatusCode();
        return client;
    }
}

public sealed class PasswordRecoveryTests(AccessFlowApiFactory factory) : IClassFixture<AccessFlowApiFactory>
{
    [Fact]
    public async Task PasswordResetRevokesSessionsAndReplacesTheCredential()
    {
        const string newPassword = "NewAccessFlow!2026";
        using var authenticatedClient = await CreateStaffClientAsync();
        var forgot = await authenticatedClient.PostAsJsonAsync(
            "/api/auth/forgot-password",
            new ForgotPasswordRequest(DemoDataSeeder.AdminEmail));
        var inbox = await authenticatedClient.GetFromJsonAsync<List<DemoEmailResponse>>("/api/demo/inbox");
        var token = inbox!.First(message => message.ActionToken is not null).ActionToken!;

        var reset = await authenticatedClient.PostAsJsonAsync(
            "/api/auth/reset-password",
            new ResetPasswordRequest(DemoDataSeeder.AdminEmail, token, newPassword));
        var revokedSession = await authenticatedClient.GetAsync("/api/auth/me");

        using var oldPasswordClient = NewClient();
        var oldPassword = await oldPasswordClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            DemoDataSeeder.AdminEmail,
            DemoDataSeeder.DemoPassword));
        using var newPasswordClient = NewClient();
        var newPasswordLogin = await newPasswordClient.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            DemoDataSeeder.AdminEmail,
            newPassword));

        Assert.Equal(HttpStatusCode.OK, forgot.StatusCode);
        Assert.Equal(HttpStatusCode.OK, reset.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, revokedSession.StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, oldPassword.StatusCode);
        Assert.Equal(HttpStatusCode.OK, newPasswordLogin.StatusCode);
    }

    private async Task<HttpClient> CreateStaffClientAsync()
    {
        var client = NewClient();
        var login = await client.PostAsJsonAsync("/api/auth/login", new LoginRequest(
            DemoDataSeeder.AdminEmail,
            DemoDataSeeder.DemoPassword));
        login.EnsureSuccessStatusCode();
        return client;
    }

    private HttpClient NewClient()
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        client.DefaultRequestHeaders.Add("X-AccessFlow-Request", "integration-test");
        return client;
    }
}

public sealed class AccessFlowApiFactory : WebApplicationFactory<Program>
{
    private readonly string _databaseName = $"accessflow_tests_{Guid.NewGuid():N}";
    private readonly string _adminConnectionString = Environment.GetEnvironmentVariable("ACCESSFLOW_TEST_POSTGRES")
        ?? "Host=127.0.0.1;Port=54329;Database=postgres;Username=accessflow;Password=accessflow-local-only;Include Error Detail=true;Pooling=false";
    private bool _databaseCreated;

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        EnsureDatabaseCreated();
        var testConnection = new NpgsqlConnectionStringBuilder(_adminConnectionString)
        {
            Database = _databaseName,
            Pooling = true
        }.ConnectionString;
        builder.UseEnvironment("Testing");
        builder.ConfigureAppConfiguration((_, configuration) => configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                ["ConnectionStrings:AccessFlow"] = testConnection,
                ["ModelInference:BaseUrl"] = "http://127.0.0.1:1/"
            }));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<AccessFlowDbContext>>();
            services.AddDbContext<AccessFlowDbContext>(options => options.UseNpgsql(testConnection));
        });
    }

    protected override void Dispose(bool disposing)
    {
        base.Dispose(disposing);
        if (disposing && _databaseCreated)
        {
            NpgsqlConnection.ClearAllPools();
            using var connection = new NpgsqlConnection(_adminConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"""
                SELECT pg_terminate_backend(pid)
                FROM pg_stat_activity
                WHERE datname = '{_databaseName}' AND pid <> pg_backend_pid();
                """;
            command.ExecuteNonQuery();
            command.CommandText = $"DROP DATABASE IF EXISTS \"{_databaseName}\";";
            command.ExecuteNonQuery();
        }
    }

    private void EnsureDatabaseCreated()
    {
        if (_databaseCreated) return;
        using var connection = new NpgsqlConnection(_adminConnectionString);
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = $"CREATE DATABASE \"{_databaseName}\";";
        command.ExecuteNonQuery();
        _databaseCreated = true;
    }
}
