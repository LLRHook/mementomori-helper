using Grpc.Net.Client;
using MementoMori.Ortega.Common.Data;
using MementoMori.Ortega.Common.Enums;
using MementoMori.Ortega.Network.MagicOnion.Interface;
using MementoMori.Ortega.Share;
using MementoMori.Ortega.Share.Data.Chat;
using MementoMori.Ortega.Share.Data.LocalRaid;
using MementoMori.Ortega.Share.Enums;
using MementoMori.Ortega.Share.Extensions;
using MementoMori.Ortega.Share.MagicOnionShare.Interfaces.Receiver;
using MementoMori.Ortega.Share.MagicOnionShare.Interfaces.Sender;
using MementoMori.Ortega.Share.MagicOnionShare.Request;
using MementoMori.Ortega.Share.MagicOnionShare.Response;

namespace MementoMori.Ortega.Network.MagicOnion.Client
{
    /// <summary>
    /// Game MagicOnion client implementation; handles all real-time communication features.
    /// Includes local raid, guild war, chat and more.
    /// </summary>
    public class OrtegaMagicOnionClient : MagicOnionClient<IOrtegaSender, IOrtegaReceiver>, IOrtegaReceiver, IDisconnectReceiver
    {
        #region Chat methods

        /// <summary>
        /// Initialize the chat message lists
        /// </summary>
        public void InitChat()
        {
            _chatInfoList = new Dictionary<ChatType, List<ChatInfo>>
            {
                [ChatType.SvS] = new List<ChatInfo>(),
                [ChatType.World] = new List<ChatInfo>(),
                [ChatType.Guild] = new List<ChatInfo>(),
                [ChatType.Block] = new List<ChatInfo>()
            };
            _chatOptionDatas = new List<ChatOptionData>();
        }

