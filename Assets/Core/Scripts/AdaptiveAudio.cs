using UnityEngine;

namespace WheelchairVR
{
    [DisallowMultipleComponent]
    [RequireComponent(typeof(GameSession), typeof(MotionFeedbackController))]
    public sealed class AdaptiveAudio : MonoBehaviour
    {
        public enum VolumeChannel { Master, Music, Effects }

        [Header("Synchronized music loops")]
        [SerializeField] private AudioClip calmMusic;
        [SerializeField] private AudioClip motionMusic;

        [Header("Wheelchair")]
        [SerializeField] private AudioClip motorLoop;
        [SerializeField] private AudioClip roughRoadLoop;
        [SerializeField] private AudioClip threshold;
        [SerializeField] private AudioClip collision;

        [Header("Actions")]
        [SerializeField] private AudioClip joystickGrip;
        [SerializeField] private AudioClip itemGrab;
        [SerializeField] private AudioClip itemPlace;
        [SerializeField] private AudioClip door;
        [SerializeField] private AudioClip trash;
        [SerializeField] private AudioClip scan;
        [SerializeField] private AudioClip payment;
        [SerializeField] private AudioClip taskComplete;
        [SerializeField] private AudioClip uiButton;

        private static readonly string[] VolumeKeys =
        {
            "WheelchairVR.Audio.Master", "WheelchairVR.Audio.Music", "WheelchairVR.Audio.Effects"
        };

        private readonly float[] volume = new float[3];
        private GameSession session;
        private EverydayRoute route;
        private GameplayEvents gameplay;
        private MotionFeedbackController motion;

        private GameObject sources;
        private AudioSource musicBed;
        private AudioSource musicTexture;
        private AudioSource motor;
        private AudioSource roughRoad;
        private AudioSource effects;
        private AudioSource ui;

        private float textureMix;
        private float musicPulse;
        private float motorGain;
        private float roadGain;
        private float nextCollisionAt;
        private bool slowing;
        private int completedTasks;

        public float GetVolume(VolumeChannel channel) => volume[(int)channel];

        public void SetVolume(VolumeChannel channel, float value)
        {
            int index = (int)channel;
            value = Mathf.Clamp01(value);
            if (Mathf.Approximately(value, volume[index]))
                return;

            volume[index] = value;
            PlayerPrefs.SetFloat(VolumeKeys[index], value);
            ApplyVolumes();
        }

        public void PlayInterfaceClick() => PlayCue(ui, uiButton, .70f);

        internal void PlayJoystickGrip()
        {
            if (session?.IsRunning == true)
                PlayCue(effects, joystickGrip, .32f);
        }

