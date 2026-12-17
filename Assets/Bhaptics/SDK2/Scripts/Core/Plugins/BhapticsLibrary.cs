using System.Collections.Generic;
using UnityEngine;
#if UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
using System.Linq;
#endif

namespace Bhaptics.SDK2
{
    /// <summary>
    /// Contains the functions for using haptic devices from bHaptics.
    /// </summary>
    public class BhapticsLibrary
    {
        private static readonly object Lock = new object();
        private static readonly List<HapticDevice> EmptyDevices = new List<HapticDevice>();

        private static readonly int[] WaveformMotors = new int[8];
        private static readonly int[] WaveformPlayTimes = new int[8];
        private static readonly int[] WaveformShapes = new int[8];

#if UNITY_ANDROID && !UNITY_EDITOR
        private static AndroidHaptic android = null;
#endif
#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
        private static readonly IBhapticsBackend AppleBackend = new AppleBleBackend();
#endif

        private static bool _initialized = false;
        private static bool isAvailable = false;
        private static bool isAvailableChecked = false;

        private static bool enableUniversalConf = true;
        private static RuntimePlatform[] excludeUniversalPlatforms =
        {
            RuntimePlatform.Android,
            RuntimePlatform.WindowsPlayer,
            RuntimePlatform.OSXPlayer,
            RuntimePlatform.IPhonePlayer
        };

        public static bool enableUniversal = UniversalEnabled();

        private static Universal.BhapticsTcpClient _client = new Universal.BhapticsTcpClient();


        private static bool UniversalEnabled()
        {
            if (!enableUniversalConf)
            {
                return false;
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return false;
#else
            foreach (var excludeUniversalPlatform in excludeUniversalPlatforms)
            {
                if (Application.platform == excludeUniversalPlatform)
                {
                    return false;
                }
            }

            return true;
#endif
        }


        public static bool IsBhapticsAvailable(bool isAutoRunPlayer)
        {
            if (isAvailableChecked)
            {
                return isAvailable;
            }

            return IsBhapticsAvailableForce(isAutoRunPlayer);
        }

        public static bool IsBhapticsAvailableForce(bool isAutoRunPlayer)
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (android == null)
            {
                BhapticsLogManager.LogErrorFormat("IsBhapticsAvailable() android object not initialized.");
                isAvailable = false;
                return isAvailable;
            }

            android.RefreshPairing();
            isAvailable = android.CheckBhapticsAvailable();
            isAvailableChecked = true;
            return isAvailable;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN
            if (!bhaptics_library.isPlayerInstalled())
            {
                isAvailable = false;
                isAvailableChecked = true;
                return isAvailable;
            }

            if (!bhaptics_library.isPlayerRunning() && isAutoRunPlayer)
            {
                BhapticsLogManager.LogFormat("bHaptics Player(PC) is not running, so try launch it.");
                bhaptics_library.launchPlayer(true);
            }
            isAvailable = true;
            isAvailableChecked = true;

            return isAvailable;
#elif UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            isAvailable = bhaptics_library.wsIsConnected();
            if (isAvailable)
            {
                isAvailableChecked = true;
            }
            return isAvailable;
#else
            isAvailable = true;
            isAvailableChecked = true;

            return isAvailable;
#endif
        }



        public static bool Initialize(string appId, string apiKey, string json, bool autoRequestBluetoothPermission = true)
        {
            lock (Lock)
            {
                if (_initialized)
                {
                    return false;
                }
                _initialized = true;
            }

            if (enableUniversal)
            {
                _client.Initialize(appId, apiKey, json);
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            BhapticsLogManager.Log("BhapticsLibrary - Initialize() Apple");
            return AppleBackend.Initialize(appId, apiKey, json);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android == null)
            {
                BhapticsLogManager.Log("BhapticsLibrary - Initialize ");
                android = new AndroidHaptic();
                android.InitializeWithPermission(appId, apiKey, json, autoRequestBluetoothPermission);
                _initialized = true;
                return true;
            }

            return false;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            if (bhaptics_library.wsIsConnected())
            {
                BhapticsLogManager.Log("BhapticsLibrary - connection already opened");
                //return false;       // NOTE-230117      Temporary comment out for IL2CPP
            }

            BhapticsLogManager.Log("BhapticsLibrary - Initialize()");
            return bhaptics_library.registryAndInit(apiKey, appId, json);
#else
            return false;
#endif
        }

