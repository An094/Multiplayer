using System.Collections.Generic;
using UnityEngine;
using static UnityEngine.Rendering.ProbeAdjustmentVolume;


[System.Serializable]
public sealed class CharacterPalette
{
    public Material Player;
    public Material OtherPlayer;
    public Material Bot;
    public Material Line;

    public static readonly Color GhostServer = new Color(1f, 0.85f, 0.2f);//last server state
    public static readonly Color GhostTruth = new Color(1f, 1f, 1f, 0.9f);
    public static readonly Color GhostAlt = new Color(1f, 0.55f, 0.1f);       // orange: the other remote mode
    public static readonly Color Snapshot = new Color(0.3f, 0.9f, 1f);        // cyan: received snapshots
    public static readonly Color Rewound = new Color(1f, 0.3f, 0.9f);         // magenta: where the server tested a shot
    public static readonly Color Hit = new Color(0.3f, 1f, 0.4f);
    public static readonly Color Miss = new Color(1f, 0.3f, 0.25f);
}

public static class VectorFloor
{
    public static Vector3 To3(Vector2 In, float height = 0f) => new Vector3(In.x, height, In.y);
    public static Vector2 To2(Vector3 In) => new Vector2(In.x, In.z);
}

public sealed class CharacterBody : MonoBehaviour
{
    public static CharacterBody Create(string InName, PrimitiveType InShape, Material InMat, float InRadius, Transform InParent)
    {
        GameObject GO = GameObject.CreatePrimitive(InShape);
        GO.name = InName;
        Destroy(GO.GetComponent<Collider>());
        GO.transform.SetParent(InParent, false);
        GO.transform.localScale = InShape == PrimitiveType.Cylinder ? new Vector3(InRadius * 2f, 0.5f, InRadius * 2f) : Vector3.one * InRadius * 2f;
        GO.GetComponent<MeshRenderer>().sharedMaterial = InMat;
        return GO.AddComponent<CharacterBody>();
    }

    public void SetPos(Vector2 InPos) => transform.position = VectorFloor.To3(InPos, 0.5f);

    public void SetVisible(bool bInVisible)
    {
        if(gameObject.activeSelf != bInVisible)
        {
            gameObject.SetActive(bInVisible);
        }
    }
}

public sealed class CharacterRing : MonoBehaviour
{
    LineRenderer Line;

    public static CharacterRing Create(string InName, Material InMat, Color InColor, float InRadius, float InWidth, Transform InParent)
    {
        var GO = new GameObject(InName);
        GO.transform.SetParent(InParent, false);
        var CharacterRing = GO.AddComponent<CharacterRing>();
        CharacterRing.Line = GO.AddComponent<LineRenderer>();
        CharacterRing.Line.sharedMaterial = InMat;
        CharacterRing.Line.useWorldSpace = false;
        CharacterRing.Line.loop = true;
        CharacterRing.Line.widthMultiplier = InWidth;
        CharacterRing.Line.startColor = CharacterRing.Line.endColor = InColor;
        CharacterRing.Line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        const int n = 28;
        CharacterRing.Line.positionCount = n;
        for (int i = 0; i < n; i++)
        {
            float a = i * Mathf.PI * 2f / n;
            CharacterRing.Line.SetPosition(i, new Vector3(Mathf.Cos(a) * InRadius, 0.06f, Mathf.Sin(a) * InRadius));
        }
        return CharacterRing;
    }

    public void SetPos(Vector2 InPos) => transform.position = VectorFloor.To3(InPos);
    public void SetVisible(bool bInVisible) { if (Line.enabled != bInVisible) Line.enabled = bInVisible; }
    public void SetColor(Color InColor) => Line.startColor = Line.endColor = InColor;
}

public sealed class ShotLine : MonoBehaviour
{
    LineRenderer Line;

    public static ShotLine Create(string name, Material mat, Color color, float width, Transform parent)
    {
        var GO = new GameObject(name);
        GO.transform.SetParent(parent, false);
        var s = GO.AddComponent<ShotLine>();
        var lr = s.Line = GO.AddComponent<LineRenderer>();
        lr.sharedMaterial = mat;
        lr.positionCount = 2;
        lr.widthMultiplier = width;
        lr.startColor = lr.endColor = color;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.enabled = false;
        return s;
    }

    public void Set(Vector2 a, Vector2 b)
    {
        Line.SetPosition(0, VectorFloor.To3(a, 0.5f));
        Line.SetPosition(1, VectorFloor.To3(b, 0.5f));
    }

    public void SetColor(Color c) => Line.startColor = Line.endColor = c;
    public void SetVisible(bool v) => Line.enabled = v;
}

public sealed class DotTrail
{
    readonly List<CharacterRing> Dots = new List<CharacterRing>();
    int Next;

    public DotTrail(int count, Material mat, Transform parent)
    {
        for (int i = 0; i < count; i++)
        {
            var r = CharacterRing.Create("Snapshot dot", mat, CharacterPalette.Snapshot, 0.1f, 0.05f, parent);
            r.SetVisible(false);
            Dots.Add(r);
        }
    }

    //Show a new snapshot position, reusing the oldest dot (a ring buffer of rings).
    public void Add(Vector2 p)
    {
        Dots[Next].SetPos(p);
        Dots[Next].SetVisible(true);
        Next = (Next + 1) % Dots.Count;
    }

    public void Hide()
    {
        foreach (var d in Dots) d.SetVisible(false);
    }
}