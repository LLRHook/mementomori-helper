using TypeGen.Core.TypeAnnotations;

namespace MementoMori.Api.Models;

/// <summary>
/// Simplified login response
/// </summary>
[ExportTsClass]
public class SimpleLoginResponse
{
    public bool Success { get; set; }
    public long UserId { get; set; }
    public string PlayerName { get; set; } = string.Empty;
    public string Message { get; set; } = string.Empty;
    public long? WorldId { get; set; }
}

/// <summary>
/// Simplified login request
/// </summary>
[ExportTsClass]
public class SimpleLoginRequest
{
    public long UserId { get; set; }
    public string ClientKey { get; set; } = string.Empty;
}
