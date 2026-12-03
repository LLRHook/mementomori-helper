using System.Text.Json;
using MementoMori.Api.Infrastructure.Database;
using MementoMori.Ortega.Share.Data.Battle.Result;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Services;

/// <summary>
/// Battle log service
/// </summary>
[RegisterSingleton]
public class BattleLogService
{
    private readonly IFreeSql _db;
    private readonly ILogger<BattleLogService> _logger;

    /// <summary>
    /// List of APIs whose responses are intercepted to save battle logs
    /// </summary>
    private static readonly HashSet<string> BattleApis = new(StringComparer.OrdinalIgnoreCase)
    {
        "battle/boss",
        "battle/pvpStart",
        "battle/legendLeagueStart",
        "battle/getPvpBattleResultDetail",
        "battle/getLegendLeagueResultDetail",
        "towerBattle/start",
        "dungeonBattle/execBattle",
        "guildRaid/startGuildRaid",
        "guildTower/battle"
    };

    public BattleLogService(IFreeSql db, ILogger<BattleLogService> logger)
    {
        _db = db;
        _logger = logger;
    }

    /// <summary>
    /// Try to save the battle log (a failure does not affect the main flow)
    /// </summary>
    public async Task TrySaveBattleLogAsync(long userId, string apiUri, object response)
    {
        if (!BattleApis.Contains(apiUri))
        {
            return;
        }

        try
        {
            var entity = ExtractBattleData(userId, apiUri, response);
            if (entity == null)
            {
                return;
            }

            // Check whether it already exists (prevents duplicate saves)
            var exists = await _db.Select<BattleLogEntity>()
                .AnyAsync(b => b.BattleToken == entity.BattleToken);

            if (exists)
            {
                _logger.LogDebug("Battle log already exists: {BattleToken}", entity.BattleToken);
                return;
            }

            await _db.Insert(entity).ExecuteAffrowsAsync();
            _logger.LogInformation("Battle log saved: {BattleToken}, type: {BattleType}, win: {IsWin}",
                entity.BattleToken, entity.BattleType, entity.IsWin);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save battle log: {ApiUri}", apiUri);
            // Does not affect the main flow
        }
    }

    /// <summary>
    /// Extract battle data from the response
    /// </summary>
    private BattleLogEntity? ExtractBattleData(long userId, string apiUri, object response)
    {
        try
        {
            BattleResult? battleResult = null;
            BattleSimulationResult? simulationResult = null;

            // Extract the battle result based on the API path
            switch (apiUri.ToLowerInvariant())
            {
                case "battle/boss":
                    battleResult = GetPropertyValue<BattleResult>(response, "BattleResult");
                    break;

                case "battle/pvpstart":
                    battleResult = GetPropertyValue<BattleResult>(response, "BattleResult");
                    break;

                case "battle/legendleaguestart":
                case "battle/getpvpbattleresultdetail":
                case "battle/getlegendleagueresultdetail":
                    battleResult = GetPropertyValue<BattleResult>(response, "BattleResult");
                    break;

                case "towerbattle/start":
                    battleResult = GetPropertyValue<BattleResult>(response, "BattleResult");
                    break;

                case "dungeonbattle/execbattle":
                    simulationResult = GetPropertyValue<BattleSimulationResult>(response, "BattleSimulationResult");
                    break;

                case "guildraid/startguildraid":
                    battleResult = GetPropertyValue<BattleResult>(response, "BattleResult");
                    break;

                case "guildtower/battle":
                    battleResult = GetPropertyValue<BattleResult>(response, "BattleResult");
                    break;
            }

            // Unified handling
            if (battleResult != null)
            {
                simulationResult = battleResult.SimulationResult;
            }

            if (simulationResult == null)
            {
                _logger.LogWarning("Unable to extract the battle result from the response: {ApiUri}", apiUri);
                return null;
            }

            var endInfo = simulationResult.BattleEndInfo;
            var battleField = simulationResult.BattleField;
            var battleTime = battleResult?.BattleTime;

            return new BattleLogEntity
            {
                BattleToken = simulationResult.BattleToken,
                UserId = userId,
                CreatedAt = DateTime.UtcNow,
                BattleType = (int)battleField.BattleType,
                QuestId = battleResult?.QuestId,
                IsWin = endInfo.WinGroupType == BattleFieldCharacterGroupType.Attacker,
                EndTurn = endInfo.EndTurn,
                BattleDurationMs = CalculateBattleDuration(battleTime),
                ApiUri = apiUri,
                BattleDataJson = JsonSerializer.Serialize(simulationResult, new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    WriteIndented = false
                })
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to extract battle data: {ApiUri}", apiUri);
            return null;
        }
    }

