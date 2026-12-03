using Microsoft.AspNetCore.SignalR;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.MagicOnionShare.Request;

namespace MementoMori.Api.Infrastructure;

/// <summary>
/// LocalRaid real-time communication Hub
/// </summary>
public class LocalRaidHub : Hub
{
    private readonly LocalRaidSessionManager _sessionManager;
    private readonly ILogger<LocalRaidHub> _logger;

    public LocalRaidHub(
        LocalRaidSessionManager sessionManager,
        ILogger<LocalRaidHub> logger)
    {
        _sessionManager = sessionManager;
        _logger = logger;
    }

    /// <summary>
    /// Get the current user ID
    /// </summary>
    private long? GetUserId()
    {
        var httpContext = Context.GetHttpContext();
        if (httpContext?.Items.TryGetValue("UserId", out var userIdObj) == true && userIdObj is long userId)
        {
            return userId;
        }
        return null;
    }

    public override async Task OnConnectedAsync()
    {
        var userId = GetUserId();
        if (userId.HasValue)
        {
            _logger.LogInformation("LocalRaidHub: User {UserId} connected, ConnectionId: {ConnectionId}", 
                userId, Context.ConnectionId);
            
            // Add the user to a personal group to allow targeted pushes
            await Groups.AddToGroupAsync(Context.ConnectionId, userId.Value.ToString());
            
            // Automatically create a MagicOnion session
            try
            {
                var session = await _sessionManager.GetOrCreateSessionAsync(userId.Value);
                _logger.LogInformation("LocalRaidHub: Session created for user {UserId}, IsConnected: {IsConnected}", 
                    userId, session.IsConnected);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "LocalRaidHub: Failed to create session for user {UserId}", userId);
            }
        }
        await base.OnConnectedAsync();
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var userId = GetUserId();
        if (userId.HasValue)
        {
            _logger.LogInformation("LocalRaidHub: User {UserId} disconnected", userId);
            
            // Remove the session when the user disconnects
            await _sessionManager.RemoveSessionAsync(userId.Value);
        }
        await base.OnDisconnectedAsync(exception);
    }

    #region Session management

    /// <summary>
    /// Join a LocalRaid session
    /// </summary>
    public async Task<LocalRaidSessionInfo> JoinSession()
    {
        var userId = GetUserId();
        if (!userId.HasValue)
        {
            throw new HubException("User not authenticated");
        }

        try
        {
            var session = await _sessionManager.GetOrCreateSessionAsync(userId.Value);
            
            _logger.LogInformation("JoinSession: User {UserId}, IsConnected: {IsConnected}, ClientState: {ClientState}", 
                userId, session.IsConnected, session.Client?.GetState());
            
            return new LocalRaidSessionInfo
            {
                UserId = userId.Value,
                IsConnected = session.IsConnected
            };
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Failed to join LocalRaid session for user {UserId}", userId);
            throw new HubException($"Failed to join session: {ex.Message}");
        }
    }

    /// <summary>
    /// Leave the LocalRaid session
    /// </summary>
    public async Task LeaveSession()
    {
        var userId = GetUserId();
        if (userId.HasValue)
        {
            await _sessionManager.RemoveSessionAsync(userId.Value);
        }
    }

    /// <summary>
    /// Get the current session state
    /// </summary>
    public async Task<LocalRaidSessionState> GetCurrentState()
    {
        var userId = GetUserId();
        if (!userId.HasValue)
        {
            return new LocalRaidSessionState { IsConnected = false };
        }

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null)
        {
            return new LocalRaidSessionState { IsConnected = false };
        }

        return new LocalRaidSessionState
        {
            IsConnected = session.IsConnected,
            IsInRoom = session.CurrentRoom != null,
            CurrentRoom = session.CurrentRoom
        };
    }

    #endregion

    #region Room operations

    /// <summary>
    /// Get the room list
    /// </summary>
    public async Task GetRoomList(long questId)
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} requesting room list for quest {QuestId}", userId, questId);
        session.SendGetRoomList(questId);
    }

    /// <summary>
    /// Create a room
    /// </summary>
    public async Task CreateRoom(OpenRoomRequest request)
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} creating room for quest {QuestId}", userId, request.QuestId);
        session.SendOpenRoom(
            request.ConditionsType,
            request.QuestId,
            request.RequiredBattlePower,
            request.Password,
            request.IsAutoStart);
    }

    /// <summary>
    /// Join a room
    /// </summary>
    public async Task JoinRoom(JoinRoomRequest request)
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} joining room {RoomId}", userId, request.RoomId);
        session.SendJoinRoom(request.RoomId, request.Password);
    }

    /// <summary>
    /// Join a random room
    /// </summary>
    public async Task JoinRandomRoom(long questId)
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} joining random room for quest {QuestId}", userId, questId);
        session.SendJoinRandomRoom(questId);
    }

    /// <summary>
    /// Set ready state
    /// </summary>
    public async Task SetReady(bool isReady)
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        session.SendReady(isReady);
    }

    /// <summary>
    /// Start the battle
    /// </summary>
    public async Task StartBattle()
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} starting battle", userId);
        session.SendStartBattle();
    }

    /// <summary>
    /// Leave the room
    /// </summary>
    public async Task LeaveRoom()
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} leaving room", userId);
        session.SendLeaveRoom();
        session.CurrentRoom = null;
    }

    /// <summary>
    /// Update room conditions
    /// </summary>
    public async Task UpdateRoomCondition(UpdateRoomConditionRequest request)
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        session.SendUpdateRoomCondition(
            request.ConditionsType,
            request.RequiredBattlePower,
            request.Password);
    }

    /// <summary>
    /// Invite a friend
    /// </summary>
    public async Task InviteFriend(long friendPlayerId)
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} inviting friend {FriendId}", userId, friendPlayerId);
        session.SendInvite(friendPlayerId);
    }

    /// <summary>
    /// Disband the room
    /// </summary>
    public async Task DisbandRoom()
    {
        var userId = GetUserId();
        if (!userId.HasValue) throw new HubException("User not authenticated");

        var session = _sessionManager.GetSession(userId.Value);
        if (session == null || !session.IsConnected)
        {
            throw new HubException("Session not connected");
        }

        _logger.LogInformation("User {UserId} disbanding room", userId);
        session.SendDisbandRoom();
        session.CurrentRoom = null;
    }

    #endregion
}
