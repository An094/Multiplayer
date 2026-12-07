using System;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UIElements;

//The on-screen panel of a scene: choose the mode, change the simulated network and the scene's options.
//Every control runs a GameDirector command, and shows the current value even when something else changed it
[RequireComponent(typeof(UIDocument))]
public sealed class GameUI : MonoBehaviour
{
    public GameDirector Director;
    public GameNet Net;
    public GameSession Session;

    //The names of the options this scene shows
    public string[] Options = new string[0];

    static readonly string[] AllOptions =
    {
        "predict", "reconcile", "smooth", "belt", "remote", "delay", "blend",
        "lagcomp", "rewind", "buffer", "slack", "redundancy", "alt", "ghosts"
    };

    static readonly string[] Modes = { "host", "server", "client" };

    static GameUI Instance;

    VisualElement Root;
    Label Status;
    Action Refresh; //Copies the game's values into the controls

    //True while the mouse is on the panel, so a click there does not also shoot or zoom
    public static bool IsPointerOver
    {
        get
        {
            if (Instance == null || Instance.Root?.panel == null || Mouse.current == null) return false;
            IPanel Panel = Instance.Root.panel;
            Vector2 Screen2 = Mouse.current.position.ReadValue();
            Screen2.y = Screen.height - Screen2.y;
            return Panel.Pick(RuntimePanelUtils.ScreenToPanel(Panel, Screen2)) != null
                || Panel.GetCapturingElement(PointerId.mousePointerId) != null;
        }
    }

    private void OnEnable()
    {
        Instance = this;
        Refresh = null;
        Root = GetComponent<UIDocument>().rootVisualElement;
        Root.pickingMode = PickingMode.Ignore;
        Status = Root.Q<Label>("status");
        Root.Q<Label>("title").text = Director.Title;

        Root.Q<Button>("previousScene").clicked += () => Director.GoScene(-1);
        Root.Q<Button>("nextScene").clicked += () => Director.GoScene(+1);
        Root.Q<Button>("menu").clicked += () => Director.Run("scene " + GameDirector.MenuScene);
        Root.Q<Button>("stop").clicked += () => Director.Run("disconnect");
        foreach (string Mode in Modes)
        {
            Root.Q<Button>(Mode).clicked += () => Director.Run(Mode);
        }

        GameFeatures F = Session.Features;
        BindSlider("rtt", "Round trip", " ms", 10, () => Net.LagSettings.RTTMs);
        BindSlider("jitter", "Jitter", " ms", 5, () => Net.LagSettings.JitterMs);
        BindSlider("loss", "Packet loss", " %", 1, () => Net.LagSettings.LossPercent);

        BindToggle("predict", () => F.Predict);
        BindToggle("reconcile", () => F.Reconcile);
        BindToggle("smooth", () => F.Smooth);
        BindToggle("belt", () => F.ServerOnlyBelt);
        BindToggle("blend", () => F.ExtrapBlend);
        BindToggle("lagcomp", () => F.LagCompensation);
        BindToggle("alt", () => F.ShowAltRemote);
        BindToggle("ghosts", () => F.ShowGhosts);

        BindSlider("delay", "Interpolation delay", " ms", 10, () => F.InterpDelayMs);
        BindSlider("rewind", "Rewind limit", " ms", 50, () => F.MaxRewindMs);
        BindSlider("buffer", "Input buffer", " ticks", 1, () => F.JitterBufferTicks);
        BindSlider("slack", "Catch-up slack", " ticks", 1, () => F.CatchUpSlack);
        BindSlider("redundancy", "Inputs per packet", "", 1, () => F.InputRedundancy);

        foreach (RemoteMode Mode in Enum.GetValues(typeof(RemoteMode)))
        {
            Button Button = Root.Q<Button>("remote" + Mode);
            Button.clicked += () => Director.Run("remote " + Mode);
            Refresh += () => Button.EnableInClassList("selected", F.Remote == Mode);
        }

        foreach (string Option in AllOptions)
        {
            Show(Option, Options.Contains(Option));
        }

        //The keyboard belongs to the game: WASD must not move a slider, nor Space press a button
        Root.Query().ForEach(Element => Element.focusable = false);
    }

    private void OnDisable()
    {
        if (Instance == this) Instance = null;
    }

    private void Update()
    {
        Show("screen", Director.ShowHud);

        string Role = Net.Role;
        foreach (string Mode in Modes)
        {
            Button Button = Root.Q<Button>(Mode);
            Button.EnableInClassList("selected", Net.IsRunning && (Role == Mode || Mode == "client" && Net.IsClientOnly));
            Button.SetEnabled(!Net.IsRunning);
        }
        Show("stop", Net.IsRunning);
        Status.text = !Net.IsRunning ? "Not connected"
            : Net.IsServer ? $"Port {Net.Port}, players: {Session.PlayerCount}"
            : Net.IsConnectedClient ? $"Connected to {Net.Address}:{Net.Port}"
            : $"Connecting to {Net.Address}:{Net.Port}...";

        //The simulated network lives in the client process
        Show("network", !Net.IsServer);
        Refresh();
    }

    void Show(string InName, bool bInVisible) => Root.Q(InName).EnableInClassList("hidden", !bInVisible);

    //The element's name is also the command it runs
    void BindToggle(string InName, Func<bool> InGet)
    {
        Toggle Toggle = Root.Q<Toggle>(InName);
        Toggle.RegisterValueChangedCallback(Event => Director.Run(InName + (Event.newValue ? " on" : " off")));
        Refresh += () => Toggle.SetValueWithoutNotify(InGet());
    }

    void BindSlider(string InName, string InLabel, string InUnit, int InStep, Func<float> InGet)
    {
        SliderInt Slider = Root.Q<SliderInt>(InName);
        Slider.RegisterValueChangedCallback(Event =>
        {
            int Value = Mathf.RoundToInt(Event.newValue / (float)InStep) * InStep;
            if (Value != Mathf.RoundToInt(InGet())) Director.Run($"{InName} {Value}");
        });
        int Shown = int.MinValue;
        Refresh += () =>
        {
            int Value = Mathf.RoundToInt(InGet());
            Slider.SetValueWithoutNotify(Value);
            if (Value == Shown) return;
            Shown = Value;
            Slider.label = $"{InLabel}: {Value}{InUnit}";
        };
    }
}
