using MementoMori.Ortega.Share.Enums;
using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.TowerBattle;

[OrtegaApi("towerBattle/buy", true, false)]
[MessagePackObject(true)]
public class BuyRequest : ApiRequestBase
{
    public int BuyCount { get; set; }
    public bool IsCurrency { get; set; }
    public TowerType TargetTowerType { get; set; }
}

[MessagePackObject(true)]
public class BuyResponse : ApiResponseBase, IUserSyncApiResponse
{
    public UserSyncData UserSyncData { get; set; }
}
