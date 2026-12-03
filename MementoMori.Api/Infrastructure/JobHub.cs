using Microsoft.AspNetCore.SignalR;

namespace MementoMori.Api.Infrastructure;

/// <summary>
/// Job log Hub - pushes scheduled job execution status
/// </summary>
public class JobHub : Hub
{
    private readonly ILogger<JobHub> _logger;

    public JobHub(ILogger<JobHub> logger)
    {
        _logger = logger;
    }

    public override async Task OnConnectedAsync()
    {
        // When a client connects, add it to the matching Group by UserId
        var userId = Context.GetHttpContext()?.Request.Query["userId"].ToString();
        if (!string.IsNullOrEmpty(userId))
        {
            await Groups.AddToGroupAsync(Context.ConnectionId, userId);
            _logger.LogInformation("SignalR client {ConnectionId} joined group {UserId}", Context.ConnectionId, userId);
        }
        await base.OnConnectedAsync();
    }
}

/// <summary>
/// Job log pusher
/// </summary>
public class JobLogger
{
    private readonly IHubContext<JobHub> _hubContext;

    public JobLogger(IHubContext<JobHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public async Task LogAsync(long userId, string message, string level = "Info")
    {
        await _hubContext.Clients.Group(userId.ToString()).SendAsync("ReceiveLog", new
        {
            Time = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"),
            Level = level,
            Message = message
        });
    }
}
