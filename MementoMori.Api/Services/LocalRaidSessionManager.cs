using System.Collections.Concurrent;
using Grpc.Net.Client;
using MementoMori.Api.Handlers.LocalRaid;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Ortega.Common.Enums;
using MementoMori.Ortega.Network.MagicOnion.Client;
using MementoMori.Ortega.Share.Data.LocalRaid;
using MementoMori.Ortega.Share.Enums;

namespace MementoMori.Api.Services;

/// <summary>
/// LocalRaid session
/// </summary>
public class LocalRaidSession : IDisposable
{
    public long UserId { get; }
    public OrtegaMagicOnionClient? Client { get; private set; }
    public LocalRaidWebReceiver? Receiver { get; private set; }
    public LocalRaidPartyInfo? CurrentRoom { get; set; }
    public bool IsConnected => Client?.GetState() == HubClientState.Ready;

    private readonly CancellationTokenSource _cts = new();
    private readonly ILogger<LocalRaidSession> _logger;

    public LocalRaidSession(long userId, ILogger<LocalRaidSession> logger)
    {
        UserId = userId;
        _logger = logger;
    }

    /// <summary>
    /// Initialize the session and connect to MagicOnion
    /// </summary>
    public async Task InitializeAsync(
        GrpcChannel grpcChannel,
        long playerId,
        string authToken,
        LocalRaidWebReceiver receiver)
    {
        Receiver = receiver;
        
        // The constructor needs IMagicOnionLocalRaidNotificaiton
        Client = new OrtegaMagicOnionClient(grpcChannel, playerId, authToken, receiver);

        // SetupLocalRaid needs IMagicOnionLocalRaidReceiver and IMagicOnionErrorReceiver
        Client.SetupLocalRaid(receiver, receiver);

        _logger.LogInformation("Connecting to MagicOnion for user {UserId}...", UserId);
        await Client.Connect();

        // Wait for the connection to be ready (the state becomes Ready only after the OnAuthenticateSuccess callback)
        int retry = 20; // Increased retry count
        while (Client.GetState() != HubClientState.Ready && retry-- > 0)
        {
            _logger.LogDebug("Waiting for MagicOnion connection... State: {State}, Retries left: {Retries}", 
                Client.GetState(), retry);
            await Task.Delay(500, _cts.Token);
        }

        var finalState = Client.GetState();
        if (finalState != HubClientState.Ready)
        {
            _logger.LogWarning("Failed to connect to MagicOnion for user {UserId}, final state: {State}", 
                UserId, finalState);
            throw new InvalidOperationException($"Failed to connect to MagicOnion, state: {finalState}");
        }

        // Start KeepAlive
        _ = Task.Run(async () =>
        {
            while (!_cts.Token.IsCancellationRequested)
            {
                Client.SendKeepAliveAsync();
                await Task.Delay(5000, _cts.Token);
            }
        }, _cts.Token);

        _logger.LogInformation("LocalRaid session initialized for user {UserId}", UserId);
    }

    /// <summary>
    /// Send the create-room request
    /// </summary>
    public void SendOpenRoom(LocalRaidRoomConditionsType conditionsType, long questId, long requiredBattlePower, int password, bool isAutoStart)
    {
        Client?.SendLocalRaidOpenRoom(conditionsType, questId, requiredBattlePower, password, isAutoStart);
    }

    /// <summary>
    /// Send the join-room request
    /// </summary>
    public void SendJoinRoom(string roomId, int password)
    {
        Client?.SendLocalRaidJoinRoom(roomId, password);
    }

    /// <summary>
    /// Send the random-join request
    /// </summary>
    public void SendJoinRandomRoom(long questId)
    {
        Client?.SendLocalRaidJoinRandomRoom(questId);
    }

    /// <summary>
    /// Send the ready request
    /// </summary>
    public void SendReady(bool isReady)
    {
        Client?.SendLocalRaidReady(isReady);
    }

    /// <summary>
    /// Send the start-battle request
    /// </summary>
    public void SendStartBattle()
    {
        Client?.SendLocalRaidStartBattle();
    }

    /// <summary>
    /// Send the leave-room request
    /// </summary>
    public void SendLeaveRoom()
    {
        Client?.SendLocalRaidLeaveRoom();
    }

