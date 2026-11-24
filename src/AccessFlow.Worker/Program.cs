using AccessFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
var defaultDatabasePath = Path.GetFullPath(Path.Combine(
    builder.Environment.ContentRootPath,
    "..",
    "AccessFlow.Api",
    "data",
    "accessflow-local.db"));
var connectionString = builder.Configuration.GetConnectionString("AccessFlow") ?? $"Data Source={defaultDatabasePath}";

builder.Services.AddDbContext<AccessFlowDbContext>(options => options.UseSqlite(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<AccessFlow.Worker.OfferExpiryWorker>();

await builder.Build().RunAsync();
