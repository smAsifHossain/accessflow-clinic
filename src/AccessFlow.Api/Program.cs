using AccessFlow.Api.Endpoints;
using AccessFlow.Application;
using AccessFlow.Infrastructure.Identity;
using AccessFlow.Infrastructure.MachineLearning;
using AccessFlow.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

var dataDirectory = Path.Combine(builder.Environment.ContentRootPath, "data");
Directory.CreateDirectory(dataDirectory);
var keyDirectory = Path.Combine(dataDirectory, "keys");
Directory.CreateDirectory(keyDirectory);

builder.Services.AddProblemDetails();
builder.Services.AddOpenApi();
builder.Services.AddDataProtection()
    .SetApplicationName("AccessFlow.Local")
    .PersistKeysToFileSystem(new DirectoryInfo(keyDirectory));
builder.Services.AddDbContext<AccessFlowDbContext>((services, options) =>
{
    var connectionString = services.GetRequiredService<IConfiguration>().GetConnectionString("AccessFlow")
        ?? throw new InvalidOperationException("ConnectionStrings:AccessFlow must point to PostgreSQL.");
    options.UseNpgsql(connectionString);
});
builder.Services.AddHttpClient<ResilientRiskScoringService>(client =>
{
    client.BaseAddress = new Uri(builder.Configuration["ModelInference:BaseUrl"] ?? "http://127.0.0.1:5200/");
    client.Timeout = TimeSpan.FromMilliseconds(750);
});
builder.Services.AddScoped<IRiskScoringService>(services => services.GetRequiredService<ResilientRiskScoringService>());
builder.Services.AddScoped<IModelStatusService>(services => services.GetRequiredService<ResilientRiskScoringService>());
builder.Services
    .AddIdentityCore<ApplicationUser>(options =>
    {
        options.Password.RequiredLength = 10;
        options.Password.RequireUppercase = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireDigit = true;
        options.Password.RequireNonAlphanumeric = true;
        options.Lockout.MaxFailedAccessAttempts = 5;
        options.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
        options.User.RequireUniqueEmail = true;
    })
    .AddRoles<IdentityRole>()
    .AddEntityFrameworkStores<AccessFlowDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.ConfigureApplicationCookie(options =>
{
    options.Cookie.Name = ".AccessFlow.Session";
    options.Cookie.HttpOnly = true;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    options.SlidingExpiration = true;
    options.ExpireTimeSpan = TimeSpan.FromHours(12);
    options.Events.OnRedirectToLogin = context =>
    {
        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
        return Task.CompletedTask;
    };
    options.Events.OnRedirectToAccessDenied = context =>
    {
        context.Response.StatusCode = StatusCodes.Status403Forbidden;
        return Task.CompletedTask;
    };
});
builder.Services.AddAuthorizationBuilder()
    .AddPolicy("ClinicStaff", policy => policy.RequireRole("Administrator", "Scheduler", "Clinician"))
    .AddPolicy("ClinicOperations", policy => policy.RequireRole("Administrator", "Scheduler"));
builder.Services.AddCors(options => options.AddPolicy("LocalFrontend", policy =>
    policy.WithOrigins("http://localhost:5173", "http://127.0.0.1:5173")
        .AllowAnyHeader()
        .AllowAnyMethod()
        .AllowCredentials()));

var app = builder.Build();
app.UseExceptionHandler();
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.UseCors("LocalFrontend");
app.UseAuthentication();
app.UseAuthorization();

app.Use(async (context, next) =>
{
    var isMutation = !HttpMethods.IsGet(context.Request.Method)
        && !HttpMethods.IsHead(context.Request.Method)
        && !HttpMethods.IsOptions(context.Request.Method);
    if (isMutation && context.Request.Path.StartsWithSegments("/api")
        && !context.Request.Headers.ContainsKey("X-AccessFlow-Request"))
    {
        context.Response.StatusCode = StatusCodes.Status400BadRequest;
        await context.Response.WriteAsJsonAsync(new { message = "Missing required request header." });
        return;
    }
    await next();
});

app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true)
    {
        var validSession = await SessionManager.ValidateAndTouchAsync(context);
        if (!validSession)
        {
            await context.SignOutAsync(IdentityConstants.ApplicationScheme);
            context.Response.Cookies.Delete("afsid");
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { message = "Your session is no longer active. Sign in again." });
            return;
        }
    }
    await next();
});

AuthEndpoints.Map(app);
OperationsEndpoints.Map(app);
PublicEndpoints.Map(app);

await DemoDataSeeder.InitializeAsync(app.Services);
await app.RunAsync();

public partial class Program;
