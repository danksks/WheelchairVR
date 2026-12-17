using UnityEngine;

namespace WheelchairVR
{
    public interface IMotionFeedback
    {
        void BeginSession();
        void Write(MotionIntent intent);
        void EndSession();
    }

    [DefaultExecutionOrder(105)]
    [DisallowMultipleComponent]
    public sealed class SimulatedMotionFeedback : MonoBehaviour, IMotionFeedback
    {
        private Vector2 commandSpeed;
        private float elapsed;

        public MotionIntent LastIntent { get; private set; }
        public Vector2 LastCommandDegrees { get; private set; }
        public bool IsSessionActive { get; private set; }

        public void BeginSession()
        {
            LastIntent = default;
            IsSessionActive = isActiveAndEnabled;
        }

        public void Write(MotionIntent intent)
        {
            if (IsSessionActive)
                LastIntent = intent;
        }

        public void EndSession()
        {
            IsSessionActive = false;
            LastIntent = default;
        }

        private void FixedUpdate()
        {
            elapsed += Time.fixedDeltaTime;
            while (elapsed >= MotionCommandLimiter.Interval)
            {
                elapsed -= MotionCommandLimiter.Interval;
                var limits = new Vector2(MotionIntent.ReferencePitchDegrees, MotionIntent.ReferenceRollDegrees);
                LastCommandDegrees = MotionCommandLimiter.Step(LastCommandDegrees, LastIntent.Degrees,
                    limits, ref commandSpeed, MotionCommandLimiter.Interval);
            }
        }

        private void OnDisable()
        {
            EndSession();
            LastCommandDegrees = commandSpeed = Vector2.zero;
            elapsed = 0f;
        }
    }
}
