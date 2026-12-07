

using System;
using System.Collections.Generic;
using UnityEngine;

public sealed class HitboxHistory
{
    struct Entry
    {
        public double Time;
        public Vector2 Pos;
        public bool bIsValid;
    }

    readonly Entry[] Ring;
    int Head = 0;
    int Count = 0;

    public readonly int Id;

    public HitboxHistory(int InId, int InCapacity = 64)
    {
        Id = InId;
        Ring = new Entry[InCapacity];
    }

    public void Record(double InTime, Vector2 InPos)
    {
        Ring[Head] = new Entry {  Time = InTime, Pos = InPos, bIsValid = true };
        Head = (Head + 1) % Ring.Length;
        if(Count < Ring.Length)
        {
            Count++;
        }
    }

    Entry At(int InBack)
    {
        if (InBack > Count) return new Entry() { bIsValid = false};
        int Index = (Head - 1 - InBack + 2 * Ring.Length) % Ring.Length;
        return Ring[Index];
    }

    public bool TryGetAt(double InTime, out Vector2 OutPos)
    {
        OutPos = default;
        if(Count == 0) return false;

        Entry Newest = At(0);
        if(Newest.bIsValid && InTime >= Newest.Time)
        {
            OutPos = Newest.Pos;
            return true;
        }

        for(int i = 0; i < Count -1; i++)
        {
            Entry B = At(i);
            Entry A = At(i + 1);

            if(B.bIsValid && A.bIsValid && InTime >= A.Time && InTime <= B.Time)
            {
                float Alpha = B.Time > A.Time ? (float)((InTime - A.Time) / (B.Time - A.Time)) : 0f;
                OutPos = Vector2.Lerp(A.Pos, B.Pos, Alpha);
                return true;
            }
        }
        OutPos = At(Count - 1).Pos;
        return false;
    }
}

public struct ShotResult
{
    public bool Hit;
    public int TargetId; //The entity hit, -1 if none
    public Vector2 HitPoint;//Where the ray entered the target
    public Vector2 TargetPos;
    public double RewindTo;// The server time the targets were rewound to
    public double RewindAmount;//how far back
    public bool Clamped;
}

public static class LagCompensator
{
    public static ShotResult Resolve(Vector2 InOrigin, Vector2 InDir, float InRange,
        IReadOnlyList<HitboxHistory> InTargets, float InRadius, int InShooterId,
        double InServerNow, double InViewTime, bool bInCompensate, double InMaxRewind)
    {
        ShotResult Result = new ShotResult { TargetId = -1, RewindTo = InServerNow };

        //Without compensation: test now. With it: the shooter's view time, never past the limit or in the future
        if(bInCompensate)
        {
            double Oldest = InServerNow - InMaxRewind;
            Result.Clamped = InViewTime < Oldest;
            Result.RewindTo = Math.Min(InServerNow, Math.Max(InViewTime, Oldest));
        }
        Result.RewindAmount = InServerNow - Result.RewindTo;

        InDir = InDir.normalized;
        float Best = InRange;
        float ClosestMiss = float.MaxValue;
        foreach(var Target in InTargets)
        {
            if (Target.Id == InShooterId) continue;
            Target.TryGetAt(Result.RewindTo, out Vector2 TargetPos);

            Vector2 To = TargetPos - InOrigin;
            float Along = Vector2.Dot(To, InDir); //Vector2.Dot(To, InDir) / InDir.magnitude (=1)
            float Side2 = To.sqrMagnitude - Along * Along;

            if (!Result.Hit && Along > 0 && Side2 < ClosestMiss * ClosestMiss)
            {
                ClosestMiss = Mathf.Sqrt(Side2);
                Result.TargetId = Target.Id;
                Result.TargetPos = TargetPos;
            }

            if(RayCircle(InOrigin, InDir, TargetPos, InRadius, out float OutDistance) && OutDistance <= Best)
            {
                Best = OutDistance;
                Result.Hit = true;
                Result.TargetId = Target.Id;
                Result.TargetPos = TargetPos;
            }
        }
        Result.HitPoint = InOrigin + InDir * Best;
        return Result;
    }

    public static bool RayCircle(Vector2 InOrigin, Vector2 InDir, Vector2 InCenter, float InRadius, out float OutDistance)
    {
        OutDistance = 0;
        Vector2 To = InCenter - InOrigin;
        float Along = Vector2.Dot(To, InDir);
        float Side2 = To.sqrMagnitude - Along * Along;
        if (Side2 > InRadius * InRadius) return false;

        OutDistance = Along - Mathf.Sqrt(InRadius * InRadius - Side2);
        if (OutDistance < 0) OutDistance = 0;
        return Along >= -InRadius;
    }
}
