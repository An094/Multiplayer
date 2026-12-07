using System;
using System.Collections.Generic;
using Unity.Collections;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEngine;
using UnityEngine.SceneManagement;

public static class GameMsg
{
    public const string Ping = "gm.ping";
    public const string Pong = "gm.pong";
    public const string Input = "gm.in";
    public const string State = "gm.state";
    public const string Shot = "gm.shot";
    public const string ShotResult = "gm.hit";
    public const string Config = "gm.cfg";
    public const string Truth = "dbg.truth";

    public static readonly string[] All = {Ping, Pong, Input, State, Shot, ShotResult, Config, Truth};
}

public sealed class GameNet : MonoBehaviour
{
    private NetworkManager NetworkManager;
    private UnityTransport Transport;

    public string Address = "127.0.0.1";
    public ushort Port = 7777;
    public LagSettings LagSettings = new LagSettings(200f);

    struct Packet
    {
        public string Name;
        public ulong Peer;
        public byte[] Data;
    }

    LagPipe<Packet> PipeIn;
    LagPipe<Packet> PipeOut;
    readonly List<Packet> PacketsDue = new List<Packet>();
    readonly List<Packet> PacketsLocal = new List<Packet>();

    bool bRegistered = false;
    double NextPing;

    public readonly ClockSync Clock = new ClockSync();

    public event Action<ulong, string, byte[]> OnMessageReceived;
    public event Action<ulong> OnClientConnected;
    public event Action<ulong> OnClientDisconnected;

    public double Now => Time.realtimeSinceStartupAsDouble;

    public bool IsRunning => NetworkManager != null && NetworkManager.IsListening;
    public bool IsServer => IsRunning && NetworkManager.IsServer;
    public bool IsHost => IsRunning && NetworkManager.IsHost;
    public bool IsClientOnly => IsRunning && NetworkManager.IsClient && !NetworkManager.IsServer;
    public bool IsConnectedClient => IsRunning && NetworkManager.IsConnectedClient;
    public ulong LocalId => IsRunning ? NetworkManager.LocalClientId : 0;

    public string Role => !IsRunning ? "offline" : IsHost ? "host" : IsServer ? "server" : IsConnectedClient ? "client" : "connecting...";

    public double ServerNow => IsServer ? Now : Clock.ServerNow(Now);
    //The server time of the data arriving right now
    public double ArrivalServerTime => IsServer ? Now : Clock.ArrivalTime(Now);

    private void Awake()
    {
        if(NetworkManager == null)
        {
            NetworkManager = GetComponent<NetworkManager>();
        }

        if(Transport == null)
        {
            Transport = GetComponent<UnityTransport>();
        }

        PipeIn = new LagPipe<Packet>(LagSettings);
        PipeOut = new LagPipe<Packet>(LagSettings);
    }

    private void Start()
    {
        //NetworkManager makes itself survive scene loads. Every scene has its own, so let this one go with its scene
        SceneManager.MoveGameObjectToScene(gameObject, SceneManager.GetActiveScene());
    }

    private void OnDestroy()
    {
        Shutdown();
    }

    private void Update()
    {
        if (!IsRunning) return;
        Register();

        //Outgoing messages
        PacketsDue.Clear();
        PipeOut.Drain(Now, PacketsDue);

        //Really send them
        foreach (Packet Packet in PacketsDue)
        {
            Transmit(Packet);
        }

        //Incoming messages
        PacketsDue.Clear();
        PipeIn.Drain(Now, PacketsDue);
        foreach(Packet Packet in PacketsDue)
        {
            Deliver(Packet);
        }

        if(PacketsLocal.Count > 0)
        {
            Packet[] Copy = PacketsLocal.ToArray();
            PacketsLocal.Clear();
            foreach (Packet Packet in Copy)
            {
                Deliver(Packet);
            }
        }

        //ping
        if(IsConnectedClient && !IsServer && Now >= NextPing)
        {
            NextPing = Now + GameConfig.PingInterval;
            SendToServer(GameMsg.Ping, new PacketWriter().Double(Now).ToArray());
        }
    }

    bool Begin(Func<bool> InStartFunc, string InListenAddress)
    {
        if (IsRunning) return false;

        Transport.SetConnectionData(Address, Port, InListenAddress);

        NetworkManager.OnClientConnectedCallback -= Connected;
        NetworkManager.OnClientConnectedCallback += Connected;
        NetworkManager.OnClientDisconnectCallback -= Disconnected;
        NetworkManager.OnClientDisconnectCallback += Disconnected;

        bool bOk = InStartFunc();

        Register();
        return bOk;
    }

    public void Shutdown()
    {
        if(IsRunning)
        {
            NetworkManager.Shutdown();
        }

        bRegistered = false;
        PipeOut.Clear();
        PipeIn.Clear();
        PacketsLocal.Clear();
    }

    public void SetLag(LagSettings InLag)
    {
        LagSettings = InLag;
        PipeIn.Settings = LagSettings;
        PipeOut.Settings = LagSettings;
    }

