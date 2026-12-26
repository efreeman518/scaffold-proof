using Aspire.Hosting;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;

namespace Test.Support.Hosting;

/// <summary>Supplies isolated credentials before an AppHost test builds its resource graph.</summary>
public static class AspireTestSecrets
{
    /// <summary>Overrides every generated parameter used by the local lanes.</summary>
    public static void Configure(DistributedApplicationOptions appOptions, HostApplicationBuilderSettings hostSettings)
    {
        appOptions.DisableDashboard = true;
        hostSettings.Configuration ??= new();
        // Aspire 17 resolves both its environment-specific store and the legacy store by ID.
        var secretsId = $"taskflow-test-{Guid.NewGuid():N}";
        hostSettings.Configuration["ASPIRE_USER_SECRETS_ID"] = secretsId;
        hostSettings.Configuration["ASPIRE_SECRETS_FILE"] = Path.Combine(Path.GetTempPath(), secretsId + ".json");
        foreach (var name in new[] { "postgres-password", "sql-password", "redis-password", "rabbitmq-password",
                     "ServiceBus1-sql-pwd" })
        {
            hostSettings.Configuration[$"Parameters:{name}"] = "Aa1" + Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        }
        hostSettings.Configuration["Parameters:s3-access-key"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(10));
        hostSettings.Configuration["Parameters:s3-secret-key"] = Convert.ToHexString(RandomNumberGenerator.GetBytes(20));
        hostSettings.Configuration["Parameters:column-encryption-key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
        hostSettings.Configuration["Parameters:blind-index-key"] = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
    }
}
