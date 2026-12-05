using EF.Common.Contracts;
using EF.Data;
using EF.IntegrationTesting.AspNetCore;
using Microsoft.AspNetCore.Hosting;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Test.Support;

/// <summary>
/// TaskFlow-specific adapter over the reusable EF.IntegrationTesting WebApplicationFactory base.
/// Keeps test factories stable while moving shared EF host-replacement plumbing into the package project.
/// </summary>
public abstract class WebApplicationFactoryBase<TProgram, TTrxnContext, TQueryContext>
    : EfWebApplicationFactoryBase<TProgram, TTrxnContext, TQueryContext>
    where TProgram : class
    where TTrxnContext : DbContextBase<string, Guid?>
    where TQueryContext : DbContextBase<string, Guid?>
{
    // EF.Host keeps the registered startup task types in one registry; removing it makes RunStartupTasksAsync a no-op.
    protected override string? StartupTaskServiceTypeFullName => "EF.Host.StartupTaskRegistry";

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureLogging(logging =>
        {
            logging.ClearProviders();
            logging.AddConsole();
        });
    }

    /// <summary>
    /// The scoped contexts carry the request tenant for repository predicates and defaults.
    /// Seeding and explicit all-tenant fixture cases disable the global query filter with AllTenants.
    /// </summary>
    protected override void ConfigureAdditionalTestServices(IServiceCollection services)
    {
        AllTenants<TTrxnContext>(services);
        AllTenants<TQueryContext>(services);
    }

    /// <summary>Lets a fixture exercise explicit repository predicates with the global query filter disabled.</summary>
    protected virtual bool AllTenantRequests => false;

    private void AllTenants<TContext>(IServiceCollection services)
        where TContext : DbContextBase<string, Guid?>
    {
        var scoped = services.Last(d => d.ServiceType == typeof(TContext)).ImplementationFactory!;
        services.AddScoped(sp =>
        {
            var context = (TContext)scoped(sp);
            context.TenantId = AllTenantRequests ? null : sp.GetRequiredService<IRequestContext<string, Guid?>>().TenantId;
            context.AllTenants = context.TenantId is null;
            return context;
        });

        var factory = (IDbContextFactory<TContext>)services
            .Last(d => d.ServiceType == typeof(IDbContextFactory<TContext>)).ImplementationInstance!;
        services.AddSingleton<IDbContextFactory<TContext>>(new EfTestDbContextFactory<TContext>(() =>
        {
            var context = factory.CreateDbContext();
            context.AllTenants = true;
            return context;
        }));
    }
}
