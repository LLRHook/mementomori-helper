using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.Character
{
	/// <summary>Turns character fragments (ItemType.CharacterFragment, ItemId = character id) into copies of the character.
	/// Field names from the Steam client metadata (upstream docs/game-coverage.json).</summary>
	[MessagePackObject(true)]
	[OrtegaApi("character/unlockCharacter", true, false)]
	public class UnlockCharacterRequest : ApiRequestBase
	{
		public long CharacterId { get; set; }

		public int Count { get; set; }
	}

	[MessagePackObject(true)]
	public class UnlockCharacterResponse : ApiResponseBase, IUserSyncApiResponse
	{
		public UserSyncData UserSyncData { get; set; }
	}
}