    /// <summary>
    /// Send the get-room-list request
    /// </summary>
    public void SendGetRoomList(long questId)
    {
        _logger.LogInformation("SendGetRoomList for user {UserId}, quest {QuestId}, state: {State}", 
            UserId, questId, Client?.GetState());
        Client?.SendLocalRaidGetRoomList(questId);
    }

    /// <summary>
    /// Send the update-room-conditions request
    /// </summary>
    public void SendUpdateRoomCondition(LocalRaidRoomConditionsType conditionsType, long requiredBattlePower, int password)
    {
        Client?.SendLocalRaidUpdateRoomCondition(conditionsType, requiredBattlePower, password);
    }

    /// <summary>
    /// Send the invite request
    /// </summary>
    public void SendInvite(long friendPlayerId)
    {
        Client?.SendLocalRaidInvite(friendPlayerId);
    }

    /// <summary>
    /// Send the disband-room request
    /// </summary>
    public void SendDisbandRoom()
    {
        Client?.SendLocalRaidDisbandRoom();
    }

    public void Dispose()
    {
        _cts.Cancel();
        _cts.Dispose();
        Client?.ClearLocalRaidReceiver();
        Client?.DisposeAsync();
        _logger.LogInformation("LocalRaid session disposed for user {UserId}", UserId);
    }
}

/// <summary>
/// LocalRaid session manager
/// Manages the connection sessions between Web users and MagicOnion
/// </summary>
[RegisterSingleton]
[AutoConstructor]
public partial class LocalRaidSessionManager
{
    private readonly IServiceProvider _serviceProvider;
    private readonly AccountManager _accountManager;
    private readonly ILoggerFactory _loggerFactory;
    private readonly ILogger<LocalRaidSessionManager> _logger;

    // User ID -> session
    private readonly ConcurrentDictionary<long, LocalRaidSession> _sessions = new();

    /// <summary>
    /// Get or create the session
    /// </summary>
    public async Task<LocalRaidSession> GetOrCreateSessionAsync(long userId)
    {
        if (_sessions.TryGetValue(userId, out var existingSession))
        {
            if (existingSession.IsConnected)
            {
                return existingSession;
            }
            // The session has disconnected; remove it and create it again
            _sessions.TryRemove(userId, out _);
            existingSession.Dispose();
        }

        _logger.LogInformation("Creating new LocalRaid session for user {UserId}", userId);

        // Get the account context
        var context = await _accountManager.GetOrCreateAsync(userId);
        var nm = context.NetworkManager;

        // Get the gRPC Channel and the auth token
        var grpcChannel = nm.GrpcChannel;
        var authToken = nm.AuthTokenOfMagicOnion;

        if (grpcChannel == null || string.IsNullOrEmpty(authToken))
        {
            throw new InvalidOperationException("User is not logged in or MagicOnion is not ready");
        }

        // Create the session
        var session = new LocalRaidSession(userId, _loggerFactory.CreateLogger<LocalRaidSession>());

        // Create the receiver
        var receiver = new LocalRaidWebReceiver(
            userId,
            _serviceProvider.GetRequiredService<Microsoft.AspNetCore.SignalR.IHubContext<LocalRaidHub>>(),
            this,
            _loggerFactory.CreateLogger<LocalRaidWebReceiver>());

        // Initialize the session
        await session.InitializeAsync(grpcChannel, nm.PlayerId, authToken, receiver);

        _sessions[userId] = session;
        return session;
    }

    /// <summary>
    /// Get the session
    /// </summary>
    public LocalRaidSession? GetSession(long userId)
    {
        _sessions.TryGetValue(userId, out var session);
        return session;
    }

    /// <summary>
    /// Remove the session
    /// </summary>
    public async Task RemoveSessionAsync(long userId)
    {
        if (_sessions.TryRemove(userId, out var session))
        {
            await Task.Run(() => session.Dispose());
            _logger.LogInformation("Removed LocalRaid session for user {UserId}", userId);
        }
    }

    /// <summary>
    /// Get the session state
    /// </summary>
    public LocalRaidSessionState GetSessionState(long userId)
    {
        var session = GetSession(userId);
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
}
