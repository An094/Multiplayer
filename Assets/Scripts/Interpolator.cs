

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

public struct Snapshot
{
    public double Time;//the snapshot's send time
    public Vector2 Pos;
    public Vector2 Vel;//for extrapolation

    public Snapshot(double InTime, Vector2 InPos, Vector2 InVel)
    {
        Time = InTime;
        Pos = InPos;
        Vel = InVel;
    }
}

public sealed class Interpolator
{
    public readonly List<Snapshot> Snapshots = new();
    public Snapshot Newest => Snapshots.Count > 0 ? Snapshots[Snapshots.Count - 1] : default;

    public void Add(Snapshot InSnapshot)
    {
        int Index = Snapshots.Count;
        while(Index > 0 && Snapshots[Index - 1].Time > InSnapshot.Time)
        {
            Index--;
        }

        if (Index > 0 && Snapshots[Index - 1].Time == InSnapshot.Time)
        {
            //duplicate
            return;
        }

        if(Index < Snapshots.Count)
        {
            Debug.LogWarning("Out of Order");
        }

        Snapshots.Insert(Index, InSnapshot);

        while(Snapshots.Count > 32)
        {
            Snapshots.RemoveAt(0);
        }
    }

    public Vector2 Sample(double InRenderTime)
    {
        if (Snapshots.Count == 0) return Vector2.zero;

        if(InRenderTime <= Snapshots[0].Time)
        {
            return Snapshots[0].Pos;
        }

        for(int i = 0; i < Snapshots.Count - 1; i++)
        {
            Snapshot A = Snapshots[i];
            Snapshot B = Snapshots[i + 1];

            if(InRenderTime >= A.Time &&  InRenderTime <= B.Time)
            {
                if(i > 0)
                {
                    Snapshots.RemoveRange(0, i);
                }

                float Alpha = Mathf.InverseLerp((float)A.Time, (float)B.Time, (float)InRenderTime);
                return Vector2.Lerp(A.Pos, B.Pos, Alpha);
            }
        }

        //Past the newest snapshot
        if(Snapshots.Count > 1)
        {
            Snapshots.RemoveRange(0, Snapshots.Count - 1);
        }
        return Snapshots[0].Pos;
    }
}
