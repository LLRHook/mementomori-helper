using Quartz;
using MementoMori.Api.Services;
using MementoMori.Api.Infrastructure;

namespace MementoMori.Api.Jobs;

/// <summary>
/// Base Job class providing common account-retrieval logic
/// </summary>
public abstract class AccountJobBase : IJob
{
    protected readonly AccountManager AccountManager;
    protected readonly ILogger Logger;
    protected readonly IServiceProvider ServiceProvider;

    protected AccountJobBase(AccountManager accountManager, ILogger logger, IServiceProvider serviceProvider)
    {
        AccountManager = accountManager;
        Logger = logger;
        ServiceProvider = serviceProvider;
    }

    public async Task Execute(IJobExecutionContext context)
    {
        var userId = context.MergedJobDataMap.GetLongValue("userId");
        if (userId <= 0)
        {
            Logger.LogWarning("Job {JobKey} executed without valid userId", context.JobDetail.Key);
            return;
        }

        var jobLogger = ServiceProvider.GetRequiredService<JobLogger>();

        try
        {
            // 1. Get the account context
            var accountContext = await AccountManager.GetOrCreateAsync(userId);

            // 2. Random jitter - only for scheduled triggers; manually triggered jobs can skip it
            if (context.Trigger.Key.Name.Contains("trigger"))
            {
                await RandomJitterAsync(userId, jobLogger);
            }

            // 3. Make sure the account is logged in (try a silent login if there is no valid Session)
            await EnsureLoggedInAsync(accountContext, jobLogger);

            // 4. Run the business logic
            await ExecuteAsync(context, accountContext);
        }
        catch (Exception ex)
        {
            Logger.LogError(ex, "Error executing job {JobType} for user {UserId}", GetType().Name, userId);
            await jobLogger.LogAsync(userId, Text.T("JobExecutionError", ex.Message), "Error");
        }
    }

    protected virtual async Task RandomJitterAsync(long userId, JobLogger jobLogger)
    {
        var random = new Random();
        var delaySeconds = random.Next(5, 31); // 5-30 s random, to avoid concurrency peaks
        Logger.LogInformation("Job {JobType} for user {UserId} will start after jitter delay of {Delay}s", GetType().Name, userId, delaySeconds);
        // await jobLogger.LogAsync(userId, $"Waiting for execution jitter ({delaySeconds}s)...");
        await Task.Delay(TimeSpan.FromSeconds(delaySeconds));
    }

    protected virtual async Task EnsureLoggedInAsync(AccountContext accountContext, JobLogger jobLogger)
    {
        // TODO: Improve the Session validity check. Currently only the in-memory state is checked
        if (accountContext.AccountInfo.IsLoggedIn)
        {
            return;
        }

        var userId = accountContext.AccountInfo.UserId;
        Logger.LogInformation("Job {JobType} for user {UserId} triggered auto-login", GetType().Name, userId);
        await jobLogger.LogAsync(userId, Text.T("JobLoginExpiredRelogin"));

        using var scope = ServiceProvider.CreateScope();
        var accountService = scope.ServiceProvider.GetRequiredService<AccountService>();
        
        var loginResp = await accountService.LoginAsync(userId, accountContext.AccountInfo.ClientKey);
        
        if (!loginResp.Success)
        {
            throw new Exception(Text.T("JobReloginFailed", loginResp.Message));
        }

        await jobLogger.LogAsync(userId, Text.T("JobReloginSucceeded"));
    }

    protected abstract Task ExecuteAsync(IJobExecutionContext context, AccountContext accountContext);
}
