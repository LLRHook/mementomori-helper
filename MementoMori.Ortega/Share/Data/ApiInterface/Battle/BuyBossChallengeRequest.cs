using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.Battle;

[OrtegaApi("battle/buyBossChallenge", true, false)]
[MessagePackObject(true)]
public class BuyBossChallengeRequest : ApiRequestBase
{
    public long BuyCount { get; set; }
    public bool IsUseCurrency { get; set; }
}

[MessagePackObject(true)]
public class BuyBossChallengeResponse : ApiResponseBase, IUserSyncApiResponse
{
    public UserSyncData UserSyncData { get; set; }
}
