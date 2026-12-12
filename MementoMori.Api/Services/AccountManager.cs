using System.Collections.Concurrent;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Infrastructure.Database;
using MementoMori.Api.Models;
using MementoMori.Api.Utils;

namespace MementoMori.Api.Services;

/// <summary>
/// Account context - an independent instance per account
/// </summary>
public class AccountContext
{
    public AccountDto AccountInfo { get; set; } = null!;
    public NetworkManager NetworkManager { get; set; } = null!;
    public TimeManager TimeManager { get; set; } = new();
    // Accessed only by the level-reset guard under the account's request semaphore.
    internal Dictionary<string, string> LevelResetSkipReasons { get; } = new();
}

/// <summary>
/// Account manager - singleton service
/// Manages all game accounts and their independent business instances, persisted with SQLite (FreeSql)
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class AccountManager
{
    private readonly ILogger<AccountManager> _logger;
    private readonly IServiceProvider _serviceProvider;
    private readonly IFreeSql _fsql;
    
    // Active account contexts in memory (including NetworkManager and live login state)
    private readonly ConcurrentDictionary<long, Lazy<Task<AccountContext>>> _activeAccounts = new();

    /// <summary>
    /// Get or create the account context
    /// </summary>
    public async Task<AccountContext> GetOrCreateAsync(long userId)
    {
        return await _activeAccounts.GetOrAdd(userId, id =>
        {
            return new Lazy<Task<AccountContext>>(async () =>
            {
                _logger.LogInformation("Creating account context for user {UserId}", id);

                // Load account info from the database
                var entity = await _fsql.Select<AccountEntity>()
                    .Where(a => a.UserId == id)
                    .FirstAsync();

                if (entity == null)
                {
                    throw new InvalidOperationException($"Account {id} not found in database");
                }

                var accountInfo = MapToDto(entity);

                // Create an independent NetworkManager instance for this account
                var networkManager = _serviceProvider.GetRequiredService<NetworkManager>();
                networkManager.UserId = id;
                networkManager.SessionLost += () => UpdateLoginStatus(id, false);

                // Restore the persisted AccessToken (if present)
                if (!string.IsNullOrWhiteSpace(entity.OrtegaAccessToken))
                {
                    networkManager.MoriHttpClientHandler.SetAccessToken(entity.OrtegaAccessToken);
                    _logger.LogInformation("Restored persisted access token for user {UserId}", id);
                }

                // Restore the persisted device UUID (if present)
                if (!string.IsNullOrWhiteSpace(entity.OrtegaUuid))
                {
                    networkManager.MoriHttpClientHandler.SetOrtegaUuid(entity.OrtegaUuid, false);
                    _logger.LogInformation("Restored persisted ortega uuid for user {UserId}", id);
                }

                // Restore the persisted Game API Host (no request is sent, to avoid CommonNoSession)
                if (!string.IsNullOrWhiteSpace(entity.GameApiHost))
                {
                    try
                    {
                        networkManager.SetGameApiHost(entity.GameApiHost);
                        _logger.LogInformation("Restored persisted game host for user {UserId}: {GameApiHost}", id, entity.GameApiHost);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to restore persisted game host for user {UserId}", id);
                    }
                }

                // Listen for token rotation and persist it
                networkManager.MoriHttpClientHandler.AccessTokenUpdated += token =>
                {
                    try
                    {
                        PersistAccessToken(id, token);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to persist access token for user {UserId}", id);
                    }
                };

                // Listen for device UUID updates and persist them
                networkManager.MoriHttpClientHandler.OrtegaUuidUpdated += uuid =>
                {
                    try
                    {
                        PersistOrtegaUuid(id, uuid);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to persist ortega uuid for user {UserId}", id);
                    }
                };

                // Make sure the UUID currently in use is stored in the database (written back when old data is first adopted)
                PersistOrtegaUuid(id, networkManager.MoriHttpClientHandler.OrtegaUuid);

                // Listen for GameApiHost updates and persist them
                networkManager.GameApiHostUpdated += gameApiHost =>
                {
                    try
                    {
                        PersistGameApiHost(id, gameApiHost);
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(ex, "Failed to persist game host for user {UserId}", id);
                    }
                };

                // Create the account context
                var context = new AccountContext
                {
                    AccountInfo = accountInfo,
                    NetworkManager = networkManager
                };
                return context;
            });
        }).Value;
    }

    /// <summary>
    /// Get all account info
    /// </summary>
    public List<AccountDto> GetAllAccountInfos()
    {
        var entities = _fsql.Select<AccountEntity>().ToList();
        var dtos = entities.Select(MapToDto).ToList();

        // Fill in the in-memory login state
        foreach (var dto in dtos)
        {
            if (_activeAccounts.TryGetValue(dto.UserId, out var lazyContext) && lazyContext.IsValueCreated)
            {
                // Note: the actual state may need to be fetched from an already created context here,
                // but for simplicity we assume that any account in activeAccounts that is logged in counts as true
                // Actually, UpdateLoginStatus synchronously updates these properties of the DTO
                dto.IsLoggedIn = lazyContext.Value.Result.AccountInfo.IsLoggedIn;
            }
        }

        return dtos;
    }

    /// <summary>
    /// Add account info
    /// </summary>
    public AccountDto AddAccount(long userId, string clientKey, string name)
    {
        if (_fsql.Select<AccountEntity>().Where(a => a.UserId == userId).Any())
        {
            throw new InvalidOperationException($"Account {userId} already exists");
        }

        var entity = new AccountEntity
        {
            UserId = userId,
            ClientKey = clientKey,
            Name = name
        };

        _fsql.Insert(entity).ExecuteAffrows();

        return MapToDto(entity);
    }

    /// <summary>
    /// Delete an account
    /// </summary>
    public async Task DeleteAccountAsync(long userId)
    {
        // Delete from the database
        await _fsql.Delete<AccountEntity>().Where(a => a.UserId == userId).ExecuteAffrowsAsync();
        
        // Remove from the active cache and release resources
        if (_activeAccounts.TryRemove(userId, out var lazyContext))
        {
            if (lazyContext.IsValueCreated)
            {
                var context = await lazyContext.Value;
                context.NetworkManager?.Dispose();
            }
            _logger.LogInformation("Removed active account context for user {UserId}", userId);
        }
    }

    /// <summary>
    /// Update the account login status (updates memory and persists some fields)
    /// </summary>
    public void UpdateLoginStatus(long userId, bool isLoggedIn, long? worldId = null)
    {
        // 1. Update the persisted fields in the database (LastLoginTime, CurrentWorldId)
        if (isLoggedIn)
        {
            _fsql.Update<AccountEntity>()
                .Set(a => a.LastLoginTime, DateTime.Now)
                .Set(a => a.CurrentWorldId, worldId)
                .Where(a => a.UserId == userId)
                .ExecuteAffrows();
        }

        // 2. Update the state of the active in-memory context
        if (_activeAccounts.TryGetValue(userId, out var lazyContext) && lazyContext.IsValueCreated)
        {
            var accountInfo = lazyContext.Value.Result.AccountInfo;
            accountInfo.IsLoggedIn = isLoggedIn;
            if (isLoggedIn)
            {
                accountInfo.LastLoginTime = DateTime.Now;
                accountInfo.CurrentWorldId = worldId;
            }
        }
    }

    private void PersistAccessToken(long userId, string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        _fsql.Update<AccountEntity>()
            .Set(a => a.OrtegaAccessToken, token)
            .Where(a => a.UserId == userId)
            .ExecuteAffrows();
    }

    private void PersistGameApiHost(long userId, string gameApiHost)
    {
        if (string.IsNullOrWhiteSpace(gameApiHost))
        {
            return;
        }

        _fsql.Update<AccountEntity>()
            .Set(a => a.GameApiHost, gameApiHost)
            .Where(a => a.UserId == userId)
            .ExecuteAffrows();
    }

    private void PersistOrtegaUuid(long userId, string uuid)
    {
        if (string.IsNullOrWhiteSpace(uuid))
        {
            return;
        }

        _fsql.Update<AccountEntity>()
            .Set(a => a.OrtegaUuid, uuid)
            .Where(a => a.UserId == userId)
            .ExecuteAffrows();
    }

    private AccountDto MapToDto(AccountEntity entity)
    {
        return new AccountDto
        {
            UserId = entity.UserId,
            ClientKey = entity.ClientKey,
            Name = entity.Name,
            LastLoginTime = entity.LastLoginTime,
            CurrentWorldId = entity.CurrentWorldId,
            IsLoggedIn = false // Initial state is not logged in; determined by UpdateLoginStatus or the in-memory state
        };
    }
}
