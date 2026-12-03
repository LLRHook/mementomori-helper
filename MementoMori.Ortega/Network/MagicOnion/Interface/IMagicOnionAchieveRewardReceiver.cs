using MementoMori.Ortega.Share.MagicOnionShare.Response;

namespace MementoMori.Ortega.Network.MagicOnion.Interface
{
	/// <summary>
	/// Achievement reward receiver interface
	/// </summary>
	public interface IMagicOnionAchieveRewardReceiver
	{
		/// <summary>
		/// Receives achievement reward notifications
		/// </summary>
		void OnReceiveAchieveReward(OnReceiveAchieveRewardResponse response);
	}
}
