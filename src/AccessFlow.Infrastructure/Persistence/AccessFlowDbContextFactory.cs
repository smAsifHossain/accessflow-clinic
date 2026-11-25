using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace AccessFlow.Infrastructure.Persistence;

public sealed class AccessFlowDbContextFactory : IDesignTimeDbContextFactory<AccessFlowDbContext>
{
    public AccessFlowDbContext CreateDbContext(string[] args)
    {
        var connectionString = Environment.GetEnvironmentVariable("ConnectionStrings__AccessFlow")
            ?? "Host=127.0.0.1;Port=54329;Database=accessflow;Username=accessflow;Password=accessflow-local-only;Include Error Detail=false";
        var options = new DbContextOptionsBuilder<AccessFlowDbContext>()
            .UseNpgsql(connectionString, postgres => postgres.MigrationsAssembly(typeof(AccessFlowDbContext).Assembly.FullName))
            .Options;
        return new AccessFlowDbContext(options);
    }
}
