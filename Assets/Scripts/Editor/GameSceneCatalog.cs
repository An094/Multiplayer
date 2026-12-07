using System.Collections.Generic;
using UnityEngine;

/// <summary>Everything the build script needs to make one scene: the title, the switches, the camera, the demo.</summary>
public sealed class GameSceneInfo
{
    public string Id;       // "05"
    public string File;     // "05_Reconciliation"
    public string Title;
    public string[] Options; // the options its panel shows (GameUI)
    public GameFeatures Features;
    public float[] Camera = { 0f, -1f, 26f, 60f, 0f }; // focus x, z, distance, pitch, yaw
    public List<GameDemoStep> Demo = new List<GameDemoStep>();
    public List<(Vector2 pos, string text)> Labels = new List<(Vector2, string)>();
}

/// <summary>The seven scenes, numbered like the docs they follow (02–08).</summary>
public static class GameSceneCatalog
{
    // A demo step on the client: wait this many seconds, run a command (as if typed in the ` box), then
    // optionally take a screenshot. E.g. C(0.5f, "move 1 0") walks right; C(1.2f, "", "02-moving") waits, then shoots.
    static GameDemoStep C(float wait, string cmd, string shot = "") => new GameDemoStep("client", wait, cmd, shot);


    public static List<GameSceneInfo> All()
    {
        var list = new List<GameSceneInfo>();

        // ------------------------------------------------------------ 02
        list.Add(new GameSceneInfo
        {
            Id = "02", File = "02_Latency",
            Title = "02 · Latency, jitter and loss",
            Options = new[] { "predict", "ghosts" },
            Features = new GameFeatures
            {
                StartRttMs = 200f, Predict = false, Remote = RemoteMode.Raw, Spawn = new Vector2(-9f, -3f),
                Bots = { new BotPath(BotKind.Circle, new Vector2(5f, 2f), 3.5f, 5f) },
            },
            Camera = new[] { -1f, -1.5f, 25f, 58f, 0f },
            Demo =
            {
                C(0.5f, "move 1 0"), C(0.1f, "", "02-pressed"),
                C(1.2f, "", "02-moving"),
                C(0, "move -1 0"), C(0, "jitter 60"), C(2f, "", "02-jitter"),
                C(0, "jitter 0"), C(0, "loss 25"), C(0, "move 1 0"), C(0, "reset"), C(2.5f, "", "02-loss"),
                C(0, "stop"),
            },
        });

        // ------------------------------------------------------------ 03
        list.Add(new GameSceneInfo
        {
            Id = "03", File = "03_ClockSync",
            Title = "03 · Ticks, time and clock sync",
            Options = new[] { "buffer", "slack", "redundancy", "ghosts" },
            Features = new GameFeatures
            {
                StartRttMs = 100f, StartJitterMs = 40f, JitterBufferTicks = 1, CatchUpSlack = 0, Spawn = new Vector2(-6f, -3f),
            },
            Camera = new[] { 0f, -1.5f, 25f, 58f, 0f },
            Demo =
            {
                C(0.5f, "move 1 0"), C(0, "reset"), C(4f, "move -1 0"), C(4f, "", "03-buffer1-strict"),
                C(0, "buffer 3"), C(0, "move 1 0"), C(0, "reset"), C(4f, "move -1 0"), C(4f, "", "03-buffer3"),
                C(0, "jitter 0"), C(0, "loss 20"), C(0, "buffer 1"), C(0, "redundancy 1"), C(0, "move 1 0"), C(0, "reset"), C(4f, "move -1 0"), C(4f, "", "03-loss-redundancy1"),
                C(0, "redundancy 3"), C(0, "move 1 0"), C(0, "reset"), C(4f, "move -1 0"), C(4f, "", "03-loss-redundancy3"),
                C(0, "stop"),
            },
        });

        // ------------------------------------------------------------ 04
        list.Add(new GameSceneInfo
        {
            Id = "04", File = "04_Prediction",
            Title = "04 · Client-side prediction",
            Options = new[] { "predict", "reconcile", "ghosts" },
            Features = new GameFeatures
            {
                StartRttMs = 200f, Reconcile = false, Spawn = new Vector2(-11f, -2f),
            },
            Camera = new[] { -1f, -1.5f, 24f, 58f, 0f },
            Demo =
            {
                C(0.5f, "predict off"), C(0, "move 1 0"), C(1.3f, "", "04-predict-off"),
                C(0, "predict on"), C(0, "move -1 0"), C(0.1f, "", "04-predict-on"),
                C(0.9f, "", "04-prediction-alone"),
                C(0, "reconcile on"), C(0, "move 1 0"), C(1.0f, "", "04-reconcile-on"),
                C(0, "stop"),
            },
        });

        // ------------------------------------------------------------ 05
        var recon = new GameSceneInfo
        {
            Id = "05", File = "05_Reconciliation",
            Title = "05 · Server reconciliation",
            Options = new[] { "predict", "reconcile", "smooth", "belt", "ghosts" },
            Features = new GameFeatures
            {
                StartRttMs = 200f, ServerOnlyBelt = true, Smooth = false, Spawn = new Vector2(-10f, -5f),
            },
            Camera = new[] { 0f, -2f, 22f, 60f, 0f },
            Demo =
            {
                C(0.5f, "reset"), C(0, "move 1 0"), C(0.8f, "", "05-before-belt"),
                C(1.15f, "", "05-belt-nosmooth"),
                C(1.3f, "move -1 0"), C(0, "smooth on"), C(1.75f, "", "05-belt-smooth"),
                C(1.5f, "stop"),
            },
        };
        recon.Labels.Add((new Vector2(0f, 3.8f), "BELT pushes north\n(server only)"));
        list.Add(recon);

        // ------------------------------------------------------------ 06
        list.Add(new GameSceneInfo
        {
            Id = "06", File = "06_Interpolation",
            Title = "06 · Entity interpolation",
            Options = new[] { "remote", "delay", "alt", "ghosts" },
            Features = new GameFeatures
            {
                StartRttMs = 150f, Remote = RemoteMode.Raw, InterpDelayMs = 120f, Spawn = new Vector2(-11f, -6f),
                Bots =
                {
                    new BotPath(BotKind.Circle, new Vector2(4f, 1f), 4f, 5f),
                    new BotPath(BotKind.Line, new Vector2(-6f, 2f), 4f, 5f),
                },
            },
            Camera = new[] { -1f, -1f, 22f, 62f, 0f },
            Demo =
            {
                C(1.5f, "", "06-raw"),
                C(0, "remote interp"), C(0, "delay 50"), C(0, "reset"), C(3f, "", "06-delay50"),
                C(0, "delay 120"), C(0, "reset"), C(3f, "", "06-delay120"),
                C(0, "jitter 40"), C(0, "reset"), C(3f, "", "06-delay120-jitter40"),
                C(0, "delay 160"), C(0, "reset"), C(3f, "", "06-delay160-jitter40"),
            },
        });

        // ------------------------------------------------------------ 07
        list.Add(new GameSceneInfo
        {
            Id = "07", File = "07_Extrapolation",
            Title = "07 · Entity extrapolation",
            Options = new[] { "remote", "blend", "alt", "ghosts" },
            Features = new GameFeatures
            {
                StartRttMs = 200f, Remote = RemoteMode.Extrapolate, ShowAltRemote = true, Spawn = new Vector2(-11f, -6f),
                Bots =
                {
                    new BotPath(BotKind.Square, new Vector2(3f, 0f), 2f, 5f),
                    new BotPath(BotKind.Circle, new Vector2(-6f, 2f), 3f, 5f),
                },
            },
            Camera = new[] { -1f, -1f, 22f, 62f, 0f },
            Demo =
            {
                C(2f, "", "07-extrapolate"),
                C(0.3f, "", "07-extrapolate-2"),
                C(0, "blend off"), C(2f, "", "07-no-blending"),
                C(0, "blend on"), C(0, "loss 40"), C(3f, "", "07-loss40"),
                C(0, "loss 0"), C(0, "remote interp"), C(2f, "", "07-interpolate"),
            },
        });

        // ------------------------------------------------------------ 08
        list.Add(new GameSceneInfo
        {
            Id = "08", File = "08_LagCompensation",
            Title = "08 · Lag compensation",
            Options = new[] { "lagcomp", "rewind", "remote", "ghosts" },
            Features = new GameFeatures
            {
                StartRttMs = 200f, AllowShooting = true, Spawn = new Vector2(-2f, -6f), ShowSnapshotDots = false,
                Bots =
                {
                    new BotPath(BotKind.Line, new Vector2(-2f, 3f), 5f, 6f),
                    new BotPath(BotKind.Circle, new Vector2(8f, -1f), 2.5f, 5f),
                },
            },
            Camera = new[] { 0f, -1.5f, 22f, 62f, 0f },
            Demo =
            {
                C(1.5f, "shoot"), C(0.6f, "", "08-rewind-hit"),
                C(0.5f, "lagcomp off"), C(0.3f, "shoot"), C(0.6f, "", "08-no-rewind-miss"),
                C(0.5f, "lagcomp on"), C(0, "rewind 100"), C(0.3f, "shoot"), C(0.6f, "", "08-rewind-clamped"),
            },
        });

        return list;
    }
}