    public bool StartHost() => Begin(() => NetworkManager.StartHost(), "0.0.0.0");
    public bool StartServer() => Begin(() => NetworkManager.StartServer(), "0.0.0.0");
    public bool StartClient() => Begin(() => NetworkManager.StartClient(), null);

    void Connected(ulong InId)
    {
        Register();
        OnClientConnected?.Invoke(InId);
    }

    void Disconnected(ulong InId)
    {
        OnClientDisconnected?.Invoke(InId);
    }

    void Register()
    {
        if (bRegistered || NetworkManager.CustomMessagingManager == null) return;
        foreach(var name in GameMsg.All)
        {
            NetworkManager.CustomMessagingManager.RegisterNamedMessageHandler(name, (sender, reader) =>
            {
                reader.ReadValueSafe(out int len);
                var data = new byte[len];
                reader.ReadBytesSafe(ref data, len);
                Arrive(new Packet { Name = name, Peer = sender, Data = data });
            });
        }
        bRegistered = true;
    }

    public void Send(string InName, ulong InTo, byte[] InData)
    {
        if (!IsRunning) return;
        if (IsServer && InTo == NetworkManager.LocalClientId)//Host
        {
            PacketsLocal.Add(new Packet { Name = InName, Peer = NetworkManager.ServerClientId, Data = InData });
            return;
        }

        Packet NewPacket = new Packet { Name = InName, Peer = InTo, Data = InData };
    
        if(IsClientOnly && !IsDebugMsg(InName))
        {
            PipeOut.Send(NewPacket, Now);
        }
        else
        {
            Transmit(NewPacket);
        }
    }

    public void SendToServer(string InName, byte[] InData)
    {
        Send(InName, NetworkManager.ServerClientId, InData);
    }

    void Transmit(Packet InPacket)
    {
        FastBufferWriter MessageStream = new FastBufferWriter(InPacket.Data.Length + 8, Unity.Collections.Allocator.Temp);

        MessageStream.WriteValueSafe(InPacket.Data.Length);
        MessageStream.WriteBytesSafe(InPacket.Data);

        NetworkManager.CustomMessagingManager.SendNamedMessage(InPacket.Name, InPacket.Peer, MessageStream, NetworkDelivery.Unreliable);

        MessageStream.Dispose();
    }


    static bool IsDebugMsg(string InMsg) => InMsg.StartsWith("dbg", StringComparison.Ordinal);
    void Arrive(Packet InPacket)
    {
        if(IsClientOnly && !IsDebugMsg(InPacket.Name))
        {
            PipeIn.Send(InPacket, Now);
        }
        else
        {
            Deliver(InPacket);
        }
    }

    void Deliver(Packet InPacket)
    {
        if(InPacket.Name == GameMsg.Ping && IsServer)
        {
            double SentAt = new PacketReader(InPacket.Data).Double();
            Send(GameMsg.Pong, InPacket.Peer, new PacketWriter().Double(SentAt).Double(Now).ToArray());
            return;
        }
        if(InPacket.Name == GameMsg.Pong && !IsServer)
        {
            PacketReader Reader = new PacketReader(InPacket.Data);
            double SentAt = Reader.Double();
            double ServerTime = Reader.Double();
            Clock.AddSample(SentAt, ServerTime, Now);
            return;
        }
        OnMessageReceived?.Invoke(InPacket.Peer, InPacket.Name, InPacket.Data);
    }
}

public sealed class PacketReader
{
    readonly byte[] Data;
    int Pos;

    public PacketReader(byte[] InData)
    {
        Data = InData;
        Pos = 0;
    }

    public int Int() => BitConverter.ToInt32(Data, Advance(4));

    public float Float() => BitConverter.ToSingle(Data, Advance(4));

    public double Double() => BitConverter.ToDouble(Data, Advance(8));

    public bool Bool() => Data[Advance(1)] != 0;
    public sbyte SByte() => unchecked((sbyte)Data[Advance(1)]);
    public Vector2 Vec() { float x = Float(); float y = Float(); return new Vector2(x, y); }

    int Advance(int InByte)
    {
        int At = Pos;
        Pos += InByte;
        return At;
    }
}

class PacketWriter
{
    FastBufferWriter Writer = new FastBufferWriter(64, Allocator.Temp, 64 * 1024);

    public PacketWriter Int(int InValue)
    {
        Writer.WriteValueSafe(InValue);
        return this;
    }

    public PacketWriter Float(float InValue)
    {
        Writer.WriteValueSafe(InValue);
        return this;
    }

    public PacketWriter Double(double InValue)
    {
        Writer.WriteValueSafe(InValue);
        return this;
    }

    public PacketWriter Bool(bool InValue)
    {
        Writer.WriteValueSafe(InValue);
        return this;
    }

    public PacketWriter SByte(sbyte InValue)
    {
        Writer.WriteValueSafe(InValue);
        return this;
    }

    public PacketWriter Vec(Vector2 InValue)
    {
        Writer.WriteValueSafe(InValue);
        return this;
    }

    public byte[] ToArray()
    {
        byte[] bytes = Writer.ToArray();
        Writer.Dispose();
        return bytes;
    }
}