    /// <summary>
    /// Get the object property value
    /// </summary>
    private T? GetPropertyValue<T>(object obj, string propertyName) where T : class
    {
        try
        {
            var property = obj.GetType().GetProperty(propertyName);
            if (property == null)
            {
                // Try the lowercase-initial name
                property = obj.GetType().GetProperty(char.ToLowerInvariant(propertyName[0]) + propertyName.Substring(1));
            }

            return property?.GetValue(obj) as T;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// Calculate the battle duration
    /// </summary>
    private long CalculateBattleDuration(BattleTime? battleTime)
    {
        if (battleTime == null)
        {
            return 0;
        }

        // Both are millisecond timestamps; EndBattle used to have no setter so it could not be read (=0), which gave a negative result
        return battleTime.EndBattle > battleTime.StartBattle ? battleTime.EndBattle - battleTime.StartBattle : 0;
    }

    /// <summary>
    /// Get the user's battle log list
    /// </summary>
    public async Task<List<BattleLogEntity>> GetUserBattleLogsAsync(
        long userId,
        int? battleType = null,
        DateTime? startDate = null,
        DateTime? endDate = null,
        int page = 1,
        int pageSize = 20)
    {
        var query = _db.Select<BattleLogEntity>()
            .Where(b => b.UserId == userId);

        if (battleType.HasValue)
        {
            query = query.Where(b => b.BattleType == battleType.Value);
        }

        if (startDate.HasValue)
        {
            query = query.Where(b => b.CreatedAt >= startDate.Value);
        }

        if (endDate.HasValue)
        {
            query = query.Where(b => b.CreatedAt <= endDate.Value);
        }

        return await query
            .OrderByDescending(b => b.CreatedAt)
            .Page(page, pageSize)
            .ToListAsync();
    }

    /// <summary>
    /// Get the total battle log count
    /// </summary>
    public async Task<long> GetUserBattleLogCountAsync(
        long userId,
        int? battleType = null,
        DateTime? startDate = null,
        DateTime? endDate = null)
    {
        var query = _db.Select<BattleLogEntity>()
            .Where(b => b.UserId == userId);

        if (battleType.HasValue)
        {
            query = query.Where(b => b.BattleType == battleType.Value);
        }

        if (startDate.HasValue)
        {
            query = query.Where(b => b.CreatedAt >= startDate.Value);
        }

        if (endDate.HasValue)
        {
            query = query.Where(b => b.CreatedAt <= endDate.Value);
        }

        return await query.CountAsync();
    }

    /// <summary>
    /// Get battle log details by Token
    /// </summary>
    public async Task<BattleLogEntity?> GetByTokenAsync(string battleToken, long userId)
    {
        return await _db.Select<BattleLogEntity>()
            .Where(b => b.BattleToken == battleToken && b.UserId == userId)
            .FirstAsync();
    }

    /// <summary>
    /// Delete battle logs
    /// </summary>
    public async Task<bool> DeleteAsync(string battleToken, long userId)
    {
        var result = await _db.Delete<BattleLogEntity>()
            .Where(b => b.BattleToken == battleToken && b.UserId == userId)
            .ExecuteAffrowsAsync();

        return result > 0;
    }

    /// <summary>
    /// Batch-delete old logs (for background cleanup)
    /// </summary>
    public async Task<long> DeleteOldLogsAsync(DateTime beforeDate)
    {
        return await _db.Delete<BattleLogEntity>()
            .Where(b => b.CreatedAt < beforeDate)
            .ExecuteAffrowsAsync();
    }
}
