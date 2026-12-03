using MementoMori.Api.Infrastructure;
using MementoMori.Ortega.Share.Data.ApiInterface.Auth;
using MementoMori.Ortega.Share.Enums;
using Newtonsoft.Json.Linq;

namespace MementoMori.Api.Services;

/// <summary>
/// Account credential service - uses a password to get the ClientKey
/// </summary>
[RegisterScoped]
[AutoConstructor]
public partial class AccountCredentialService
{
    private readonly ILogger<AccountCredentialService> _logger;
    private readonly IHttpClientFactory _httpClientFactory;
    private readonly NetworkManager _networkManager;
    private readonly VersionService _versionService;

    /// <summary>
    /// Using the password (transfer code) to get the ClientKey
    /// Migrated from MementoMoriFuncs.GetClientKey
    /// </summary>
    public async Task<string> GetClientKeyAsync(long userId, string password)
    {
        try
        {
            // 1. Get AuthToken
            var authToken = await GetAuthTokenAsync();
            if (authToken == 0)
            {
                throw new InvalidOperationException("Failed to get AuthToken");
            }

            // 2. Create a temporary user
            var createUserResponse = await _networkManager.SendRequest<CreateUserRequest, CreateUserResponse>(
                new CreateUserRequest
                {
                    AdverisementId = Guid.NewGuid().ToString("D"),
                    AppVersion = _versionService.AppVersion,
                    CountryCode = "CN",
                    DeviceToken = "",
                    ModelName = "API",
                    DisplayLanguage = LanguageType.zhCN,
                    OSVersion = "Windows 10",
                    SteamTicket = "",
                    AuthToken = authToken
                });

            _logger.LogInformation("Created temporary user: {UserId}", createUserResponse.UserId);

            // 3. Get the transfer user data
            var getComebackUserDataResponse = await _networkManager.SendRequest<GetComebackUserDataRequest, GetComebackUserDataResponse>(
                new GetComebackUserDataRequest
                {
                    FromUserId = createUserResponse.UserId,
                    Password = password,
                    SnsType = SnsType.OrtegaId,
                    UserId = userId,
                    AuthToken = authToken
                });

            _logger.LogInformation("Got comeback data, OneTimeToken obtained");

            // 4. Perform the transfer
            var comebackUserResponse = await _networkManager.SendRequest<ComebackUserRequest, ComebackUserResponse>(
                new ComebackUserRequest
                {
                    FromUserId = createUserResponse.UserId,
                    OneTimeToken = getComebackUserDataResponse.OneTimeToken,
                    ToUserId = userId
                });

            _logger.LogInformation("Comeback successful, got ClientKey for user {UserId}", userId);

            return comebackUserResponse.ClientKey;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get ClientKey for user {UserId}", userId);
            throw;
        }
    }

    /// <summary>
    /// Get AuthToken
    /// </summary>
    private async Task<int> GetAuthTokenAsync()
    {
        try
        {
            var client = _httpClientFactory.CreateClient();
            var url = $"https://list.moonheart.dev/d/public/mmtm/AddressableLocalAssets/ScriptableObjects/AuthToken/AuthTokenData.json?v={DateTimeOffset.Now.ToUnixTimeSeconds()}";
            var json = await client.GetStringAsync(url);
            var token = JObject.Parse(json)["_authToken"]?.Value<int>() ?? 0;
            
            _logger.LogInformation("Got AuthToken: {Token}", token);
            return token;
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to get AuthToken");
            return 0;
        }
    }
}
