using MementoMori.Api.Models;

namespace MementoMori.Api.Services;

/// <summary>
/// Game network service - simplified version, placeholder logic for now
/// Can later be integrated step by step with MementoMori.Ortega
/// </summary>
[RegisterScoped]
[AutoConstructor]
public partial class GameNetworkService
{
    private readonly ILogger<GameNetworkService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;

    /// <summary>
    /// Get player data info (available world list) - placeholder implementation
    /// TODO: integrate the real Ortega API
    /// </summary>
    public async Task<List<WorldDto>> GetPlayerWorldsAsync(long userId)
    {
        try
        {
            // TODO: actually call the Auth API
            await Task.Delay(100); // Simulate network latency
            
            return new List<WorldDto>
            {
                new WorldDto
                {
                    WorldId = 1,
                    WorldName = "World 1",
                    LastLoginTime = DateTimeOffset.Now.ToUnixTimeSeconds()
                }
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get player worlds for user {UserId}", userId);
            throw;
        }
    }

    /// <summary>
    /// Log in to the specified world - placeholder implementation
    /// TODO: integrate the real Ortega API
    /// </summary>
    public async Task<bool> LoginToWorldAsync(
        long userId, 
        string clientKey, 
        long worldId)
    {
        try
        {
            // TODO: actually call the Auth API
            await Task.Delay(100); // Simulate network latency
            
            _logger.LogInformation("Login successful for user {UserId} to world {WorldId}", userId, worldId);
            return true;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to login for user {UserId} to world {WorldId}", userId, worldId);
            return false;
        }
    }
}
