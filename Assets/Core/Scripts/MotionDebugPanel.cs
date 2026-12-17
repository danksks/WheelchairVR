using UnityEngine;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(MotionFeedbackController))]
    public sealed class MotionDebugPanel : MonoBehaviour
    {
        [SerializeField] private bool showDeveloperPanel;

        private MotionFeedbackController motion;

        private HapticFeedbackController haptics;
        private string inputStatus;
        private string futuriftStatus;
        private string hapticsStatus;
        private string operatorCommands;

        public void SetOperatorStatus(string input, string futurift, string hapticsLine, string commands)
        {
            inputStatus = input;
            futuriftStatus = futurift;
            hapticsStatus = hapticsLine;
            operatorCommands = commands;
        }

        private void Awake()
        {
            motion = GetComponent<MotionFeedbackController>();
            haptics = GetComponent<HapticFeedbackController>();
        }

        private void OnGUI()
        {
            if ((!showDeveloperPanel && inputStatus == null) || Event.current.type != EventType.Repaint)
                return;

            MotionTelemetry data = motion.Telemetry;
            MotionIntent intent = motion.Intent;
            bool hasOperatorStatus = inputStatus != null;
            var area = new Rect(12f, 12f, hasOperatorStatus ? 620f : 324f, hasOperatorStatus ? 301f : 207f);
            GUI.Box(area, "Motion Feedback");
            float x = area.x + 12f;
            float y = area.y + 22f;
            bool sdkActive = haptics != null && haptics.IsSdkSession;
            string mode = sdkActive ? "bHaptics Player" : "Simulation";
            GUI.Label(new Rect(x, y, 300f, 20f), "bHaptics: " + mode);
            GUI.Label(new Rect(x, y + 19f, 300f, 20f), "Motion intent (normalized)");
            GUI.Label(new Rect(x, y + 38f, 300f, 20f), $"Speed {data.PlanarSpeed:F2} m/s    aZ {data.LongitudinalAcceleration:+0.00;-0.00;0.00} m/s²");
            GUI.Label(new Rect(x, y + 57f, 300f, 20f), $"Yaw {data.YawRate:+0.00;-0.00;0.00} rad/s    Slopes Z {data.LongitudinalSlope:F1}° X {data.LateralSlope:F1}°");
            string surface = data.IsGrounded ? motion.IsOnRoughSurface ? "Rough" : "Ground" : "No ground";
            GUI.Label(new Rect(x, y + 76f, 300f, 20f), $"Surface: {surface}    Brake: {(data.IsBraking ? "On" : "Off")}");
            GUI.Label(new Rect(x, y + 95f, 300f, 20f), $"Last event: {motion.LastEvent?.ToString() ?? "—"}");
            DrawAxis(x, y + 116f, "Pitch", intent.Pitch);
            DrawAxis(x, y + 139f, "Roll", intent.Roll);
            if (hasOperatorStatus)
            {
                GUI.Label(new Rect(x, y + 179f, 594f, 20f), "Input: " + inputStatus);
                GUI.Label(new Rect(x, y + 198f, 594f, 20f), futuriftStatus);
                GUI.Label(new Rect(x, y + 217f, 594f, 38f), hapticsStatus);
                GUI.Label(new Rect(x, y + 255f, 594f, 20f), operatorCommands);
            }
            GUI.Label(new Rect(x, y + 159f, 300f, 20f), $"Last haptic: {(haptics != null ? haptics.LastRequestedEffect : null) ?? "—"}");
        }

        private static void DrawAxis(float x, float y, string label, float value)
        {
            GUI.Label(new Rect(x, y, 105f, 20f), $"{label} {value:+0.00;-0.00;0.00}");
            const float halfWidth = 94f;
            var track = new Rect(x + 107f, y + 5f, halfWidth * 2f, 10f);
            var centre = track.x + halfWidth;
            Color previousColor = GUI.color;
            GUI.color = new Color(0.25f, 0.29f, 0.33f);
            GUI.DrawTexture(track, Texture2D.whiteTexture);
            GUI.color = new Color(0.28f, 0.83f, 0.72f);
            GUI.DrawTexture(new Rect(centre + Mathf.Min(0f, value) * halfWidth, track.y,
                Mathf.Abs(value) * halfWidth, track.height), Texture2D.whiteTexture);
            GUI.color = Color.white;
            GUI.DrawTexture(new Rect(centre, track.y - 1f, 1f, track.height + 2f), Texture2D.whiteTexture);
            GUI.color = previousColor;
        }
    }
}
