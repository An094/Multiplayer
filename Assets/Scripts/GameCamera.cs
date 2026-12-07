using UnityEngine;
using UnityEngine.InputSystem;

/// <summary>Right drag: orbit. Middle drag: pan. Wheel: zoom. The demo sets a pose with "cam x z distance pitch yaw".</summary>
public sealed class GameCamera : MonoBehaviour
{
    public Vector3 Focus;
    public float Distance = 24f;
    public float Pitch = 58f;
    public float Yaw;

    public void Set(float x, float z, float distance, float pitch, float yaw)
    {
        Focus = new Vector3(x, 0f, z);
        Distance = distance;
        Pitch = pitch;
        Yaw = yaw;
        Apply();
    }

    /// <summary>Place the camera: look at Focus from Distance metres away, tilted down by Pitch, turned by Yaw.</summary>
    public void Apply()
    {
        var rot = Quaternion.Euler(Pitch, Yaw, 0f);
        transform.SetPositionAndRotation(Focus - rot * Vector3.forward * Distance, rot);
    }

    void LateUpdate()
    {
        var m = Mouse.current;
        if (m != null && !GameUI.IsPointerOver)
        {
            Vector2 d = m.delta.ReadValue();
            if (m.rightButton.isPressed) // orbit around the focus point
            {
                Yaw += d.x * 0.25f;
                Pitch = Mathf.Clamp(Pitch - d.y * 0.25f, 12f, 89f);
            }
            if (m.middleButton.isPressed) // pan along the floor, faster when zoomed out
            {
                Vector3 right = Vector3.ProjectOnPlane(transform.right, Vector3.up).normalized;
                Vector3 fwd = Vector3.ProjectOnPlane(transform.forward, Vector3.up).normalized;
                Focus -= (right * d.x + fwd * d.y) * Distance * 0.002f;
            }
            float wheel = m.scroll.ReadValue().y; // zoom 10 % per notch
            if (Mathf.Abs(wheel) > 0.01f) Distance = Mathf.Clamp(Distance * (wheel > 0 ? 0.9f : 1.1f), 5f, 80f);
        }
        Apply();
    }
}
