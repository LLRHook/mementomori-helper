using TypeGen.Core.TypeAnnotations;

namespace MementoMori.Api.Models;

/// <summary>
/// Add account request - option 1: directly use ClientKey
/// </summary>
[ExportTsClass]
public class AddAccountWithClientKeyRequest
{
    public string Name { get; set; } = string.Empty;
    public long UserId { get; set; }
    public string ClientKey { get; set; } = string.Empty;
}

/// <summary>
/// Add account request - option 2: use a password (transfer code)
/// </summary>
[ExportTsClass]
public class AddAccountWithPasswordRequest
{
    public string Name { get; set; } = string.Empty;
    public long UserId { get; set; }
    public string Password { get; set; } = string.Empty;
}

/// <summary>
/// Get ClientKey response
/// </summary>
[ExportTsClass]
public class GetClientKeyResponse
{
    public bool Success { get; set; }
    public string? ClientKey { get; set; }
    public string Message { get; set; } = string.Empty;
}
