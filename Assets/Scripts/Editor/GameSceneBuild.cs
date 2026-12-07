using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UIElements;

/// <summary>
/// Writes the materials and the numbered scenes. They are generated: edit this file or
/// <see cref="GameSceneCatalog"/> and run Multiplayer > Build Scenes again. The scenes are also
/// added to the Build Settings, because scenes load each other by name.
/// </summary>
public static class GameSceneBuild
{
    public const string SceneDir = "Assets/Scenes";
    public const string UIDir = "Assets/UI";
    public const string MatDir = "Assets/Materials";
    public const string MenuScenePath = SceneDir + "/" + GameDirector.MenuScene + ".unity";

    [MenuItem("Multiplayer/Build Scenes")]
    public static void BuildMenuItem()
    {
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Build();
    }

    /// <summary>Builds every material and scene. Save the open scenes first.</summary>
    public static void Build()
    {
        string previousScene = SceneManager.GetActiveScene().path;

        EnsureFolder(SceneDir);
        EnsureFolder(MatDir);
        var palette = BuildMaterials(out var floorMats);

        var catalog = GameSceneCatalog.All();
        foreach (var info in catalog)
        {
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            Populate(info, palette, floorMats);
            EditorSceneManager.SaveScene(scene, $"{SceneDir}/{info.File}.unity");
        }

        var menuScene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        BuildMenu(catalog);
        EditorSceneManager.SaveScene(menuScene, MenuScenePath);

        RegisterScenes(catalog);
        AssetDatabase.SaveAssets();
        if (!string.IsNullOrEmpty(previousScene) && File.Exists(previousScene))
            EditorSceneManager.OpenScene(previousScene, OpenSceneMode.Single);
    }

    /// <summary>Build Settings: the menu first, then the scenes, then whatever else was already listed.</summary>
    static void RegisterScenes(List<GameSceneInfo> catalog)
    {
        var ours = new List<string> { MenuScenePath };
        foreach (var info in catalog) ours.Add($"{SceneDir}/{info.File}.unity");
        EditorBuildSettings.scenes = ours.Select(p => new EditorBuildSettingsScene(p, true))
            .Concat(EditorBuildSettings.scenes.Where(s => !ours.Contains(s.path)))
            .ToArray();
    }

