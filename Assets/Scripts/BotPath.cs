
using UnityEngine;

public enum BotKind
{
    Circle,
    Square,
    Line
}

[System.Serializable]
public sealed class BotPath
{
    public BotKind Kind;

    public Vector2 Center;
    /// <summary>Radius (circle), half side (square) or half length (line), metres.</summary>
    public float Size = 3f;
    public float Speed = 5f;

    public BotPath() { }

    public BotPath(BotKind kind, Vector2 center, float size, float speed)
    {
        Kind = kind; Center = center; Size = size; Speed = speed;
    }

    /// <summary>Where the bot is, and its velocity, at server time <paramref name="time"/>.</summary>
    public MoveState At(double time)
    {
        float t = (float)time;
        switch (Kind)
        {
            case BotKind.Circle:
                {
                    // Angular speed w = v / r; the angle grows with time. Velocity is tangent to the circle.
                    float w = Speed / Size;
                    float a = w * t;
                    return new MoveState(Center + new Vector2(Mathf.Cos(a), Mathf.Sin(a)) * Size,
                                           new Vector2(-Mathf.Sin(a), Mathf.Cos(a)) * Speed);
                }
            case BotKind.Line:
                {
                    // Back and forth between a and b. leg = time for one way; c = time into the current there-and-back.
                    float leg = 2f * Size / Speed;
                    float c = Mathf.Repeat(t, 2f * leg);
                    Vector2 a = Center - new Vector2(Size, 0f), b = Center + new Vector2(Size, 0f);
                    return c < leg
                        ? new MoveState(Vector2.Lerp(a, b, c / leg), Vector2.right * Speed)
                        : new MoveState(Vector2.Lerp(b, a, (c - leg) / leg), Vector2.left * Speed);
                }
            default:
                {
                    // Square: four legs at constant speed, with a sharp 90° turn at each corner (doc 07 §2).
                    Vector2[] corner =
                    {
                        Center + new Vector2(-Size, -Size), Center + new Vector2(Size, -Size),
                        Center + new Vector2(Size, Size), Center + new Vector2(-Size, Size),
                    };
                    float leg = 2f * Size / Speed;
                    float c = Mathf.Repeat(t, 4f * leg);
                    int i = Mathf.Min(3, (int)(c / leg)); // which leg we are on
                    Vector2 from = corner[i], to = corner[(i + 1) % 4];
                    return new MoveState(Vector2.Lerp(from, to, (c - i * leg) / leg), (to - from).normalized * Speed);
                }
        }
    }
}
