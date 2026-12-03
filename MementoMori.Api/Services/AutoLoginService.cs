using MementoMori.Api.Infrastructure.Database;

namespace MementoMori.Api.Services;

/// <summary>
/// At startup, log in again to every saved account (a fresh login, without reusing the old token); scheduled jobs are registered after login.
/// This way there is no need to click "Login" manually after a restart/deploy, and the scheduled jobs keep running.
/// </summary>
public class AutoLoginService : BackgroundService
{
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(30);
    private const int Attempts = 5;

    private readonly IServiceProvider _services;
    private readonly IFreeSql _db;
    private readonly IConfiguration _configuration;
    private readonly ILogger<AutoLoginService> _logger;

    public AutoLoginService(IServiceProvider services, IFreeSql db, IConfiguration configuration, ILogger<AutoLoginService> logger)
    {
        _services = services;
        _db = db;
        _configuration = configuration;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        // During local development, don't fight the server for the same account's session
        if (!_configuration.GetValue("AutoLogin:Enabled", true)) return;

        var accounts = await _db.Select<AccountEntity>().Where(a => a.ClientKey != "").ToListAsync(ct);
        // AutoLogin == false: the old config explicitly turned off automatic login; wait for the user to log in manually
        foreach (var account in accounts.Where(a => a.AutoLogin != false))
        {
            for (var attempt = 1; attempt <= Attempts && !ct.IsCancellationRequested; attempt++)
            {
                try
                {
                    using var scope = _services.CreateScope();
                    var result = await scope.ServiceProvider.GetRequiredService<AccountService>().LoginAsync(account.UserId, account.ClientKey);
                    if (result.Success)
                    {
                        _logger.LogInformation("Auto-login ok for {UserId} ({Name})", account.UserId, account.Name);
                        break;
                    }

                    _logger.LogWarning("Auto-login attempt {Attempt} for {UserId} failed: {Message}", attempt, account.UserId, result.Message);
                }
                catch (Exception e)
                {
                    // Right after startup the version/Master may not be ready yet; wait a moment and retry
                    _logger.LogWarning(e, "Auto-login attempt {Attempt} for {UserId} threw", attempt, account.UserId);
                }

                await Task.Delay(RetryDelay, ct);
            }
        }
    }
}
