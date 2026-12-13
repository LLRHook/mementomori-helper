using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.Item;

[MessagePackObject(true)]
[OrtegaApi("item/getLotteryItemList", true, false)]
public class GetLotteryItemListRequest : ApiRequestBase
{
    public long TreasureChestId { get; set; }
}
