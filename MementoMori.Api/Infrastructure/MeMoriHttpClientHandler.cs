namespace MementoMori.Api.Infrastructure;

/// <summary>
/// Memento Mori HTTP client handler
/// Manages the special Ortega protocol Header
/// </summary>
public class MeMoriHttpClientHandler : HttpClientHandler
{
    private readonly Dictionary<string, string> _managedHeaders = new();
    private readonly SemaphoreSlim _semaphoreSlim = new(1, 1);

    public event Action<string>? AccessTokenUpdated;
    public event Action<string>? OrtegaUuidUpdated;

    public string OrtegaAccessToken { get; private set; } = string.Empty;
    public string OrtegaMasterVersion { get; private set; } = string.Empty;
    public string OrtegaAssetVersion { get; private set; } = string.Empty;
    public TimeSpan TimeZoneOffset { get; set; } = TimeSpan.FromHours(8); // Defaults to Beijing time

    public string AppVersion
    {
        get => _managedHeaders.GetValueOrDefault("ortegaappversion", string.Empty);
        set => _managedHeaders["ortegaappversion"] = value;
    }

    public string OrtegaUuid => _managedHeaders.GetValueOrDefault("ortegauuid", string.Empty);

    public MeMoriHttpClientHandler()
    {
        _managedHeaders["ortegaaccesstoken"] = "";
        _managedHeaders["ortegadevicetype"] = "2"; // Android
        SetOrtegaUuid(Guid.NewGuid().ToString("N"), false);
        _managedHeaders["accept-encoding"] = "gzip";
        _managedHeaders["user-agent"] = "BestHTTP/2 v2.3.0";
    }

    public void SetAccessToken(string token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return;
        }

        _managedHeaders["ortegaaccesstoken"] = token;
        OrtegaAccessToken = token;
    }

    public void SetOrtegaUuid(string uuid, bool raiseUpdated = true)
    {
        if (string.IsNullOrWhiteSpace(uuid))
        {
            return;
        }

        _managedHeaders["ortegauuid"] = uuid;
        if (raiseUpdated)
        {
            OrtegaUuidUpdated?.Invoke(uuid);
        }
    }

    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request,
        CancellationToken cancellationToken)
    {
        await _semaphoreSlim.WaitAsync(cancellationToken);
        try
        {
            // Add custom Headers
            foreach (var pair in _managedHeaders)
            {
                request.Headers.TryAddWithoutValidation(pair.Key, pair.Value);
            }

            var response = await base.SendAsync(request, cancellationToken);

            // Update Access Token
            if (response.Headers.TryGetValues("orteganextaccesstoken", out var accessTokenHeaders))
            {
                var token = accessTokenHeaders.FirstOrDefault();
                if (!string.IsNullOrEmpty(token))
                {
                    SetAccessToken(token);
                    AccessTokenUpdated?.Invoke(token);
                }
            }

            // Update Master Version
            if (response.Headers.TryGetValues("ortegamasterversion", out var masterHeaders))
            {
                var version = masterHeaders.FirstOrDefault();
                if (!string.IsNullOrEmpty(version))
                {
                    OrtegaMasterVersion = version;
                }
            }

            // Update Asset Version
            if (response.Headers.TryGetValues("ortegaassetversion", out var assetHeaders))
            {
                var version = assetHeaders.FirstOrDefault();
                if (!string.IsNullOrEmpty(version))
                {
                    OrtegaAssetVersion = version;
                }
            }

            // Update the time zone offset (if the server returns the related Header, which the Ortega protocol sometimes carries,
            // otherwise it is set by external business logic such as LoginAsync)

            return response;
        }
        finally
        {
            _semaphoreSlim.Release();
        }
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _semaphoreSlim?.Dispose();
        }
        base.Dispose(disposing);
    }
}
