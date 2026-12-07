using System;
using System.Collections.Generic;

public sealed class ServerPlayer
{
    readonly List<InputCmd> InputQueue = new();
    public MoveState CurrentState;
    public GameWorld World; //The world the server moves this player in (with or without the server-only belt)
    
    bool bStarted = false;

    public int LastProcessedSeq = -1;

    public int TargetBuffer = 1;
    public int CatchUpSlack = 2;

    public int Starved { get; private set; }
    public int Lost { get; private set; }
    public int Duplicates { get; private set; }
    public int CatchUps { get; private set; }
    public int QueueLength => InputQueue.Count;

    public ServerPlayer(GameWorld InWorld, MoveState InStart)
    {
        World = InWorld;
        CurrentState = InStart;
    }

    public void ResetStats()
    {
        Starved = Lost = Duplicates = CatchUps = 0;
    }

    public void ReceiveInput(InputCmd InInput)
    {
        if(InInput.Seq <= LastProcessedSeq)
        {
            Duplicates++;
            return;
        }

        int Index = InputQueue.Count;
        while(Index > 0 && InputQueue[Index - 1].Seq >= InInput.Seq)
        {
            if (InputQueue[Index - 1].Seq == InInput.Seq)
            {
                Duplicates++;
                return;
            }
            Index--;
        }

        InputQueue.Insert(Index, InInput);
    }

    public void Tick(float InDelta)
    {
        if(!bStarted)
        {
            if(InputQueue.Count < Math.Max(1, TargetBuffer))
            {
                return;
            }
            bStarted = true;
        }

        if(InputQueue.Count == 0)
        {
            Starved++;
            //No input: the player does not walk this tick, but a belt still pushes
            CurrentState = Mover.Step(CurrentState, new InputCmd { Seq = LastProcessedSeq }, InDelta, World);
            return;
        }

        ApplyNext(InDelta);

        if(InputQueue.Count > TargetBuffer + CatchUpSlack)
        {
            ApplyNext(InDelta);
            CatchUps++;
        }
    }

    void ApplyNext(float InDelta)
    {
        InputCmd Input = InputQueue[0];
        InputQueue.RemoveAt(0);
        if (LastProcessedSeq >= 0 && Input.Seq > LastProcessedSeq + 1)
        {
            Lost += Input.Seq - LastProcessedSeq - 1;
        }
        CurrentState = Mover.Step(CurrentState, Input, InDelta, World);
        LastProcessedSeq = Input.Seq; //the ack the next snapshot carries
    }
}
