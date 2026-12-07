using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;

public sealed class GameSession : MonoBehaviour
{
    public GameNet Net;
    public CharacterPalette Palette = new();
    public GameFeatures Features = new();
    public GameObject BeltVisual; //Hidden while the belt is switched off

    const float Dt = GameConfig.TickDt;

    public const ushort PlayerIdBase = 1000;

    //World
    GameWorld ServerWorld;     //With the server-only belt, if the scene has one
    GameWorld ServerWorldCalm; //The same without it (when the belt is switched off)
    GameWorld ClientWorld;     //What the client knows: never the server-only belt

    //Server side
    sealed class PlayerState
    {
        public ulong ClientId;
        public ServerPlayer ServerPlayer;
        public HitboxHistory HitboxHistory;
        public CharacterBody Body;
    }

    readonly Dictionary<ulong, PlayerState> Players = new();
    readonly List<MoveState> BotStates = new();
    readonly List<HitboxHistory> BotHistories = new();
    readonly List<CharacterBody> BotBodies = new();
    readonly FixedStepper ServerStep = new();
    int ServerSeq;

    public int PlayerCount => Players.Count;
    public bool HadPlayers { get; private set; }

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
    public bool ClientReady { get; private set; }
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
    bool bScriptActive;
    Vector2 ScriptDirection;

    //Shooting
    ShotLine ShotLine;
    CharacterRing ShotSeen;
    CharacterRing ShotRewound;

    float ShotShowUntil;
    int Shots, Hits, LocalHits;
    string LastShot = "";

    private void Awake()
    {
        ServerWorld = BuildWorld(Features);
        ServerWorldCalm = ServerWorld.ClientView();
        ClientWorld = ServerWorld.ClientView();
    }

    //The server-only belt: 4 m wide, pushes north at 4 m/s
    public static readonly Rect BeltArea = new Rect(-2f, -9f, 4f, 12f);
    public static readonly Vector2 BeltPush = new Vector2(0f, 4f);

    //The level for a feature set. The scene builder draws the same walls and belt from this function
    public static GameWorld BuildWorld(GameFeatures InFeatures)
    {
        GameWorld World = new GameWorld();
        World.Walls.Add(new Rect(-4f, 5f, 1.5f, 1.5f));
        World.Walls.Add(new Rect(9.5f, -6.5f, 1.5f, 1.5f));
        if (InFeatures.ServerOnlyBelt)
        {
            World.Belts.Add(new Belt { Area = BeltArea, Push = BeltPush, ServerOnly = true });
        }
        return World;
    }