        private void OnEnable()
        {
            session = GetComponent<GameSession>();
            route = GetComponent<EverydayRoute>();
            gameplay = GetComponent<GameplayEvents>();
            motion = GetComponent<MotionFeedbackController>();
            volume[0] = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKeys[0], .85f));
            volume[1] = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKeys[1], .75f));
            volume[2] = Mathf.Clamp01(PlayerPrefs.GetFloat(VolumeKeys[2], .80f));

            sources = new GameObject("Adaptive Audio Sources");
            sources.transform.SetParent(transform, false);
            musicBed = CreateSource("Calm music", calmMusic);
            musicTexture = CreateSource("Motion music", motionMusic);
            motor = CreateSource("Motor", motorLoop);
            roughRoad = CreateSource("Rough road", roughRoadLoop);
            effects = CreateSource("Game effects");
            ui = CreateSource("Interface effects");
            textureMix = 0f;
            completedTasks = 0;
            ApplyVolumes();

            double start = AudioSettings.dspTime + .10;
            if (musicBed.clip != null)
                musicBed.PlayScheduled(start);
            if (musicTexture.clip != null)
                musicTexture.PlayScheduled(start);

            gameplay.Occurred += OnGameplayEvent;
            session.StateChanged += OnStateChanged;
            OnStateChanged();
        }

        private void OnDisable()
        {
            gameplay.Occurred -= OnGameplayEvent;
            session.StateChanged -= OnStateChanged;
            StopGameSounds();
            musicBed.Stop();
            musicTexture.Stop();
            ui.Stop();
            sources.SetActive(false);
            Destroy(sources);
        }

        private AudioSource CreateSource(string sourceName, AudioClip loop = null)
        {
            var node = new GameObject(sourceName);
            node.transform.SetParent(sources.transform, false);
            var source = node.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.spatialBlend = 0f;
            source.loop = loop != null;
            source.clip = loop;
            return source;
        }

        private void OnStateChanged()
        {
            if (session.IsRunning)
                return;

            StopGameSounds();
            if (session.State == DaySessionState.MainMenu)
                completedTasks = 0;
            else if (session.State == DaySessionState.Success)
                CheckCompletedTasks(ui);
        }

        private void StopGameSounds()
        {
            motor.Stop();
            roughRoad.Stop();
            effects.Stop();
            motorGain = roadGain = musicPulse = nextCollisionAt = 0f;
            slowing = false;
            ApplyVolumes();
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            float textureTarget = 0f;
            if (session.IsRunning)
            {
                textureTarget = UpdateDrivingSounds(motion.Telemetry, motion.Intent, dt);
                CheckCompletedTasks(effects);
            }

            textureMix = Mathf.MoveTowards(textureMix, textureTarget, .9f * dt);
            musicPulse = Mathf.MoveTowards(musicPulse, 0f, .60f * dt);
            ApplyVolumes();
        }

        private float UpdateDrivingSounds(MotionTelemetry telemetry, MotionIntent intent, float dt)
        {
            float speed = telemetry.HasSample ? telemetry.PlanarSpeed : 0f;
            float speedMix = Mathf.InverseLerp(.05f, 2.2f, speed);
            float tilt = Mathf.Clamp01(Mathf.Abs(intent.Pitch) + .75f * Mathf.Abs(intent.Roll));

            motorGain = Mathf.MoveTowards(motorGain, speed > .04f ? .055f + .38f * speedMix : 0f, 2.8f * dt);
            motor.pitch = Mathf.MoveTowards(motor.pitch, .72f + .68f * speedMix + .10f * intent.Pitch, 2.6f * dt);
            UpdateLoop(motor, motorGain);

            bool rollingOnRoughRoad = telemetry.IsGrounded && motion.IsOnRoughSurface && speed >= .08f;
            float surfaceGain = gameplay.IsOnDirt ? .48f : 1f;
            roadGain = Mathf.MoveTowards(roadGain, rollingOnRoughRoad ? surfaceGain * (.16f + .33f * speedMix + .20f * tilt) : 0f, 4f * dt);
            roughRoad.pitch = .83f + .34f * speedMix + .10f * tilt;
            UpdateLoop(roughRoad, roadGain);

            // As with the existing haptic output, releasing the XR stick can brake without a brake button.
            float deceleration = telemetry.IsGrounded && Mathf.Abs(telemetry.ForwardSpeed) > .14f
                ? -telemetry.LongitudinalAcceleration * Mathf.Sign(telemetry.ForwardSpeed) : 0f;
            bool brakingNow = deceleration >= (slowing ? .28f : .52f);
            if (brakingNow)
                PulseBrakingMusic();
            slowing = brakingNow;

            musicTexture.panStereo = .21f * intent.Roll;
            return Mathf.Clamp01(.60f * speedMix + .56f * tilt + .62f * musicPulse);
        }

        private static void UpdateLoop(AudioSource source, float gain)
        {
            if (gain > 0f && !source.isPlaying && source.clip != null)
                source.Play();
            else if (gain <= 0f && source.isPlaying)
                source.Stop();
        }

        private void ApplyVolumes()
        {
            if (musicBed == null)
                return;

            float music = volume[0] * volume[1];
            float sfx = volume[0] * volume[2];
            musicBed.volume = music * (.59f - .16f * textureMix);
            musicTexture.volume = music * .66f * textureMix;
            motor.volume = sfx * motorGain;
            roughRoad.volume = sfx * roadGain;
            effects.volume = ui.volume = sfx;
        }

        private void PulseBrakingMusic()
        {
            if (slowing)
                return;

            slowing = true;
            musicPulse = Mathf.Max(musicPulse, .46f);
        }

        private void OnGameplayEvent(MotionEvent kind, MotionTelemetry telemetry)
        {
            if (!session.IsRunning)
                return;

            switch (kind)
            {
                case MotionEvent.MovementStarted:
                    musicPulse = Mathf.Max(musicPulse, .40f);
                    break;
                case MotionEvent.Braking:
                    PulseBrakingMusic();
                    break;
                case MotionEvent.ThresholdCrossed:
                    PlayCue(effects, threshold, .72f);
                    musicPulse = Mathf.Max(musicPulse, .43f);
                    break;
                case MotionEvent.ObstacleHit:
                    if (Time.unscaledTime < nextCollisionAt)
                        break;

                    nextCollisionAt = Time.unscaledTime + .18f;
                    PlayCue(effects, collision, Mathf.Lerp(.38f, .84f,
                        Mathf.InverseLerp(.25f, 1.6f, gameplay.LastCollisionImpact)));
                    musicPulse = Mathf.Max(musicPulse, .52f);
                    break;
                case MotionEvent.ItemPickedUp:
                    PlayCue(effects, itemGrab, .62f);
                    break;
                case MotionEvent.ItemPlaced:
                    PlayCue(effects, itemPlace, .60f);
                    break;
                case MotionEvent.DoorOpened:
                case MotionEvent.DoorClosed:
                case MotionEvent.MailboxOpened:
                    PlayCue(effects, door, .68f);
                    break;
                case MotionEvent.TrashDisposed:
                    PlayCue(effects, trash, .73f);
                    musicPulse = Mathf.Max(musicPulse, .61f);
                    break;
                case MotionEvent.ProductScanned:
                    PlayCue(effects, scan, .59f);
                    musicPulse = Mathf.Max(musicPulse, .38f);
                    break;
                case MotionEvent.CheckoutPaid:
                    PlayCue(effects, payment, .65f);
                    musicPulse = Mathf.Max(musicPulse, .68f);
                    break;
            }
        }

        private void CheckCompletedTasks(AudioSource output)
        {
            int current = (route.HomeTidied ? 1 << (int)DayTask.TidyHome : 0) |
                (route.WasteDisposed ? 1 << (int)DayTask.TakeOutWaste : 0) |
                (route.ShoppingCompleted ? 1 << (int)DayTask.BuyGroceries : 0) |
                (route.DinnerPrepared ? 1 << (int)DayTask.PrepareDinner : 0);

            if ((current & ~completedTasks) == 0)
                return;

            completedTasks |= current;
            PlayCue(output, taskComplete, .73f);
            musicPulse = Mathf.Max(musicPulse, .83f);
        }

        private static void PlayCue(AudioSource output, AudioClip clip, float gain)
        {
            if (output != null && output.isActiveAndEnabled && clip != null)
                output.PlayOneShot(clip, gain);
        }
    }
}
