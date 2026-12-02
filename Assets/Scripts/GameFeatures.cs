using System.Collections.Generic;
using UnityEngine;

public enum RemoteMode
{
    Raw, //Jump to each snapshot as it arrives
    Interpolate, //Draw in the past between two snapshots
    Extrapolate, //Guess the present from the newest snapshot
}

[System.Serializable]
public class GameFeatures
{
    [Header("Network at start")]
    public float StartRttMs = 200f;   // round trip; each way is half
    public float StartJitterMs;       // each packet's one-way delay moves by up to ± this
    public float StartLossPercent;    // chance that a packet never arrives

    [Header("Inputs and snapshots")]
    public int InputRedundancy = 3;   // inputs per packet
    public int JitterBufferTicks = 1; // inputs the server collects before its first tick
    public int CatchUpSlack = 2;      // extra inputs allowed to wait before the server applies two in a tick
    /// <summary>The server sends a snapshot every this many ticks: 3 = 10 snapshots/s.</summary>
    public int SnapshotEveryTicks = 3;

    [Header("Local player")]
    public bool Predict = true;      
    public bool Reconcile = true;    
    public bool Smooth = true;       

    public Vector2 Spawn = new Vector2(-8f, -4f);

    [Header("Remote entities")]
    public RemoteMode Remote = RemoteMode.Interpolate;
    /// <summary>Also draw the other remote mode as an orange ring, to compare.</summary>
    public bool ShowAltRemote;
    public float InterpDelayMs = 100f;      // how far behind the arriving data to draw
    public bool ExtrapBlend = true;         // projective velocity blending
    public float MaxExtrapolationMs = 500f; // the clamp
    public List<BotPath> Bots = new List<BotPath>();

    [Header("Shooting")]
    public bool AllowShooting;
    public bool LagCompensation = true;
    public float MaxRewindMs = 500f;  // the rewind limit

    [Header("Teaching overlays")]
    public bool ShowGhosts = true;       // the yellow, white and orange rings
    public bool ShowSnapshotDots = true; // cyan dots where bot 0's snapshots landed

    public float SnapshotsPerSecond => GameConfig.TickRate / (float)Mathf.Max(1, SnapshotEveryTicks);
}
