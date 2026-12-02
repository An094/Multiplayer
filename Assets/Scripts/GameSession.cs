using UnityEngine;

public sealed class GameSession : MonoBehaviour
{
    public GameNet Net;
    public CharacterPalette Palette = new();
    public GameFeatures Features = new();

    const float Dt = GameConfig.TickDt;

    public const ushort PlayerIdBase = 1000;

    public void OnNetworkStarted()
    {
        //Net.SetLag()
        Net.OnMessageReceived -= HandleMessage;
        Net.OnMessageReceived += HandleMessage;

        Net.OnClientConnected -= HandlePeerConnected;
        Net.OnClientConnected += HandlePeerConnected;   

        Net.OnClientDisconnected -= HandlePeerDisconnected;
        Net.OnClientDisconnected += HandlePeerDisconnected;
    }


    void HandleMessage(ulong InSender, string InName, byte[] InData)
    {

    }

    void HandlePeerConnected(ulong InId)
    {

    }

    void HandlePeerDisconnected(ulong InId)
    {

    }
}
