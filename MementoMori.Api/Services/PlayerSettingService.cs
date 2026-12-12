using System.Text.Json;
using MementoMori.Api.Infrastructure.Database;
using MementoMori.Api.Models;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Enums;
using Newtonsoft.Json;

namespace MementoMori.Api.Services;

/// <summary>
/// Player settings service - handles persisted settings stored separately by sub-type
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class PlayerSettingService
{
    private readonly IFreeSql _fsql;
    private readonly ILogger<PlayerSettingService> _logger;

    /// <summary>
    /// Get the specified setting item
    /// </summary>
    /// <typeparam name="T">Type of the setting item</typeparam>
    /// <param name="userId">Player ID</param>
    /// <param name="key">Setting item key name (e.g. 'AutoJob')</param>
    /// <returns>The setting item instance or the default value</returns>
    public async Task<T?> GetSettingAsync<T>(long userId, string key) where T : class, new()
    {
        return await GetSettingWithFallbackAsync<T>(userId, key) ?? new T();
    }

    /// <summary>
    /// Reads the first existing setting item in order; when none exists, returns null.
    /// Used for compatibility with old key names (e.g. ShopConfig / GachaConfig / PlayerOption); new code should prefer the keys in SettingKeys.
    /// </summary>
    public async Task<T?> GetSettingWithFallbackAsync<T>(long userId, params string[] keys) where T : class, new()
    {
        if (keys == null)
        {
            return null;
        }

        foreach (var key in keys)
        {
            var value = await ReadSettingAsync<T>(userId, key);
            if (value != null)
            {
                return value;
            }
        }

        return null;
    }

    private async Task<T?> ReadSettingAsync<T>(long userId, string key) where T : class, new()
    {
        if (string.IsNullOrEmpty(key))
        {
            return null;
        }

        var entity = await _fsql.Select<PlayerSettingEntity>()
            .Where(s => s.UserId == userId && s.SettingKey == key)
            .FirstAsync();

        if (entity == null || string.IsNullOrEmpty(entity.JsonValue))
        {
            return null;
        }

        try
        {
            if (typeof(T) == typeof(object))
            {
                // Return JsonElement directly for unknown keys, to avoid a Newtonsoft JObject being serialized by System.Text.Json into a wrong structure
                return (T) (object) System.Text.Json.JsonSerializer.Deserialize<JsonElement>(entity.JsonValue, JsonSerializerOptions.Web);
            }

            return JsonConvert.DeserializeObject<T>(entity.JsonValue);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to deserialize setting {Key} for user {UserId}", key, userId);
            return null;
        }
    }

    /// <summary>
    /// Save the specified setting item
    /// </summary>
    /// <typeparam name="T">Type of the setting item</typeparam>
    /// <param name="userId">Player ID</param>
    /// <param name="key">Setting item key name</param>
    /// <param name="value">Setting item instance</param>
    public async Task SaveSettingAsync<T>(long userId, string key, T value) where T : class
    {
        // JsonElement is the intermediate product when SettingsController does not specify a type;
        // Take the raw JSON directly, otherwise Newtonsoft would serialize it as { "ValueKind": ... }
        var jsonValue = value is JsonElement jsonElement
            ? jsonElement.GetRawText()
            : JsonConvert.SerializeObject(value);

        var entity = new PlayerSettingEntity
        {
            UserId = userId,
            SettingKey = key,
            JsonValue = jsonValue,
            UpdatedAt = DateTime.Now
        };

        await _fsql.InsertOrUpdate<PlayerSettingEntity>()
            .SetSource(entity)
            .ExecuteAffrowsAsync();
    }

    /// <summary>
    /// Get all of a player's setting items in bulk (returns a Key-Value dictionary)
    /// </summary>
    public async Task<Dictionary<string, object?>> GetAllSettingsAsync(long userId)
    {
        var entities = await _fsql.Select<PlayerSettingEntity>()
            .Where(s => s.UserId == userId && s.SettingKey != LevelResetAllowanceKey)
            .ToListAsync();

        return entities.ToDictionary(
            e => e.SettingKey,
            e => (object?) e.JsonValue // Returns the raw JSON; the controller or caller decides how to parse it
        );
    }

    /// <summary>
    /// Initialize the player's default config
    /// </summary>
    public async Task InitializeDefaultSettingsAsync(long userId)
    {
        _logger.LogInformation("Initializing default settings for user {UserId}", userId);

        // 1. Local Raid
        var localRaid = new GameConfig.LocalRaidConfig
        {
            RewardItems = new List<GameConfig.WeightedItem>
            {
                new() { ItemType = ItemType.ExchangePlaceItem, ItemId = 4, Weight = 4.0 },
                new() { ItemType = ItemType.CharacterTrainingMaterial, ItemId = 2, Weight = 3.0 },
                new() { ItemType = ItemType.EquipmentReinforcementItem, ItemId = 2, Weight = 2.5 },
                new() { ItemType = ItemType.CharacterTrainingMaterial, ItemId = 1, Weight = 2.0 },
                new() { ItemType = ItemType.EquipmentReinforcementItem, ItemId = 1, Weight = 1.0 }
            },
            SelfCreateRoom = false,
            WaitSeconds = 3,
            JoinWaitMinutes = 10,
            HostWhenNoRoom = false,
            MaxSoloLosses = 3,
            RoomWaitMinutes = 3,
            QuestLevel = 0,
            DropToLowerQuest = false,
            LowerQuestAfterMinutes = 3,
            MaxTaskMinutes = 20
        };
        await SaveSettingAsync(userId, SettingKeys.LocalRaid, localRaid);

        // 2. Bounty Quest Auto
        var bountyQuestAuto = new GameConfig.BountyQuestAutoConfig
        {
            TargetItems = new List<UserItem>
            {
                new() { ItemType = ItemType.Gold, ItemId = 1 },
                new() { ItemType = ItemType.CurrencyFree, ItemId = 1 },
                new() { ItemType = ItemType.CharacterTrainingMaterial, ItemId = 2 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 4 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 5 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 6 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 7 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 8 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 9 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 10 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 27 },
                new() { ItemType = ItemType.TreasureChest, ItemId = 28 }
            }
        };
        await SaveSettingAsync(userId, SettingKeys.BountyQuestAuto, bountyQuestAuto);

        // 3. AutoJob (some switches are on by default)
        var autoJob = new GameConfig.AutoJobModel
        {
            AutoLocalRaid = true,
            AutoPvp = true,
            AutoLegendLeague = true,
            AutoDungeonBattle = true,
            AutoUseItems = true,
            AutoFreeGacha = true,
            AutoBuyShopItem = true,
            AutoReceiveAutoBattleReward = true,
            AutoBossQuickBattle = true,
            AutoBossHighSpeedBattle = true,
            AutoBountyQuestDispatch = true,
            AutoBountyQuestReward = true
        };
        await SaveSettingAsync(userId, SettingKeys.AutoJob, autoJob);
    }

    internal const string LevelResetAllowanceKey = "internal-level-reset-allowance";

    private sealed record LevelResetAllowance(long DayStart, int Attempts);

    // Both the read and the write run under the account's request semaphore.
    internal async Task<bool> TryReserveLevelResetAsync(long userId, long dayStart, int limit)
    {
        var row = await _fsql.Select<PlayerSettingEntity>()
            .Where(s => s.UserId == userId && s.SettingKey == LevelResetAllowanceKey).FirstAsync();
        var used = 0;
        if (row != null)
        {
            // An unreadable row must stop the reset instead of replenishing the allowance.
            var state = JsonConvert.DeserializeObject<LevelResetAllowance>(row.JsonValue);
            if (state == null || state.DayStart <= 0 || state.DayStart > dayStart || state.Attempts < 1)
                throw new InvalidOperationException("Invalid level-reset allowance");
            if (state.DayStart == dayStart) used = state.Attempts;
        }

        if (used >= limit) return false;

        // Count before sending so an interrupted or unconfirmed request cannot restore a slot.
        await SaveSettingAsync(userId, LevelResetAllowanceKey, new LevelResetAllowance(dayStart, used + 1));
        return true;
    }

    #region Convenience methods

    /// <summary>
    /// Get the friend management settings
    /// </summary>
    public async Task<FriendManageOption> GetFriendManageSettingsAsync(long userId)
    {
        return await GetSettingAsync<FriendManageOption>(userId, SettingKeys.FriendManage) ?? new FriendManageOption();
    }

    /// <summary>
    /// Get the guild tower settings
    /// </summary>
    public async Task<GuildTowerOption> GetGuildTowerSettingsAsync(long userId)
    {
        return await GetSettingAsync<GuildTowerOption>(userId, SettingKeys.GuildTower) ?? new GuildTowerOption();
    }

    /// <summary>
    /// Get the dungeon battle settings
    /// </summary>
    public async Task<GameConfig.DungeonBattleConfig> GetDungeonBattleSettingsAsync(long userId)
    {
        return await GetSettingAsync<GameConfig.DungeonBattleConfig>(userId, SettingKeys.DungeonBattle) ?? new GameConfig.DungeonBattleConfig();
    }

    /// <summary>
    /// Get the auto job settings
    /// </summary>
    public async Task<GameConfig.AutoJobModel> GetAutoJobSettingsAsync(long userId)
    {
        return await GetSettingAsync<GameConfig.AutoJobModel>(userId, SettingKeys.AutoJob) ?? new GameConfig.AutoJobModel();
    }

    /// <summary>
    /// Get the item settings
    /// </summary>
    public async Task<GameConfig.ItemsConfig> GetItemSettingsAsync(long userId)
    {
        return await GetSettingAsync<GameConfig.ItemsConfig>(userId, SettingKeys.Items) ?? new GameConfig.ItemsConfig();
    }

    /// <summary>
    /// Get the gacha settings (compatible with the old gacha / GachaConfig keys, and the config aggregated inside PlayerOption)
    /// </summary>
    public async Task<GameConfig.GachaConfigModel> GetGachaSettingsAsync(long userId)
    {
        var own = await GetSettingWithFallbackAsync<GameConfig.GachaConfigModel>(userId, SettingKeys.Gacha, "gacha", "GachaConfig");
        if (own != null)
        {
            return own;
        }

        var legacy = await GetLegacyPlayerOptionAsync(userId);
        return legacy?.GachaConfig ?? new GameConfig.GachaConfigModel();
    }

    /// <summary>
    /// Get the shop auto-buy settings (compatible with the old ShopConfig key)
    /// </summary>
    public async Task<GameConfig.ShopConfig> GetShopSettingsAsync(long userId)
    {
        return await GetSettingWithFallbackAsync<GameConfig.ShopConfig>(userId, SettingKeys.Shop, "ShopConfig")
               ?? new GameConfig.ShopConfig();
    }

    /// <summary>
    /// Get the bounty quest auto config
    /// </summary>
    public async Task<GameConfig.BountyQuestAutoConfig> GetBountyQuestAutoSettingsAsync(long userId)
    {
        return await GetSettingAsync<GameConfig.BountyQuestAutoConfig>(userId, SettingKeys.BountyQuestAuto)
               ?? new GameConfig.BountyQuestAutoConfig();
    }

    /// <summary>
    /// Get the arena settings (compatible with the legacy config aggregated inside PlayerOption)
    /// </summary>
    public async Task<PvpOption> GetBattleLeagueSettingsAsync(long userId)
    {
        return await GetPvpSettingsAsync(userId, SettingKeys.BattleLeague, option => option.BattleLeague);
    }

    /// <summary>
    /// Get the Legend League settings (compatible with the legacy config aggregated inside PlayerOption)
    /// </summary>
    public async Task<PvpOption> GetLegendLeagueSettingsAsync(long userId)
    {
        return await GetPvpSettingsAsync(userId, SettingKeys.LegendLeague, option => option.LegendLeague);
    }

    /// <summary>
    /// Get the bounty quest settings (compatible with the legacy config aggregated inside PlayerOption)
    /// </summary>
    public async Task<BountyQuestOption> GetBountyQuestSettingsAsync(long userId)
    {
        var own = await GetSettingWithFallbackAsync<BountyQuestOption>(userId, SettingKeys.BountyQuest);
        if (own != null)
        {
            return own;
        }

        var legacy = await GetLegacyPlayerOptionAsync(userId);
        return legacy?.BountyQuest ?? new BountyQuestOption();
    }

    /// <summary>
    /// Get the Local Raid settings (compatible with the legacy config aggregated inside PlayerOption)
    /// </summary>
    public async Task<GameConfig.LocalRaidConfig> GetLocalRaidSettingsAsync(long userId)
    {
        var own = await GetSettingWithFallbackAsync<GameConfig.LocalRaidConfig>(userId, SettingKeys.LocalRaid);
        if (own != null)
        {
            return own;
        }

        var legacy = await GetLegacyPlayerOptionAsync(userId);
        return legacy?.LocalRaid ?? new GameConfig.LocalRaidConfig();
    }

    private async Task<PvpOption> GetPvpSettingsAsync(long userId, string key, Func<PlayerOption, PvpOption?> legacySelector)
    {
        var own = await GetSettingWithFallbackAsync<PvpOption>(userId, key);
        if (own != null)
        {
            return own;
        }

        var legacy = await GetLegacyPlayerOptionAsync(userId);
        return (legacy == null ? null : legacySelector(legacy)) ?? new PvpOption();
    }

    private async Task<PlayerOption?> GetLegacyPlayerOptionAsync(long userId)
    {
        return await GetSettingWithFallbackAsync<PlayerOption>(userId, SettingKeys.LegacyPlayerOption,
            SettingKeys.LegacyPlayerOption.ToLowerInvariant());
    }

    #endregion
}
