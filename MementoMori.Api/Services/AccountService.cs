using MementoMori.Api.Models;
using MementoMori.Ortega.Share.Data.ApiInterface.User;

namespace MementoMori.Api.Services;

/// <summary>
/// Account service - simplified version, uses AccountManager
/// </summary>
[RegisterScoped]
[AutoConstructor]
public partial class AccountService
{
    private readonly ILogger<AccountService> _logger;
    private readonly AccountManager _accountManager;
    private readonly AccountCredentialService _credentialService;
    private readonly JobManagerService _jobManager;
    private readonly PlayerSettingService _settingService;
    private readonly Autopilot.GrowthTracker _growthTracker;

    public List<AccountDto> GetAllAccounts()
    {
        return _accountManager.GetAllAccountInfos();
    }

    public async Task<AccountDto> AddAccountAsync(long userId, string clientKey, string name)
    {
        var account = _accountManager.AddAccount(userId, clientKey, name);
        await _settingService.InitializeDefaultSettingsAsync(userId);
        return account;
    }

    /// <summary>
    /// Add an account - using a password (transfer code)
    /// </summary>
    public async Task<GetClientKeyResponse> AddAccountWithPasswordAsync(long userId, string password, string name)
    {
        try
        {
            // Get ClientKey
            var clientKey = await _credentialService.GetClientKeyAsync(userId, password);
            
            if (string.IsNullOrEmpty(clientKey))
            {
                return new GetClientKeyResponse
                {
                    Success = false,
                    Message = "Failed to get ClientKey from password"
                };
            }

            // Add the account
            _accountManager.AddAccount(userId, clientKey, name);
            await _settingService.InitializeDefaultSettingsAsync(userId);

            return new GetClientKeyResponse
            {
                Success = true,
                ClientKey = clientKey,
                Message = "Account added successfully"
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to add account with password");
            return new GetClientKeyResponse
            {
                Success = false,
                Message = ex.Message
            };
        }
    }

    public async Task DeleteAccountAsync(long userId)
    {
        await _accountManager.DeleteAccountAsync(userId);
    }

    public record WorldInfo(long WorldId, long PlayerId, string Name, long PlayerRank, long LastLoginTime, bool Current);

    /// <summary>This account's characters in each world (the same transfer code can have one character in each of several worlds)</summary>
    public async Task<List<WorldInfo>> GetWorldsAsync(long userId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        var list = await context.NetworkManager.GetPlayerDataInfoListAsync(new MementoMori.Ortega.Share.Data.ApiInterface.Auth.LoginRequest
        {
            UserId = userId, ClientKey = context.AccountInfo.ClientKey
        });
        return (list ?? new()).OrderByDescending(p => p.PlayerRank)
            .Select(p => new WorldInfo(p.WorldId, p.PlayerId, p.Name, p.PlayerRank, p.LastLoginTime, p.WorldId == context.AccountInfo.CurrentWorldId))
            .ToList();
    }

    /// <summary>Switch to the character in another world and log in again (later automatic logins will also stay in this world)</summary>
    public async Task<SimpleLoginResponse> SwitchWorldAsync(long userId, long worldId)
    {
        var context = await _accountManager.GetOrCreateAsync(userId);
        _accountManager.UpdateLoginStatus(userId, false);
        context.AccountInfo.CurrentWorldId = worldId; // LoginAsync prefers it; written to the database after a successful login
        return await LoginAsync(userId, context.AccountInfo.ClientKey);
    }

    public async Task<SimpleLoginResponse> LoginAsync(long userId, string clientKey)
    {
        try
        {
            // 1. Get the account context (including its dedicated NetworkManager)
            var context = await _accountManager.GetOrCreateAsync(userId);
            var nm = context.NetworkManager;

            // 2. Get the player data list (this also caches LoginRequest inside NetworkManager)
            var loginRequest = new MementoMori.Ortega.Share.Data.ApiInterface.Auth.LoginRequest
            {
                UserId = userId,
                ClientKey = clientKey
            };
            var playerDataList = await nm.GetPlayerDataInfoListAsync(loginRequest);
            
            if (playerDataList == null || playerDataList.Count == 0)
            {
                return new SimpleLoginResponse
                {
                    Success = false,
                    UserId = userId,
                    PlayerName = context.AccountInfo.Name,
                    Message = "No available worlds found"
                };
            }

            // 3. Pick the most recently logged-in world
            // Stay in the world used last time; if none, pick the highest-level character. It used to pick the "most recently logged in" world,
            // so if the player started a new account in another world (or logged in via the game client), it would switch to that level-2 new account
            var latestWorld = playerDataList.FirstOrDefault(p => p.WorldId == context.AccountInfo.CurrentWorldId)
                              ?? playerDataList.OrderByDescending(p => p.PlayerRank).ThenByDescending(p => p.LastLoginTime).First();
            
            // 4. Run the actual login flow (send LoginPlayerRequest, establish the Session)
            _logger.LogInformation("Attempting full login for user {UserId} on World {WorldId}", userId, latestWorld.WorldId);
            await nm.LoginAsync(latestWorld.WorldId);

            // 4.1 Sync TimeServer to the account-level TimeManager
            if (nm.TimeServerMb != null)
            {
                context.TimeManager.SetTimeServerMb(nm.TimeServerMb);
            }

            // 4.2 Get the user data (following the AuthLogin flow of the original Blazor version)
            _logger.LogInformation("Fetching user data for user {UserId}", userId);
            await nm.SendRequest<GetUserDataRequest, GetUserDataResponse>(new GetUserDataRequest());

            // 5. Update the local account login status
            _accountManager.UpdateLoginStatus(userId, true, latestWorld.WorldId);

            // 6. Register/refresh scheduled jobs
            await _jobManager.RegisterJobsAsync(userId);
            await _growthTracker.SnapshotAsync(userId, context.NetworkManager.UserSyncData);
            
            _logger.LogInformation("Login successful and Session established. WorldId: {WorldId}", latestWorld.WorldId);
            
            return new SimpleLoginResponse
            {
                Success = true,
                UserId = userId,
                PlayerName = context.AccountInfo.Name,
                Message = $"Logged in to World {latestWorld.WorldId}",
                WorldId = latestWorld.WorldId
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Login failed for user {UserId}", userId);
            return new SimpleLoginResponse
            {
                Success = false,
                UserId = userId,
                PlayerName = "",
                Message = ex.Message
            };
        }
    }
}
