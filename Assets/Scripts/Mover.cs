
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

public static class Mover
{
    public static MoveState Step(MoveState InState, InputCmd InInput, float InDelta)
    {
        Vector2 Vel = InInput.Dir * GameConfig.Speed;

        Vector2 Pos = InState.Pos + Vel * InDelta;

        return new MoveState(Pos, Vel);
    }
}