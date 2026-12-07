using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

/// <summary>One step of a scene's scripted demo.</summary>
[System.Serializable]
public sealed class GameDemoStep
{
    /// <summary>"client", "server" or "any": which process runs the step.</summary>
    public string Role = "client";
    /// <summary>Seconds to wait before the step.</summary>
    public float Wait;
    /// <summary>A command such as "rtt 200" or "predict off". Empty for none.</summary>
    public string Command = "";
    /// <summary>Screenshot file name without extension. Empty for none.</summary>
    public string Shot = "";

    public GameDemoStep() { }
    public GameDemoStep(string role, float wait, string command, string shot = "") { Role = role; Wait = wait; Command = command; Shot = shot; }
}

/// <summary>
/// One per scene. Runs commands from the on-screen panel (<see cref="GameUI"/>), from the in-game
/// command box (` key) and from the scripted demo. Scene commands go to the <see cref="GameSession"/>.
///
/// Keys: ` command box, H hide the panel, F12 screenshot, PageUp/PageDown scene, Esc menu.
/// </summary>
public sealed class GameDirector : MonoBehaviour
{
    [Header("Text")]
    public string SceneId = "00";
    public string Title = "Multiplayer";

    [Header("Parts")]
    public GameNet Net;
    public GameSession Session;
    public GameCamera Cam;

    [Header("Demo")]
    public List<GameDemoStep> Demo = new List<GameDemoStep>();

    public const string MenuScene = "00_Menu";

    public static readonly string[] SceneOrder =
    {
        "02_Latency", "03_ClockSync", "04_Prediction", "05_Reconciliation",
        "06_Interpolation", "07_Extrapolation", "08_LagCompensation",
    };

    public bool ShowHud { get; private set; } = true;

    bool m_Console;
    string m_ConsoleText = "";

    // ================================================================== start

    void Awake()
    {
        Application.runInBackground = true;
        Application.targetFrameRate = 120;
    }

    IEnumerator Start()
    {
        if (Cam != null) Cam.Apply();
        if (ushort.TryParse(GameCli.Value("-gmPort"), out ushort port)) Net.Port = port;

        string role = GameCli.Value("-gmRole");
        if (!string.IsNullOrEmpty(role)) yield return StartRole(role);
        if (GameCli.Has("-gmDemo")) StartCoroutine(RunDemo(string.IsNullOrEmpty(role) ? "client" : role));
    }

    /// <summary>Start as "-gmRole server|host|client" (the demo runner uses this). A client retries until the server is up.</summary>
    IEnumerator StartRole(string role)
    {
        if (role != "client") { Run(role); yield break; }
        // The server process may still be loading: keep trying for 20 s.
        float until = Time.realtimeSinceStartup + 20f;
        while (Time.realtimeSinceStartup < until)
        {
            Run("client");
            float wait = Time.realtimeSinceStartup + 3f;
            while (Time.realtimeSinceStartup < wait && !Net.IsConnectedClient) yield return null;
            if (Net.IsConnectedClient) yield break;
            Net.Shutdown();
            yield return new WaitForSecondsRealtime(0.5f);
        }
    }

    // ================================================================== commands

    /// <summary>Run one command line, e.g. "rtt 200". Returns the result.</summary>
    public string Run(string line)
    {
        if (string.IsNullOrWhiteSpace(line)) return "";
        var parts = line.Trim().Split(new[] { ' ' }, System.StringSplitOptions.RemoveEmptyEntries);
        string cmd = parts[0].ToLowerInvariant();
        var args = new string[parts.Length - 1];
        System.Array.Copy(parts, 1, args, 0, args.Length);
        // Global commands first (network, lag, camera...); anything else belongs to the scene's session.
        string result = RunGlobal(cmd, args);
        if (result == null && Session != null && Session.RunCommand(cmd, args, out string r)) result = r;
        if (result == null) result = $"unknown command '{cmd}'";
        return result;
    }

