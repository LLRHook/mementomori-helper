using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.Character
{
	/// <summary>Sells characters; the server only accepts N rarity (CharacterNotRarityN) and refuses locked ones (CharacterLocked).
	/// Field names from the Steam client metadata (upstream docs/game-coverage.json); the result lists' types are not in it.</summary>
	[MessagePackObject(true)]
	[OrtegaApi("character/sell", true, false)]
	public class SellRequest : ApiRequestBase
	{
		public List<string> UserCharacterGuids { get; set; }
	}

	[MessagePackObject(true)]
	public class SellResponse : ApiResponseBase, IUserSyncApiResponse
	{
		public object RemovedEquipmentList { get; set; }

		public object ResultItems { get; set; }

		public UserSyncData UserSyncData { get; set; }
	}
}
