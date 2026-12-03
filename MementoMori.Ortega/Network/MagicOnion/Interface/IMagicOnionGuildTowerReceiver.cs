using MementoMori.Ortega.Share.MagicOnionShare.Response;

namespace MementoMori.Ortega.Network.MagicOnion.Interface
{
	/// <summary>
	/// Guild tower receiver interface
	/// </summary>
	public interface IMagicOnionGuildTowerReceiver
	{
		/// <summary>
		/// Receives guild tower info notifications
		/// </summary>
		void OnNoticeGuildTowerInfo(GuildTowerInfoResponse response);
	}
}
