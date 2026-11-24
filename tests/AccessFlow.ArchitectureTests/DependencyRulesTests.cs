using AccessFlow.Application;
using AccessFlow.Domain;
using NetArchTest.Rules;

namespace AccessFlow.ArchitectureTests;

public sealed class DependencyRulesTests
{
    [Fact]
    public void DomainDoesNotDependOnOuterLayers()
    {
        var result = Types.InAssembly(typeof(Clinic).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("AccessFlow.Application", "AccessFlow.Infrastructure", "AccessFlow.Api")
            .GetResult();

        Assert.True(result.IsSuccessful);
    }

    [Fact]
    public void ApplicationDoesNotDependOnInfrastructureOrApi()
    {
        var result = Types.InAssembly(typeof(IRiskScoringService).Assembly)
            .ShouldNot()
            .HaveDependencyOnAny("AccessFlow.Infrastructure", "AccessFlow.Api")
            .GetResult();

        Assert.True(result.IsSuccessful);
    }
}
