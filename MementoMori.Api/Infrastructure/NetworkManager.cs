using System.Globalization;
using System.Reflection;
using System.Text.RegularExpressions;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data;
using MementoMori.Ortega.Share.Data.ApiInterface;
using MementoMori.Ortega.Share.Data.ApiInterface.Auth;
using MementoMori.Ortega.Share.Data.Auth;
using MementoMori.Ortega.Share.Enums;
using MessagePack;
using Grpc.Net.Client;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Data.ApiInterface.User;
using MementoMori.Ortega.Share.Master;
using MementoMori.Ortega.Share.Master.Data;

namespace MementoMori.Api.Infrastructure;

/// <summary>
/// Network manager - full version
/// Migrated from MementoMori.MementoNetworkManager
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class NetworkManager : IDisposable
{
    private readonly ILogger<NetworkManager> _logger;
    private readonly IConfiguration _configuration;
    private readonly VersionService _versionService;

    [AutoConstructorIgnore]
    private readonly SemaphoreSlim _requestSemaphore = new(1, 1);
    // Read only inside a request's guard or sync callback, where the request lock is held.
    internal long RequestSequence { get; private set; }
    [AutoConstructorIgnore]
    private readonly CancellationTokenSource _cts = new();

    // HTTP Clients
    public MeMoriHttpClientHandler MoriHttpClientHandler { get; private set; } = null!;
    private HttpClient _httpClient = null!;
    private HttpClient _unityHttpClient = null!; // Used to download Master data

    // API URLs
    private Uri _authApiUrl = null!;
    private Uri? _gameApiUrl;
    private GrpcChannel? _grpcChannel;

    public event Action<string>? GameApiHostUpdated;

    /// <summary>Session lost (logged in elsewhere / expired); the next job will log in again</summary>
    public event Action? SessionLost;

    /// <summary>Reason for the most recent session loss: CommonLoggedInAnotherDevice = someone logged in elsewhere, CommonNoSession = the session itself is gone</summary>
    public ErrorCode? LastSessionError { get; private set; }

    /// <summary>Every successful response (userId, request, response), used to record growth records such as rewards/friends</summary>
    public static event Action<long, object, object>? ResponseReceived;

    // State
    public long UserId { get; set; }
    public long PlayerId { get; set; }
    public CultureInfo CultureInfo { get; private set; } = new("zh-CN");
    public LanguageType LanguageType => ParseLanguageType(CultureInfo);

    /// <summary>
    /// TimeServer config for the currently logged-in world
    /// </summary>
    public TimeServerMB? TimeServerMb { get; private set; }

    // MagicOnion
    private string? _authTokenOfMagicOnion;

    /// <summary>
    /// MagicOnion gRPC Channel
    /// </summary>
    public GrpcChannel? GrpcChannel => _grpcChannel;

    /// <summary>
    /// MagicOnion auth token
    /// </summary>
    public string? AuthTokenOfMagicOnion => _authTokenOfMagicOnion;

    // Last login request
    private LoginRequest? _lastLoginRequest;

    // Synchronized data
    public UserSyncData UserSyncData { get; private set; } = new();

    [AutoConstructorInitializer]
    private void InitializeInternal()
    {
        // Read the Auth API URL from config; use the default if absent
        var authUrl = _configuration["Auth:AuthUrl"];
        _authApiUrl = new Uri(string.IsNullOrEmpty(authUrl)
            ? "https://prd1-auth.mememori-boi.com/api/"
            : authUrl);

        // Create the HTTP handler
        MoriHttpClientHandler = new MeMoriHttpClientHandler
        {
            AppVersion = _versionService.AppVersion
        };

        // Create the HTTP client
        _httpClient = new HttpClient(MoriHttpClientHandler)
        {
            Timeout = TimeSpan.FromSeconds(30)
        };

        // Create the Unity HTTP client (for certain special requests)
        _unityHttpClient = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(30)
        };
        _unityHttpClient.DefaultRequestHeaders.Add("User-Agent", "UnityPlayer/2021.3.10f1 (UnityWebRequest/1.0, libcurl/7.80.0-DEV)");
        _unityHttpClient.DefaultRequestHeaders.Add("X-Unity-Version", "2021.3.10f1");

        _logger.LogInformation("NetworkManager initialized - AuthUrl: {AuthUrl}, AppVersion: {AppVersion}",
            _authApiUrl, _versionService.AppVersion);
    }

    /// <summary>
    /// Initialize - get the data URI
    /// </summary>
    public async Task InitializeAsync(string countryCode = "CN")
    {
        try
        {
            // Make sure version info is refreshed
            if (string.IsNullOrEmpty(_versionService.MasterUriFormat))
            {
                await _versionService.RefreshVersionAsync();
            }

            MoriHttpClientHandler.AppVersion = _versionService.AppVersion;

            _logger.LogInformation("NetworkManager initialized. AppVersion: {Version}", _versionService.AppVersion);
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to initialize NetworkManager");
            throw;
        }
    }

    /// <summary>
    /// Get the player data list
    /// </summary>
    public async Task<List<PlayerDataInfo>> GetPlayerDataInfoListAsync(LoginRequest loginRequest)
    {
        _lastLoginRequest = loginRequest;
        var response = await SendRequest<LoginRequest, LoginResponse>(loginRequest);
        return response.PlayerDataInfoList?.ToList() ?? new List<PlayerDataInfo>();
    }

    /// <summary>
    /// Log in to the specified world
    /// </summary>
    public async Task LoginAsync(long worldId)
    {
        if (_lastLoginRequest == null)
        {
            throw new InvalidOperationException("Must call GetPlayerDataInfoListAsync first");
        }

        // Re-fetch player data
        var response = await SendRequest<LoginRequest, LoginResponse>(_lastLoginRequest);
        var playerDataInfo = response.PlayerDataInfoList?.FirstOrDefault(x => x.WorldId == worldId);

        if (playerDataInfo == null)
        {
            throw new InvalidOperationException($"World {worldId} not found");
        }

        // Set the TimeServer for the current world (worldId prefix)
        var timeServerId = playerDataInfo.WorldId / 1000;
        TimeServerMb = TimeServerTable.GetById(timeServerId);

        // Set the server Host
        await SetServerHostAsync(worldId);

        // Log in the player
        var loginPlayerRequest = new LoginPlayerRequest
        {
            PlayerId = playerDataInfo.PlayerId,
            Password = playerDataInfo.Password
        };

        var loginPlayerResponse = await SendRequest<LoginPlayerRequest, LoginPlayerResponse>(
            loginPlayerRequest);

        PlayerId = playerDataInfo.PlayerId;
        _authTokenOfMagicOnion = loginPlayerResponse.AuthTokenOfMagicOnion;

        _logger.LogInformation("Logged in to world {WorldId}, PlayerId: {PlayerId}", worldId, PlayerId);
    }

    /// <summary>
    /// Directly set and restore the persisted Game API Host (no network request is made)
    /// </summary>
    public void SetGameApiHost(string apiHost)
    {
        if (string.IsNullOrWhiteSpace(apiHost))
        {
            throw new ArgumentException("apiHost cannot be null or empty", nameof(apiHost));
        }

        _gameApiUrl = new Uri(apiHost);
        GameApiHostUpdated?.Invoke(apiHost);
        _logger.LogInformation("Game API URL restored/set to {Url}", _gameApiUrl);
    }

    /// <summary>
    /// Set the game server Host
    /// </summary>
    public async Task SetServerHostAsync(long worldId)
    {
        var request = new GetServerHostRequest
        {
            WorldId = worldId
        };

        var response = await SendRequest<GetServerHostRequest, GetServerHostResponse>(request);

        SetGameApiHost(response.ApiHost);
        _grpcChannel?.Dispose();
        _grpcChannel = GrpcChannel.ForAddress(new Uri($"https://{response.MagicOnionHost}:{response.MagicOnionPort}"));

        _logger.LogInformation("MagicOnion channel set: {Host}:{Port}", response.MagicOnionHost, response.MagicOnionPort);
    }


    /// <summary>
    /// Set the language culture
    /// </summary>
    public void SetCultureInfo(CultureInfo cultureInfo)
    {
        CultureInfo = cultureInfo;
        // TODO: TextResourceTable.SetLanguageType(ParseLanguageType(cultureInfo));
        // TODO: LoadAllMasters();
        _logger.LogInformation("Culture set to {Culture}", cultureInfo.Name);
    }

    /// <summary>
    /// Parse the language type
    /// </summary>
    private LanguageType ParseLanguageType(CultureInfo cultureInfo)
    {
        return cultureInfo.TwoLetterISOLanguageName switch
        {
            "zh" => LanguageType.zhTW,
            "en" => LanguageType.enUS,
            "ja" => LanguageType.jaJP,
            "ko" => LanguageType.koKR,
            "fr" => LanguageType.frFR,
            "de" => LanguageType.deDE,
            "es" => LanguageType.esMX,
            "pt" => LanguageType.ptBR,
            "th" => LanguageType.thTH,
            "id" => LanguageType.idID,
            "vi" => LanguageType.viVN,
            "ru" => LanguageType.ruRU,
            _ => LanguageType.enUS
        };
    }

    /// <summary>
    /// Compute the file MD5
    /// </summary>
    private async Task<string> CalcFileMd5Async(string path)
    {
        using var file = new FileStream(path, FileMode.Open);
        using var md5 = System.Security.Cryptography.MD5.Create();
        var hash = await md5.ComputeHashAsync(file);
        return BitConverter.ToString(hash).Replace("-", "").ToLower();
    }

    /// <summary>
    /// Send an API request (enhanced version - includes automatic retry, error handling, etc.)
    /// </summary>
    public async Task<TResp> SendRequest<TReq, TResp>(TReq request, Action<UserSyncData>? userDataCallback = null)
        where TReq : ApiRequestBase
        where TResp : ApiResponseBase =>
        (await SendRequestCoreAsync<TReq, TResp>(request, userDataCallback, null))!;

    // Check state while holding the same lock that serializes requests and their sync updates.
    internal Task<TResp?> SendRequestIfAsync<TReq, TResp>(TReq request, Func<UserSyncData, bool> canSend,
        Action<UserSyncData>? userDataCallback = null)
        where TReq : ApiRequestBase
        where TResp : ApiResponseBase =>
        SendRequestCoreAsync<TReq, TResp>(request, userDataCallback, data => Task.FromResult(canSend(data)));

    internal Task<TResp?> SendRequestIfAsync<TReq, TResp>(TReq request, Func<UserSyncData, Task<bool>> canSend,
        Action<UserSyncData>? userDataCallback = null)
        where TReq : ApiRequestBase
        where TResp : ApiResponseBase =>
        SendRequestCoreAsync<TReq, TResp>(request, userDataCallback, canSend);

    private async Task<TResp?> SendRequestCoreAsync<TReq, TResp>(TReq request,
        Action<UserSyncData>? userDataCallback, Func<UserSyncData, Task<bool>>? canSend)
        where TReq : ApiRequestBase
        where TResp : ApiResponseBase
    {
        await _requestSemaphore.WaitAsync();
        try
        {
            // Automatic delay (if configured)
            var autoDelay = _configuration.GetValue<int>("Game:AutoRequestDelay", 0);
            if (autoDelay > 0)
            {
                await Task.Delay(autoDelay);
            }

            var (apiUrl, path) = GetApiInfo<TReq>();
            var uri = new Uri(apiUrl, path);

            _logger.LogDebug("Sending request to {Uri}", uri);

            // Serialize the request
            var requestBytes = MessagePackSerializer.Serialize(request);

        // Retry label (used to retry after an automatic update)
        RETRY_AFTER_UPDATE:
            if (canSend != null && !await canSend(UserSyncData)) return null;
            RequestSequence++;

            try
            {
                // Send the request
                using var content = new ByteArrayContent(requestBytes);
                content.Headers.Add("content-type", "application/json; charset=UTF-8");

                using var response = await _httpClient.PostAsync(uri, content);

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError("HTTP Error: {StatusCode}", response.StatusCode);
                    throw new InvalidOperationException($"HTTP request failed: {response.StatusCode}");
                }

                // Check the Ortega status code
                if (response.Headers.TryGetValues("ortegastatuscode", out var statusCodes))
                {
                    var statusCode = statusCodes.FirstOrDefault();
                    if (statusCode != "0")
                    {
                        await using var errorStream = await response.Content.ReadAsStreamAsync();
                        var error = MessagePackSerializer.Deserialize<ApiErrorResponse>(errorStream);

                        // Special handling: client update required
                        if (error.ErrorCode == ErrorCode.CommonRequireClientUpdate)
                        {
                            _logger.LogWarning("Client update required, attempting auto-update via VersionService...");
                            await _versionService.RefreshVersionAsync();
                            MoriHttpClientHandler.AppVersion = _versionService.AppVersion;

                            // Update the bytes in the request (if needed; GetDataUriRequest carries no version, but just in case)
                            goto RETRY_AFTER_UPDATE; // Retry after the update
                        }

                        // Special error log
                        if (error.ErrorCode == ErrorCode.InvalidRequestHeader)
                        {
                            _logger.LogError("Login expired, please log in again");
                        }
                        else if (error.ErrorCode == ErrorCode.AuthLoginInvalidRequest)
                        {
                            _logger.LogError("Login failed, please check your account configuration");
                        }
                        else if (error.ErrorCode == ErrorCode.CommonNoSession)
                        {
                            _logger.LogError("No session found");
                        }

                        if (error.ErrorCode is ErrorCode.CommonNoSession or ErrorCode.CommonLoggedInAnotherDevice)
                        {
                            LastSessionError = error.ErrorCode;
                            SessionLost?.Invoke();
                        }

                        // Detailed error log
                        _logger.LogError("API Error at {Uri}: {ErrorCode}", uri, error.ErrorCode);

                        // Throw a custom exception
                        throw new ApiErrorException(error.ErrorCode);
                    }
                }

                // Deserialize the response
                await using var stream = await response.Content.ReadAsStreamAsync();
                var result = MessagePackSerializer.Deserialize<TResp>(stream);

                // Handle UserSyncData (incremental merge)
                if (result is IUserSyncApiResponse userSyncResponse)
                {
                    if (userSyncResponse.UserSyncData != null)
                    {
                        // Use UserItemEditorMergeUserSyncData for incremental merge
                        UserSyncData.UserItemEditorMergeUserSyncData(userSyncResponse.UserSyncData);
                    }
                    userDataCallback?.Invoke(userSyncResponse.UserSyncData);
                }

                try { ResponseReceived?.Invoke(UserId, request, result!); }
                catch (Exception e) { _logger.LogWarning(e, "ResponseReceived handler failed"); }

                _logger.LogDebug("Request successful");
                return result;
            }
            catch (TaskCanceledException)
            {
                _logger.LogError("Request timed out, check your network");
                throw new Exception("Request timed out, check your network");
            }
        }
        finally
        {
            _requestSemaphore.Release();
        }
    }

    /// <summary>
    /// API error exception
    /// </summary>
    public class ApiErrorException : Exception
    {
        public ErrorCode ErrorCode { get; }

        // An unhandled game-server exception can invalidate the session before it reports CommonNoSession.
        internal bool MayHaveLostSession => ErrorCode is ErrorCode.CommonNoSession
            or ErrorCode.CommonLoggedInAnotherDevice or ErrorCode.UncaughtException;

        public ApiErrorException(ErrorCode errorCode)
            : base($"API Error: {errorCode}")
        {
            ErrorCode = errorCode;
        }
    }

    /// <summary>
    /// Get the API path
    /// </summary>
    private (Uri api, string path) GetApiInfo<TReq>() where TReq : ApiRequestBase
    {
        var type = typeof(TReq);

        // Try to get the path from an Attribute
        var authAttr = type.GetCustomAttribute<OrtegaAuthAttribute>();
        if (authAttr != null)
            return (_authApiUrl, authAttr.Uri);

        var apiAttr = type.GetCustomAttribute<OrtegaApiAttribute>();
        if (apiAttr != null)
            return (_gameApiUrl, apiAttr.Uri);

        throw new InvalidOperationException($"No API attribute found for type {type.Name}");
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        _requestSemaphore?.Dispose();
        _httpClient?.Dispose();
        _unityHttpClient?.Dispose();
        MoriHttpClientHandler?.Dispose();
        _grpcChannel?.Dispose();
    }
}
