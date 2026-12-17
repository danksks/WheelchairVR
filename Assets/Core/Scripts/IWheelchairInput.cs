using UnityEngine;

namespace WheelchairVR
{
    public interface IWheelchairInput
    {
        WheelchairCommand ReadCommand();
    }

    public readonly struct WheelchairCommand
    {
        public float Throttle { get; }
        public float Steering { get; }
        public bool Brake { get; }

        public WheelchairCommand(float throttle, float steering, bool brake = false)
        {
            Throttle = ClampAxis(throttle);
            Steering = ClampAxis(steering);
            Brake = brake;
        }

        public static WheelchairCommand FromStick(Vector2 stick, float deadZone)
        {
            var axes = new Vector2(ClampAxis(stick.x), ClampAxis(stick.y));
            float radius = axes.magnitude;
            float threshold = Mathf.Clamp(ClampAxis(deadZone), 0f, 0.95f);
            if (radius <= threshold)
                return default;

            // Rescale the live range to avoid a jump when the stick leaves the dead zone.
            Vector2 command = axes / radius * Mathf.InverseLerp(threshold, 1f, radius);
            return new WheelchairCommand(command.y, command.x);
        }

        private static float ClampAxis(float value)
        {
            return float.IsNaN(value) || float.IsInfinity(value) ? 0f : Mathf.Clamp(value, -1f, 1f);
        }
    }
}
