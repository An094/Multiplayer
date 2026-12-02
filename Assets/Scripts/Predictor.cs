using System.Collections.Generic;
using UnityEngine;

public sealed class Predictor
{
    public bool Predict = true;
    public bool Reconcile = true;
    public bool Smooth = true;

    public float SmoothTime = 0.1f;//Time constant of the correction fade

    public float SnapDistance = 3f;//Correction larger than this snap
    public float Epsilon = 0.001f;//A correction smaller than this is rounding

    readonly List<InputCmd> Pending = new();

    public MoveState CurrentState;
    public MoveState PrevState;
    public MoveState LastServerState;
    public int LastAckSeq = -1;
    public int PendingCount => Pending.Count;

    public Predictor(MoveState InStart)
    {
        CurrentState = PrevState = LastServerState = InStart;
    }

    public void ApplyLocalInput(InputCmd InInput)
    {
        Pending.Add(InInput);
        PrevState = CurrentState;

        if(Predict)
        {
            CurrentState = Mover.Step(CurrentState, InInput, GameConfig.TickDt);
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
                CurrentState = Mover.Step(CurrentState, Input, GameConfig.TickDt);
            }
        }

        Vector2 Jump = Before - CurrentState.Pos;
        float Size = Jump.magnitude;
        if(Size <= Epsilon)
        {
            return;
        }

        if(Size >= SnapDistance)
        {
            PrevState = CurrentState;
        }
    }

    public Vector2 DisplayPos(float InAlpha) => Vector2.Lerp(PrevState.Pos, CurrentState.Pos, InAlpha);
}