        public static void Destroy()
        {
            if (enableUniversal)
            {
                _client.Destroy();
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            AppleBackend.StopAll();
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                android.Dispose();
                android = null;
            }
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            BhapticsLogManager.LogFormat("Destroy()");
            bhaptics_library.wsClose();
#endif

            _initialized = false;
        }

        /// <summary>
        /// checks if the same device as the type in the parameter is connected.
        /// </summary>
        /// <param name="type">type of device</param>
        /// <returns>true if there are more than zero connected devices.</returns>
        public static bool IsConnect(PositionType type)
        {
            if (!isAvailable)
            {
                return false;
            }

            return GetConnectedDevices(type).Count > 0;
        }

        /// <summary>
        /// Play haptic event, with adjusting the strength, duration, and direction of the haptic.
        /// <para>eventId refers to the name of an event as defined on <a href="https://developer.bhaptics.com">developer.bhaptics.com</a></para>
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to play.</param>
        /// <param name="intensity">The haptic intensity is multiplied by this value.</param>
        /// <param name="duration">The haptic duration is multiplied by this value.</param>
        /// <param name="angleX">Rotate haptic counterclockwise around the global Vector3.up. Valid range is: [0.0f - 360.0f]</param>
        /// <param name="offsetY">Move haptic up or down. Valid range is: [-0.5f - 0.5f]</param>
        /// <param name="requestId">Optional caller-supplied request ID to identify this playback. If omitted or negative, a random ID is generated.</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlayParam(string eventId, float intensity = 1.0f, float duration = 1.0f, float angleX = 0.0f, float offsetY = 0.0f, int requestId = -1)
        {
            return Play(eventId, 0, intensity, duration, angleX, offsetY, requestId);
        }

        /// <summary>
        /// Play haptic event, with adjusting the direction of the haptic.
        /// <para>eventId refers to the name of an event as defined on <a href="https://developer.bhaptics.com">developer.bhaptics.com</a></para>
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to play.</param>
        /// <param name="angleX">Rotate haptic counterclockwise around the global Vector3.up. Valid range is: [0.0f - 360.0f]</param>
        /// <param name="offsetY">Move haptic up or down. Valid range is: [-0.5f - 0.5f]</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlayAngle(string eventId, float angleX, float offsetY)
        {
            return PlayParam(eventId, 1.0f, 1.0f, angleX, offsetY);
        }