    static float F(string[] a, int i, float fallback) =>
        a.Length > i && float.TryParse(a[i], NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : fallback;

    string RunGlobal(string cmd, string[] a)
    {
        switch (cmd)
        {
            case "host":
            case "server":
            case "client":
            {
                if (Net.IsRunning) return "already running as " + Net.Role;
                bool ok = cmd == "host" ? Net.StartHost() : cmd == "server" ? Net.StartServer() : Net.StartClient();
                if (ok) Session.OnNetworkStarted(); // the session now sets up the server and/or client side
                return ok ? $"started as {cmd} on {Net.Address}:{Net.Port}" : $"could not start as {cmd}";
            }
            case "disconnect":
                // Reload, so the next start begins from a clean session.
                Net.Shutdown();
                SceneManager.LoadScene(SceneManager.GetActiveScene().name);
                return "network stopped";
            case "rtt": return SetLag(new LagSettings(Mathf.Clamp(F(a, 0, Net.LagSettings.RTTMs), 0f, 1000f), Net.LagSettings.JitterMs, Net.LagSettings.LossPercent));
            case "jitter": return SetLag(new LagSettings(Net.LagSettings.RTTMs, Mathf.Clamp(F(a, 0, Net.LagSettings.JitterMs), 0f, 200f), Net.LagSettings.LossPercent));
            case "loss": return SetLag(new LagSettings(Net.LagSettings.RTTMs, Net.LagSettings.JitterMs, Mathf.Clamp(F(a, 0, Net.LagSettings.LossPercent), 0f, 50f)));
            case "reset":
                return Session.RunCommand("resetstats", a, out var r) ? r : "stats reset";
            case "cam":
                if (Cam == null) return "no camera";
                Cam.Set(F(a, 0, Cam.Focus.x), F(a, 1, Cam.Focus.z), F(a, 2, Cam.Distance), F(a, 3, Cam.Pitch), F(a, 4, Cam.Yaw));
                return "camera moved";
            case "hud": ShowHud = a.Length == 0 ? !ShowHud : a[0] == "on"; return "HUD " + (ShowHud ? "on" : "off");
            case "scene":
                if (a.Length > 0) { Net.Shutdown(); SceneManager.LoadScene(a[0]); }
                return "loading " + (a.Length > 0 ? a[0] : "?");
            case "quit": Quit(); return "quitting";
            default: return null;
        }
    }

    /// <summary>Change the fake network. It lives in the client process (GameNet), so set it there.</summary>
    string SetLag(LagSettings lag)
    {
        Net.SetLag(lag);
        string note = Net.IsServer && !Net.IsHost ? " (the lag lives in the client process: change it there)" : "";
        return "network: " + Describe(lag) + note;
    }

    static string Describe(LagSettings lag) => $"RTT {lag.RTTMs:F0} ms · jitter ±{lag.JitterMs:F0} ms · loss {lag.LossPercent:F0} %";

    void Quit()
    {
        Net.Shutdown();
#if UNITY_EDITOR
        UnityEditor.EditorApplication.ExitPlaymode();
#else
        Application.Quit();
#endif
    }

    // ================================================================== keys

    void Update()
    {
        var k = Keyboard.current;
        if (k != null)
        {
            if (k.backquoteKey.wasPressedThisFrame) { m_Console = !m_Console; m_ConsoleText = ""; }
            if (!m_Console)
            {
                if (k.hKey.wasPressedThisFrame) ShowHud = !ShowHud;
                if (k.f12Key.wasPressedThisFrame) StartCoroutine(Capture("manual-" + System.DateTime.Now.ToString("HHmmss")));
                if (k.pageDownKey.wasPressedThisFrame) GoScene(+1);
                if (k.pageUpKey.wasPressedThisFrame) GoScene(-1);
                if (k.escapeKey.wasPressedThisFrame) { Net.Shutdown(); SceneManager.LoadScene(MenuScene); }
            }
        }
    }

    public void GoScene(int delta)
    {
        int i = System.Array.IndexOf(SceneOrder, SceneManager.GetActiveScene().name);
        int next = ((i < 0 ? 0 : i + delta) % SceneOrder.Length + SceneOrder.Length) % SceneOrder.Length;
        Net.Shutdown();
        SceneManager.LoadScene(SceneOrder[next]);
    }

    // ================================================================== demo

    /// <summary>
    /// The scripted demo ("-gmDemo"): run the scene's steps (wait, command, screenshot), then quit.
    /// The server process only serves, and quits once its client has come and gone.
    /// </summary>
    IEnumerator RunDemo(string role)
    {
        if (role == "server")
        {
            // A server just serves: wait for a client to come and go (or give up after 3 minutes).
            float give = Time.realtimeSinceStartup + 180f;
            while (Time.realtimeSinceStartup < give && !(Session.HadPlayers && Session.PlayerCount == 0))
            {
                yield return new WaitForSecondsRealtime(0.25f);
            }
            yield return new WaitForSecondsRealtime(1f);
        }
        else
        {
            float connectBy = Time.realtimeSinceStartup + 25f;
            while (!Session.ClientReady && Time.realtimeSinceStartup < connectBy) yield return null;
            // Let the clock and RTT estimate settle before the first step.
            while (Net.Clock.SampleCount == 0 && Time.realtimeSinceStartup < connectBy) yield return null;
            yield return new WaitForSecondsRealtime(1.5f);

            foreach (var step in Demo)
            {
                if (step.Role != "any" && step.Role != role) continue;
                if (step.Wait > 0) yield return new WaitForSecondsRealtime(step.Wait);
                if (!string.IsNullOrEmpty(step.Command)) Run(step.Command);
                if (!string.IsNullOrEmpty(step.Shot)) yield return Capture(step.Shot);
            }
        }
        yield return new WaitForSecondsRealtime(0.5f);
        Quit();
    }

    /// <summary>Save a screenshot (HUD included) to "-gmShots" or the player's data folder.</summary>
    IEnumerator Capture(string name)
    {
        string dir = GameCli.Value("-gmShots");
        if (string.IsNullOrEmpty(dir)) dir = Path.Combine(Application.persistentDataPath, "shots");
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, name + ".png");
        yield return new WaitForEndOfFrame();
        ScreenCapture.CaptureScreenshot(path);
        yield return null;
        yield return null;
    }

    // ================================================================== HUD

    // The command box. Everything else on screen is GameUI.
    void OnGUI()
    {
        if (!m_Console) return;
        // Lay out on a virtual 900-pixel-high screen, scaled to the real one.
        float k = Screen.height / 900f;
        GUI.matrix = Matrix4x4.Scale(new Vector3(k, k, 1f));
        CommandBox(Screen.width / k);
    }

    void CommandBox(float w)
    {
        var r = new Rect(12, 900 - 100, w - 24, 44);
        var e = Event.current;
        if (e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter))
        {
            Run(m_ConsoleText);
            m_ConsoleText = "";
            m_Console = false;
            e.Use();
            return;
        }
        if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape) { m_Console = false; e.Use(); return; }
        GUI.SetNextControlName("cmdbox");
        m_ConsoleText = GUI.TextField(new Rect(r.x + 8, r.y + 8, r.width - 16, 28), m_ConsoleText.Replace("`", ""));
        GUI.FocusControl("cmdbox");
    }
}
