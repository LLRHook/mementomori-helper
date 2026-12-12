using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using TypeGen.Core.TypeAnnotations;
using MementoMori.Api.Services;
using MementoMori;
using MementoMori.Api.Models;
using MementoMori.Api.Handlers;

namespace MementoMori.Api.Controllers;

[ApiController]
[Route("api/[controller]")]
[AutoConstructor]
public partial class SettingsController : ControllerBase
{
    private readonly PlayerSettingService _settingService;
    private readonly JobManagerService _jobManager;
    private readonly ILogger<SettingsController> _logger;

    /// <summary>
    /// Get all of the player's settings
    /// </summary>
    [HttpGet("{userId}")]
    public async Task<IActionResult> GetAllSettings(long userId)
    {
        var settings = await _settingService.GetAllSettingsAsync(userId);
        return Ok(settings);
    }

    /// <summary>
    /// Get a specific settings section of the player (e.g. AutoJob)
    /// </summary>
    [HttpGet("{userId}/{key}")]
    public async Task<IActionResult> GetSetting(long userId, string key)
    {
        key = key.ToLowerInvariant();
        if (key == PlayerSettingService.LevelResetAllowanceKey) return NotFound();
        _logger.LogInformation("Getting setting {Key} for user {UserId}", key, userId);
        
        // Always go through the PlayerSettingService convenience methods: new keys take priority, and legacy keys stay supported (ShopConfig / GachaConfig / PlayerOption)
        object? result = key switch
        {
            SettingKeys.AutoJob => await _settingService.GetAutoJobSettingsAsync(userId),
            SettingKeys.Shop => await _settingService.GetShopSettingsAsync(userId),
            SettingKeys.DungeonBattle => await _settingService.GetDungeonBattleSettingsAsync(userId),
            SettingKeys.Items => await _settingService.GetItemSettingsAsync(userId),
            SettingKeys.LocalRaid => await _settingService.GetLocalRaidSettingsAsync(userId),
            SettingKeys.BountyQuestAuto => await _settingService.GetBountyQuestAutoSettingsAsync(userId),
            SettingKeys.FriendManage => await _settingService.GetFriendManageSettingsAsync(userId),
            SettingKeys.GuildTower => await _settingService.GetGuildTowerSettingsAsync(userId),
            SettingKeys.Gacha => await _settingService.GetGachaSettingsAsync(userId),
            SettingKeys.BattleLeague => await _settingService.GetBattleLeagueSettingsAsync(userId),
            SettingKeys.LegendLeague => await _settingService.GetLegendLeagueSettingsAsync(userId),
            SettingKeys.BountyQuest => await _settingService.GetBountyQuestSettingsAsync(userId),
            SmeltJunkGearHandler.SettingKey => await _settingService.GetSettingAsync<SmeltJunkGearHandler.Settings>(userId, key),
            _ => await _settingService.GetSettingAsync<object>(userId, key)
        };

        _logger.LogInformation("Returning setting {Key} for user {UserId}: {@Result}", key, userId, result);
        return Ok(result);
    }

    /// <summary>
    /// Save a specific settings section of the player
    /// </summary>
    [HttpPost("{userId}/{key}")]
    public async Task<IActionResult> SaveSetting(long userId, string key, [FromBody] JsonElement value)
    {
        try
        {
            key = key.ToLowerInvariant();
            if (key == PlayerSettingService.LevelResetAllowanceKey) return NotFound();

            // Convert the JsonElement to a JSON string, then save it
            var jsonString = JsonSerializer.Serialize(value, JsonSerializerOptions.Web);
            _logger.LogInformation("Saving setting {Key} for user {UserId}: {Json}", key, userId, jsonString);
            
            // Use deserialization + serialization to make sure the data format is correct
            // Determine the correct type from the key
            object? typedValue = key switch
            {
                SettingKeys.AutoJob => JsonSerializer.Deserialize<GameConfig.AutoJobModel>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.Shop => JsonSerializer.Deserialize<GameConfig.ShopConfig>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.DungeonBattle => JsonSerializer.Deserialize<GameConfig.DungeonBattleConfig>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.Items => JsonSerializer.Deserialize<GameConfig.ItemsConfig>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.LocalRaid => JsonSerializer.Deserialize<GameConfig.LocalRaidConfig>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.BountyQuestAuto => JsonSerializer.Deserialize<GameConfig.BountyQuestAutoConfig>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.FriendManage => JsonSerializer.Deserialize<FriendManageOption>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.GuildTower => JsonSerializer.Deserialize<GuildTowerOption>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.Gacha => JsonSerializer.Deserialize<GameConfig.GachaConfigModel>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.BattleLeague => JsonSerializer.Deserialize<PvpOption>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.LegendLeague => JsonSerializer.Deserialize<PvpOption>(jsonString, JsonSerializerOptions.Web),
                SettingKeys.BountyQuest => JsonSerializer.Deserialize<BountyQuestOption>(jsonString, JsonSerializerOptions.Web),
                SmeltJunkGearHandler.SettingKey => JsonSerializer.Deserialize<SmeltJunkGearHandler.Settings>(jsonString, JsonSerializerOptions.Web),
                _ => JsonSerializer.Deserialize<object>(jsonString, JsonSerializerOptions.Web)
            };
            
            if (typedValue == null)
            {
                return BadRequest(new { error = "Invalid JSON data" });
            }
            
            // Save to the database (always use lowercase key names)
            await _settingService.SaveSettingAsync(userId, key, typedValue);
            
            // If the autojob config was updated, the job scheduler needs to be refreshed
            if (key.Equals(SettingKeys.AutoJob, StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogInformation("AutoJob config updated for user {UserId}, refreshing job scheduler", userId);
                await _jobManager.RegisterJobsAsync(userId);
            }
            
            return Ok(new { success = true });
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to save setting {Key} for user {UserId}", key, userId);
            return BadRequest(new { error = ex.Message });
        }
    }
}
