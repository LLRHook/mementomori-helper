using System.Text;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Infrastructure.Database;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.Auth;
using MementoMori.Ortega.Share.Data.Auth;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Newtonsoft.Json;

namespace MementoMori.Api.Import;

/// <summary>
/// One-time importer for the legacy Blazor version config.
///
/// Called automatically by Program.cs only when the new database has no accounts; it can also be run manually via
/// --import-legacy &lt;path&gt; [--dry-run] [--force].
/// After the import, the runtime only uses the new key names and no longer reads the legacy appsettings.user.json.
/// </summary>
[RegisterScoped]
[AutoConstructor]
public partial class LegacyConfigImporter
{
    private const string EquipmentReinforcementAction = "EquipmentReinforcement";

    private readonly IFreeSql _fsql;
    private readonly PlayerSettingService _settings;
    private readonly IServiceProvider _serviceProvider;
    private readonly IConfiguration _configuration;
    private readonly IHostEnvironment _environment;
    private readonly ILogger<LegacyConfigImporter> _logger;

    /// <summary>
    /// Auto-detect the legacy config: environment variable/config first, then the working directory, ContentRoot and the program directory.
    /// Only looks for appsettings.user.json; does not recursively scan other directories.
    /// </summary>
    public string? ResolveAutoPath()
    {
        var paths = ResolveAutoPaths().ToList();
        foreach (var path in paths)
        {
            try
            {
                if (HasAccounts(Load(path).AuthOption)) return path;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Failed to read candidate legacy config {Path}", path);
            }
        }

        return paths.FirstOrDefault();
    }

    private IEnumerable<string> ResolveAutoPaths()
    {
        var configured = _configuration["LegacyImport:Path"];
        if (string.IsNullOrWhiteSpace(configured))
        {
            configured = Environment.GetEnvironmentVariable("LEGACY_IMPORT_PATH");
        }

        if (!string.IsNullOrWhiteSpace(configured))
        {
            var fullPath = Path.GetFullPath(configured);
            if (File.Exists(fullPath))
            {
                yield return fullPath;
            }
            else
            {
                _logger.LogWarning("LegacyImport:Path {Path} does not exist", fullPath);
            }
        }

        var candidates = new[]
        {
            Path.Combine(Directory.GetCurrentDirectory(), "appsettings.user.json"),
            Path.Combine(_environment.ContentRootPath, "appsettings.user.json"),
            Path.Combine(AppContext.BaseDirectory, "appsettings.user.json"),
            // Also found when the legacy Blazor project is still next to the source directory/extracted folder
            Path.Combine(Directory.GetCurrentDirectory(), "MementoMori.WebUI", "appsettings.user.json"),
            Path.Combine(_environment.ContentRootPath, "..", "MementoMori.WebUI", "appsettings.user.json"),
            Path.Combine(AppContext.BaseDirectory, "..", "MementoMori.WebUI", "appsettings.user.json")
        };

        foreach (var path in candidates
                     .Select(Path.GetFullPath)
                     .Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (File.Exists(path)) yield return path;
        }
    }

    /// <summary>
    /// First-start auto-detection: only imports when the database has no accounts and a legacy config was found.
    /// Failures are only logged and do not prevent the program from starting.
    /// </summary>
    public async Task AutoImportAsync()
    {
        if (!_configuration.GetValue("LegacyImport:Enabled", true))
        {
            _logger.LogInformation("Legacy config auto-import is disabled (LegacyImport:Enabled=false)");
            return;
        }

        var accountCount = await _fsql.Select<AccountEntity>().CountAsync();
        if (accountCount > 0)
        {
            _logger.LogInformation("The database already has {Count} account(s), skipping legacy config auto-import", accountCount);
            return;
        }

        var paths = ResolveAutoPaths().ToList();
        if (paths.Count == 0)
        {
            _logger.LogInformation("appsettings.user.json not found, skipping legacy config auto-import");
            return;
        }

        _logger.LogInformation("Detected legacy config candidates: {Paths}", string.Join(", ", paths));

        foreach (var path in paths)
        {
            try
            {
                var legacy = Load(path);
                if (!HasAccounts(legacy.AuthOption))
                {
                    _logger.LogInformation("Found legacy config {Path}, but it has no usable accounts; continuing to search", path);
                    continue;
                }

                var result = await ImportCoreAsync(path, legacy, force: false, dryRun: false);
                _logger.LogInformation("Legacy config import completed: {Summary}", result.ToSummary());
                return;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to auto-import legacy config {Path}, skipped", path);
            }
        }

        _logger.LogInformation("None of the candidate legacy configs has a usable account, skipping the import");
    }

