using System.Collections.Generic;
using UnityEngine;

[System.Serializable]
public struct LagSettings
{
    public float RTTMs;
    public float JitterMs;
    public float LossPercent;

    public LagSettings(float InRTTMs, float InJitterMs = 0f, float InLossPercent = 0f)
    {
        RTTMs = InRTTMs;
        JitterMs = InJitterMs;
        LossPercent = InLossPercent;
    }

    public float OneWayMs => RTTMs * 0.5f;
}

public sealed class LagPipe<T>
{
    struct Item
    {
        public double SentAt;
        public long Order;
        public T Msg;
    }

    private readonly List<Item> Queue = new List<Item>();

    private long Order;
    public LagSettings Settings;

    public int Sent { get; private set; }
    public int Lost { get; private set; }  
    public int Delivered { get; private set; }

    public int InFlight => Queue.Count;

    public LagPipe(LagSettings InSettings)
    {
        Settings = InSettings;
    }

    public void Send(T InMsg, double InNow)
    {
        Sent++;
        double LossRoll = Random.value * 100.0;
        double JitterRoll = Random.value * 2 - 1.0; //[0.0...1.0] -> [-1.0...1.0]

        if(LossRoll < Settings.LossPercent)
        {
            Lost++;
            return;
        }

        double DelayMs = Settings.OneWayMs + Settings.JitterMs * JitterRoll;

        if(DelayMs < 0)
        {
            DelayMs = 0;
        }

        Item NewItem = new Item { SentAt = InNow + DelayMs / 1000.0, Order = Order++, Msg = InMsg };

        int i = Queue.Count;
        while (i > 0 && Queue[i - 1].SentAt > NewItem.SentAt) i--;
        Queue.Insert(i, NewItem);
    }

    public int Drain(double InNow, List<T> OutMsgs)
    {
        int Count = 0;
        while(Count < Queue.Count && Queue[Count].SentAt <= InNow)
        {
            OutMsgs.Add(Queue[Count].Msg);
            Count++;
        }

        if(Count > 0)
        {
            Queue.RemoveRange(0, Count);
        }
        Delivered += Count;
        return Count;
    }

    public void Clear() => Queue.Clear();
}
