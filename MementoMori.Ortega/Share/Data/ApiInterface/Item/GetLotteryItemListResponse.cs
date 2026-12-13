using MementoMori.Ortega.Share.Data.TreasureChest;
using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.Item;

[MessagePackObject(true)]
public class GetLotteryItemListResponse : ApiResponseBase
{
    public List<TreasureChestReward> TreasureChestRewardList { get; set; }
}
