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

    internal async Task<bool> TryReserveLevelResetAsync(long userId, long dayStart, int limit)
    {
        // A single conditional upsert keeps the last slot exclusive even across helper processes.
        // Keep the stored JSON shape compatible with allowances written by earlier builds.
        const string reserve = """
            INSERT INTO PlayerSettingEntity (UserId, SettingKey, JsonValue, UpdatedAt)
            VALUES (@userId, @settingKey, json_object('DayStart', @dayStart, 'Attempts', 1), @updatedAt)
            ON CONFLICT (UserId, SettingKey) DO UPDATE SET
                JsonValue = json_object('DayStart', @dayStart, 'Attempts',
                    CASE WHEN json_extract(JsonValue, '$.DayStart') = @dayStart
                        THEN json_extract(JsonValue, '$.Attempts') + 1 ELSE 1 END),
                UpdatedAt = excluded.UpdatedAt
            WHERE CASE WHEN json_valid(JsonValue) THEN
                json_type(JsonValue, '$.DayStart') = 'integer'
                AND json_extract(JsonValue, '$.DayStart') BETWEEN 1 AND @dayStart
                AND json_type(JsonValue, '$.Attempts') = 'integer'
                AND json_extract(JsonValue, '$.Attempts') BETWEEN 1 AND 2147483647
                AND (json_extract(JsonValue, '$.DayStart') < @dayStart
                    OR json_extract(JsonValue, '$.Attempts') < @limit)
                ELSE 0 END
            """;
        if (_fsql.CodeFirst.IsAutoSyncStructure) _fsql.CodeFirst.SyncStructure<PlayerSettingEntity>();
        var reserved = await _fsql.Ado.ExecuteNonQueryAsync(reserve,
            new {userId, settingKey = LevelResetAllowanceKey, dayStart, limit, updatedAt = DateTime.Now});
        if (reserved == 1) return true;

        // Diagnose a blocked row without making another write. Keep malformed or future rows intact.
        var row = await _fsql.Select<PlayerSettingEntity>()
            .Where(s => s.UserId == userId && s.SettingKey == LevelResetAllowanceKey).FirstAsync();
        if (row == null) throw new InvalidOperationException("Missing level-reset allowance");
        using var document = JsonDocument.Parse(row.JsonValue);
        var state = document.RootElement;
        if (state.ValueKind != JsonValueKind.Object
            || !state.TryGetProperty("DayStart", out var day) || day.ValueKind != JsonValueKind.Number
            || !day.TryGetInt64(out var storedDay) || storedDay <= 0 || storedDay > dayStart
            || !state.TryGetProperty("Attempts", out var attempts) || attempts.ValueKind != JsonValueKind.Number
            || !attempts.TryGetInt32(out var storedAttempts) || storedAttempts < 1)
            throw new InvalidOperationException("Invalid level-reset allowance");

        return false;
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