        /// <summary>
        /// Get the latest chat message of the given type
        /// </summary>
        /// <param name="chatType">Chat type</param>
        /// <param name="chatViewType">Chat view type</param>
        /// <returns>The latest valid chat message, or null if there is none</returns>
        public ChatInfo GetLatestChatInfo(ChatType chatType, ChatViewType chatViewType)
        {
            if (_chatInfoList == null) return null;
            
            if (_chatInfoList.TryGetValue(chatType, out var list))
            {
                // Iterate from the end to find the first chat message that is not filtered out
                for (int i = list.Count - 1; i >= 0; i--)
                {
                    var chatInfo = list[i];
                    if (!IsRemoveBlockPlayerAndSharedInfoChat(chatInfo, chatViewType))
                    {
                        return chatInfo;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Check whether a chat message should be filtered out (blocked player or shared info)
        /// </summary>
        /// <param name="chatInfo">Chat message</param>
        /// <param name="chatViewType">Chat view type</param>
        /// <returns>true if it should be filtered out, false to keep it</returns>
        private bool IsRemoveBlockPlayerAndSharedInfoChat(ChatInfo chatInfo, ChatViewType chatViewType)
        {
            // Check whether the player is blocked
            // if (_blockedPlayerIds != null && _blockedPlayerIds.Contains(chatInfo.PlayerId))
            // {
            //     return true;
            // }
            
            // If chatViewType is not Chat (i.e. GuildChat or PlayVideoComment), check whether it is shared info
            if (chatViewType != ChatViewType.Chat && chatInfo.IsSharedInfo())
            {
                return true;
            }
            
            return false;
        }

        /// <summary>
        /// Get the chat message list of the given type
        /// </summary>
        public List<ChatInfo> GetChatInfos(ChatType chatType)
        {
            if (chatType > ChatType.Guild)
            {
                return new List<ChatInfo>();
            }

            if (_chatInfoList.TryGetValue(chatType, out var list))
            {
                return GetRemovedBlockPlayerChat(list);
            }
            return new List<ChatInfo>();
        }

        /// <summary>
        /// Get the player IDs of all world channels
        /// </summary>
        public List<long> GetAllWorldPlayerIds()
        {
            var result = new List<long>();
            if (_chatInfoList.TryGetValue(ChatType.World, out var list))
            {
                var filteredList = GetRemovedBlockPlayerChat(list);
                foreach (var chatInfo in filteredList)
                {
                    if (chatInfo.SystemChatType == SystemChatType.None)
                    {
                        if (!result.Contains(chatInfo.PlayerId))
                        {
                            result.Add(chatInfo.PlayerId);
                        }
                    }
                }
            }
            return result;
        }

        /// <summary>
        /// Get chat option data
        /// </summary>
        public ChatOptionData GetChatOptionData(ChatType chatType, ChatIdentityInfo chatIdentityInfo)
        {
            if (chatType == ChatType.Guild)
            {
                foreach (var chatOptionData in _chatOptionDatas)
                {
                    if (chatOptionData.ChatIdentityInfo.Equals(chatIdentityInfo))
                    {
                        return chatOptionData;
                    }
                }
            }
            return null;
        }

        /// <summary>
        /// Add chat option data
        /// </summary>
        public void AddChatOptionData(ChatOptionData chatOptionData)
        {
            _chatOptionDatas.Add(chatOptionData);
        }

        /// <summary>
        /// Clear guild chat history
        /// </summary>
        public void ClearGuildChat()
        {
            if (_chatInfoList.TryGetValue(ChatType.Guild, out var list))
            {
                list.Clear();
            }
        }

        /// <summary>
        /// Clear SvS chat history
        /// </summary>
        public void ClearSvsChat()
        {
            if (_chatInfoList.TryGetValue(ChatType.SvS, out var list))
            {
                list.Clear();
            }
        }

        /// <summary>
        /// Clear world chat history
        /// </summary>
        public void ClearWorldChat()
        {
            if (_chatInfoList.TryGetValue(ChatType.World, out var list))
            {
                list.Clear();
            }
        }

        /// <summary>
        /// Clear blocked chat history
        /// </summary>
        public void ClearBlockChat()
        {
            if (_chatInfoList.TryGetValue(ChatType.Block, out var list))
            {
                list.Clear();
            }
        }

        /// <summary>
        /// Send a chat message
        /// </summary>
        public void SendChatMessageAsync(ChatType chatType, string message)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.SendMessageAsync(new SendMessageRequest
                {
                    ChatType = chatType,
                    Message = message
                });
            }
        }

        /// <summary>
        /// Send join guild chat
        /// </summary>
        public void SendChatJoinGuildAsync()
        {
            TryReconnect();
            // Join the guild chat channel; no specific request needs to be sent
        }

        /// <summary>
        /// Filter chat from blocked players
        /// </summary>
        private List<ChatInfo> GetRemovedBlockPlayerChat(List<ChatInfo> chatList)
        {
            // TODO: Implement blocked-player filter logic
            return chatList ?? new List<ChatInfo>();
        }

        #endregion

        #region Constructor and initialization

        public OrtegaMagicOnionClient(GrpcChannel channel, long playerId, string authToken, IMagicOnionLocalRaidNotificaiton localRaidNotificaiton)
            : base(channel, playerId, authToken)
        {
            _localRaidNotificaiton = localRaidNotificaiton;
            _currentLocalRaidPartyInfo = new LocalRaidPartyInfo();
            _chatInfoList = new Dictionary<ChatType, List<ChatInfo>>
            {
                [ChatType.SvS] = new List<ChatInfo>(),
                [ChatType.World] = new List<ChatInfo>(),
                [ChatType.Guild] = new List<ChatInfo>(),
                [ChatType.Block] = new List<ChatInfo>()
            };
            _chatOptionDatas = new List<ChatOptionData>();
            AttachInternalReceiver(this, this);
        }

        #endregion

        #region Setup methods

        public void SetupLocalRaid(IMagicOnionLocalRaidReceiver localRaidReceiver, IMagicOnionErrorReceiver errorReceiver)
        {
            _localRaidReceiver = localRaidReceiver;
            _errorReceiver = errorReceiver;
        }

        public void SetupChat(IMagicOnionChatReceiver receiver, IMagicOnionAuthenticateReceiver authenticateReceiver, IMagicOnionErrorReceiver errorReceiver)
        {
            _chatReceiver = receiver;
            _authenticateReceiver = authenticateReceiver;
            _errorReceiver = errorReceiver;
        }

        public void SetupGvg(IMagicOnionGvgReceiver receiver, IMagicOnionErrorReceiver errorReceiver, BattleType battleType)
        {
            if (battleType == BattleType.GuildBattle)
            {
                _gvgLocalReceiver = receiver;
            }
            else
            {
                _gvgGlobalReceiver = receiver;
            }

            _errorReceiver = errorReceiver;
        }

        public void ClearGvgReceiver()
        {
            _gvgLocalReceiver = null;
            _gvgGlobalReceiver = null;
        }

        public void ClearLocalRaidReceiver()
        {
            _localRaidReceiver = null;
        }

        public void ClearGuildTowerReceiver(IMagicOnionGuildTowerReceiver receiver)
        {
            if (_guildTowerReceiver == receiver)
            {
                _guildTowerReceiver = null;
            }
        }

        public void ClearAchieveRewardReceiver()
        {
            _achieveRewardReceiver = null;
        }

        public void ClearErrorReceiver()
        {
            _errorReceiver = null;
        }

        public void ClearLocalRaidPartyInfo()
        {
            _currentLocalRaidPartyInfo = null;
        }

        public void SetupGuildTower(IMagicOnionGuildTowerReceiver receiver)
        {
            _guildTowerReceiver = receiver;
        }

        public void SetupAchieveReward(IMagicOnionAchieveRewardReceiver receiver)
        {
            _achieveRewardReceiver = receiver;
        }

        #endregion

        #region Basic methods

        public long GetPlayerId()
        {
            return _playerId;
        }

        public void SendKeepAliveAsync()
        {
            TryReconnect();
            if (_state == HubClientState.Ready)
            {
                _sender.KeepAliveAsync();
            }
        }

        protected override async Task Authenticate()
        {
            if (_sender != null)
            {
                await base.Authenticate();
                var authenticateRequest = new AuthenticateRequest
                {
                    PlayerId = _playerId,
                    AuthToken = _authToken,
                    DeviceType = DeviceType.Android
                };
                await _sender.AuthenticateAsync(authenticateRequest);
            }
        }

        #endregion

        #region IOrtegaReceiver implementation

        void IDisconnectReceiver.OnDisconnect()
        {
            _currentLocalRaidPartyInfo = null;
        }

        void IOrtegaReceiver.OnAuthenticateSuccess()
        {
            SucceededAuthentication();
            _authenticateReceiver?.OnAuthenticateSuccess();
            _gvgLocalReceiver?.OnAuthenticateSuccess();
            _gvgGlobalReceiver?.OnAuthenticateSuccess();
        }

        void IOrtegaReceiver.OnError(ErrorCode errorCode)
        {
            // Handle LocalRaid-related errors
            if (errorCode > ErrorCode.MagicOnionLocalRaidLeaveRoomNotExistRoom)
            {
                if (errorCode == ErrorCode.MagicOnionLocalRaidExpiredLocalRaidQuest ||
                    errorCode == ErrorCode.MagicOnionLocalRaidRefuseNotExistRoom)
                {
                    _currentLocalRaidPartyInfo = null;
                }
            }

            if (errorCode == ErrorCode.MagicOnionLocalRaidDisbandRoomFailed ||
                errorCode == ErrorCode.MagicOnionLocalRaidStartBattleExpiredLocalRaidQuest)
            {
                _currentLocalRaidPartyInfo = null;
            }

            // Authentication failed
            if (errorCode == ErrorCode.MagicOnionAuthenticationFail)
            {
                FailedAuthentication();
            }

            _errorReceiver?.OnError(errorCode);
            _localRaidNotificaiton?.OnError(errorCode);
        }

        #endregion

        #region GvG guild war methods

        public void SendGvgAddCastleParty(BattleType battleType, long castleId, List<long> characterIds, int memberCount)
        {
            TryReconnect();
            var addCastlePartyRequest = new AddCastlePartyRequest
            {
                CastleId = castleId,
                CharacterIds = characterIds,
                MemberCount = memberCount
            };
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgAddCastleParty(addCastlePartyRequest);
            }
            else
            {
                _sender.GlobalGvgAddCastleParty(addCastlePartyRequest);
            }
        }

        public void SendGvgOrderCastleParty(BattleType battleType, int index, long firstCharacterId, long ownerPlayerId, bool isUp)
        {
            TryReconnect();
            var orderCastlePartyRequest = new OrderCastlePartyRequest
            {
                Index = index,
                FirstCharacterId = firstCharacterId,
                OwnerPlayerId = ownerPlayerId,
                IsUp = isUp
            };
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgOrderCastleParty(orderCastlePartyRequest);
            }
            else
            {
                _sender.GlobalGvgOrderCastleParty(orderCastlePartyRequest);
            }
        }

