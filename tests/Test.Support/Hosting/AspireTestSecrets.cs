using Aspire.Hosting;
using EF.Testing.Environment;
using Microsoft.Extensions.Configuration.UserSecrets;
using System.Reflection;
using Microsoft.Extensions.Hosting;
using System.Security.Cryptography;
using System.Text.Json;

namespace Test.Support.Hosting;

/// <summary>Supplies isolated credentials before an AppHost test builds its resource graph.</summary>
public static class AspireTestSecrets
{
    /// <summary>Overrides every generated parameter used by the local lanes.</summary>
    public static void Configure(DistributedApplicationOptions appOptions, HostApplicationBuilderSettings hostSettings)
    {
        appOptions.DisableDashboard = true;
        hostSettings.Configuration ??= new();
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

    /// <summary>Redirects Aspire's process-level secrets store until the host stops.</summary>
    public static IDisposable IsolateStore(EnvironmentVariableScope environment)
    {
        var id = $"taskflow-test-{Guid.NewGuid():N}";
        var path = Path.Combine(Path.GetTempPath(), id + ".json");
        environment.Set("ASPIRE_USER_SECRETS_ID", id)
            .Set("ASPIRE_SECRETS_FILE", path);
        return new TemporaryStore(path);
    }

    /// <summary>Returns the content hash of the AppHost's developer store, or null if absent.</summary>
    public static string? SnapshotDeveloperStore(Type appHostProgramType)
    {
        var id = appHostProgramType.Assembly.GetCustomAttribute<UserSecretsIdAttribute>()!.UserSecretsId;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".aspire", "secrets", id);
        if (!Directory.Exists(path)) return null;

        var files = Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
            .Order(StringComparer.Ordinal)
            .Select(file => new
            {
                Name = Path.GetRelativePath(path, file),
                Hash = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)))
            });
        return Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(files)));
    }

    private sealed class TemporaryStore(string path) : IDisposable
    {
        public void Dispose()
        {
            try
            {
                File.Delete(path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.Error.WriteLine($"Warning: Could not delete temporary Aspire secrets file '{path}': {ex.Message}");
            }
        }
    }
}