        /// <summary>
        /// Play haptic event, with adjusting the strength, duration, and direction of the haptic.
        /// <para>eventId refers to the name of an event as defined on <a href="https://developer.bhaptics.com">developer.bhaptics.com</a></para>
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to play.</param>
        /// <param name="startMillis">The playback start position in milliseconds. The event starts from this point, skipping the part before it. e.g. with startMillis = 20, a 10000ms-long event plays from 20ms to the end (the first 20ms are skipped).</param>
        /// <param name="intensity">The haptic intensity is multiplied by this value.</param>
        /// <param name="duration">The haptic duration is multiplied by this value.</param>
        /// <param name="angleX">Rotate haptic counterclockwise around the global Vector3.up. Valid range is: [0.0f - 360.0f]</param>
        /// <param name="offsetY">Move haptic up or down. Valid range is: [-0.5f - 0.5f]</param>
        /// <param name="requestId">Optional caller-supplied request ID to identify this playback. If omitted or negative, a random ID is generated.</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int Play(string eventId, int startMillis = 0, float intensity = 1f, float duration = 1.0f, float angleX = 0.0f, float offsetY = 0.0f, int requestId = -1)
        {
            if (!isAvailable)
            {
                return -1;
            }

            if (eventId == null || eventId.Equals(string.Empty))
            {
                return -1;
            }

            if (startMillis < 0)
            {
                return -1;
            }

            if (requestId < 0)
            {
                requestId = UnityEngine.Random.Range(1, int.MaxValue);
            }

            if (enableUniversal)
            {
                int result = _client.Play(eventId, requestId, startMillis, intensity, duration, angleX, offsetY);

                // In the Editor(universal test mode), fall through so the native path also plays.
                if (!Application.isEditor)
                {
                    return result;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.Play(eventId, requestId, startMillis, intensity, duration, angleX, offsetY);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.Play(eventId, requestId, startMillis, intensity, duration, angleX, offsetY);
            }

            return -1;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.playWithStartTime(eventId, requestId, startMillis, intensity, duration, angleX, offsetY);
#else
            return -1;
#endif
        }

        /// <summary>
        /// Play the haptic repeatedly. Additionally, like the function PlayHapticWithOption, you can adjust the strength, duration, and direction of the haptic.
        /// <para>eventId refers to the name of an event as defined on <a href="https://developer.bhaptics.com">developer.bhaptics.com</a></para>
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to play.</param>
        /// <param name="intensity">The haptic intensity is multiplied by this value.</param>
        /// <param name="duration">The haptic duration is multiplied by this value.</param>
        /// <param name="angleX">Rotate haptic counterclockwise around the global Vector3.up. Valid range is: [0.0f - 360.0f]</param>
        /// <param name="offsetY">Move haptic up or down. Valid range is: [-0.5f - 0.5f]</param>
        /// <param name="interval">The time interval between loops, measured in milliseconds.</param>
        /// <param name="maxCount">The number of loops.</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlayLoop(string eventId, float intensity = 1.0f, float duration = 1.0f, float angleX = 0.0f, float offsetY = 0.0f, int interval = 200, int maxCount = 999999)
        {
            if (!isAvailable)
            {
                return -1;
            }

            if (eventId == null || eventId.Equals(string.Empty))
            {
                return -1;
            }

            int requestId = UnityEngine.Random.Range(1, int.MaxValue);

            if (enableUniversal)
            {
                int result = _client.PlayLoop(eventId, requestId, intensity, duration, angleX, offsetY, interval, maxCount);

                if (!Application.isEditor)
                {
                    return result;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.PlayLoop(eventId, intensity, duration, angleX, offsetY, interval, maxCount);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.PlayLoop(eventId, requestId, intensity, duration, angleX, offsetY, interval, maxCount);
            }

            return -1;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.playLoop(eventId, requestId, intensity, duration, angleX, offsetY, interval, maxCount);
#else
            return -1;
#endif
        }

        /// <summary>
        /// Play the haptic repeatedly.
        /// <para>eventId refers to the name of an event as defined on <a href="https://developer.bhaptics.com">developer.bhaptics.com</a></para>
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to play.</param>
        /// <param name="interval">The time interval between loops, measured in milliseconds.</param>
        /// <param name="maxCount">The number of loops.</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlayLoopOnly(string eventId, int interval = 200, int maxCount = 999999)
        {
            return PlayLoop(eventId, 1.0f, 1.0f, 0.0f, 0.0f, interval, maxCount);
        }

        /// <summary>
        /// Play haptic feedback on the specific haptic actuator. You can use this function without creating an event.
        /// </summary>
        /// <param name="position">
        /// <para>type of device(int)</para>
        /// <para> 0 = <see cref="PositionType.Vest"/></para>
        /// <para> 1 = <see cref="PositionType.ForearmL"/> || 2 = <see cref="PositionType.ForearmR"/> || 3 = <see cref="PositionType.Head"/> || 4 = <see cref="PositionType.HandL"/> || 5 = <see cref="PositionType.HandR"/> </para>
        /// <para> 6 = <see cref="PositionType.FootL"/> || 7 = <see cref="PositionType.ForearmR"/> || 8 = <see cref="PositionType.GloveL"/> || 9 = <see cref="PositionType.GloveR"/> </para>
        /// </param>
        /// <param name="motors">Assign the length of the array by the number of motors for device. Values in the array means motors' intensity. Valid range for each value in the array is: [1 - 100]</param>
        /// <param name="durationMillis">The duration of haptic, measured in millisecond. Greater than or equal to 100 is recommended.</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlayMotors(int position, int[] motors, int durationMillis)
        {
            if (!isAvailable)
            {
                return -1;
            }

            int requestId = UnityEngine.Random.Range(1, int.MaxValue);

            if (enableUniversal)
            {
                int result = _client.PlayMotors(position, requestId, motors, durationMillis);

                if (!Application.isEditor)
                {
                    return result;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.PlayMotors(position, motors, durationMillis);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.PlayMotors(position, motors, durationMillis);
            }

            return -1;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.playDot(requestId, position, durationMillis, motors, motors.Length);
#else
            return -1;
#endif
        }

        /// <summary>
        /// Initiates a single motor vibration based on the specified parameters.
        /// <para>Note: This function incurs significant overhead and is recommended for simple tests only.
        /// For production or repeated calls, consider caching arrays and using the PlayMotor function to reduce overhead and enhance performance.</para>
        /// </summary>
        /// <param name="position">
        /// <para>type of device(int)</para>
        /// <para> 0 = <see cref="PositionType.Vest"/></para>
        /// <para> 1 = <see cref="PositionType.ForearmL"/> || 2 = <see cref="PositionType.ForearmR"/> || 3 = <see cref="PositionType.Head"/> || 4 = <see cref="PositionType.HandL"/> || 5 = <see cref="PositionType.HandR"/> </para>
        /// <para> 6 = <see cref="PositionType.FootL"/> || 7 = <see cref="PositionType.ForearmR"/> || 8 = <see cref="PositionType.GloveL"/> || 9 = <see cref="PositionType.GloveR"/> </para>
        /// </param>
        /// <param name="motorNumber">The number of the motor to vibrate</param>
        /// <param name="intensity">vibration intensity</param>
        /// <param name="durationMillis">The duration of haptic, measured in millisecond. Greater than or equal to 100 is recommended.</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlaySingleMotor(PositionType position, int motorNumber, int intensity, int durationMillis)
        {
            int[] devices;
            switch (position)
            {
                case PositionType.Vest: devices = new int[32]; break;
                case PositionType.ForearmL: devices = new int[3]; break;
                case PositionType.ForearmR: devices = new int[3]; break;
                case PositionType.Head: devices = new int[4]; break;
                case PositionType.HandL: devices = new int[3]; break;
                case PositionType.HandR: devices = new int[3]; break;
                case PositionType.FootL: devices = new int[3]; break;
                case PositionType.FootR: devices = new int[3]; break;
                case PositionType.GloveL: devices = new int[8]; break;
                case PositionType.GloveR: devices = new int[8]; break;

                default: Debug.LogError($"Invalid position type."); return -1;
            }
            devices[motorNumber] = intensity;

            return PlayMotors((int)position, devices, durationMillis);
        }

        /// <summary>
        /// TactGlove Only. Play haptics in TactGlove. Unlike using PlayMotors, you can finely adjust haptic duration and vibration intensity changes. This allows for even finer expression of haptic feedback.
        /// <para>Each array must have six (TactGlove DK2) or eight (TactGlove DK3) elements, all three arrays the same length.</para>
        /// </summary>
        /// <param name="positionType">
        /// <para>type of device</para>
        /// <para> 8 = <see cref="PositionType.GloveL"/> || 9 = <see cref="PositionType.GloveR"/> </para>
        /// </param>
        /// <param name="motorValues">
        /// <para> An array of motor intensities. The array length must match the number of motors in the TactGlove: six (TactGlove DK2) or eight (TactGlove DK3). Valid range for each value in the array is: [1 - 100] </para>
        /// <para> Index 0: Tip of the thumb </para>
        /// <para> Index 1: Tip of the index finger </para>
        /// <para> Index 2: Tip of the middle finger </para>
        /// <para> Index 3: Tip of the ring finger </para>
        /// <para> Index 4: Tip of the little finger </para>
        /// <para> Index 5: On the wrist </para>
        /// <para> Index 6: the palm area below the thumb </para>
        /// <para> Index 7: the palm area below the pinky </para>
        /// </param>
        /// <param name="playTimeValues">
        /// <para> An array with the same length as motorValues (6 or 8), each element representing a time interval for actuation, with time defined using Bhaptics.SDK2.GlovePlayTime enums.</para>
        /// <para> (5ms : 1  /  10ms : 2  /  20ms : 4  /  30ms : 6  /  40ms : 8)</para>
        /// </param>
        /// <param name="shapeValues">
        /// <para>  An array with the same length as motorValues (6 or 8), each element representing the forms of haptic intensity changes over time, specified by the Bhaptics.SDK2.GloveShapeValue enums. </para>
        /// <para> Constant : Constant intensity for the duration </para>
        /// <para> Decreasing : Starts at the specified intensity and decreases by half </para>
        /// <para> Increasing : Starts at half of the specified intensity and increases to the specified one. </para>
        /// </param>
        /// <param name="frequency">
        /// <para> [TactGlove DK3 only] Vibration frequency in Hz of the DK3 glove's own actuators. This affects only the DK3 glove itself; it does NOT change the operating frequency of any other connected device. 80 is the device default. Has no effect on DK2 gloves or on the universal(TCP) path. </para>
        /// </param>
        /// <param name="repeatCount">
        /// <para> Number of times to repeat the waveform from 1. 0 plays once. </para>
        /// </param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlayWaveform(PositionType positionType, int[] motorValues, GlovePlayTime[] playTimeValues, GloveShapeValue[] shapeValues, int frequency = 80, int repeatCount = 0)
        {
            if (!isAvailable)
            {
                return -1;
            }

            // DK2 = 6 motors, DK3 = 8 motors
            int motorLen = motorValues.Length;
            if ((motorLen != 6 && motorLen != 8) || playTimeValues.Length != motorLen || shapeValues.Length != motorLen)
            {
                BhapticsLogManager.LogError("[bHaptics] BhapticsLibrary - PlayWaveform() 'motorValues, playTimeValues, shapeValues' require 6 (DK2) or 8 (DK3) values each, all the same length.");
                return -1;
            }

            for (int i = 0; i < 8; i++)
            {
                WaveformMotors[i]    = i < motorLen ? motorValues[i]         : 0;
                WaveformPlayTimes[i] = i < motorLen ? (int)playTimeValues[i] : 0;
                WaveformShapes[i]    = i < motorLen ? (int)shapeValues[i]    : 0;
            }

            int requestId = UnityEngine.Random.Range(1, int.MaxValue);

            if (enableUniversal)
            {
                int result = _client.PlayWaveform((int)positionType, requestId, WaveformMotors, WaveformPlayTimes, WaveformShapes, frequency, repeatCount);

                if (!Application.isEditor)
                {
                    return result;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.PlayWaveform((int)positionType, WaveformMotors, WaveformPlayTimes, WaveformShapes, motorLen, frequency, repeatCount);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.PlayGloveDK3((int)positionType, WaveformMotors, WaveformPlayTimes, WaveformShapes, frequency, repeatCount);
            }

            return -1;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.playWaveformDk3(requestId, (int)positionType, WaveformMotors, WaveformPlayTimes, WaveformShapes, frequency, repeatCount, 8);
#else
            return -1;
#endif
        }

        /// <summary>
        /// <para>Play haptic around specific coordinates. Unlike PlayMotors function, which specifies the haptic intensity for each haptic actuator individually, this method specify the haptic intensity for particular coordinates.</para>
        /// <para>When specifying haptic position, PlayMotors offers discrete control, while PlayPath is more continuous. PlayMotors assigns intensity to individual actuators, whereas PlayPath allows intensity specification for specific coordinates (between 0 and 1 for both X and Y axis), causing nearby actuators to vibrate accordingly.</para>
        /// <para>You can put multiple coordinates with multiple intensities. Note that all actuators around these coordinates in the array will activate simultaneously (at the same time), not sequentially. Moreover, the size of all arrays must be the same.</para>
        /// <para>By continuously calling this function while gradually changing the values, you can achieve the effect of a moving haptic point.</para>
        /// </summary>
        /// <param name="position">
        /// <para>type of device(int)</para>
        /// <para> 0 = <see cref="PositionType.Vest"/></para>
        /// <para> 1 = <see cref="PositionType.ForearmL"/> || 2 = <see cref="PositionType.ForearmR"/> || 3 = <see cref="PositionType.Head"/> || 4 = <see cref="PositionType.HandL"/> || 5 = <see cref="PositionType.HandR"/> </para>
        /// <para> 6 = <see cref="PositionType.FootL"/> || 7 = <see cref="PositionType.ForearmR"/> || 8 = <see cref="PositionType.GloveL"/> || 9 = <see cref="PositionType.GloveR"/> </para>
        /// </param>
        /// <param name="xValues">Assign X coordinate. Valid range for each value in the array is: [0.0f - 1.0f]</param>
        /// <param name="yValues">Assign Y coordinate. Valid range for each value in the array is: [0.0f - 1.0f]</param>
        /// <param name="intensityValues">Assign the length of the array by the number of coordinate. Values in the array means coordinates' intensity. Valid range for each value in the array is: [1 - 100]</param>
        /// <param name="duration">The duration of haptic, measured in millisecond. Greater than or equal to 100 is recommended.</param>
        /// <returns>requestId. You can use the requestId to stop the haptic. It returns -1 if the return fails.</returns>
        public static int PlayPath(int position, float[] xValues, float[] yValues, int[] intensityValues, int duration)
        {
            if (!isAvailable)
            {
                return -1;
            }

            int requestId = UnityEngine.Random.Range(1, int.MaxValue);

            if (enableUniversal)
            {
                int result = _client.PlayPath(position, requestId, xValues, yValues, intensityValues, duration);

                if (!Application.isEditor)
                {
                    return result;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.PlayPath(position, xValues, yValues, intensityValues, duration);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.PlayPath(position, xValues, yValues, intensityValues, duration);
            }

            return -1;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.playPath(requestId, position, duration, xValues, yValues, intensityValues, xValues.Count());
#else
            return -1;
#endif
        }

        /// <summary>
        /// Pauses an active haptic event. Use PauseByEventId(string eventId) to pause a specific haptic event. The paused event can later be resumed using ResumeByEventId(string eventId).
        /// <para>eventId refers to the name of an event as defined on <a href="https://developer.bhaptics.com">developer.bhaptics.com</a></para>
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to pause.</param>
        public static void PauseByEventId(string eventId)
        {
            if (!isAvailable)
            {
                return;
            }

            if (eventId == null || eventId.Equals(string.Empty))
            {
                return;
            }

            if (enableUniversal)
            {
                _client.PausePlay(eventId);

                if (!Application.isEditor)
                {
                    return;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            AppleBackend.PauseByEventId(eventId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                android.Pause(eventId);
            }
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            bhaptics_library.pause(eventId);
#endif
        }

        /// <summary>
        /// Resumes a paused haptic event. Use ResumeByEventId(string eventId) to resume playback from the position it was paused at.
        /// <para>eventId refers to the name of an event as defined on <a href="https://developer.bhaptics.com">developer.bhaptics.com</a></para>
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to resume.</param>
        public static void ResumeByEventId(string eventId)
        {
            if (!isAvailable)
            {
                return;
            }

            if (eventId == null || eventId.Equals(string.Empty))
            {
                return;
            }

            if (enableUniversal)
            {
                _client.ResumePlay(eventId);

                if (!Application.isEditor)
                {
                    return;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            AppleBackend.ResumeByEventId(eventId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                android.Resume(eventId);
            }
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            bhaptics_library.resume(eventId);
#endif
        }

        /// <summary>
        /// Stop the haptic event by Event ID.
        /// </summary>
        /// <param name="eventId">Name of haptic event which you want to stop.</param>
        /// <returns>Returns whether the stop was successful.</returns>
        public static bool StopByEventId(string eventId)
        {
            if (!isAvailable)
            {
                return false;
            }

            if (enableUniversal)
            {
                _client.StopByEventId(eventId);

                if (!Application.isEditor)
                {
                    return true;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.StopByEventId(eventId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.StopByEventId(eventId);
            }

            return false;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.stopByEventId(eventId);
#else
            return false;
#endif
        }

        /// <summary>
        /// Stop the Haptic Event by using the Request ID from the return of the function that executes the haptic.
        /// </summary>
        /// <param name="requestId">Request ID of playing haptic event which you want to stop.</param>
        /// <returns>Returns whether the stop was successful.</returns>
        public static bool StopInt(int requestId)
        {
            if (!isAvailable)
            {
                return false;
            }

            if (enableUniversal)
            {
                _client.StopByRequestId(requestId);

                if (!Application.isEditor)
                {
                    return true;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.StopByRequestId(requestId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.StopByRequestId(requestId);
            }

            return false;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.stop(requestId);
#else
            return false;
#endif
        }

        /// <summary>
        /// Stops all haptic currently playing.
        /// </summary>
        /// <returns>Returns whether the stop was successful.</returns>
        public static bool StopAll()
        {
            if (!isAvailable)
            {
                return false;
            }

            if (enableUniversal)
            {
                _client.StopAll();

                if (!Application.isEditor)
                {
                    return true;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.StopAll();
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.Stop();
            }

            return false;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.stopAll();
#else
            return false;
#endif
        }

        /// <summary>
        /// Check if any haptic is currently playing.
        /// </summary>
        /// <returns>Whether the event is playing.</returns>
        public static bool IsPlaying()
        {
            if (!isAvailable)
            {
                return false;
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.IsPlaying();
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.IsPlaying();
            }

            return false;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.isPlaying();
#else
            return false;
#endif
        }

        /// <summary>
        /// Check if the haptic event for this Event ID is currently playing.
        /// </summary>
        /// <param name="eventId">Name of haptic event to check if it is currently playing.</param>
        /// <returns>Whether the event is playing.</returns>
        public static bool IsPlayingByEventId(string eventId)
        {
            if (!isAvailable)
            {
                return false;
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.IsPlayingByEventId(eventId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.IsPlayingByEventId(eventId);
            }

            return false;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.isPlayingByEventId(eventId);
#else
            return false;
#endif
        }

        /// <summary>
        /// Check if the haptic event for this Request ID is currently playing.
        /// </summary>
        /// <param name="requestId">Request ID of haptic event to check if it is currently playing.</param>
        /// <returns>Whether the event is playing.</returns>
        public static bool IsPlayingByRequestId(int requestId)
        {
            if (!isAvailable)
            {
                return false;
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return AppleBackend.IsPlayingByRequestId(requestId);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.IsPlayingByRequestId(requestId);
            }

            return false;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.isPlayingByRequestId(requestId);
#else
            return false;
#endif
        }

        public static List<HapticDevice> GetDevices()
        {
            if (!isAvailable)
            {
                return EmptyDevices;
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            return BhapticsAppleDevices.GetDevices();
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                return android.GetDevices();
            }

            return EmptyDevices;
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            return bhaptics_library.GetDevices();
#else
            if (enableUniversal)
            {
                return _client.GetDevices();
            }

            return EmptyDevices;
#endif
        }

        public static List<HapticDevice> GetConnectedDevices(PositionType pos)
        {
            if (!isAvailable)
            {
                return EmptyDevices;
            }

            var pairedDeviceList = new List<HapticDevice>();
            var devices = GetDevices();
            foreach (var device in devices)
            {
                if (device.IsPaired && device.Position == pos && device.IsConnected)
                {
                    pairedDeviceList.Add(device);
                }
            }

            return pairedDeviceList;
        }

        public static List<HapticDevice> GetPairedDevices(PositionType pos)
        {
            if (!isAvailable)
            {
                return EmptyDevices;
            }

            var res = new List<HapticDevice>();
            var devices = GetDevices();
            foreach (var device in devices)
            {
                if (device.IsPaired && device.Position == pos)
                {
                    res.Add(device);
                }
            }

            return res;
        }

        public static void Ping(PositionType pos)
        {
            if (!isAvailable)
            {
                return;
            }

            var currentDevices = GetConnectedDevices(pos);

            foreach (var device in currentDevices)
            {
                Ping(device);
            }
        }

        public static void Ping(HapticDevice targetDevice)
        {
            if (!isAvailable)
            {
                return;
            }

            if (enableUniversal)
            {
                _client.Ping(targetDevice.Address);

                if (!Application.isEditor)
                {
                    return;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            AppleBackend.Ping(targetDevice.Address);
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                android.Ping(targetDevice.Address);
            }
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            bhaptics_library.ping(targetDevice.Address);
#endif
        }

        public static void PingAll()
        {
            if (!isAvailable)
            {
                return;
            }

            if (enableUniversal)
            {
                _client.PingAll();

                if (!Application.isEditor)
                {
                    return;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            AppleBackend.PingAll();
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                android.PingAll();
            }
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            bhaptics_library.pingAll();
#endif
        }

        public static void TogglePosition(HapticDevice targetDevice)
        {
            if (!isAvailable)
            {
                return;
            }

            if (enableUniversal)
            {
                _client.TogglePosition(targetDevice.Address);

                if (!Application.isEditor)
                {
                    return;
                }
            }

#if (UNITY_IOS || UNITY_VISIONOS) && !UNITY_EDITOR
            // TODO: TogglePosition not yet supported on iOS/visionOS (no matching native export).
            BhapticsLogManager.Log("[bHaptics] TODO: TogglePosition() is not supported on iOS/visionOS yet.");
#elif UNITY_ANDROID && !UNITY_EDITOR
            if (android != null)
            {
                android.TogglePosition(targetDevice.Address);
            }
#elif UNITY_STANDALONE_WIN || UNITY_EDITOR_WIN || UNITY_STANDALONE_OSX || UNITY_EDITOR_OSX
            bhaptics_library.swapPosition(targetDevice.Address);
#endif
        }

        public static void OnApplicationFocus()
        {
            IsBhapticsAvailableForce(false);
        }

        public static void OnApplicationPause()
        {
            StopAll();
        }

        public static void OnApplicationQuit()
        {
            Destroy();
        }
    }
}