        public void SendGvgOpenBattleDialog(BattleType battleType, long castleId)
        {
            TryReconnect();
            var openBattleDialogRequest = new OpenBattleDialogRequest { CastleId = castleId };
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgOpenBattleDialog(openBattleDialogRequest);
            }
            else
            {
                _sender.GlobalGvgOpenBattleDialog(openBattleDialogRequest);
            }
        }

        public void SendGvgOpenPartyDeployDialog(BattleType battleType, long castleId)
        {
            TryReconnect();
            var openPartyDeployDialogRequest = new OpenPartyDeployDialogRequest { CastleId = castleId };
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgOpenPartyDeployDialog(openPartyDeployDialogRequest);
            }
            else
            {
                _sender.GlobalGvgOpenPartyDeployDialog(openPartyDeployDialogRequest);
            }
        }

        public void SendGvgCloseCastleDialog(BattleType battleType, GvgDialogType gvgDialogType)
        {
            TryReconnect();
            var closeDialogRequest = new CloseDialogRequest { DialogType = gvgDialogType };
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgCloseCastleDialog(closeDialogRequest);
            }
            else
            {
                _sender.GlobalGvgCloseCastleDialog(closeDialogRequest);
            }
        }

        public void SendGvgCastleDeclaration(BattleType battleType, long castleId)
        {
            TryReconnect();
            var castleDeclarationRequest = new CastleDeclarationRequest { CastleId = castleId };
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgCastleDeclaration(castleDeclarationRequest);
            }
            else
            {
                _sender.GlobalGvgCastleDeclaration(castleDeclarationRequest);
            }
        }

        public void SendGvgCastleDeclarationCounter(BattleType battleType, long castleId)
        {
            TryReconnect();
            var castleDeclarationCounterRequest = new CastleDeclarationCounterRequest { CastleId = castleId };
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgCastleDeclarationCounter(castleDeclarationCounterRequest);
            }
            else
            {
                _sender.GlobalGvgCastleDeclarationCounter(castleDeclarationCounterRequest);
            }
        }

        public void SendGvgOpenMap(BattleType battleType, int matchingNumber = 0)
        {
            TryReconnect();
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgOpenMap();
            }
            else
            {
                _sender.GlobalGvgOpenMap(new OpenMapRequest { MatchingNumber = matchingNumber });
            }
        }

        public void SendGvgCloseMap(BattleType battleType)
        {
            TryReconnect();
            if (battleType == BattleType.GuildBattle)
            {
                _sender.LocalGvgCloseMap();
            }
            else
            {
                _sender.GlobalGvgCloseMap();
            }
        }

        /// <summary>
        /// Set castle note
        /// </summary>
        public void SetGvgMemo(BattleType battleType, long castleId, GvgCastleMemoMarkType memoMarkType, string memoMessage)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                var setCastleMemoRequest = new SetCastleMemoRequest
                {
                    CastleId = castleId,
                    GvgCastleMemoMarkType = memoMarkType,
                    Message = memoMessage
                };
                if (battleType == BattleType.GrandBattle)
                {
                    _sender.GlobalGvgSetCastleMemo(setCastleMemoRequest);
                }
                else
                {
                    _sender.LocalGvgSetCastleMemo(setCastleMemoRequest);
                }
            }
        }

        /// <summary>
        /// Reset castle note
        /// </summary>
        public void ResetGvgMemo(BattleType battleType, long castleId)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                var resetCastleMemoRequest = new ResetCastleMemoRequest { CastleId = castleId };
                if (battleType == BattleType.GrandBattle)
                {
                    _sender.GlobalGvgResetCastleMemo(resetCastleMemoRequest);
                }
                else
                {
                    _sender.LocalGvgResetCastleMemo(resetCastleMemoRequest);
                }
            }
        }

        #endregion

        #region GvG receiver implementation

        void IOrtegaReceiver.OnGlobalGvgEndCastleBattle(OnEndCastleBattleResponse response)
        {
            _gvgGlobalReceiver?.OnEndCastleBattle(response);
        }

        void IOrtegaReceiver.OnGlobalGvgOpenBattleDialog(OnOpenBattleDialogResponse response)
        {
            _gvgGlobalReceiver?.OnOpenBattleDialog(response);
        }

        void IOrtegaReceiver.OnGlobalGvgUpdateCastleParty(OnUpdateCastlePartyResponse response)
        {
            _gvgGlobalReceiver?.OnUpdateCastleParty(response);
        }

        void IOrtegaReceiver.OnGlobalGvgUpdateMap(OnUpdateMapResponse response)
        {
            _gvgGlobalReceiver?.OnUpdateMap(response);
        }

        void IOrtegaReceiver.OnGlobalGvgUpdateDeployCharacter(OnUpdateDeployCharacterResponse response)
        {
            _gvgGlobalReceiver?.OnUpdateDeployCharacter(response);
        }

        void IOrtegaReceiver.OnGlobalGvgAddOnlyReceiverParty(OnAddOnlyReceiverPartyResponse response)
        {
            _gvgGlobalReceiver?.OnAddOnlyReceiverParty(response);
        }

        void IOrtegaReceiver.OnLocalGvgEndCastleBattle(OnEndCastleBattleResponse response)
        {
            _gvgLocalReceiver?.OnEndCastleBattle(response);
        }

        void IOrtegaReceiver.OnLocalGvgOpenBattleDialog(OnOpenBattleDialogResponse response)
        {
            _gvgLocalReceiver?.OnOpenBattleDialog(response);
        }

        void IOrtegaReceiver.OnLocalGvgUpdateCastleParty(OnUpdateCastlePartyResponse response)
        {
            _gvgLocalReceiver?.OnUpdateCastleParty(response);
        }

        void IOrtegaReceiver.OnLocalGvgUpdateMap(OnUpdateMapResponse response)
        {
            _gvgLocalReceiver?.OnUpdateMap(response);
        }

        void IOrtegaReceiver.OnLocalGvgUpdateDeployCharacter(OnUpdateDeployCharacterResponse response)
        {
            _gvgLocalReceiver?.OnUpdateDeployCharacter(response);
        }

        void IOrtegaReceiver.OnLocalGvgAddOnlyReceiverParty(OnAddOnlyReceiverPartyResponse response)
        {
            _gvgLocalReceiver?.OnAddOnlyReceiverParty(response);
        }

        void IOrtegaReceiver.OnLocalGvgUpdateCastleMemo(OnUpdateCastleMemoResponse response)
        {
            _gvgLocalReceiver?.OnUpdateCastleMemo(response);
        }

        void IOrtegaReceiver.OnGlobalGvgUpdateCastleMemo(OnUpdateCastleMemoResponse response)
        {
            _gvgGlobalReceiver?.OnUpdateCastleMemo(response);
        }

        #endregion

        #region Other receiver implementations

        void IOrtegaReceiver.OnNoticeGuildTowerInfo(GuildTowerInfoResponse response)
        {
            _guildTowerReceiver?.OnNoticeGuildTowerInfo(response);
        }

        void IOrtegaReceiver.OnReceiveAchieveReward(OnReceiveAchieveRewardResponse response)
        {
            _achieveRewardReceiver?.OnReceiveAchieveReward(response);
        }

        void IOrtegaReceiver.OnInviteRefuse(OnInviteRefuseResponse response)
        {
            _localRaidReceiver?.OnInviteRefuse(response);
        }

        void IOrtegaReceiver.OnReceiveBlockChatLog(OnReceiveBlockChatLogResponse response)
        {
            _chatReceiver?.OnReceiveBlockChatLog(response);
        }

        void IOrtegaReceiver.OnReactChat(OnReactChatResponse response)
        {
            if (response.ReactChatInfoList.IsNullOrEmpty()) return;

            // Sort by whether it was sent by the player (own messages first)
            var orderedList = response.ReactChatInfoList
                .OrderByDescending(x => x.ReactPlayerId == _playerId)
                .ToList();

            foreach (var reactChatInfo in orderedList)
            {
                var chatOptionData = GetChatOptionData(ChatType.Guild, reactChatInfo.ChatIdentityInfo);
                if (chatOptionData == null)
                {
                    chatOptionData = new ChatOptionData(reactChatInfo.ChatIdentityInfo);
                    AddChatOptionData(chatOptionData);
                }

                if (chatOptionData.ChatReactionCountMap == null)
                {
                    chatOptionData.ChatReactionCountMap = new Dictionary<ChatReactionType, int>();
                }

                // Update reaction counts
                if (chatOptionData.ChatReactionCountMap.ContainsKey(reactChatInfo.ChatReactionType))
                {
                    chatOptionData.ChatReactionCountMap[reactChatInfo.ChatReactionType]++;
                }
                else
                {
                    chatOptionData.ChatReactionCountMap[reactChatInfo.ChatReactionType] = 1;
                }

                // Update the player's own reaction type
                if (reactChatInfo.ReactPlayerId == _playerId)
                {
                    chatOptionData.MyChatReactionType = reactChatInfo.ChatReactionType;
                }
            }

            _chatReceiver?.OnReactChat(response);
        }

        void IOrtegaReceiver.OnChangeChatOption(OnChangeChatOptionResponse response)
        {
            if (response.ChangeChatOptionInfoList.IsNullOrEmpty()) return;

            foreach (var changeChatOptionInfo in response.ChangeChatOptionInfoList)
            {
                var chatOptionData = GetChatOptionData(ChatType.Guild, changeChatOptionInfo.ChatIdentityInfo);
                if (chatOptionData == null)
                {
                    chatOptionData = new ChatOptionData(changeChatOptionInfo.ChatIdentityInfo);
                    AddChatOptionData(chatOptionData);
                }
                chatOptionData.IsAnnounced = changeChatOptionInfo.IsAnnounced;
            }

            _chatReceiver?.OnChangeChatOption(response);
        }

        void IOrtegaReceiver.OnNoticePrivateMessage(OnNoticePrivateMessageResponse response)
        {
            // TODO: Check whether blocked
            // var isBlocked = UserDataManager.Instance.IsBlockedPlayer(response.PlayerId);
            // if (isBlocked) return;

            _chatReceiver?.OnNoticePrivateMessage(response);
        }

        void IOrtegaReceiver.OnRemovedFromGuild()
        {
            _chatReceiver?.OnRemovedFromGuild();
        }

        void IOrtegaReceiver.OnReceiveGuildChatLog(OnReceiveGuildChatLogResponse response)
        {
            if (_chatInfoList.TryGetValue(ChatType.Guild, out var list))
            {
                list.Clear();
                if (response.ChatInfoList != null)
                {
                    list.AddRange(response.ChatInfoList);
                }
            }
            _chatReceiver?.OnReceiveGuildChatLog(response);
        }

        void IOrtegaReceiver.OnReceiveSvSChatLog(OnReceiveSvSChatLogResponse response)
        {
            if (_chatInfoList.TryGetValue(ChatType.SvS, out var list))
            {
                list.Clear();
                if (response.ChatInfoList != null)
                {
                    list.AddRange(response.ChatInfoList);
                }
            }
            _chatReceiver?.OnReceiveSvSChatLog(response);
        }

        void IOrtegaReceiver.OnReceiveWorldChatLog(OnReceiveWorldChatLogResponse response)
        {
            if (_chatInfoList.TryGetValue(ChatType.World, out var list))
            {
                list.Clear();
                if (response.ChatInfoList != null)
                {
                    list.AddRange(response.ChatInfoList);
                }
            }
            _chatReceiver?.OnReceiveWorldChatLog(response);
        }

        void IOrtegaReceiver.OnReceiveMessage(OnReceiveMessageResponse response)
        {
            var chatInfo = response.ChatInfo;
            if (chatInfo.ChatType <= ChatType.Guild)
            {
                if (_chatInfoList.TryGetValue(chatInfo.ChatType, out var list))
                {
                    list.Add(chatInfo);
                }
            }
            _chatReceiver?.OnReceiveMessage(response);
        }

        #endregion

        #region LocalRaid methods

        public LocalRaidPartyInfo GetCurrentLocalRaidPartyInfo()
        {
            return _currentLocalRaidPartyInfo;
        }

        public bool IsLocalRaidMasterInRoom()
        {
            return _currentLocalRaidPartyInfo != null && _currentLocalRaidPartyInfo.LeaderPlayerId == _playerId;
        }

        public bool IsLocalRaidInRoom()
        {
            return _currentLocalRaidPartyInfo != null;
        }

        public bool IsLocalRaidInvitedInRoom()
        {
            if (_currentLocalRaidPartyInfo == null) return false;
            foreach (var info in _currentLocalRaidPartyInfo.LocalRaidBattleLogPlayerInfoList)
            {
                if (info.IsInvite && info.PlayerInfo.PlayerId == _playerId)
                {
                    return true;
                }
            }
            return false;
        }

        public bool IsLocalRaidReadyInRoom()
        {
            if (_currentLocalRaidPartyInfo == null) return false;
            if (_currentLocalRaidPartyInfo.LeaderPlayerId == _playerId) return true;
            foreach (var info in _currentLocalRaidPartyInfo.LocalRaidBattleLogPlayerInfoList)
            {
                if (info.IsReady && info.PlayerInfo.PlayerId == _playerId)
                {
                    return true;
                }
            }
            return false;
        }

        public void SendLocalRaidGetRoomList(long questId)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.GetRoomListAsync(new GetRoomListRequest
                {
                    QuestId = questId
                });
            }
        }

        public void SendLocalRaidDisbandRoom()
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.DisbandRoomAsync();
            }
        }

        public void SendLocalRaidInvite(long playerId)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.InviteAsync(new InviteRequest
                {
                    FriendPlayerId = playerId
                });
            }
        }

        public void SendLocalRaidJoinRandomRoom(long questId)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.JoinRandomRoomAsync(new JoinRandomRoomRequest
                {
                    QuestId = questId
                });
            }
        }

        public void SendLocalRaidJoinRoom(string roomId, int password)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.JoinRoomAsync(new JoinRoomRequest
                {
                    RoomId = roomId,
                    Password = password
                });
            }
        }

        public void SendLocalRaidJoinFriendRoom(string roomId)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.JoinFriendRoomAsync(new JoinFriendRoomRequest
                {
                    RoomId = roomId
                });
            }
        }

        public void SendLocalRaidLeaveRoom()
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.LeaveRoomAsync();
            }
        }

        public void SendLocalRaidOpenRoom(LocalRaidRoomConditionsType conditionType, long questId, long requiredBattlePower, int password, bool isAutoStart = true)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.OpenRoomAsync(new OpenRoomRequest
                {
                    ConditionsType = conditionType,
                    QuestId = questId,
                    RequiredBattlePower = requiredBattlePower,
                    Password = password,
                    IsAutoStart = isAutoStart
                });
            }
        }

        public void SendLocalRaidStartBattle()
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.StartBattleAsync();
            }
        }

        public void SendLocalRaidUpdatePartyCount()
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.UpdatePartyCountAsync();
            }
        }

        public void SendLocalRaidRefuse(long targetPlayerId)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.RefuseAsync(new RefuseRequest
                {
                    TargetPlayerId = targetPlayerId
                });
            }
        }

        public void SendLocalRaidReady(bool isReady)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.ReadyAsync(new ReadyRequest
                {
                    IsReady = isReady
                });
            }
        }

        public void SendLocalRaidUpdateRoomCondition(LocalRaidRoomConditionsType conditionType, long requiredBattlePower, int password, bool isAutoStart = true)
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.UpdateRoomConditionAsync(new UpdateRoomConditionRequest
                {
                    ConditionsType = conditionType,
                    RequiredBattlePower = requiredBattlePower,
                    Password = password,
                    IsAutoStart = isAutoStart
                });
            }
        }

        public void SendLocalRaidUpdateBattlePower()
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.UpdateBattlePowerAsync(new UpdateBattlePowerRequest());
            }
        }

        public void SendRoomClear()
        {
            TryReconnect();
            if (_state == HubClientState.Ready && _sender != null)
            {
                _sender.RoomClearAsync();
            }
        }

        #endregion

        #region LocalRaid receiver implementation

        void IOrtegaReceiver.OnDisbandRoom()
        {
            _localRaidReceiver?.OnDisbandRoom();
            _currentLocalRaidPartyInfo = null;
        }

        void IOrtegaReceiver.OnGetRoomList(OnGetRoomListResponse response)
        {
            _localRaidReceiver?.OnGetRoomList(response);
        }

        void IOrtegaReceiver.OnInvite(OnInviteResponse response)
        {
            // If already in a room, automatically decline other invitations
            if (_currentLocalRaidPartyInfo != null)
            {
                if (_currentLocalRaidPartyInfo.RoomId != response.RoomId && _sender != null)
                {
                    _sender.InviteRefuseAsync(new InviteRefuseRequest
                    {
                        InvitedFriendPlayerId = response.PlayerId
                    });
                }
                return;
            }

            _localRaidReceiver?.OnInvite(response);
        }

        void IOrtegaReceiver.OnJoinRoom(OnJoinRoomResponse response)
        {
            _currentLocalRaidPartyInfo = response.LocalRaidPartyInfo;
            _localRaidReceiver?.OnJoinRoom(response);

            // If not the room owner and was invited, notify
            if (_currentLocalRaidPartyInfo != null && _currentLocalRaidPartyInfo.LeaderPlayerId != _playerId)
            {
                if (IsLocalRaidInvitedInRoom())
                {
                    _localRaidNotificaiton?.OnJoinRoom();
                }
            }
        }

        void IOrtegaReceiver.OnLeaveRoom()
        {
            _localRaidReceiver?.OnLeaveRoom();
            _currentLocalRaidPartyInfo = null;
        }

        void IOrtegaReceiver.OnLockRoom()
        {
            _localRaidReceiver?.OnLockRoom();
        }

        void IOrtegaReceiver.OnRefuse()
        {
            _localRaidReceiver?.OnRefuse();

            // If the room owner, notify of the rejection
            if (_currentLocalRaidPartyInfo != null && _currentLocalRaidPartyInfo.LeaderPlayerId == _playerId)
            {
                _localRaidNotificaiton?.OnRefused();
            }
            _currentLocalRaidPartyInfo = null;
        }

        void IOrtegaReceiver.OnStartBattle()
        {
            _localRaidReceiver?.OnStartBattle();

            // If not the room owner and not auto-start, notify
            if (_currentLocalRaidPartyInfo != null)
            {
                if (_currentLocalRaidPartyInfo.LeaderPlayerId != _playerId && !_currentLocalRaidPartyInfo.IsAutoStart)
                {
                    _localRaidNotificaiton?.OnStartBattle();
                }
            }
            _currentLocalRaidPartyInfo = null;
        }

        void IOrtegaReceiver.OnUpdatePartyCount(OnUpdatePartyCountResponse response)
        {
            _localRaidReceiver?.OnUpdatePartyCount(response);
        }

        void IOrtegaReceiver.OnUpdateRoom(OnUpdateRoomResponse response)
        {
            _currentLocalRaidPartyInfo = response.LocalRaidPartyInfo;
            _localRaidReceiver?.OnUpdateRoom(response);

            // If the room owner, check whether everyone is ready and it is auto-start
            if (_currentLocalRaidPartyInfo != null && _currentLocalRaidPartyInfo.LeaderPlayerId == _playerId)
            {
                if (_currentLocalRaidPartyInfo.IsAutoStart && IsLocalRaidReadyInRoom())
                {
                    _localRaidNotificaiton?.OnStartBattle();
                }
            }
        }

        #endregion

        #region Private fields

        private IMagicOnionChatReceiver _chatReceiver;
        private IMagicOnionGvgReceiver _gvgLocalReceiver;
        private IMagicOnionGvgReceiver _gvgGlobalReceiver;
        private IMagicOnionAuthenticateReceiver _authenticateReceiver;
        private IMagicOnionErrorReceiver _errorReceiver;
        private IMagicOnionLocalRaidNotificaiton _localRaidNotificaiton;
        private IMagicOnionLocalRaidReceiver _localRaidReceiver;
        private IMagicOnionGuildTowerReceiver _guildTowerReceiver;
        private IMagicOnionAchieveRewardReceiver _achieveRewardReceiver;
        private Dictionary<ChatType, List<ChatInfo>> _chatInfoList;
        private List<ChatOptionData> _chatOptionDatas;
        private LocalRaidPartyInfo _currentLocalRaidPartyInfo;

        #endregion
    }
}
