using MessagePack;

namespace MementoMori.Ortega.Share.Data.ApiInterface.Character
{
	/// <summary>Raises an Arcana (CharacterCollectionMB) to its next level once its characters reach the required rarity.
	/// Field names from the Steam client metadata (upstream docs/game-coverage.json).</summary>
	[MessagePackObject(true)]
	[OrtegaApi("character/collection", true, false)]
	public class CollectionRequest : ApiRequestBase
	{
		public long CharacterCollectionId { get; set; }
	}

	[MessagePackObject(true)]
	public class CollectionResponse : ApiResponseBase, IUserSyncApiResponse
	{
		public int CollectionLevel { get; set; }

		public UserSyncData UserSyncData { get; set; }
	}
}
