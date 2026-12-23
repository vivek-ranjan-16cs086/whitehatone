using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Whitehatone.Endpoints;

public sealed class DataProtectionDiagnostics(
    IConfiguration configuration,
    IWebHostEnvironment environment,
    IKeyManager keyManager,
    IOptions<DataProtectionOptions> options,
    ILogger<DataProtectionDiagnostics> logger) : IHostedService
{
    public Task StartAsync(CancellationToken cancellationToken)
    {
        var sharedDirectory = configuration["DataProtection:SharedDirectory"];
        logger.LogInformation(
            "Data Protection diagnostic: application={ApplicationName}; environment={Environment}; persistentStorageConfigured={PersistentStorageConfigured}; keyCount={KeyCount}",
            options.Value.ApplicationDiscriminator,
            environment.EnvironmentName,
            !string.IsNullOrWhiteSpace(sharedDirectory),
            keyManager.GetAllKeys().Count);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
