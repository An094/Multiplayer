
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

public struct InputCmd
{
    public int Seq;
    public sbyte X;
    public sbyte Y;

    public Vector2 Dir
    {
        get
        {
            var direction = new Vector2(X / 127f, Y / 127f);
            return direction.sqrMagnitude > 1f ? direction.normalized : direction;
        }
    }

    public static InputCmd Make(int InSeq, Vector2 InDir)
    {
        InDir = InDir.normalized;
        return new InputCmd
        {
            Seq = InSeq,
            X = (sbyte)Mathf.RoundToInt(InDir.x * 127),
            Y = (sbyte)Mathf.RoundToInt(InDir.y * 127)
        };
    }
}

public struct MoveState
{
    public Vector2 Pos;
    public Vector2 Vel;

    public MoveState(Vector2 InPos, Vector2 InVel)
    {
        Pos = InPos;
        Vel = InVel;
    }
}

//A conveyor belt that pushes anyone standing on it. A ServerOnly belt is missing from the client's world
public struct Belt
{
    public Rect Area;
    public Vector2 Push;
    public bool ServerOnly;
}

//The static level: arena bounds, walls and belts
public sealed class GameWorld
{
    public Rect Bounds = new Rect(-15f, -10f, 30f, 20f);
    public readonly List<Rect> Walls = new();
    public readonly List<Belt> Belts = new();

    //The world as the client knows it: the same, minus server-only belts
    public GameWorld ClientView()
    {
        GameWorld World = new GameWorld { Bounds = Bounds };
        World.Walls.AddRange(Walls);
        foreach (Belt Belt in Belts)
        {
            if (!Belt.ServerOnly)
            {
                World.Belts.Add(Belt);
            }
        }
        return World;
    }
}

public static class Mover
{
    public static MoveState Step(MoveState InState, InputCmd InInput, float InDelta, GameWorld InWorld)
    {
        Vector2 Vel = InInput.Dir * GameConfig.Speed;

        //A belt adds its push, checked where the step starts
        foreach (Belt Belt in InWorld.Belts)
        {
            if (Belt.Area.Contains(InState.Pos))
            {
                Vel += Belt.Push;
            }
        }

        Vector2 Pos = InState.Pos + Vel * InDelta;

        //Walls and the arena edge stop the body
        float Radius = GameConfig.BodyRadius;
        foreach (Rect Wall in InWorld.Walls)
        {
            Pos = PushOut(Pos, Wall, Radius);
        }
        Pos.x = Mathf.Clamp(Pos.x, InWorld.Bounds.xMin + Radius, InWorld.Bounds.xMax - Radius);
        Pos.y = Mathf.Clamp(Pos.y, InWorld.Bounds.yMin + Radius, InWorld.Bounds.yMax - Radius);

        //The velocity actually moved (after walls), which extrapolation uses
        return new MoveState(Pos, (Pos - InState.Pos) / InDelta);
    }

    //Move a circle out of a box along the shortest way
    public static Vector2 PushOut(Vector2 InCenter, Rect InBox, float InRadius)
    {
        Vector2 Nearest = new Vector2(Mathf.Clamp(InCenter.x, InBox.xMin, InBox.xMax), Mathf.Clamp(InCenter.y, InBox.yMin, InBox.yMax));
        Vector2 Away = InCenter - Nearest;
        float Distance2 = Away.sqrMagnitude;

        if (Distance2 >= InRadius * InRadius) return InCenter; //Not touching
        if (Distance2 > 1e-10f) return Nearest + Away / Mathf.Sqrt(Distance2) * InRadius;

        //The center is inside the box: leave by the nearest side
        float Left = InCenter.x - InBox.xMin;
        float Right = InBox.xMax - InCenter.x;
        float Down = InCenter.y - InBox.yMin;
        float Up = InBox.yMax - InCenter.y;
        float Min = Mathf.Min(Mathf.Min(Left, Right), Mathf.Min(Down, Up));

        if (Min == Left) return new Vector2(InBox.xMin - InRadius, InCenter.y);
        if (Min == Right) return new Vector2(InBox.xMax + InRadius, InCenter.y);
        if (Min == Down) return new Vector2(InCenter.x, InBox.yMin - InRadius);
        return new Vector2(InCenter.x, InBox.yMax + InRadius);
    }
}