using System.Reflection;

namespace FoodLoop.UnitTests;

public sealed class ArchitectureTests
{
    private static readonly string[] ExpectedModules =
    [
        "FoodLoop.Modules.Identity",
        "FoodLoop.Modules.Organizations",
        "FoodLoop.Modules.Offers",
        "FoodLoop.Modules.Safety",
        "FoodLoop.Modules.Discovery",
        "FoodLoop.Modules.Claims",
        "FoodLoop.Modules.Pickup",
        "FoodLoop.Modules.Moderation",
        "FoodLoop.Modules.Notifications",
        "FoodLoop.Modules.Reporting"
    ];

    [Fact]
    public void ApiAssembly_ShouldReferenceAllModularMonolithModules()
    {
        var apiAssembly = typeof(Program).Assembly;
        var referencedNames = apiAssembly.GetReferencedAssemblies()
            .Select(a => a.Name)
            .ToHashSet(StringComparer.Ordinal);

        Assert.Contains("FoodLoop.SharedKernel", referencedNames);

        foreach (var moduleName in ExpectedModules)
        {
            Assert.Contains(moduleName, referencedNames);
        }
    }

    [Fact]
    public void Modules_ShouldNotReferenceOtherModulesDirectly()
    {
        var moduleAssemblies = ExpectedModules
            .Select(name => Assembly.Load(new AssemblyName(name)))
            .ToArray();

        var moduleNameSet = ExpectedModules.ToHashSet(StringComparer.Ordinal);

        foreach (var assembly in moduleAssemblies)
        {
            var ownName = assembly.GetName().Name!;
            var referencedModules = assembly.GetReferencedAssemblies()
                .Select(a => a.Name!)
                .Where(name => moduleNameSet.Contains(name) && !string.Equals(name, ownName, StringComparison.Ordinal))
                .ToArray();

            Assert.Empty(referencedModules);
        }
    }
}
