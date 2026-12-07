using System;
using System.Collections.Generic;
using TMPro.EditorUtilities;
using UnityEngine;

public sealed class GameSession : MonoBehaviour
{
    public GameNet Net;
    public CharacterPalette Palette = new();
    public GameFeatures Features = new();

    const float Dt = GameConfig.TickDt;

    public const ushort PlayerIdBase = 1000;
    
    //Server side
    sealed class PlayerState
    {
        public ulong ClientId;
        public ServerPlayer Player;
        public HitboxHistory HitboxHistory;
        public CharacterBody Body;
    }

    readonly Dictionary<ulong, PlayerState> Players = new();
    readonly List<MoveState> BotStates = new();
    readonly List<HitboxHistory> BotHistories = new();
    readonly List<CharacterBody> BotBodies = new();
    readonly FixedStepper ServerStep = new();
    int ServerSeq;

    //Client side
    sealed class RemoteEntity
    {
        public int Id;
        public readonly Interpolator Interpolator = new();
        public readonly Extrapolator Extrapolator = new();
        public CharacterBody Body;
        public CharacterRing Alt;
        public CharacterRing Truth;
        public Snapshot Last;
        public Vector2 Shown;
        public Vector2 TruthPos;
        public float LastSeen;

        public bool IsPlayer => Id >= PlayerIdBase;
    }

    Predictor Predictor;
    bool ClientReady;
    int ClientSeq;
    readonly FixedStepper ClientStep = new();
    readonly List<InputCmd> RecentInputs = new();
    readonly Dictionary<int, RemoteEntity> RemoteEntities = new();
    CharacterBody Me;
    CharacterRing MeServer;
    CharacterRing MeTruth;
    Vector2 MeTruthPos;
    DotTrail Dots;
    double LastSnapTime = double.NegativeInfinity;

    double TruthServerTime = double.NaN;
    double TruthArriveAt;

    //Input

    //Shooting
    ShotLine ShotLine;
    CharacterRing ShotSeen;
    CharacterRing ShotRewound;

    float ShotShowUntil;
    int Shots, Hits, LocalHits;
    string LastShot = "";

    public void OnNetworkStarted()
    {
        Net.SetLag(new LagSettings(Features.StartRttMs, Features.StartJitterMs, Features.StartLossPercent));
        Net.OnMessageReceived -= HandleMessage;
        Net.OnMessageReceived += HandleMessage;

        Net.OnClientConnected -= HandleClientConnected;
        Net.OnClientConnected += HandleClientConnected;

        Net.OnClientDisconnected -= HandleClientDisconnected;
        Net.OnClientDisconnected += HandleClientDisconnected;

        if (Net.IsServer)
        {
            for (int i = 0; i < Features.Bots.Count; i++)
            {
                BotHistories.Add(new HitboxHistory(i));
                BotStates.Add(Features.Bots[i].At(0));
                if (!Net.IsHost)
                {
                    BotBodies.Add(CharacterBody.Create("Server Bot " + i, PrimitiveType.Sphere, Palette.Bot, GameConfig.BodyRadius, null));
                }
            }
        }

        if (Net.IsServer && !Net.IsHost)
        {
            ShotLine = ShotLine.Create("Shot", Palette.Line, CharacterPalette.Miss, 0.06f, null);
            ShotRewound = CharacterRing.Create("Rewound Hitbox", Palette.Line, CharacterPalette.Rewound, GameConfig.BodyRadius, 0.08f, null);
            ShotRewound.SetVisible(false);
        }

        //NGO raise the host's own "client connected" inside StartHost(), before this method runs. Replay it.
        if (Net.IsHost) HandleClientConnected(Net.LocalId);
    }


    void HandleMessage(ulong InSender, string InName, byte[] InData)
    {

    }

    void HandleClientConnected(ulong InId)
    {
        if(Net.IsServer && !Players.ContainsKey(InId) && !(!Net.IsHost && InId == Net.LocalId))
        {
            MoveState Start = new MoveState(Features.Spawn + new Vector2(0f, 2.5f + Players.Count), Vector2.zero);
            PlayerState PS = new PlayerState
            {
                ClientId = InId,
                Player = new ServerPlayer(Start)
                {
                    TargetBuffer = Features.JitterBufferTicks,
                    CatchUpSlack = Features.CatchUpSlack
                },
                HitboxHistory = new HitboxHistory(PlayerIdBase + (int)InId)
            };
            if(!Net.IsHost)
            {
                PS.Body = CharacterBody.Create("Server Player" + InId, PrimitiveType.Cylinder, Palette.Player, GameConfig.BodyRadius, null);
            }
            Players[InId] = PS;
        }

        if ((Net.IsClientOnly || Net.IsHost) && InId == Net.LocalId) StartClientSide(); 
    }

    void HandleClientDisconnected(ulong InId)
    {
        if (!Players.TryGetValue(InId, out var Player)) return;
        if(Player.Body != null)
        {
            Destroy(Player.Body.gameObject);
        }
        Players.Remove(InId);
    }

    void StartClientSide()
    {
        if (ClientReady) return;
        ClientReady = true;

        Predictor = new Predictor(new MoveState(Features.Spawn, Vector2.zero));
        Me = CharacterBody.Create("Me", PrimitiveType.Cylinder, Palette.Player, GameConfig.BodyRadius, null);
        MeServer = CharacterRing.Create("Me - Last Server State", Palette.Line, CharacterPalette.GhostServer, GameConfig.BodyRadius + 0.1f, 0.07f, null);
        MeTruth = CharacterRing.Create("Me - Server Now (Debug)", Palette.Line, CharacterPalette.GhostTruth, GameConfig.BodyRadius + 0.22f, 0.04f, null);
        Dots = new DotTrail(8, Palette.Line, null);
        ShotLine = ShotLine.Create("Shot", Palette.Line, CharacterPalette.Hit, 0.05f, null);
        ShotSeen = CharacterRing.Create("Shot Seen", Palette.Line, CharacterPalette.Hit, GameConfig.BodyRadius + 0.05f, 0.05f, null);
        ShotRewound = CharacterRing.Create("Shot Rewound", Palette.Line, CharacterPalette.Rewound, GameConfig.BodyRadius, 0.08f, null);
        ShotSeen.SetVisible(false);
        ShotRewound.SetVisible(false);

        if (Net.IsClientOnly) ForwardServerSettings();
    }

    private void Update()
    {
        if (Net == null || !Net.IsRunning) return;
        double Delta = Time.unscaledDeltaTime;

        if(Net.IsServer)
        {
            for(int n = ServerStep.Advance(Delta); n > 0; n--)
            {
                ServerTick();
            }
            DrawServer();
        }

        if(ClientReady)
        {
            for(int n = ClientStep.Advance(Delta); n > 0; n--)
            {
                ClientTick();
            }
            DrawClient((float)Math.Min(Delta, ClientStep.MaxFrame));
        }

        if(ShotLine != null && Time.unscaledTime > ShotShowUntil)
        {
            ShotLine.SetVisible(false);
            ShotSeen?.SetVisible(false);
            ShotRewound?.SetVisible(false);
        }
    }

    private void DrawClient(float v)
    {
        throw new NotImplementedException();
    }

    private void ClientTick()
    {
        throw new NotImplementedException();
    }

    private void DrawServer()
    {
        throw new NotImplementedException();
    }

    private void ServerTick()
    {
        throw new NotImplementedException();
    }

    private void ForwardServerSettings()
    {
        throw new NotImplementedException();
    }
}
