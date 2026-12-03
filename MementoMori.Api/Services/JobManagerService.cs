using Quartz;
using Quartz.Spi;
using Quartz.Impl.Matchers;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;

namespace MementoMori.Api.Services;

/// <summary>
/// Scheduled job management service - independent per-account scheduling
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class JobManagerService
{
    private readonly ILogger<JobManagerService> _logger;
    private readonly ISchedulerFactory _schedulerFactory;
    private readonly AccountManager _accountManager;
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;

    public const string PauseKey = "pause";

    /// <summary>Pause: run no scheduled jobs, so no re-login either (you will not be kicked offline while playing the game on your computer)</summary>
    public class PauseState
    {
        public bool Paused { get; set; }

        /// <summary>null = paused until manually resumed</summary>
        public DateTime? Until { get; set; }
    }

    public async Task<PauseState> GetPauseAsync(long userId)
    {
        using var scope = _serviceProvider.CreateScope();
        var state = await scope.ServiceProvider.GetRequiredService<PlayerSettingService>().GetSettingAsync<PauseState>(userId, PauseKey) ?? new();
        return state.Paused && state.Until <= DateTime.Now ? new PauseState() : state; // An expired pause is treated as not paused
    }

    public async Task SetPauseAsync(long userId, PauseState state)
    {
        using (var scope = _serviceProvider.CreateScope())
            await scope.ServiceProvider.GetRequiredService<PlayerSettingService>().SaveSettingAsync(userId, PauseKey, state);
        await RegisterJobsAsync(userId);
    }

    /// <summary>
    /// Register/refresh all scheduled jobs for the specified user
    /// </summary>
    public async Task RegisterJobsAsync(long userId)
    {
        var pause = await GetPauseAsync(userId);
        if (pause.Paused)
        {
            await UnregisterJobsAsync(userId);
            if (pause.Until is { } until)
            {
                // Resumes automatically when due; after a restart (auto login → register jobs) it is scheduled again
                var sched = await _schedulerFactory.GetScheduler();
                var job = JobBuilder.Create<Jobs.ResumeJob>().WithIdentity($"ResumeJob-{userId}", "resume").UsingJobData("userId", userId).Build();
                await sched.DeleteJob(job.Key);
                await sched.ScheduleJob(job, TriggerBuilder.Create().StartAt(until).Build());
            }
            return;
        }

        var scheduler = await _schedulerFactory.GetScheduler();
        var accountContext = await _accountManager.GetOrCreateAsync(userId);
        
        // Get the user's AutoJob config
        using var scope = _serviceProvider.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<PlayerSettingService>();
        var config = await settingService.GetSettingAsync<GameConfig.AutoJobModel>(userId, SettingKeys.AutoJob);

        // Jobs:Enabled=false: do not run scheduled jobs during local development, to avoid competing with the server for the same account
        if (config == null || config.DisableAll || !_configuration.GetValue("Jobs:Enabled", true))
        {
            await UnregisterJobsAsync(userId);
            return;
        }

        // Get the time zone offset
        var offset = accountContext.TimeManager.DiffFromUtc; 

        _logger.LogInformation("Registering jobs for user {UserId} with offset {Offset}", userId, offset);

        // Delete all old jobs first, so that jobs no longer needed are removed correctly when the config changes
        var jobKeys = await scheduler.GetJobKeys(Quartz.Impl.Matchers.GroupMatcher<JobKey>.GroupEquals(userId.ToString()));
        if (jobKeys.Count > 0)
        {
            await scheduler.DeleteJobs(jobKeys);
            _logger.LogInformation("Removed {Count} existing jobs for user {UserId}", jobKeys.Count, userId);
        }

        // Register the core jobs (these are always needed)
        await RegisterJobAsync<Jobs.DailyJob>(scheduler, userId, config.DailyJobCron, Text.T("JobDescDaily"), offset);
        await RegisterJobAsync<Jobs.HourlyJob>(scheduler, userId, config.HourlyJobCron, Text.T("JobDescHourly"), offset);

        // Auto-buy shop items
        if (config.AutoBuyShopItem)
        {
            await RegisterJobAsync<Jobs.AutoBuyShopItemJob>(scheduler, userId, config.AutoBuyShopItemJobCron, Text.T("ActionShopAutoBuy"), offset);
        }

        // Auto-change Relic target
        if (config.AutoChangeGachaRelic)
        {
            await RegisterJobAsync<Jobs.AutoChangeGachaRelicJob>(scheduler, userId, config.AutoChangeGachaRelicJobCron, Text.T("ActionGachaRelicChange"), offset);
        }

        // Auto-draw Relic
        if (config.AutoDrawGachaRelic)
        {
            await RegisterJobAsync<Jobs.AutoDrawGachaRelicJob>(scheduler, userId, config.AutoDrawGachaRelicJobCron, Text.T("ActionGachaRelicDraw"), offset);
        }

        // Auto-open guild raid
        if (config.AutoOpenGuildRaid)
        {
            await RegisterJobAsync<Jobs.GuildRaidBossReleaseJob>(scheduler, userId, config.GuildRaidBossReleaseCron, Text.T("ActionGuildRaidOpen"), offset);
        }

        // Legend League auto battle
        if (config.AutoLegendLeague)
        {
            await RegisterJobAsync<Jobs.LegendLeagueJob>(scheduler, userId, config.LegendLeagueJobCron, Text.T("ActionLegendLeague"), offset);
        }

        // Auto Local Raid
        if (config.AutoLocalRaid)
        {
            await RegisterJobAsync<Jobs.AutoLocalRaidJob>(scheduler, userId, config.AutoLocalRaidJobCron, Text.T("ActionLocalRaid"), offset);
        }

        // Arena auto battle
        if (config.AutoPvp)
        {
            await RegisterJobAsync<Jobs.PvpJob>(scheduler, userId, config.PvpJobCron, Text.T("JobDescPvp"), offset);
        }
        
        // Autopilot (auto growth/stage pushing/gacha, separate config)
        var autopilot = await settingService.GetSettingAsync<Autopilot.AutopilotConfig>(userId, Autopilot.AutopilotJob.SettingKey);
        if (autopilot is {Enabled: true})
        {
            await RegisterJobAsync<Autopilot.AutopilotJob>(scheduler, userId, autopilot.Cron, "Autopilot", offset);
        }

        _logger.LogInformation("Successfully registered jobs for user {UserId}", userId);
    }

    /// <summary>
    /// Get the status of all of the user's jobs
    /// </summary>
    public async Task<List<JobStatusDto>> GetJobStatusAsync(long userId)
    {
        var scheduler = await _schedulerFactory.GetScheduler();
        var triggerKeys = await scheduler.GetTriggerKeys(GroupMatcher<TriggerKey>.GroupEquals(userId.ToString()));
        
        var result = new List<JobStatusDto>();
        foreach (var triggerKey in triggerKeys)
        {
            var trigger = await scheduler.GetTrigger(triggerKey);
            if (trigger == null) continue;

            var jobDetail = await scheduler.GetJobDetail(trigger.JobKey);
            
            result.Add(new JobStatusDto
            {
                JobType = trigger.JobKey.Name,
                Description = jobDetail?.Description ?? trigger.JobKey.Name,
                NextRunTime = trigger.GetNextFireTimeUtc()?.LocalDateTime,
                LastRunTime = trigger.GetPreviousFireTimeUtc()?.LocalDateTime,
                IsActive = true
            });
        }
        return result;
    }

    /// <summary>
    /// Unregister all jobs of the specified user
    /// </summary>
    public async Task UnregisterJobsAsync(long userId)
    {
        var scheduler = await _schedulerFactory.GetScheduler();
        var jobKeys = await scheduler.GetJobKeys(Quartz.Impl.Matchers.GroupMatcher<JobKey>.GroupEquals(userId.ToString()));
        await scheduler.DeleteJobs(jobKeys);
        _logger.LogInformation("Unregistered all jobs for user {UserId}", userId);
    }

    /// <summary>
    /// Trigger a job immediately
    /// </summary>
    public async Task TriggerJobAsync(long userId, string jobTypeName)
    {
        var scheduler = await _schedulerFactory.GetScheduler();
        var jobKey = new JobKey(jobTypeName, userId.ToString());
        
        if (await scheduler.CheckExists(jobKey))
        {
            await scheduler.TriggerJob(jobKey);
            _logger.LogInformation("Manually triggered job {JobKey}", jobKey);
        }
        else
        {
            _logger.LogWarning("Job {JobTypeName} not registered for user {UserId}, cannot trigger", jobTypeName, userId);
            throw new InvalidOperationException(Text.T("ApiJobNotRegistered", jobTypeName));
        }
    }

    /// <summary>
    /// Run once immediately, whether or not it is scheduled
    /// </summary>
    public async Task RunOnceAsync<T>(long userId, IDictionary<string, string>? data = null) where T : IJob
    {
        var scheduler = await _schedulerFactory.GetScheduler();
        var builder = JobBuilder.Create<T>()
            .WithIdentity($"{typeof(T).Name}-once-{Guid.NewGuid():N}", userId.ToString())
            .UsingJobData("userId", userId);
        foreach (var (k, v) in data ?? new Dictionary<string, string>()) builder.UsingJobData(k, v);
        var job = builder.Build();
        await scheduler.ScheduleJob(job, TriggerBuilder.Create().StartNow().Build());
    }

    private async Task RegisterJobAsync<T>(IScheduler scheduler, long userId, string cron, string description, TimeSpan offset) where T : IJob
    {
        if (string.IsNullOrEmpty(cron)) return;

        var jobKey = new JobKey($"{typeof(T).Name}", userId.ToString());
        var triggerKey = new TriggerKey($"{typeof(T).Name}-trigger", userId.ToString());

        var jobDetail = JobBuilder.Create<T>()
            .WithIdentity(jobKey)
            .WithDescription(description)
            .UsingJobData("userId", userId)
            .Build();

        // Create a custom time zone
        var customTimeZone = TimeZoneInfo.CreateCustomTimeZone(offset.ToString(), offset, null, null);

        var trigger = TriggerBuilder.Create()
            .WithIdentity(triggerKey)
            .ForJob(jobKey)
            .WithCronSchedule(cron, builder => builder.InTimeZone(customTimeZone))
            .Build();

        // If it already exists, delete it first
        if (await scheduler.CheckExists(jobKey))
        {
            await scheduler.DeleteJob(jobKey);
        }

        await scheduler.ScheduleJob(jobDetail, trigger);
    }
    
    // Compatible with the PvpJob parameter order
    private async Task RegisterJobAsync<T>(IScheduler scheduler, string cron, string description, long userId, TimeSpan offset) where T : IJob
    {
        await RegisterJobAsync<T>(scheduler, userId, cron, description, offset);
    }
}