    /// <summary>
    /// Manual import. path points to the legacy appsettings.user.json.
    /// </summary>
    public async Task<LegacyImportResult> ImportAsync(string path, bool force = false, bool dryRun = false)
    {
        var fullPath = Path.GetFullPath(path);
        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException("Legacy config file not found", fullPath);
        }

        if (!dryRun && !force && await _fsql.Select<AccountEntity>().AnyAsync())
        {
            throw new InvalidOperationException("The database already has accounts, so the repeated import was refused; add --force to overwrite");
        }

        var legacy = Load(fullPath);
        return await ImportCoreAsync(fullPath, legacy, force, dryRun);
    }

    private async Task<LegacyImportResult> ImportCoreAsync(string path, LegacyRoot legacy, bool force, bool dryRun)
    {
        var result = new LegacyImportResult {SourcePath = path, DryRun = dryRun};
        var accounts = BuildAccounts(legacy, result);
        result.AccountsFound = accounts.Count;

        if (accounts.Count == 0)
        {
            result.Warnings.Add("The legacy config has no usable accounts");
            return result;
        }

        if (!dryRun && !force && await _fsql.Select<AccountEntity>().AnyAsync())
        {
            throw new InvalidOperationException("The database already has accounts, so the repeated import was refused; add --force to overwrite");
        }

        _logger.LogInformation("Starting import of legacy config {Path}: {Count} account(s){DryRun}",
            path, accounts.Count, dryRun ? " (dry-run)" : "");

        ReportLegacyOnlyFields(legacy, result);

        var resolutions = new Dictionary<long, PlayerResolution>();
        foreach (var account in accounts)
        {
            resolutions[account.UserId] = await ResolvePlayerAsync(account, legacy, result);
        }

        ReportUnusedPlayerOptions(legacy, resolutions.Values, result);

        if (dryRun)
        {
            foreach (var account in accounts)
            {
                var resolution = resolutions.GetValueOrDefault(account.UserId) ?? new PlayerResolution();
                result.Warnings.Add(resolution.Selected == null
                    ? $"Account {account.UserId}: no character resolved, player config will not be imported"
                    : $"Account {account.UserId}: will use character {resolution.Selected.PlayerId} (world {resolution.Selected.WorldId})");

                // dry-run also lists the unsupported fields in the player config
                PreviewPlayerOptions(legacy, resolution, account.UserId, result);
            }

            return result;
        }

        // Write the settings first and insert the accounts last: that way, if it fails midway the database still has "no accounts",
        // so the next start can auto-import again; this avoids skipping after only half of the accounts were imported.
        foreach (var account in accounts)
        {
            try
            {
                var resolution = resolutions.GetValueOrDefault(account.UserId) ?? new PlayerResolution();
                await ImportSettingsAsync(account, resolution, legacy, result);
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Account {account.UserId} settings import failed: {ex.Message}");
                _logger.LogError(ex, "Failed to import the settings of legacy account {UserId}", account.UserId);
            }
        }

        foreach (var account in accounts)
        {
            try
            {
                var resolution = resolutions.GetValueOrDefault(account.UserId) ?? new PlayerResolution();
                var currentWorldId = account.AutoLoginWorldId > 0
                    ? account.AutoLoginWorldId
                    : resolution.Selected?.WorldId;
                await UpsertAccountAsync(account, currentWorldId, resolution);
                result.AccountsImported++;
            }
            catch (Exception ex)
            {
                result.Errors.Add($"Account {account.UserId} insert failed: {ex.Message}");
                _logger.LogError(ex, "Failed to insert legacy account {UserId}", account.UserId);
            }
        }

        return result;
    }

    private async Task ImportSettingsAsync(
        LegacyAccountInfo account,
        PlayerResolution resolution,
        LegacyRoot legacy,
        LegacyImportResult result)
    {
        var userId = account.UserId;
        var gameConfig = legacy.GameConfig;

        // Legacy global config -> store one copy per account
        if (gameConfig.AutoJob != null)
        {
            await SaveAsync(userId, SettingKeys.AutoJob, MapAutoJob(gameConfig.AutoJob), result);
        }
        else
        {
            await SaveAsync(userId, SettingKeys.AutoJob, new GameConfig.AutoJobModel {DisableAll = true}, result);
            AddWarningOnce(result, "The legacy config has no AutoJob; wrote DisableAll=true to avoid jobs running automatically right after the import");
        }

        if (gameConfig.Shop != null)
            await SaveAsync(userId, SettingKeys.Shop, Normalize(gameConfig.Shop), result);
        if (gameConfig.DungeonBattle != null)
            await SaveAsync(userId, SettingKeys.DungeonBattle, MapDungeon(gameConfig.DungeonBattle, result), result);
        if (gameConfig.Items != null)
            await SaveAsync(userId, SettingKeys.Items, Normalize(gameConfig.Items), result);
        if (gameConfig.BountyQuestAuto != null)
            await SaveAsync(userId, SettingKeys.BountyQuestAuto, Normalize(gameConfig.BountyQuestAuto), result);
        if (gameConfig.GachaConfig != null)
            await SaveAsync(userId, SettingKeys.Gacha, Normalize(gameConfig.GachaConfig), result);
        if (gameConfig.LocalRaid != null)
            await SaveAsync(userId, SettingKeys.LocalRaid, Normalize(gameConfig.LocalRaid), result);

        // Legacy PlayersOption -> split into the new key names
        var (playerOption, optionPlayer) = SelectPlayerOption(legacy, resolution);
        if (playerOption != null)
        {
            if (optionPlayer != null && resolution.Selected != null && optionPlayer.PlayerId != resolution.Selected.PlayerId)
            {
                AddWarningOnce(result,
                    $"Account {userId}: selected character {resolution.Selected.PlayerId} has no config; using the legacy config of character {optionPlayer.PlayerId} instead");
            }

            if (playerOption.BattleLeague != null)
                await SaveAsync(userId, SettingKeys.BattleLeague,
                    MapPvp(playerOption.BattleLeague, $"Account {userId}.BattleLeague", result), result);
            if (playerOption.LegendLeague != null)
                await SaveAsync(userId, SettingKeys.LegendLeague,
                    MapPvp(playerOption.LegendLeague, $"Account {userId}.LegendLeague", result), result);
            if (playerOption.LocalRaid != null)
                await SaveAsync(userId, SettingKeys.LocalRaid, Normalize(playerOption.LocalRaid), result);
            if (playerOption.FriendManage != null)
                await SaveAsync(userId, SettingKeys.FriendManage, Normalize(playerOption.FriendManage), result);
            if (playerOption.GuildTower != null)
                await SaveAsync(userId, SettingKeys.GuildTower, Normalize(playerOption.GuildTower), result);
            if (playerOption.BountyQuest != null)
                await SaveAsync(userId, SettingKeys.BountyQuest, Normalize(playerOption.BountyQuest), result);
            if (playerOption.BountyQuestAuto != null)
                await SaveAsync(userId, SettingKeys.BountyQuestAuto, Normalize(playerOption.BountyQuestAuto), result);
            if (playerOption.GachaConfig != null)
                await SaveAsync(userId, SettingKeys.Gacha, Normalize(playerOption.GachaConfig), result);
        }
        else if (resolution.Selected != null)
        {
            result.Warnings.Add($"Account {userId}: character {resolution.Selected.PlayerId} has no PlayersOption config");
        }
        else
        {
            result.Warnings.Add($"Account {userId}: no character resolved, skipping player configs such as PVP/Dungeon/Bounty");
        }

        if (resolution.Players.Count > 1)
        {
            var importedPlayerId = optionPlayer?.PlayerId ?? resolution.Selected?.PlayerId ?? 0;
            var skipped = resolution.Players
                .Where(p => p.PlayerId != importedPlayerId)
                .Select(p => p.PlayerId)
                .ToList();
            AddWarningOnce(result,
                $"Account {userId}: has {resolution.Players.Count} character(s); only the player config of {importedPlayerId} was imported, not imported: {string.Join(", ", skipped)}");
        }
    }

    private async Task UpsertAccountAsync(LegacyAccountInfo account, long? currentWorldId, PlayerResolution resolution)
    {
        var name = string.IsNullOrWhiteSpace(account.Name) ? account.UserId.ToString() : account.Name!;
        var existing = await _fsql.Select<AccountEntity>()
            .Where(a => a.UserId == account.UserId)
            .FirstAsync();

        if (existing == null)
        {
            var entity = new AccountEntity
            {
                UserId = account.UserId,
                ClientKey = account.ClientKey!,
                Name = name,
                AutoLogin = account.AutoLogin,
                CurrentWorldId = currentWorldId,
                OrtegaUuid = resolution.Uuid ?? string.Empty,
                OrtegaAccessToken = resolution.AccessToken ?? string.Empty
            };
            await _fsql.Insert(entity).ExecuteAffrowsAsync();
            return;
        }

        existing.ClientKey = account.ClientKey!;
        if (!string.IsNullOrWhiteSpace(name)) existing.Name = name;
        existing.AutoLogin = account.AutoLogin;
        existing.CurrentWorldId ??= currentWorldId;
        if (!string.IsNullOrWhiteSpace(resolution.Uuid)) existing.OrtegaUuid = resolution.Uuid!;
        if (!string.IsNullOrWhiteSpace(resolution.AccessToken)) existing.OrtegaAccessToken = resolution.AccessToken!;
        await _fsql.Update<AccountEntity>().SetSource(existing).ExecuteAffrowsAsync();
    }

    /// <summary>
    /// Query the character list from the game with the ClientKey. Returns an empty result on failure; the account and global config are still imported.
    /// </summary>
    private async Task<PlayerResolution> ResolvePlayerAsync(
        LegacyAccountInfo account,
        LegacyRoot legacy,
        LegacyImportResult result)
    {
        var resolution = new PlayerResolution();
        try
        {
            // NetworkManager is disposed by the current DI scope; do not Dispose it manually here
            var networkManager = _serviceProvider.GetRequiredService<NetworkManager>();
            networkManager.UserId = account.UserId;
            var players = await networkManager.GetPlayerDataInfoListAsync(new LoginRequest
            {
                UserId = account.UserId,
                ClientKey = account.ClientKey!
            });

            resolution.Players = players;
            resolution.Uuid = networkManager.MoriHttpClientHandler.OrtegaUuid;
            resolution.AccessToken = networkManager.MoriHttpClientHandler.OrtegaAccessToken;

            var current = account.AutoLoginWorldId > 0
                ? players.FirstOrDefault(p => p.WorldId == account.AutoLoginWorldId)
                : null;
            var ordered = players
                .OrderByDescending(p => p.PlayerRank)
                .ThenByDescending(p => p.LastLoginTime)
                .ToList();

            resolution.Selected = current
                                   ?? ordered.FirstOrDefault(p => legacy.PlayersOption.ContainsKey(p.PlayerId.ToString()))
                                   ?? ordered.FirstOrDefault();

            if (resolution.Selected == null)
            {
                result.Warnings.Add($"Account {account.UserId}: the game returned an empty character list");
            }
            else if (current == null && account.AutoLoginWorldId > 0)
            {
                result.Warnings.Add(
                    $"Account {account.UserId}: AutoLoginWorldId={account.AutoLoginWorldId} has no matching character; using {resolution.Selected.PlayerId} instead");
            }
        }
        catch (Exception ex)
        {
            result.Warnings.Add($"Account {account.UserId}: failed to resolve characters ({ex.Message}); only the account and global config are imported");
            _logger.LogWarning(ex, "Failed to resolve the characters of legacy account {UserId}", account.UserId);
        }

        return resolution;
    }

    private static void ReportUnusedPlayerOptions(
        LegacyRoot legacy,
        IEnumerable<PlayerResolution> resolutions,
        LegacyImportResult result)
    {
        var matched = new HashSet<long>();
        foreach (var resolution in resolutions)
        {
            var (option, player) = SelectPlayerOption(legacy, resolution);
            if (option != null && player != null)
            {
                matched.Add(player.PlayerId);
            }
        }

        var unused = legacy.PlayersOption.Keys
            .Where(key => long.TryParse(key, out var id) && id != 0 && !matched.Contains(id))
            .ToList();
        if (unused.Count == 0) return;

        AddWarningOnce(result,
            $"PlayersOption has {unused.Count} character(s) with no matching account or not selected, not imported: {string.Join(", ", unused.Take(10))}{(unused.Count > 10 ? " ..." : "")}");
    }

    private static void PreviewPlayerOptions(
        LegacyRoot legacy,
        PlayerResolution resolution,
        long userId,
        LegacyImportResult result)
    {
        var (option, _) = SelectPlayerOption(legacy, resolution);
        if (option == null) return;

        if (option.BattleLeague != null)
            MapPvp(option.BattleLeague, $"Account {userId}.BattleLeague", result);
        if (option.LegendLeague != null)
            MapPvp(option.LegendLeague, $"Account {userId}.LegendLeague", result);
    }

    private static (LegacyPlayerOption? option, PlayerDataInfo? player) SelectPlayerOption(
        LegacyRoot legacy,
        PlayerResolution resolution)
    {
        if (resolution.Selected != null &&
            legacy.PlayersOption.TryGetValue(resolution.Selected.PlayerId.ToString(), out var selectedOption))
        {
            return (selectedOption, resolution.Selected);
        }

        foreach (var player in resolution.Players
                     .OrderByDescending(p => p.PlayerRank)
                     .ThenByDescending(p => p.LastLoginTime))
        {
            if (legacy.PlayersOption.TryGetValue(player.PlayerId.ToString(), out var option))
            {
                return (option, player);
            }
        }

        return (null, null);
    }

    private static List<LegacyAccountInfo> BuildAccounts(LegacyRoot legacy, LegacyImportResult result)
    {
        var auth = legacy.AuthOption;
        var accounts = new List<LegacyAccountInfo>();

        if (auth.Accounts is {Count: > 0})
        {
            foreach (var account in auth.Accounts)
            {
                if (account.UserId <= 0)
                {
                    result.Warnings.Add("Skipping legacy account with an empty UserId");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(account.ClientKey))
                {
                    result.Warnings.Add($"Account {account.UserId} has no ClientKey, skipped");
                    continue;
                }

                accounts.Add(account);
            }
        }
        else if (auth.UserId > 0 && !string.IsNullOrWhiteSpace(auth.ClientKey))
        {
            accounts.Add(new LegacyAccountInfo
            {
                UserId = auth.UserId,
                ClientKey = auth.ClientKey,
                Name = "Main account",
                AutoLogin = legacy.GameConfig.Login?.AutoLogin ?? false
            });
        }

        var deduped = new Dictionary<long, LegacyAccountInfo>();
        foreach (var account in accounts)
        {
            if (deduped.ContainsKey(account.UserId))
            {
                result.Warnings.Add($"Account {account.UserId} is duplicated, using the last entry");
            }

            deduped[account.UserId] = account;
        }

        return deduped.Values.ToList();
    }

    private static bool HasAccounts(LegacyAuthOption auth)
    {
        return auth.Accounts?.Any(a => a.UserId > 0 && !string.IsNullOrWhiteSpace(a.ClientKey)) == true
               || auth.UserId > 0 && !string.IsNullOrWhiteSpace(auth.ClientKey);
    }

    private static LegacyRoot Load(string path)
    {
        var fullPath = Path.GetFullPath(path);
        var directory = Path.GetDirectoryName(fullPath)!;
        var fileName = Path.GetFileName(fullPath);

        var configuration = new ConfigurationBuilder()
            .SetBasePath(directory)
            .AddJsonFile("appsettings.json", optional: true, reloadOnChange: false)
            .AddJsonFile("appsettings.other.json", optional: true, reloadOnChange: false)
            .AddJsonFile(fileName, optional: false, reloadOnChange: false)
            .Build();

        var playersOption = new Dictionary<string, LegacyPlayerOption>();
        foreach (var child in configuration.GetSection("PlayersOption").GetChildren())
        {
            playersOption[child.Key] = child.Get<LegacyPlayerOption>() ?? new LegacyPlayerOption();
        }

        return new LegacyRoot
        {
            AuthOption = configuration.GetSection("AuthOption").Get<LegacyAuthOption>() ?? new LegacyAuthOption(),
            GameConfig = configuration.GetSection("GameConfig").Get<LegacyGameConfig>() ?? new LegacyGameConfig(),
            PlayersOption = playersOption
        };
    }

    private static GameConfig.AutoJobModel MapAutoJob(LegacyAutoJob legacy)
    {
        var json = JsonConvert.SerializeObject(legacy);
        var model = JsonConvert.DeserializeObject<GameConfig.AutoJobModel>(json) ?? new GameConfig.AutoJobModel();
        model.DisabledDailyActions ??= new List<string>();

        if (legacy.AutoReinforcementEquipmentOneTime != true)
        {
            if (!model.DisabledDailyActions.Contains(EquipmentReinforcementAction))
            {
                model.DisabledDailyActions.Add(EquipmentReinforcementAction);
            }
        }
        else
        {
            model.DisabledDailyActions.Remove(EquipmentReinforcementAction);
        }

        return model;
    }

    private static GameConfig.DungeonBattleConfig MapDungeon(
        LegacyDungeonBattle legacy,
        LegacyImportResult result)
    {
        var json = JsonConvert.SerializeObject(legacy);
        var model = JsonConvert.DeserializeObject<GameConfig.DungeonBattleConfig>(json)
                    ?? new GameConfig.DungeonBattleConfig();
        model.ShopTargetItems ??= new List<GameConfig.ShopDiscountItem>();

        if (legacy.ShopDiscountPercent is > 0)
        {
            AddDropped(result,
                $"DungeonBattle.ShopDiscountPercent={legacy.ShopDiscountPercent} is deprecated; the new version only uses ShopTargetItems.MinDiscountPercent");
        }

        return model;
    }

    private static PvpOption MapPvp(LegacyPvpOption? legacy, string label, LegacyImportResult result)
    {
        var option = new PvpOption();
        if (legacy == null) return option;

        option.SelectStrategy = legacy.SelectStrategy;
        option.ExcludePlayerIds = legacy.ExcludePlayerIds?.ToList() ?? new List<long>();
        option.CharacterFilters = new List<CharacterFilter>();

        foreach (var filter in legacy.CharacterFilters ?? new List<LegacyCharacterFilter>())
        {
            if (filter.FilterStrategy == LegacyCharacterFilterStrategy.Character)
            {
                option.CharacterFilters.Add(new CharacterFilter
                {
                    CharacterId = filter.CharacterId,
                    FilterStrategy = CharacterFilterStrategy.Character
                });
            }
            else
            {
                AddDropped(result,
                    $"{label}: filter strategy {filter.FilterStrategy} is not supported by the new version (characterId={filter.CharacterId})");
            }

            if (filter.BattleParameterType != 0)
            {
                AddDropped(result,
                    $"{label}: BattleParameterType={filter.BattleParameterType} is not supported by the new version (characterId={filter.CharacterId})");
            }
        }

        return option;
    }

    private static void ReportLegacyOnlyFields(LegacyRoot legacy, LegacyImportResult result)
    {
        var gameConfig = legacy.GameConfig;

        if (gameConfig.DungeonBattleRelicSort is {Count: > 0})
        {
            AddDropped(result, $"DungeonBattleRelicSort ({gameConfig.DungeonBattleRelicSort.Count} entries) is not supported by the new version");
        }

        if (gameConfig.DungeonBattle?.ShopDiscountPercent is > 0)
        {
            AddDropped(result,
                $"DungeonBattle.ShopDiscountPercent={gameConfig.DungeonBattle.ShopDiscountPercent} is deprecated; the new version only uses ShopTargetItems.MinDiscountPercent");
        }

        if (gameConfig.RecordBattleLog == false)
        {
            AddDropped(result, "RecordBattleLog=false: the new version always records battle logs to the database");
        }

        if (gameConfig.ReportBattleLog == false)
        {
            AddDropped(result, "ReportBattleLog=false has no counterpart in the new version");
        }

        if (!string.IsNullOrWhiteSpace(gameConfig.BattleLogDir) &&
            !string.Equals(gameConfig.BattleLogDir, "BattleLogs/", StringComparison.OrdinalIgnoreCase))
        {
            AddDropped(result, $"BattleLogDir={gameConfig.BattleLogDir}: the new version always uses the database");
        }

        if (!string.IsNullOrWhiteSpace(gameConfig.ServerUrl))
        {
            AddDropped(result, $"ServerUrl={gameConfig.ServerUrl} has no counterpart in the new version");
        }

        if (gameConfig.AutoRequestDelay is > 0)
        {
            AddDropped(result, $"AutoRequestDelay={gameConfig.AutoRequestDelay}: use the environment variable Game__AutoRequestDelay instead");
        }

        if (!string.IsNullOrWhiteSpace(legacy.AuthOption.OSVersion) ||
            !string.IsNullOrWhiteSpace(legacy.AuthOption.ModelName) ||
            !string.IsNullOrWhiteSpace(legacy.AuthOption.DeviceToken))
        {
            AddDropped(result, "AuthOption.OSVersion/ModelName/DeviceToken is no longer read by the new version");
        }

        if (legacy.PlayersOption.Values.Any(p => p.QuickActionSwitch is {Count: > 0}))
        {
            AddDropped(result, "PlayerOption.QuickActionSwitch was not actually used by the legacy version, ignored");
        }
    }

    private static T Normalize<T>(T value) where T : class
    {
        switch (value)
        {
            case GameConfig.ShopConfig shop:
                shop.AutoBuyItems ??= new List<GameConfig.ShopAutoBuyItem>();
                break;
            case GameConfig.ItemsConfig items:
                items.AutoUseItemTypes ??= new List<GameConfig.AutoUseItemType>();
                break;
            case GameConfig.BountyQuestAutoConfig bountyAuto:
                bountyAuto.TargetItems ??= new List<MementoMori.Ortega.Share.Data.Item.UserItem>();
                break;
            case GameConfig.GachaConfigModel gacha:
                gacha.AutoGachaConsumeUserItems ??= new List<MementoMori.Ortega.Share.Data.Item.UserItem>();
                break;
            case GameConfig.LocalRaidConfig localRaid:
                localRaid.RewardItems ??= new List<GameConfig.WeightedItem>();
                break;
            case FriendManageOption friendManage:
                friendManage.AutoRemoveWhitelist ??= new List<long>();
                break;
            case BountyQuestOption bountyQuest:
                bountyQuest.TodayRefreshCount ??= new Dictionary<string, int>();
                break;
        }

        return value;
    }

    private async Task SaveAsync<T>(long userId, string key, T value, LegacyImportResult result) where T : class
    {
        await _settings.SaveSettingAsync(userId, key, value);
        if (result.WrittenSettings.Add((userId, key)))
        {
            result.SettingsImported++;
        }
    }

    private static void AddDropped(LegacyImportResult result, string message)
    {
        if (!result.Dropped.Contains(message)) result.Dropped.Add(message);
    }

    private static void AddWarningOnce(LegacyImportResult result, string message)
    {
        if (!result.Warnings.Contains(message)) result.Warnings.Add(message);
    }

    private sealed class PlayerResolution
    {
        public List<PlayerDataInfo> Players { get; set; } = new();
        public PlayerDataInfo? Selected { get; set; }
        public string? Uuid { get; set; }
        public string? AccessToken { get; set; }
    }
}

public class LegacyImportResult
{
    public string SourcePath { get; set; } = string.Empty;
    public bool DryRun { get; set; }
    public int AccountsFound { get; set; }
    public int AccountsImported { get; set; }
    public int SettingsImported { get; set; }
    public HashSet<(long UserId, string Key)> WrittenSettings { get; } = new();
    public List<string> Warnings { get; } = new();
    public List<string> Dropped { get; } = new();
    public List<string> Errors { get; } = new();

    public string ToSummary()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"legacy import{(DryRun ? " (dry-run)" : "")}: {SourcePath}");
        sb.AppendLine($"accounts: found={AccountsFound}, imported={AccountsImported}, settings={SettingsImported}");

        AppendSection(sb, "warnings", Warnings);
        AppendSection(sb, "not imported", Dropped);
        AppendSection(sb, "errors", Errors);

        return sb.ToString().TrimEnd();
    }

    private static void AppendSection(StringBuilder sb, string title, List<string> items)
    {
        if (items.Count == 0) return;

        sb.AppendLine($"{title}:");
        foreach (var item in items.Take(20))
        {
            sb.AppendLine($"  - {item}");
        }

        if (items.Count > 20)
        {
            sb.AppendLine($"  ... and {items.Count - 20} more");
        }
    }
}
