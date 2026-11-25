using AccessFlow.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

var builder = Host.CreateApplicationBuilder(args);
var connectionString = builder.Configuration.GetConnectionString("AccessFlow")
    ?? throw new InvalidOperationException("ConnectionStrings:AccessFlow must point to PostgreSQL.");

builder.Services.AddDbContext<AccessFlowDbContext>(options => options.UseNpgsql(connectionString));
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddHostedService<AccessFlow.Worker.OfferExpiryWorker>();

await builder.Build().RunAsync();
