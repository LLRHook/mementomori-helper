using System.Diagnostics;
using MementoMori.Api.Infrastructure;
using MementoMori.Api.Models;
using MementoMori.Api.Services;
using MementoMori.Ortega.Common.Enums;
using MementoMori.Ortega.Network.MagicOnion.Client;
using MementoMori.Ortega.Network.MagicOnion.Interface;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.ApiInterface.LocalRaid;
using MementoMori.Ortega.Share.Data.Item;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Extensions;
using MementoMori.Ortega.Share.MagicOnionShare.Response;
using MementoMori.Ortega.Share.Master;
using MementoMori.Ortega.Share.Master.Interfaces;

namespace MementoMori.Api.Handlers.LocalRaid;

/// <summary>
/// Auto Temple of Illusions (LocalRaid) handler
/// </summary>
[RegisterTransient]
[AutoConstructor]
public partial class LocalRaidHandler : IGameActionHandler, IMagicOnionLocalRaidNotificaiton
{
    private readonly ILogger<LocalRaidHandler> _logger;
    private readonly JobLogger _jobLogger;
    private readonly IServiceProvider _serviceProvider;

    public string ActionName => Text.T("ActionLocalRaid");

    public async Task ExecuteAsync(AccountContext context)
    {
        var userId = context.AccountInfo.UserId;
        var nm = context.NetworkManager;

        // Get the config
        using var scope = _serviceProvider.CreateScope();
        var settingService = scope.ServiceProvider.GetRequiredService<PlayerSettingService>();
        var localRaid = await settingService.GetLocalRaidSettingsAsync(userId);

        var rewardItems = localRaid.RewardItems;
        if (rewardItems.Count == 0)
        {
            // Default reward weights
            rewardItems.AddRange(new[]
            {
                new GameConfig.WeightedItem { ItemType = ItemType.ExchangePlaceItem, ItemId = 4, Weight = 4 }, // Rune exchange ticket
                new GameConfig.WeightedItem { ItemType = ItemType.CharacterTrainingMaterial, ItemId = 2, Weight = 3 }, // Potential Orb
                new GameConfig.WeightedItem { ItemType = ItemType.EquipmentReinforcementItem, ItemId = 2, Weight = 2.5 }, // Reinforcement Elixir
                new GameConfig.WeightedItem { ItemType = ItemType.CharacterTrainingMaterial, ItemId = 1, Weight = 2 }, // EXP Orb
                new GameConfig.WeightedItem { ItemType = ItemType.EquipmentReinforcementItem, ItemId = 1, Weight = 1 } // Reinforcement Water
            });
        }

        var createRoom = localRaid.SelfCreateRoom;
        var questStep = 0; // 0 = best stage; with DropToLowerQuest each step goes down one level

        // 1. Get the event info
        var localRaidInfo = await nm.SendRequest<GetLocalRaidInfoRequest, GetLocalRaidInfoResponse>(new GetLocalRaidInfoRequest());
        var questId = GetQuestId(localRaidInfo, rewardItems, localRaid.QuestLevel, questStep);

        await _jobLogger.LogAsync(userId, Text.T("LocalRaidStarting", questId, createRoom));

        // 2. Connect to MagicOnion
        var joinWait = TimeSpan.FromMinutes(Math.Max(1, localRaid.JoinWaitMinutes));
        var lowerAfter = TimeSpan.FromMinutes(Math.Max(1, localRaid.LowerQuestAfterMinutes));
        var roomWait = TimeSpan.FromMinutes(Math.Max(1, localRaid.RoomWaitMinutes));
        var cts = new CancellationTokenSource(TimeSpan.FromMinutes(Math.Max(1, localRaid.MaxTaskMinutes))); // time limit for the whole job, to prevent getting stuck
        var joinSw = Stopwatch.StartNew();
        var logAction = new Action<string>(async msg => await _jobLogger.LogAsync(userId, msg));

        // Join mode finds no room: optionally drop one stage level and search again (DropToLowerQuest), then optionally host a room and solo it (HostWhenNoRoom), otherwise give up.
        // After losing MaxSoloLosses times in a row in a self-hosted room: optionally drop one stage level and continue, otherwise stop. All of it is bounded by MaxTaskMinutes.
        while (!cts.IsCancellationRequested)
        {
        var soloLosses = 0;
        OrtegaMagicOnionClient? client = null;
        try
        {
            client = await ConnectOnionAsync(nm, logAction, cts.Token);
            if (client == null) return;

            // Join wait for this round: the remaining join time, or (when dropping a level is allowed) first wait LowerQuestAfterMinutes
            var remaining = joinWait - joinSw.Elapsed;
            if (remaining < TimeSpan.FromMinutes(1)) remaining = TimeSpan.FromMinutes(1);
            var passWait = localRaid.DropToLowerQuest && HasLowerQuest(localRaidInfo, rewardItems, localRaid.QuestLevel, questStep) && lowerAfter < remaining
                ? lowerAfter
                : remaining;

            LocalRaidBaseReceiver receiver = createRoom 
                ? new LocalRaidCreateRoomReceiver(client, logAction, localRaid.WaitSeconds, cts.Token)
                : new LocalRaidJoinRoomReceiver(client, logAction, passWait, cts.Token);

            receiver.QuestId = questId;
            client.SetupLocalRaid(receiver, receiver);

            // 3. Enter the loop
            while (!cts.Token.IsCancellationRequested)
            {
                // Get the latest info
                localRaidInfo = await nm.SendRequest<GetLocalRaidInfoRequest, GetLocalRaidInfoResponse>(new GetLocalRaidInfoRequest());
                questId = GetQuestId(localRaidInfo, rewardItems, localRaid.QuestLevel, questStep);
                receiver.QuestId = questId;
                receiver.IsBattleStarted = false;

                if (createRoom)
                {
                    await _jobLogger.LogAsync(userId, Text.T("LocalRaidCreatingRoom"));
                    client.SendLocalRaidOpenRoom(LocalRaidRoomConditionsType.None, questId, 0, 0);
                }
                else
                {
                    await _jobLogger.LogAsync(userId, Text.T("LocalRaidFindingRoom"));
                    client.SendLocalRaidJoinRandomRoom(questId);
                }

                // Wait for the battle to start
                while (!cts.Token.IsCancellationRequested)
                {
                    await Task.Delay(2000, cts.Token);
                    if (receiver.IsNoRemainingChallenges)
                    {
                        await _jobLogger.LogAsync(userId, Text.T("LocalRaidNoAttempts"));
                        return;
                    }
                    if (receiver.IsMaxTimeExceeded)
                    {
                        await _jobLogger.LogAsync(userId, Text.T("LocalRaidWaitTimeout"));
                        goto PassDone;
                    }

                    // Joined a room but the battle never starts (host idle, etc.): leave and look for another room
                    if (receiver is LocalRaidJoinRoomReceiver joined && !receiver.IsBattleStarted && joined.InRoomSw?.Elapsed > roomWait)
                    {
                        joined.InRoomSw = null;
                        await _jobLogger.LogAsync(userId, Text.T("LocalRaidRoomStuck", localRaid.RoomWaitMinutes));
                        client.SendLocalRaidLeaveRoom();
                    }

                    if (receiver.IsBattleStarted)
                    {
                        if (receiver is LocalRaidJoinRoomReceiver started) started.InRoomSw = null;
                        await Task.Delay(3000, cts.Token); // wait for the server to sync the result
                        try
                        {
                            var battleResult = await nm.SendRequest<GetLocalRaidBattleResultRequest, GetLocalRaidBattleResultResponse>(new GetLocalRaidBattleResultRequest());
                            bool isWin = battleResult.BattleResult.SimulationResult.BattleEndInfo.IsWinAttacker();
                            await _jobLogger.LogAsync(userId, isWin ? Text.T("LocalRaidVictory") : Text.T("LocalRaidDefeat"));
                            soloLosses = isWin ? 0 : soloLosses + 1;
                            if (createRoom && localRaid.MaxSoloLosses > 0 && soloLosses >= localRaid.MaxSoloLosses)
                            {
                                if (!localRaid.DropToLowerQuest || !HasLowerQuest(localRaidInfo, rewardItems, localRaid.QuestLevel, questStep))
                                {
                                    await _jobLogger.LogAsync(userId, Text.T("LocalRaidSoloStop"));
                                    return;
                                }
                                questStep++;
                                soloLosses = 0;
                                await _jobLogger.LogAsync(userId, Text.T("LocalRaidLowerQuest", GetQuestId(localRaidInfo, rewardItems, localRaid.QuestLevel, questStep)));
                            }
                        }
                        catch (Exception ex)
                        {
                            _logger.LogWarning(ex, "Failed to fetch battle result for user {UserId}", userId);
                        }
                        break; // go to the next battle
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            await _jobLogger.LogAsync(userId, Text.T("LocalRaidTimeoutOrCancelled"));
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "LocalRaidHandler error for user {UserId}", userId);
            await _jobLogger.LogAsync(userId, Text.T("LocalRaidError", ex.Message), "Error");
        }
        finally
        {
            if (client != null)
            {
                client.ClearLocalRaidReceiver();
                await client.DisposeAsync();
            }
        }

        PassDone:
        if (createRoom || cts.IsCancellationRequested) return;
        // Join wait timed out: still within the join time and a lower stage exists -> drop one level and search again
        if (localRaid.DropToLowerQuest && joinSw.Elapsed < joinWait && HasLowerQuest(localRaidInfo, rewardItems, localRaid.QuestLevel, questStep))
        {
            questStep++;
            await _jobLogger.LogAsync(userId, Text.T("LocalRaidLowerQuest", GetQuestId(localRaidInfo, rewardItems, localRaid.QuestLevel, questStep)));
            continue;
        }
        // Otherwise: only host a room if HostWhenNoRoom is enabled, else give up (legacy mode)
        if (!localRaid.HostWhenNoRoom) return;
        await _jobLogger.LogAsync(userId, Text.T("LocalRaidHostingOwnRoom"));
        createRoom = true;
        }
    }

    private async Task<OrtegaMagicOnionClient?> ConnectOnionAsync(NetworkManager nm, Action<string> log, CancellationToken ct)
    {
        // Emulate NetworkManager.GetOnionClient()
        // Since the new project does not provide this method directly, we need to create it manually
        // Based on the earlier analysis of NetworkManager.cs:
        // _grpcChannel = GrpcChannel.ForAddress(new Uri($"https://{response.MagicOnionHost}:{response.MagicOnionPort}"));
        
        // Here we need to get the private fields via reflection, or change NetworkManager to expose them.
        // To keep the intrusion minimal, we try to get _grpcChannel and _authTokenOfMagicOnion via reflection
        var type = typeof(NetworkManager);
        var channelField = type.GetField("_grpcChannel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);
        var tokenField = type.GetField("_authTokenOfMagicOnion", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance);

        var channel = channelField?.GetValue(nm) as Grpc.Net.Client.GrpcChannel;
        var token = tokenField?.GetValue(nm) as string;

        if (channel == null || string.IsNullOrEmpty(token))
        {
            log(Text.T("LocalRaidOnionNotReady"));
            return null;
        }

        var client = new OrtegaMagicOnionClient(channel, nm.PlayerId, token, this);
        await client.Connect();

        int retry = 10;
        while (client.GetState() != HubClientState.Ready && retry-- > 0 && !ct.IsCancellationRequested)
        {
            await Task.Delay(1000, ct);
        }

        if (client.GetState() != HubClientState.Ready)
        {
            log(Text.T("LocalRaidOnionConnectFailed"));
            await client.DisposeAsync();
            return null;
        }

        // Start KeepAlive
        _ = Task.Run(async () =>
        {
            while (!ct.IsCancellationRequested)
            {
                client.SendKeepAliveAsync();
                await Task.Delay(5000, ct);
            }
        });

        return client;
    }

    // step 0: starting stage (manual level, or auto-picked by reward); step N: the Nth stage below it (same category: event or regular dungeon)
    private long GetQuestId(GetLocalRaidInfoResponse response, List<GameConfig.WeightedItem> rewardItems, int questLevel, int step)
    {
        var best = GetStartQuestId(response, rewardItems, questLevel);
        if (step <= 0) return best;
        var lower = LowerQuests(response, best);
        return lower.Count == 0 ? best : lower[Math.Min(step, lower.Count) - 1];
    }

    private bool HasLowerQuest(GetLocalRaidInfoResponse response, List<GameConfig.WeightedItem> rewardItems, int questLevel, int step) =>
        LowerQuests(response, GetStartQuestId(response, rewardItems, questLevel)).Count > step;

    // Manually specified level (for low-level alt accounts): the stage of that level, else the highest one below it, else the lowest; 0 = auto-pick by reward
    private long GetStartQuestId(GetLocalRaidInfoResponse response, List<GameConfig.WeightedItem> rewardItems, int questLevel)
    {
        if (questLevel <= 0) return GetBestQuestId(response, rewardItems);
        var events = response.OpenEventLocalRaidQuestIds;
        var pool = response.LocalRaidQuestInfos.Where(q => events.Contains(q.Id)).ToList();
        if (pool.Count == 0) pool = response.LocalRaidQuestInfos.ToList();
        var pick = pool.Where(q => q.Level <= questLevel).OrderByDescending(q => q.Level).FirstOrDefault()
                   ?? pool.OrderBy(q => q.Level).FirstOrDefault();
        return pick?.Id ?? GetBestQuestId(response, rewardItems);
    }

    private static List<long> LowerQuests(GetLocalRaidInfoResponse response, long best)
    {
        var quests = response.LocalRaidQuestInfos;
        var bestQuest = quests.FirstOrDefault(q => q.Id == best);
        if (bestQuest == null) return new List<long>();
        var isEvent = response.OpenEventLocalRaidQuestIds.Contains(best);
        return quests
            .Where(q => q.Level < bestQuest.Level && response.OpenEventLocalRaidQuestIds.Contains(q.Id) == isEvent)
            .OrderByDescending(q => q.Level)
            .Select(q => q.Id)
            .ToList();
    }

    private long GetBestQuestId(GetLocalRaidInfoResponse response, List<GameConfig.WeightedItem> rewardItems)
    {
        if (response.OpenEventLocalRaidQuestIds.Count > 0)
        {
            // Prefer the event dungeon
            var sorted = response.LocalRaidQuestInfos.OrderByDescending(d =>
            {
                if (response.ClearCountDict.TryGetValue(d.Id, out var c) && c > 0) 
                    return d.FixedBattleRewards[0].ItemCount;
                return d.FixedBattleRewards[0].ItemCount + d.FirstBattleRewards[0].ItemCount;
            }).ToList();
            return sorted.First().Id;
        }

        // Play the regular dungeon, calculated from the reward weights
        return response.LocalRaidQuestInfos.Select(d =>
        {
            double score = 0;
            bool isFirst = !response.ClearCountDict.ContainsKey(d.Id);
            foreach (var weightConfig in rewardItems)
            {
                foreach (var reward in d.FixedBattleRewards)
                {
                    if (reward.IsEqual(weightConfig.ItemType, weightConfig.ItemId))
                        score += (double)reward.ItemCount / GetMaxItemCount(weightConfig) * weightConfig.Weight;
                }
                if (isFirst)
                {
                    foreach (var reward in d.FirstBattleRewards)
                    {
                        if (reward.IsEqual(weightConfig.ItemType, weightConfig.ItemId))
                            score += (double)reward.ItemCount / GetMaxItemCount(weightConfig) * weightConfig.Weight;
                    }
                }
            }
            return new { Id = d.Id, Score = score };
        }).OrderByDescending(x => x.Score).First().Id;
    }

    private double GetMaxItemCount(IUserItem userItem)
    {
        return (userItem.ItemType, userItem.ItemId) switch
        {
            (ItemType.CharacterTrainingMaterial, 1) => 241032D,
            (ItemType.EquipmentReinforcementItem, 1) => 296D,
            (ItemType.EquipmentReinforcementItem, 2) => 34D,
            (ItemType.CharacterTrainingMaterial, 2) => 378D,
            (ItemType.ExchangePlaceItem, 4) => 27D,
            _ => 99999999D
        };
    }

    // IMagicOnionLocalRaidNotificaiton implementation (normally used for UI updates, left empty here)
    public void OnError(ErrorCode errorCode) { }
    public void OnReadyBattle() { }
    public void OnStartBattle() { }
    public void OnDisbandRoom() { }
    public void OnRefused() { }
    public void OnInvited(OnInviteResponse response) { }
    public void OnJoinRoom() { }
}