    public void OnNetworkStarted()
    {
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

    void HandleClientConnected(ulong InId)
    {
        if (Net.IsServer && !Players.ContainsKey(InId) && !(!Net.IsHost && InId == Net.LocalId))
        {
            MoveState Start = new MoveState(Features.Spawn + new Vector2(0f, 2.5f * Players.Count), Vector2.zero);
            PlayerState PS = new PlayerState
            {
                ClientId = InId,
                ServerPlayer = new ServerPlayer(ServerWorld, Start)
                {
                    TargetBuffer = Features.JitterBufferTicks,
                    CatchUpSlack = Features.CatchUpSlack
                },
                HitboxHistory = new HitboxHistory(PlayerIdBase + (int)InId)
            };
            if (!Net.IsHost)
            {
                PS.Body = CharacterBody.Create("Server Player" + InId, PrimitiveType.Cylinder, Palette.Player, GameConfig.BodyRadius, null);
            }
            Players[InId] = PS;
            HadPlayers = true;
        }

        if ((Net.IsClientOnly || Net.IsHost) && InId == Net.LocalId) StartClientSide();
    }

    void HandleClientDisconnected(ulong InId)
    {
        if (!Players.TryGetValue(InId, out var Player)) return;
        if (Player.Body != null)
        {
            Destroy(Player.Body.gameObject);
        }
        Players.Remove(InId);
    }

    void StartClientSide()
    {
        if (ClientReady) return;
        ClientReady = true;

        Predictor = new Predictor(ClientWorld, new MoveState(Features.Spawn, Vector2.zero));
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
        if (BeltVisual != null && BeltVisual.activeSelf != Features.ServerOnlyBelt)
        {
            BeltVisual.SetActive(Features.ServerOnlyBelt);
        }

        if (Net == null || !Net.IsRunning) return;
        double Delta = Time.unscaledDeltaTime;

        if (Net.IsServer)
        {
            for (int n = ServerStep.Advance(Delta); n > 0; n--)
            {
                ServerTick();
            }
            DrawServer();
        }

        if (ClientReady)
        {
            for (int n = ClientStep.Advance(Delta); n > 0; n--)
            {
                ClientTick();
            }
            DrawClient((float)Math.Min(Delta, ClientStep.MaxFrame));
        }

        if (ShotLine != null && Time.unscaledTime > ShotShowUntil)
        {
            ShotLine.SetVisible(false);
            ShotSeen?.SetVisible(false);
            ShotRewound?.SetVisible(false);
        }
    }

    private void ServerTick()
    {
        ServerSeq++;
        double Now = Net.Now;

        foreach (var Player in Players.Values)
        {
            Player.ServerPlayer.World = Features.ServerOnlyBelt ? ServerWorld : ServerWorldCalm;
            Player.ServerPlayer.TargetBuffer = Features.JitterBufferTicks;
            Player.ServerPlayer.CatchUpSlack = Features.CatchUpSlack;
            Player.ServerPlayer.Tick(Dt);
            Player.HitboxHistory.Record(Now, Player.ServerPlayer.CurrentState.Pos);
        }

        for (int i = 0; i < Features.Bots.Count; i++)
        {
            BotStates[i] = Features.Bots[i].At(Now);
            BotHistories[i].Record(Now, BotStates[i].Pos);
        }

        if (ServerSeq % Mathf.Max(1, Features.TicksPerSnapshot) == 0)
        {
            SendSnapshots(Now);
        }
        SendTruth(Now);
    }

    void SendSnapshots(double InNow)
    {
        foreach (var Player in Players.Values)
        {
            PacketWriter Writer = new PacketWriter()
                                    .Double(InNow)
                                    .Int(Player.ServerPlayer.LastProcessedSeq)
                                    .Vec(Player.ServerPlayer.CurrentState.Pos)
                                    .Vec(Player.ServerPlayer.CurrentState.Vel);
            //everyone else
            int Count = BotStates.Count + Players.Count - 1;
            Writer.Int(Count);
            for (int i = 0; i < BotStates.Count; i++)
            {
                Writer.Int(i).Vec(BotStates[i].Pos).Vec(BotStates[i].Vel);
            }

            foreach (var Other in Players.Values)
            {
                if (Other != Player)
                {
                    Writer.Int(PlayerIdBase + (int)Other.ClientId).Vec(Other.ServerPlayer.CurrentState.Pos).Vec(Other.ServerPlayer.CurrentState.Vel);
                }
            }

            Net.Send(GameMsg.State, Player.ClientId, Writer.ToArray());
        }
    }

    void SendTruth(double InNow)
    {
        foreach (var Player in Players.Values)
        {
            if(Net.IsHost && Player.ClientId == Net.LocalId)
            {
                continue;
            }

            PacketWriter writer = new PacketWriter().Double(InNow).Vec(Player.ServerPlayer.CurrentState.Pos).Int(BotStates.Count);
            foreach (var Bot in BotStates)
            {
                writer.Vec(Bot.Pos);
            }
            Net.Send(GameMsg.Truth, Player.ClientId, writer.ToArray());
        }
    }

    void HandleMessage(ulong InSender, string InName, byte[] InData)
    {
        switch (InName)
        {
            case GameMsg.Input when Net.IsServer: ServerOnInput(InSender, InData); break;
            case GameMsg.Shot when Net.IsServer: ServerOnShot(InSender, InData); break;
            case GameMsg.Config when Net.IsServer: ServerOnConfig(InData); break;
            case GameMsg.State when ClientReady: ClientOnState(InData); break;
            case GameMsg.ShotResult when ClientReady: ClientOnShotResult(InData); break;
            case GameMsg.Truth when ClientReady: ClientOnTruth(InData); break;
        }
    }

    void ServerOnInput(ulong InSender, byte[] InData)
    {
        if(!Players.TryGetValue(InSender, out var Player))
        {
            return;
        }

        PacketReader Reader = new PacketReader(InData);
        int Count = Reader.Int();
        for(int i = 0; i < Count; i++)
        {
            Player.ServerPlayer.ReceiveInput(new InputCmd
            {
                Seq = Reader.Int(),
                X = Reader.SByte(),
                Y = Reader.SByte(),
            });
        }
    }

    void ServerOnShot(ulong InSender, byte[] InData)
    {
        if(!Players.TryGetValue(InSender, out var Player))
        {
            return;
        }

        PacketReader Reader = new PacketReader(InData);
        Vector2 Origin = Reader.Vec();
        Vector2 Direction = Reader.Vec();
        double ViewTime = Reader.Double();
        double Now = Net.Now;

        //Trust the client's origin only if it is near where the server has the shooter
        if ((Origin - Player.ServerPlayer.CurrentState.Pos).magnitude > 3.0f)
        {
            Origin = Player.ServerPlayer.CurrentState.Pos;
        }

        List<HitboxHistory> Targets = new List<HitboxHistory>(BotHistories);
        foreach(var Other in Players.Values)
        {
            if(Other != Player)
            {
                Targets.Add(Other.HitboxHistory);
            }
        }

        ShotResult Result = LagCompensator.Resolve(Origin, Direction, 40.0f, Targets, GameConfig.BodyRadius, PlayerIdBase + (int)InSender,
            Now, ViewTime, Features.LagCompensation, Features.MaxRewindMs / 1000.0f);

        Net.Send(GameMsg.ShotResult, InSender, new PacketWriter().Bool(Result.Hit).Int(Result.TargetId).Double(Result.RewindAmount)
            .Bool(Result.Clamped).Vec(Result.TargetPos).ToArray());

        //Debug
        if(ShotLine != null && !Net.IsHost)
        {
            ShotLine.Set(Origin, Origin + Direction.normalized * 40.0f);
            ShotLine.SetColor(Result.Hit ? CharacterPalette.Hit : CharacterPalette.Miss);
            ShotLine.SetVisible(true);
            ShotRewound.SetPos(Result.TargetPos);
            ShotRewound.SetVisible(Result.TargetId >= 0);
            ShotShowUntil = Time.unscaledTime + 3.0f;
        }
    }

    void DrawServer()
    {
        if(Net.IsHost)
        {
            return;
        }

        for(int i = 0; i < BotBodies.Count && i < BotStates.Count; i++)
        {
            BotBodies[i].SetPos(BotStates[i].Pos);
        }

        foreach(var Player in Players.Values)
        {
            if(Player.Body != null)
            {
                Player.Body.SetPos(Player.ServerPlayer.CurrentState.Pos);
            }
        }
    }

    Vector2 SampleDirection()
    {
        if (bScriptActive) return ScriptDirection;
        var Kb = Keyboard.current;
        if (Kb == null) return Vector2.zero;
        Vector2 Direction = Vector2.zero;
        if (Kb.wKey.isPressed || Kb.upArrowKey.isPressed) Direction.y += 1;
        if (Kb.sKey.isPressed || Kb.downArrowKey.isPressed) Direction.y -= 1;
        if (Kb.aKey.isPressed || Kb.leftArrowKey.isPressed) Direction.x -= 1;
        if (Kb.dKey.isPressed || Kb.rightArrowKey.isPressed) Direction.x += 1;
        return Direction.normalized;
    }

    void ClientTick()
    {
        Predictor.Predict = Features.Predict;
        Predictor.Reconcile = Features.Reconcile;
        Predictor.Smooth = Features.Smooth;

        InputCmd Input = InputCmd.Make(ClientSeq++, SampleDirection());
        Predictor.ApplyLocalInput(Input);
        RecentInputs.Add(Input);

        if (RecentInputs.Count > 8) RecentInputs.RemoveAt(0);

        int InputNum = Mathf.Clamp(Features.InputRedundancy, 1, RecentInputs.Count);
        PacketWriter Writer = new PacketWriter().Int(InputNum);
        for(int i = RecentInputs.Count - InputNum; i < RecentInputs.Count; i++)
        {
            Writer.Int(RecentInputs[i].Seq).SByte(RecentInputs[i].X).SByte(RecentInputs[i].Y);
        }
        Net.SendToServer(GameMsg.Input, Writer.ToArray());
    }

    void ClientOnState(byte[] InData)
    {
        PacketReader Reader = new PacketReader(InData);
        double ServerTime = Reader.Double();
        int Ack = Reader.Int();
        MoveState OwnerState = new MoveState(Reader.Vec(), Reader.Vec());

        if(ServerTime > LastSnapTime)
        {
            LastSnapTime = ServerTime;
        }

        Predictor.OnServerState(OwnerState, Ack);

        double ServerNow = Net.ServerNow;
        int Count = Reader.Int();

        for(int i = 0; i < Count; i++)
        {
            int Id = Reader.Int();
            Snapshot Snapshot = new Snapshot(ServerTime, Reader.Vec(), Reader.Vec());
            if(!RemoteEntities.TryGetValue(Id, out var Remote))
            {
                Remote = CreateRemote(Id);
            }

            Remote.Interpolator.Add(Snapshot);
            Remote.Extrapolator.Add(Snapshot, ServerNow);

            if(Snapshot.Time >= Remote.Last.Time)
            {
                //The newest, for Raw mode
                Remote.Last = Snapshot;
            }
            Remote.LastSeen = Time.unscaledTime;

            if(Id == 0 && Features.ShowSnapshotDots && Features.ShowGhosts)
            {
                Dots.Add(Snapshot.Pos);
            }
        }
    }

    static string Name(int InId) => InId >= PlayerIdBase ? "Player " + (InId - PlayerIdBase) : "Bot " + InId;

    RemoteEntity CreateRemote(int InId)
    {
        bool bIsPlayer = InId >= PlayerIdBase;
        RemoteEntity NewRE = new RemoteEntity
        {
            Id = InId,
            Body = CharacterBody.Create(Name(InId), bIsPlayer ? PrimitiveType.Cylinder : PrimitiveType.Sphere, bIsPlayer ? Palette.OtherPlayer : Palette.Bot, GameConfig.BodyRadius, null),
            Alt = CharacterRing.Create("Alt " + InId, Palette.Line, CharacterPalette.GhostAlt, GameConfig.BodyRadius + 0.08f, 0.07f, null),
            Truth = CharacterRing.Create("Truth " + InId, Palette.Line, CharacterPalette.GhostTruth, GameConfig.BodyRadius + 0.2f, 0.04f, null),
        };
        RemoteEntities[InId] = NewRE;
        return NewRE;
    }

    void ClientOnTruth(byte[] InData)
    {
        PacketReader Reader = new PacketReader(InData);
        TruthServerTime = Reader.Double();
        TruthArriveAt = Net.Now;
        MeTruthPos = Reader.Vec();
        int Count = Reader.Int();
        for (int i = 0; i < Count; i++)
        {
            Vector2 Pos = Reader.Vec();
            if (RemoteEntities.TryGetValue(i, out var Remote))
            {
                Remote.TruthPos = Pos;
            }
        }
    }

    double InterpTime => Net.ArrivalServerTime - Features.InterpDelayMs / 1000.0f;

    public double RemoteViewTime =>
        Features.Remote == RemoteMode.Extrapolate ? Net.ServerNow :
        Features.Remote == RemoteMode.Raw ? LastSnapTime :
        InterpTime;

    void DrawClient(float InFrameDt)
    {
        Predictor.Fade(InFrameDt);
        Me.SetPos(Predictor.DisplayPos(ClientStep.Alpha));

        bool bShowGhost = Features.ShowGhosts;
        MeServer.SetPos(Predictor.LastServerState.Pos);
        MeServer.SetVisible(bShowGhost && Predictor.LastAckSeq >= 0);

        MeTruth.SetPos(MeTruthPos);
        MeTruth.SetVisible(bShowGhost && !double.IsNaN(TruthServerTime));
        if(!bShowGhost || !Features.ShowSnapshotDots)
        {
            Dots.Hide();
        }

        double interpTime = InterpTime;
        double now = Net.ServerNow;

        foreach(var remoteEntity in RemoteEntities.Values)
        {
            remoteEntity.Extrapolator.Blend = Features.ExtrapBlend;
            remoteEntity.Extrapolator.MaxExtrapolation = Features.MaxExtrapolationMs / 1000.0f;

            Vector2 Interp = remoteEntity.Interpolator.Sample(interpTime);
            Vector2 Extrap = remoteEntity.Extrapolator.Sample(now);
            Vector2 Shown, Alt;

            switch(Features.Remote)
            {
                case RemoteMode.Raw: Shown = remoteEntity.Last.Pos; Alt = Interp; break;
                case RemoteMode.Extrapolate: Shown = Extrap; Alt = Interp; break;
                default: Shown = Interp; Alt = Extrap; break;
            }

            remoteEntity.Shown = Shown;
            remoteEntity.Body.SetPos(Shown);
            bool bStale = Time.unscaledTime - remoteEntity.LastSeen > 1.0f;
            remoteEntity.Body.SetVisible(!bStale);
            remoteEntity.Alt.SetPos(Alt);
            remoteEntity.Alt.SetVisible(bShowGhost && Features.ShowAltRemote && !bStale);
            remoteEntity.Truth.SetPos(remoteEntity.TruthPos);
            remoteEntity.Truth.SetVisible(bShowGhost && !remoteEntity.IsPlayer && !bStale && !double.IsNaN(TruthServerTime));
        }

        if(Features.AllowShooting)
        {
            HandleShootInput();
        }
    }

    void HandleShootInput()
    {
        var mouse = Mouse.current;
        var keyboard = Keyboard.current;

        if(mouse != null && mouse.leftButton.wasPressedThisFrame && !GameUI.IsPointerOver && TryMouseOnFloor(out var aim))
        {
            Shoot(aim);
        }
        else if(keyboard != null && keyboard.spaceKey.wasPressedThisFrame && TryNearestRemote(out aim))
        {
            Shoot(aim);
        }
    }

    static bool TryMouseOnFloor(out Vector2 OutPoint)
    {
        OutPoint = default;
        var Cam = Camera.main;
        if(Cam == null || Mouse.current == null)
        {
            return false;
        }
        var Ray = Cam.ScreenPointToRay(Mouse.current.position.ReadValue());
        if (Mathf.Abs(Ray.direction.y) < 1e-4f)
        {
            return false;
        }

        float t = -Ray.origin.y / Ray.direction.y;
        if (t < 0) return false;

        OutPoint = VectorFloor.To2(Ray.origin + Ray.direction * t);
        return true;
    }

    bool TryNearestRemote(out Vector2 OutPoint)
    {
        OutPoint = default;
        float Best = float.MaxValue;
        Vector2 Me = Predictor.CurrentState.Pos;
        foreach(var remoteEntity in RemoteEntities.Values)
        {
            float distance = (remoteEntity.Shown - Me).sqrMagnitude;
            if(distance < Best)
            {
                Best = distance;
                OutPoint = remoteEntity.Shown;
            }
        }
        return Best < float.MaxValue;
    }

    void Shoot(Vector2 InAim)
    {
        if (!ClientReady) return;
        Vector2 Origin = Predictor.CurrentState.Pos;
        Vector2 Direction = InAim - Origin;

        if (Direction.sqrMagnitude < 1e-6f) return;

        Net.SendToServer(GameMsg.Shot, new PacketWriter().Vec(Origin).Vec(Direction).Double(RemoteViewTime).ToArray());

        bool localHit = false;
        foreach(var remoteEntity in RemoteEntities.Values)
        {
            if(LagCompensator.RayCircle(Origin, Direction.normalized, remoteEntity.Shown, GameConfig.BodyRadius, out _))
            {
                localHit = true;
            }
        }
        if (localHit)
        {
            LocalHits++;
        }

        ShotLine.Set(Origin, Origin + Direction.normalized * 40.0f);
        ShotLine.SetColor(localHit ? CharacterPalette.Hit : CharacterPalette.GhostTruth);
        ShotLine.SetVisible(true);
        ShotSeen.SetPos(InAim);
        ShotSeen.SetVisible(localHit);
        ShotRewound.SetVisible(false);
        ShotShowUntil = Time.unscaledTime + 3.0f;
    }

    void ClientOnShotResult(byte[] InData)
    {
        PacketReader Reader = new PacketReader(InData);
        bool bHit = Reader.Bool();
        int Target = Reader.Int();
        double Rewind = Reader.Double();
        bool Clamped = Reader.Bool();
        Vector2 Tested = Reader.Vec();
        Shots++;
        if(bHit)
        {
            Hits++;
        }
        ShotRewound.SetPos(Tested);
        ShotRewound.SetVisible(Target >= 0);
    }

    //Settings that live on the server. Changing one on a client forwards it there
    static readonly HashSet<string> ServerCommands = new() { "buffer", "slack", "belt", "lagcomp", "rewind", "resetstats" };

    //A client sends the server-side settings of its scene once it connects
    private void ForwardServerSettings()
    {
        RunCommand("buffer", new[] { Features.JitterBufferTicks.ToString() }, out _);
        RunCommand("slack", new[] { Features.CatchUpSlack.ToString() }, out _);
        RunCommand("belt", new[] { Features.ServerOnlyBelt ? "on" : "off" }, out _);
        RunCommand("lagcomp", new[] { Features.LagCompensation ? "on" : "off" }, out _);
        RunCommand("rewind", new[] { Features.MaxRewindMs.ToString(CultureInfo.InvariantCulture) }, out _);
    }

    void ServerOnConfig(byte[] InData)
    {
        string[] Parts = Encoding.UTF8.GetString(InData).Split(' ');
        RunCommand(Parts[0], Parts[1..], out _, false);
    }

    static string OnOff(bool bIn) => bIn ? "ON" : "off";

    //No argument toggles
    static bool ParseOn(string[] InArgs, bool bInCurrent) =>
        InArgs.Length == 0 ? !bInCurrent : InArgs[0] == "on" || InArgs[0] == "1" || InArgs[0] == "true";

    static float Arg(string[] InArgs, int InIndex, float InFallback) =>
        InArgs.Length > InIndex && float.TryParse(InArgs[InIndex], NumberStyles.Float, CultureInfo.InvariantCulture, out float Value) ? Value : InFallback;

    public bool RunCommand(string InCmd, string[] InArgs, out string OutResult, bool bInForward = true)
    {
        OutResult = null;
        if (bInForward && Net.IsClientOnly && ServerCommands.Contains(InCmd))
        {
            string Line = InArgs.Length > 0 ? InCmd + " " + string.Join(" ", InArgs) : InCmd;
            Net.SendToServer(GameMsg.Config, Encoding.UTF8.GetBytes(Line));
        }

        GameFeatures F = Features;
        switch (InCmd)
        {
            case "predict": F.Predict = ParseOn(InArgs, F.Predict); OutResult = "prediction " + OnOff(F.Predict); break;
            case "reconcile": F.Reconcile = ParseOn(InArgs, F.Reconcile); OutResult = "reconciliation " + OnOff(F.Reconcile); break;
            case "smooth": F.Smooth = ParseOn(InArgs, F.Smooth); OutResult = "smoothing " + OnOff(F.Smooth); break;
            case "belt": F.ServerOnlyBelt = ParseOn(InArgs, F.ServerOnlyBelt); OutResult = "server-only belt " + OnOff(F.ServerOnlyBelt); break;
            case "ghosts": F.ShowGhosts = ParseOn(InArgs, F.ShowGhosts); OutResult = "rings " + OnOff(F.ShowGhosts); break;
            case "alt": F.ShowAltRemote = ParseOn(InArgs, F.ShowAltRemote); OutResult = "orange comparison ring " + OnOff(F.ShowAltRemote); break;
            case "dots": F.ShowSnapshotDots = ParseOn(InArgs, F.ShowSnapshotDots); OutResult = "snapshot dots " + OnOff(F.ShowSnapshotDots); break;
            case "blend": F.ExtrapBlend = ParseOn(InArgs, F.ExtrapBlend); OutResult = "projective velocity blending " + OnOff(F.ExtrapBlend); break;
            case "lagcomp": F.LagCompensation = ParseOn(InArgs, F.LagCompensation); OutResult = "lag compensation " + OnOff(F.LagCompensation); break;
            case "remote":
                if (InArgs.Length > 0)
                {
                    if (Enum.TryParse(InArgs[0], true, out RemoteMode Mode)) F.Remote = Mode;
                    else if (InArgs[0].StartsWith("interp")) F.Remote = RemoteMode.Interpolate;
                    else if (InArgs[0].StartsWith("extrap")) F.Remote = RemoteMode.Extrapolate;
                }
                OutResult = "remote entities: " + F.Remote;
                break;
            case "delay": F.InterpDelayMs = Mathf.Clamp(Arg(InArgs, 0, F.InterpDelayMs), 0f, 500f); OutResult = $"interpolation delay {F.InterpDelayMs:F0} ms"; break;
            case "maxextrap": F.MaxExtrapolationMs = Mathf.Clamp(Arg(InArgs, 0, F.MaxExtrapolationMs), 0f, 2000f); OutResult = $"max extrapolation {F.MaxExtrapolationMs:F0} ms"; break;
            case "buffer": F.JitterBufferTicks = Mathf.Clamp((int)Arg(InArgs, 0, F.JitterBufferTicks), 1, 8); OutResult = $"server input buffer target {F.JitterBufferTicks} input(s)"; break;
            case "slack": F.CatchUpSlack = Mathf.Clamp((int)Arg(InArgs, 0, F.CatchUpSlack), 0, 8); OutResult = $"catch-up slack {F.CatchUpSlack}"; break;
            case "redundancy": F.InputRedundancy = Mathf.Clamp((int)Arg(InArgs, 0, F.InputRedundancy), 1, 5); OutResult = $"each packet carries the last {F.InputRedundancy} inputs"; break;
            case "rewind": F.MaxRewindMs = Mathf.Clamp(Arg(InArgs, 0, F.MaxRewindMs), 0f, 2000f); OutResult = $"max rewind {F.MaxRewindMs:F0} ms"; break;
            case "move":
                bScriptActive = true;
                ScriptDirection = new Vector2(Arg(InArgs, 0, 0f), Arg(InArgs, 1, 0f));
                OutResult = $"walking ({ScriptDirection.x:F1}, {ScriptDirection.y:F1})";
                break;
            case "stop": bScriptActive = true; ScriptDirection = Vector2.zero; OutResult = "standing still"; break;
            case "keys": bScriptActive = false; OutResult = "keyboard control"; break;
            case "shoot":
                if (InArgs.Length >= 2) Shoot(new Vector2(Arg(InArgs, 0, 0f), Arg(InArgs, 1, 0f)));
                else if (ClientReady && TryNearestRemote(out var Aim)) Shoot(Aim);
                OutResult = "shot fired";
                break;
            case "resetstats":
                Shots = Hits = LocalHits = 0;
                foreach (var Player in Players.Values)
                {
                    Player.ServerPlayer.ResetStats();
                }
                OutResult = "stats reset";
                break;
            default: return false;
        }
        return true;
    }
}
