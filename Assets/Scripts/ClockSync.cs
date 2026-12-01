using System;
using System.Collections.Generic;

public sealed class ClockSync
{

    struct Sample
    {
        public double RTT;
        public double Offset;
    }

    public const int SampleQueueSize = 16;
    private readonly Queue<Sample> Samples = new Queue<Sample>();

    public double RTT { get; private set; }

    public double Jitter { get; private set; } 

    public double Offset { get; private set; }
    public int SampleCount { get; private set; }

    public void AddSample(double InSentAt, double InServerTime, double InNow)
    {
        double Rtt = InNow - InSentAt;

        if(SampleCount == 0)
        {
            RTT = Rtt;
            Jitter = 0;
        }
        else
        {
            Jitter += 0.1 * (Math.Abs(Rtt - RTT) - Jitter);
            RTT += 0.1 * (Rtt - RTT);
        }
        SampleCount++;

        Samples.Enqueue(new Sample { RTT = Rtt, Offset = InServerTime + Rtt * 0.5 - InNow });
        while(Samples.Count > SampleQueueSize)
        {
            Samples.Dequeue();
        }

        double Best = double.MaxValue;
        foreach (var sample in Samples)
        {
            if(sample.RTT < Best)
            {
                Best = sample.RTT;
                Offset = sample.Offset;
            }
        }
    }

    public double ServerNow(double InClientNow) => InClientNow + Offset;

    //The server time of data arriving right now
    public double ArrivalTime(double InClientNow) => ServerNow(InClientNow) - RTT * 0.5;
}
