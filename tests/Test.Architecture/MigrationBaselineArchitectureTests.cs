using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using System.Reflection;
using TaskFlow.Infrastructure.Data;
using TaskFlow.Infrastructure.Data.Provider;

namespace Test.Architecture;

/// <summary>
/// D-025: each provider starts with an initial migration per context. The FlowEngine
/// revision migration preserves existing workflow and execution data.
/// Pure-unit tier: reflection over the two provider migration assemblies.
/// </summary>
[TestClass]
[TestCategory("Architecture")]
public class MigrationBaselineArchitectureTests : BaseTest
{
    private static readonly (Type Context, string[] Expected)[] MigrationChains =
    [
        (typeof(TaskFlowDbContextTrxn), ["InitialCreate"]),
        (typeof(TaskFlowSchedulerDbContext), ["InitialScheduler"]),
        (typeof(TaskFlowFlowEngineDbContext), ["InitialFlowEngine", "AddFlowEngineRevisionHistory"]),
    ];

    /// <summary>The provider migration assemblies, one per <see cref="TaskFlowDbProvider"/>.</summary>
    public static IEnumerable<object[]> MigrationAssemblies() =>
    [
        [TaskFlowDbProviderSelector.SqlServerMigrationsAssembly],
        [TaskFlowDbProviderSelector.PostgreSqlMigrationsAssembly],
    ];

    /// <summary>Each context has the expected migration chain in each provider assembly.</summary>
    [TestMethod]
    [DynamicData(nameof(MigrationAssemblies))]
    public void ProviderMigrationAssembly_ContainsTheExpectedMigrationChains(string assemblyName)
    {
        var migrations = Assembly.Load(assemblyName).GetTypes()
            .Where(t => typeof(Migration).IsAssignableFrom(t) && !t.IsAbstract)
            .Select(t => (Type: t, Context: t.GetCustomAttribute<DbContextAttribute>()?.ContextType))
            .ToList();

        Assert.IsFalse(migrations.Any(m => m.Context is null),
            $"{assemblyName}: every migration must name its DbContext ({string.Join(", ", migrations.Where(m => m.Context is null).Select(m => m.Type.Name))}).");
        foreach (var (context, expected) in MigrationChains)
        {
            var names = migrations.Where(m => m.Context == context)
                .Select(m => m.Type.GetCustomAttribute<MigrationAttribute>()!.Id)
                .Order(StringComparer.Ordinal)
                .Select(id => id[(id.IndexOf('_', StringComparison.Ordinal) + 1)..]).ToArray();
            CollectionAssert.AreEqual(expected, names, $"{assemblyName}: {context.Name}");
        }
        Assert.IsTrue(migrations.All(m => MigrationChains.Any(chain => chain.Context == m.Context)),
            $"{assemblyName}: a migration targets a context this rule does not know; add the context to {nameof(MigrationChains)}.");
    }
}
