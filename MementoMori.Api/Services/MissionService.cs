using MementoMori.Api.Models;
using MementoMori.Ortega.Share.Data.ApiInterface.Mission;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Services;

/// <summary>
/// Mission service - handles mission-related business logic
/// </summary>
[RegisterScoped]
[AutoConstructor]
public partial class MissionService
{
    private readonly ILogger<MissionService> _logger;
    private readonly AccountManager _accountManager;

    /// <summary>
    /// Get mission info
    /// </summary>
    public async Task<ApiGetMissionInfoResponse> GetMissionInfoAsync(long userId, List<MissionGroupType> missionGroupTypes)
    {
        try
        {
            // Get the account context
            var context = await _accountManager.GetOrCreateAsync(userId);
            var networkManager = context.NetworkManager;

            _logger.LogInformation("Getting mission info for user {UserId}", userId);

            // Build the request
            var request = new GetMissionInfoRequest
            {
                TargetMissionGroupList = missionGroupTypes
            };

            // Send the request
            var response = await networkManager.SendRequest<GetMissionInfoRequest, GetMissionInfoResponse>(
                request);

            _logger.LogInformation("Successfully retrieved mission info for user {UserId}", userId);

            return new ApiGetMissionInfoResponse
            {
                Success = true,
                Message = Text.T("MissionInfoFetched"),
                MissionInfoDict = response.MissionInfoDict
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get mission info for user {UserId}", userId);
            return new ApiGetMissionInfoResponse
            {
                Success = false,
                Message = Text.T("MissionInfoFetchFailed", ex.Message)
            };
        }
    }

    /// <summary>
    /// Claim mission rewards
    /// </summary>
    public async Task<ApiClaimMissionResponse> ClaimMissionRewardsAsync(long userId, List<long> missionIds)
    {
        try
        {
            // Get the account context
            var context = await _accountManager.GetOrCreateAsync(userId);
            var networkManager = context.NetworkManager;

            _logger.LogInformation("Claiming mission rewards for user {UserId}, mission IDs: {MissionIds}", 
                userId, string.Join(", ", missionIds));

            // Build the request
            var request = new RewardMissionRequest
            {
                TargetMissionIdList = missionIds
            };

            // Send the request
            var response = await networkManager.SendRequest<RewardMissionRequest, RewardMissionResponse>(
                request);

            _logger.LogInformation("Successfully claimed mission rewards for user {UserId}", userId);

            return new ApiClaimMissionResponse
            {
                Success = true,
                Message = Text.T("MissionRewardClaimSucceeded"),
                RewardInfo = response.RewardInfo
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to claim mission rewards for user {UserId}", userId);
            return new ApiClaimMissionResponse
            {
                Success = false,
                Message = Text.T("MissionRewardClaimFailed", ex.Message)
            };
        }
    }

    /// <summary>
    /// Claim activity/merit rewards
    /// </summary>
    public async Task<ApiClaimActivityRewardResponse> ClaimActivityRewardAsync(
        long userId, 
        MissionGroupType missionGroupType, 
        long requiredCount)
    {
        try
        {
            // Get the account context
            var context = await _accountManager.GetOrCreateAsync(userId);
            var networkManager = context.NetworkManager;

            _logger.LogInformation("Claiming activity reward for user {UserId}, type: {Type}, count: {Count}", 
                userId, missionGroupType, requiredCount);

            // Build the request
            var request = new RewardMissionActivityRequest
            {
                MissionGroupType = missionGroupType,
                RequiredCount = requiredCount
            };

            // Send the request
            var response = await networkManager.SendRequest<RewardMissionActivityRequest, RewardMissionActivityResponse>(
                request);

            _logger.LogInformation("Successfully claimed activity reward for user {UserId}", userId);

            return new ApiClaimActivityRewardResponse
            {
                Success = true,
                Message = Text.T("MissionPanelRewardClaimSucceeded"),
                RewardInfo = response.RewardInfo
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to claim activity reward for user {UserId}", userId);
            return new ApiClaimActivityRewardResponse
            {
                Success = false,
                Message = Text.T("MissionPanelRewardClaimFailed", ex.Message)
            };
        }
    }
}
