namespace WheelchairVR
{
    public interface IHapticFeedback
    {
        string LastRequestedEffect { get; }
        void Play(string eventId, float intensity = 1f);
        void StopEffect(string eventId);
        void Stop();
    }

    public sealed class SimulatedHapticFeedback : IHapticFeedback
    {
        public string LastRequestedEffect { get; private set; }
        public string LastStoppedEffect { get; private set; }
        public float LastIntensity { get; private set; }
        public int RequestCount { get; private set; }

        public void Play(string eventId, float intensity = 1f)
        {
            LastRequestedEffect = eventId;
            LastIntensity = intensity;
            RequestCount++;
        }

        public void StopEffect(string eventId) => LastStoppedEffect = eventId;

        public void Stop()
        {
            LastRequestedEffect = LastStoppedEffect = null;
            LastIntensity = 0f;
            RequestCount = 0;
        }
    }
}
