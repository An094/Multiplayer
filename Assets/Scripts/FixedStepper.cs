using System;

public sealed class FixedStepper
{
    public double MaxFrame = 0.25;

    //Accumulator
    public double Acc { get; private set; }

    public int Advance(double InFrameDelta)
    {
        if (InFrameDelta > MaxFrame)
        {
            InFrameDelta = MaxFrame;
        }

        if (InFrameDelta < 0)
        {
            InFrameDelta = 0;
        }

        Acc += InFrameDelta;

        int Ticks = 0;

        while(Acc >= GameConfig.TickDt)
        {
            Acc -= GameConfig.TickDt;
            Ticks++;
        }
        return Ticks;
    }

    //Between the last tick and the next one
    public float Alpha => (float)Math.Min(1.0, Acc / GameConfig.TickDt);
}