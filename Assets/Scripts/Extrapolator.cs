
using UnityEngine;

public sealed class Extrapolator
{
    public float MaxExtrapolation = 0.5f;

    public bool Blend = true;//off: jump straight to each new guess

    public float BlendTime = 0.2f;

    Snapshot LastSnapshot;
    bool bHas = false;

    Vector2 BlendFromPos, BlendFromVel;
    double BlendStart = double.NegativeInfinity;

    Vector2 ShownPos, ShownVel;
    bool bShown = false;
    double ShownAt;

    public void Add(Snapshot InSnapshot, double InNow)
    {
        if(bHas && InSnapshot.Time <= LastSnapshot.Time)
        {
            return;
        }

        if(bShown)
        {
            //Start a blend form exactly where the entity is on screen right now
            BlendFromPos = ShownPos;
            BlendFromVel = ShownVel;
            BlendStart = InNow;
        }

        LastSnapshot = InSnapshot;
        bHas = true;
    }

    Vector2 Project(Snapshot InSnapshot, double InNow)
    {
        double Delta = InNow - InSnapshot.Time;
        if(Delta > MaxExtrapolation)
        {
            Delta = MaxExtrapolation;
        }

        if(Delta < 0)
        {
            Delta = 0;
        }

        return InSnapshot.Pos + InSnapshot.Vel * (float)Delta;
    }

    public Vector2 Sample(double InNow)
    {
        if (!bHas)
        {
            return Vector2.zero;
        }
        Vector2 Target = Project(LastSnapshot, InNow);
        Vector2 Result = Target;

        if (Blend && InNow - BlendStart < BlendTime)
        {
            float Alpha = Mathf.Clamp01((float)(InNow - BlendStart) / BlendTime);
            Vector2 Vel = Vector2.Lerp(BlendFromVel, LastSnapshot.Vel, Alpha);
            Vector2 FromOld = BlendFromPos + Vel * (float)(InNow - BlendStart);
            Result = Vector2.Lerp(FromOld, Target, Alpha);
        }

        ShownVel = bShown && InNow > ShownAt ? (Result - ShownPos) / (float)(InNow - ShownAt) : LastSnapshot.Vel;
        ShownPos = Result;
        ShownAt = InNow;
        bShown = true;
        return Result;
    }

}