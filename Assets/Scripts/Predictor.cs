using System.Collections.Generic;
using UnityEngine;

public sealed class Predictor
{
    public bool Predict = true;
    public bool Reconcile = true;
    public bool Smooth = true;

    public float SmoothTime = 0.1f;//Time constant of the correction fade

    public float SnapDistance = 3f;//Corrections larger than this are not smoothed
    public float CorrectionEpsilon = 0.001f;

    readonly List<InputCmd> Pending = new();
    readonly GameWorld World;

    public MoveState CurrentState;
    public MoveState PrevState;
    public MoveState LastServerState;

    public int LastAckSeq = -1;

    public Vector2 VisualOffset;//Visual-only offset added on top of CurrentState while a correction fades out
    public int PendingCount => Pending.Count;

    public Predictor(GameWorld InClientWorld, MoveState InStart)
    {
        World = InClientWorld;
        CurrentState = PrevState = LastServerState = InStart;
    }

    public void ApplyLocalInput(InputCmd InInput)
    {
        Pending.Add(InInput);
        PrevState = CurrentState;

        if(Predict)
        {
            CurrentState = Mover.Step(CurrentState, InInput, GameConfig.TickDt, World);
        }
    }

    public void OnServerState(MoveState InServerState, int InAckSeq)
    {
        if (InAckSeq < LastAckSeq) return;
        LastAckSeq = InAckSeq;
        LastServerState = InServerState;

        int Drop = 0;
        while(Drop < Pending.Count && Pending[Drop].Seq <= InAckSeq)
        {
            Drop++;
        }

        Pending.RemoveRange(0, Drop);

        //If Prediction off, simply show what the server says
        if(!Predict)
        {
            PrevState = CurrentState = InServerState;
            return;
        }

        Vector2 Before = CurrentState.Pos;
        CurrentState = InServerState;//Start from the truth

        if(Reconcile)
        {
            foreach(InputCmd Input in Pending)
            {
                CurrentState = Mover.Step(CurrentState, Input, GameConfig.TickDt, World);
            }
        }

        Vector2 Jump = Before - CurrentState.Pos;
        float Size = Jump.magnitude;
        if(Size <= CorrectionEpsilon)
        {
            return;
        }

        //The simulation is already correct; only the drawing lags behind by an offset that Fade() removes
        if(Smooth && Reconcile && Size < SnapDistance)
        {
            VisualOffset += Jump;
            PrevState.Pos -= Jump;//Keep the between-ticks blend continuous
        }
        else
        {
            VisualOffset = Vector2.zero;
            PrevState = CurrentState;
        }
    }

    //Fade the visual offset. Call every rendered frame
    public void Fade(float InFrameDelta)
    {
        if(!Smooth)
        {
            VisualOffset = Vector2.zero;
            return;
        }

        VisualOffset *= Mathf.Exp(-InFrameDelta / SmoothTime);
        if(VisualOffset.sqrMagnitude < 1e-8f)
        {
            VisualOffset = Vector2.zero;
        }
    }

    public Vector2 DisplayPos(float InAlpha) => Vector2.Lerp(PrevState.Pos, CurrentState.Pos, InAlpha) + VisualOffset;
}
