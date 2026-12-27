using Whitehatone.Endpoints;

namespace Whitehatone.Web.Models;

/// <summary>Generates the salaries on pay day without anybody having to open a page.</summary>
public sealed class SalaryDay(IServiceScopeFactory scopes, ILogger<SalaryDay> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stopping)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromHours(1));
        try
        {
            do
            {
                try
                {
                    using var scope = scopes.CreateScope();
                    foreach (var problem in await scope.ServiceProvider.GetRequiredService<SalaryService>().GenerateDue()) logger.LogWarning("Salary not generated: {Problem}", problem);
                }
                // The site keeps running when the database is unavailable; the next hour tries again.
                catch (Exception e) when (e is not OperationCanceledException) { logger.LogWarning("Salaries could not be generated ({ErrorType})", e.GetType().Name); }
            }
            while (await timer.WaitForNextTickAsync(stopping));
        }
        catch (OperationCanceledException) { }
    }
}