    // ------------------------------------------------------------------ materials

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, Path.GetFileName(path));
    }

    static Material Mat(string name, string shader, Color color)
    {
        string path = $"{MatDir}/{name}.mat";
        var sh = Shader.Find(shader);
        if (sh == null) throw new Exception($"Shader '{shader}' not found (is URP active?)");
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m == null)
        {
            m = new Material(sh);
            AssetDatabase.CreateAsset(m, path);
        }
        m.shader = sh;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", color);
        if (m.HasProperty("_Color")) m.SetColor("_Color", color);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.2f);
        EditorUtility.SetDirty(m);
        return m;
    }

    public sealed class FloorMaterials
    {
        public Material Floor, Wall, Belt;
    }

    public static CharacterPalette BuildMaterials(out FloorMaterials floor)
    {
        const string lit = "Universal Render Pipeline/Lit";
        floor = new FloorMaterials
        {
            Floor = Mat("Floor", lit, new Color(0.13f, 0.15f, 0.19f)),
            Wall = Mat("Wall", lit, new Color(0.5f, 0.52f, 0.58f)),
            Belt = Mat("Belt", lit, new Color(0.9f, 0.5f, 0.12f)),
        };
        var p = new CharacterPalette
        {
            Player = Mat("Self", lit, new Color(0.22f, 0.5f, 1f)),
            OtherPlayer = Mat("OtherPlayer", lit, new Color(0.3f, 0.85f, 0.4f)),
            Bot = Mat("Bot", lit, new Color(0.95f, 0.25f, 0.22f)),
            Line = Mat("Line", "Sprites/Default", Color.white),
        };
        AssetDatabase.SaveAssets();
        return p;
    }

    // ------------------------------------------------------------------ scenes

    /// <summary>Fills the active, empty scene for one catalog entry.</summary>
    public static GameDirector Populate(GameSceneInfo info, CharacterPalette palette, FloorMaterials mats)
    {
        // Camera.
        var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
        var cam = camGo.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
        cam.fieldOfView = 50f;
        camGo.AddComponent<AudioListener>();
        var orbit = camGo.AddComponent<GameCamera>();
        orbit.Set(info.Camera[0], info.Camera[1], info.Camera[2], info.Camera[3], info.Camera[4]);

        // Light.
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.15f;
        sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.Euler(52f, -35f, 0f);
        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(0.45f, 0.47f, 0.53f);

        // Level.
        var level = new GameObject("Level").transform;
        var world = GameSession.BuildWorld(info.Features);
        GameObject beltGo = BuildArena(level, world, mats, palette.Line);
        foreach (var (pos, text) in info.Labels) Label(level, text, pos);

        // Network: NetworkManager + UnityTransport + GameNet.
        var netGo = new GameObject("Network");
        var transport = netGo.AddComponent<UnityTransport>();
        var nm = netGo.AddComponent<NetworkManager>();
        nm.NetworkConfig = new NetworkConfig
        {
            NetworkTransport = transport,
            TickRate = GameConfig.TickRate,
            EnableSceneManagement = false, // each process loads the scene by itself
            ConnectionApproval = false,
        };
        var net = netGo.AddComponent<GameNet>();
        net.LagSettings = new LagSettings(info.Features.StartRttMs, info.Features.StartJitterMs, info.Features.StartLossPercent);

        // Session: the game, both sides.
        var session = new GameObject("Session").AddComponent<GameSession>();
        session.Net = net;
        session.Palette = palette;
        session.Features = info.Features;
        session.BeltVisual = beltGo;

        // Director.
        var dir = new GameObject("Director").AddComponent<GameDirector>();
        dir.SceneId = info.Id;
        dir.Title = info.Title;
        dir.Net = net;
        dir.Session = session;
        dir.Cam = orbit;
        dir.Demo = info.Demo;

        // UI.
        var ui = CreateUI("UI", "GameUI").AddComponent<GameUI>();
        ui.Director = dir;
        ui.Net = net;
        ui.Session = session;
        ui.Options = info.Options;
        return dir;
    }

    /// <summary>A GameObject showing one of the screens in <see cref="UIDir"/>.</summary>
    static GameObject CreateUI(string name, string screen)
    {
        string path = UIDir + "/PanelSettings.asset";
        var settings = AssetDatabase.LoadAssetAtPath<PanelSettings>(path);
        if (settings == null)
        {
            settings = ScriptableObject.CreateInstance<PanelSettings>();
            settings.themeStyleSheet = AssetDatabase.LoadAssetAtPath<ThemeStyleSheet>(UIDir + "/GameTheme.tss");
            settings.scaleMode = PanelScaleMode.ScaleWithScreenSize;
            settings.referenceResolution = new Vector2Int(1600, 900);
            settings.screenMatchMode = PanelScreenMatchMode.MatchWidthOrHeight;
            settings.match = 1f; // follow the height
            AssetDatabase.CreateAsset(settings, path);
        }
        var go = new GameObject(name);
        var document = go.AddComponent<UIDocument>();
        document.panelSettings = settings;
        document.visualTreeAsset = AssetDatabase.LoadAssetAtPath<VisualTreeAsset>($"{UIDir}/{screen}.uxml");
        return go;
    }

    static GameObject Box(string name, Transform parent, Vector3 pos, Vector3 size, Material mat)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
        go.name = name;
        UnityEngine.Object.DestroyImmediate(go.GetComponent<Collider>());
        go.transform.SetParent(parent, false);
        go.transform.position = pos;
        go.transform.localScale = size;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    /// <summary>Floor, 2 m grid, walls and the belt. Returns the belt object (or null).</summary>
    static GameObject BuildArena(Transform level, GameWorld world, FloorMaterials m, Material line)
    {
        var b = world.Bounds;
        Box("Floor", level, new Vector3(b.center.x, -0.05f, b.center.y), new Vector3(b.width, 0.1f, b.height), m.Floor);

        var grid = new GameObject("Grid").transform;
        grid.SetParent(level, false);
        for (float x = b.xMin; x <= b.xMax + 0.01f; x += 2f)
            GridLine(grid, line, new Vector3(x, 0.01f, b.yMin), new Vector3(x, 0.01f, b.yMax), x <= b.xMin + 0.01f || x >= b.xMax - 0.01f);
        for (float y = b.yMin; y <= b.yMax + 0.01f; y += 2f)
            GridLine(grid, line, new Vector3(b.xMin, 0.01f, y), new Vector3(b.xMax, 0.01f, y), y <= b.yMin + 0.01f || y >= b.yMax - 0.01f);

        int i = 0;
        foreach (var w in world.Walls)
            Box("Wall " + i++, level, new Vector3(w.center.x, 0.6f, w.center.y), new Vector3(w.width, 1.2f, w.height), m.Wall);

        GameObject belt = null;
        foreach (var z in world.Belts)
            belt = Box("Belt (server only)", level, new Vector3(z.Area.center.x, 0.005f, z.Area.center.y), new Vector3(z.Area.width, 0.02f, z.Area.height), m.Belt);

        Label(level, "1 square = 2 m", new Vector2(b.xMax - 2.5f, b.yMin - 0.8f), 0.05f);
        return belt;
    }

    static void GridLine(Transform parent, Material mat, Vector3 a, Vector3 b, bool edge)
    {
        var lr = new GameObject("Line").AddComponent<LineRenderer>();
        lr.transform.SetParent(parent, false);
        // Lie flat on the floor instead of facing the camera (a camera-facing line straight below the camera looks thick).
        lr.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        lr.alignment = LineAlignment.TransformZ;
        lr.sharedMaterial = mat;
        lr.positionCount = 2;
        lr.SetPosition(0, a);
        lr.SetPosition(1, b);
        lr.widthMultiplier = edge ? 0.08f : 0.025f;
        lr.startColor = lr.endColor = edge ? new Color(0.6f, 0.66f, 0.78f, 0.9f) : new Color(0.5f, 0.56f, 0.68f, 0.3f);
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    /// <summary>Text lying on the floor (TextMesh with the built-in font).</summary>
    static void Label(Transform parent, string text, Vector2 pos, float size = 0.06f)
    {
        var go = new GameObject("Label " + text.Split('\n')[0]);
        go.transform.SetParent(parent, false);
        go.transform.position = new Vector3(pos.x, 0.05f, pos.y);
        go.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        var tm = go.AddComponent<TextMesh>();
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        tm.font = font;
        tm.text = text;
        tm.fontSize = 48;
        tm.characterSize = size;
        tm.anchor = TextAnchor.MiddleCenter;
        tm.alignment = TextAlignment.Center;
        tm.color = new Color(0.95f, 0.95f, 0.95f, 0.9f);
        go.GetComponent<MeshRenderer>().sharedMaterial = font.material;
    }

    static void BuildMenu(List<GameSceneInfo> catalog)
    {
        var cam = new GameObject("Main Camera") { tag = "MainCamera" }.AddComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.05f, 0.06f, 0.09f);
        var menu = CreateUI("Menu", "GameMenu").AddComponent<GameMenu>();
        menu.Titles = catalog.Select(c => c.Title).ToArray();
    }
}
