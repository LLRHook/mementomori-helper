using MementoMori.Ortega.Share.Data.Item;
using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.Character
{
	/// <summary>Resets a character to level 1 and returns its level-up materials (costs OrtegaConst.Character.ResetLevelRequiredCurrency diamonds).
	/// Field names from the Steam client metadata (upstream docs/game-coverage.json).</summary>
	[MessagePackObject(true)]
	[OrtegaApi("character/resetLevel", true, false)]
	public class ResetLevelRequest : ApiRequestBase
	{
		public string UserCharacterGuid { get; set; }
	}

	[MessagePackObject(true)]
	public class ResetLevelResponse : ApiResponseBase, IUserSyncApiResponse
	{
		public List<UserItem> ReturnItemList { get; set; }

		public UserSyncData UserSyncData { get; set; }
	}
}
