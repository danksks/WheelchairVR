using System;
using System.Collections.Generic;
using System.IO;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using UnityEngine;

namespace WheelchairVR
{
    public sealed class BhapticsFeedback : IHapticFeedback, IDisposable
    {
        private readonly BhapticsVest vest;
        private readonly Func<bool> canPlay;
        private float now;
        private float secondThresholdAt = -1f;

        public BhapticsFeedback(Uri playerUri, Func<bool> canPlay)
        {
            vest = new BhapticsVest(playerUri);
            this.canPlay = canPlay;
        }

        public string LastRequestedEffect { get; private set; }
        public string Status => vest.Status;

        public void Tick(float unscaledTime)
        {
            now = unscaledTime;
            vest.Tick(now);
            if (!vest.Connected || !canPlay())
                secondThresholdAt = -1f;
            else if (secondThresholdAt >= 0f && now >= secondThresholdAt)
            {
                secondThresholdAt = -1f;
                PlayPulse("threshold", .45f, .12f, BhapticsVest.Side.Front);
            }
        }

        public void Play(string eventId, float intensity = 1f)
        {
            if (!canPlay())
                return;

            bool accepted;
            switch (eventId)
            {
                case "acceleration":
                    accepted = PlayPulse(eventId, intensity, .22f, BhapticsVest.Side.Back);
                    break;
                case "braking":
                    accepted = PlayPulse(eventId, intensity, .25f, BhapticsVest.Side.Front);
                    break;
                case "threshold":
                    accepted = PlayPulse(eventId, .65f * intensity, .10f, BhapticsVest.Side.Back);
                    secondThresholdAt = accepted ? now + .16f : -1f;
                    break;
                case "rough_surface":
                    accepted = PlayPulse(eventId, .7f * intensity, .42f);
                    break;
                case "collision":
                    // The shared collision event gives strength but has no contact direction.
                    accepted = PlayImpact(eventId, Vector3.zero, intensity);
                    break;
                case "trash_disposed":
                    accepted = PlayPulse(eventId, .6f * intensity, .32f, BhapticsVest.Side.Back);
                    break;
                case "product_scanned":
                    accepted = PlayPulse(eventId, .55f * intensity, .12f, BhapticsVest.Side.Front);
                    break;
                default:
                    return;
            }

            if (accepted)
                LastRequestedEffect = eventId;
        }

        private bool PlayPulse(string eventId, float intensity, float seconds, BhapticsVest.Side side = BhapticsVest.Side.Both) =>
            vest.Play(eventId, Mathf.Clamp01(intensity), seconds, side);

        private bool PlayImpact(string eventId, Vector3 localImpact, float intensity)
        {
            BhapticsVest.Side side = BhapticsVest.Side.Both;
            if (localImpact.sqrMagnitude > .0001f)
            {
                side = Mathf.Abs(localImpact.x) > Mathf.Abs(localImpact.z)
                    ? (localImpact.x < 0f ? BhapticsVest.Side.Left : BhapticsVest.Side.Right)
                    : (localImpact.z < 0f ? BhapticsVest.Side.Back : BhapticsVest.Side.Front);
            }
            return PlayPulse(eventId, intensity, .28f, side);
        }

        public void StopEffect(string eventId)
        {
            if (eventId == "threshold")
                secondThresholdAt = -1f;
            vest.StopEffect(eventId);
        }

        public void Stop()
        {
            secondThresholdAt = -1f;
            LastRequestedEffect = null;
            vest.StopGameplay();
        }

        public void Dispose()
        {
            Stop();
            vest.FlushStops();
            vest.Dispose();
        }
    }

    // Локальный интерфейс bHaptics Player. Формат кадров опубликован в C# примере bHaptics:
    // https://github.com/bhaptics/haptic-library/tree/master/samples/csharp/src/Bhaptics.Tact
    internal sealed class BhapticsVest : IDisposable
    {
        internal enum Side { Both, Front, Back, Left, Right }

        readonly Uri m_PlayerUri;
        const string Front = "VestFront", Back = "VestBack", GameplayPrefix = "Unity.Game.";
        const int MaxQueued = 24;
        readonly List<Command> m_Pending = new List<Command>();
        readonly HashSet<string> m_GameplayKeys = new HashSet<string>();
        ClientWebSocket m_Socket;
        CancellationTokenSource m_Connection;
        Task m_Connect, m_Send;
        Task<string> m_Receive;
        float m_RetryAt;
        bool m_VestPresent;
        bool m_ConnectionAttemptLogged;
        string m_LastConnectionError;

        public bool Connected => m_Socket?.State == WebSocketState.Open && m_VestPresent;
        public string Status => Connected ? "Жилет подключён к игре." :
            m_Socket?.State == WebSocketState.Open ? "Player отвечает. Подключите жилет в разделе Device." :
            "Нет связи с bHaptics Player. Откройте Player на этом ПК.";

        public void Tick(float now)
        {
            if (m_Socket == null)
            {
                if (now < m_RetryAt)
                    return;
                m_RetryAt = now + 2f;
                if (!m_ConnectionAttemptLogged)
                {
                    Debug.Log($"[TactSuit] Connecting to bHaptics Player WebSocket at {m_PlayerUri.Authority}.");
                    m_ConnectionAttemptLogged = true;
                }
                m_Socket = new ClientWebSocket();
                m_Connection = new CancellationTokenSource(1500);
                m_Connect = m_Socket.ConnectAsync(m_PlayerUri, m_Connection.Token);
                return;
            }

            if (m_Connect != null)
            {
                if (!m_Connect.IsCompleted)
                    return;
                if (SocketFailed(m_Connect, "connect"))
                {
                    Dispose();
                    return;
                }
                m_Connect = null;
                m_Connection.Dispose();
                m_Connection = new CancellationTokenSource();
                m_LastConnectionError = null;
                m_ConnectionAttemptLogged = false;
                Debug.Log("[TactSuit] WebSocket connected to bHaptics Player.");
            }

            if (SocketFailed(m_Send, "send") || SocketFailed(m_Receive, "receive"))
            {
                Dispose();
                return;
            }
            if (m_Socket.State != WebSocketState.Open)
            {
                Debug.Log($"[TactSuit] Player WebSocket disconnected ({m_Socket.State}).");
                Dispose();
                return;
            }

            if (m_Receive?.IsCompleted == true)
            {
                string message = m_Receive.Result;
                if (message == null)
                {
                    Debug.LogWarning("[TactSuit] Player WebSocket closed or returned an unsupported message.");
                    Dispose();
                    return;
                }
                PlayerStatus status;
                try { status = JsonUtility.FromJson<PlayerStatus>(message); }
                catch (ArgumentException) { status = null; }
                if (status?.ConnectedPositions != null)
                {
                    bool present = Array.Exists(status.ConnectedPositions,
                        value => value == "Vest" || value == Front || value == Back);
                    if (present != m_VestPresent)
                        Debug.Log(present ? "[TactSuit] жилет подключён" : "[TactSuit] жилет отключён");
                    if (!present)
                    {
                        m_Pending.Clear();
                        m_GameplayKeys.Clear();
                    }
                    m_VestPresent = present;
                }
                m_Receive = null;
            }
            m_Receive ??= ReceiveStatus(m_Socket, m_Connection.Token);

            SendPending();
        }

        void SendPending()
        {
            if (m_Pending.Count == 0 || !Connected || m_Send?.IsCompleted == false)
                return;

            string json = BuildRequest();
            m_Send = m_Socket.SendAsync(new ArraySegment<byte>(Encoding.UTF8.GetBytes(json)),
                WebSocketMessageType.Text, true, m_Connection.Token);
            m_Pending.Clear();
        }

        string BuildRequest()
        {
            var json = new StringBuilder("{\"Register\":[],\"Submit\":[");
            for (int i = 0; i < m_Pending.Count; i++)
            {
                if (i > 0) json.Append(',');
                var command = m_Pending[i];
                json.Append(command.Frame == null
                    ? JsonUtility.ToJson(new StopCommand { type = command.type, key = command.key })
                    : JsonUtility.ToJson(command));
            }
            return json.Append("]}").ToString();
        }

        public BhapticsVest(Uri playerUri) => m_PlayerUri = playerUri;

        public bool Play(string eventId, float strength, float seconds, Side side)
        {
            int intensity = Mathf.RoundToInt(55f * strength);
            if (!Connected || intensity < 1 || seconds <= 0f || m_Pending.Count > MaxQueued - 2)
                return false;

            int duration = Mathf.Clamp(Mathf.RoundToInt(seconds * 1000f), 100, 450);
            string key = GameplayPrefix + eventId + ".";
            float x = side == Side.Left ? 0.18f : side == Side.Right ? 0.82f : 0.5f;
            if (side != Side.Back)
                AddFrame(key, Front, x, intensity, duration);
            if (side != Side.Front)
                AddFrame(key, Back, 1f - x, intensity, duration);
            return true;
        }

        void AddFrame(string key, string position, float x, int intensity, int duration)
        {
            key += position;
            m_Pending.Add(new Command
            {
                type = "frame", key = key,
                Frame = new Frame
                {
                    position = position, durationMillis = duration,
                    pathPoints = new[] { new PathPoint { x = x, y = 0.5f, intensity = intensity, motorCount = 3 } }
                }
            });
            m_GameplayKeys.Add(key);
        }

        public void StopEffect(string eventId) => StopKeys(GameplayPrefix + eventId + ".");
        public void StopGameplay() => StopKeys(GameplayPrefix);

        void StopKeys(string prefix)
        {
            m_Pending.RemoveAll(c => c.Frame != null && c.key.StartsWith(prefix, StringComparison.Ordinal));
            if (!Connected)
                return;

            foreach (string key in m_GameplayKeys)
                if (key.StartsWith(prefix, StringComparison.Ordinal) &&
                    !m_Pending.Exists(c => c.key == key && c.Frame == null))
                    m_Pending.Add(new Command { type = "turnOff", key = key });
        }

        // At shutdown the component will no longer get Update. Give pending stops a bounded send.
        public void FlushStops()
        {
            if (!Connected || m_Pending.Count == 0)
                return;
            try
            {
                if (m_Send != null && !m_Send.Wait(100))
                    return;
                SendPending();
                m_Send?.Wait(100);
            }
            catch (AggregateException error) { LogSocketError("shutdown send", error.GetBaseException()); }
            catch (WebSocketException error) { LogSocketError("shutdown send", error); }
        }

        public void Dispose()
        {
            m_Connection?.Cancel();
            m_Socket?.Dispose();
            // The async operations may finish after the socket has been dropped.
            ObserveSocketFault(m_Connect);
            ObserveSocketFault(m_Send);
            ObserveSocketFault(m_Receive);
            m_Connection?.Dispose();
            m_Connection = null;
            m_Socket = null;
            m_Connect = null;
            m_Send = null;
            m_Receive = null;
            m_VestPresent = false;
            m_Pending.Clear();
            m_GameplayKeys.Clear();
        }

        static void ObserveSocketFault(Task task)
        {
            if (task != null)
                _ = task.ContinueWith(fault => { _ = fault.Exception; }, CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        bool SocketFailed(Task task, string operation)
        {
            if (task?.IsFaulted == true)
                LogSocketError(operation, task.Exception.GetBaseException());
            else if (task?.IsCanceled == true)
                LogSocketError(operation, new OperationCanceledException());
            else
                return false;

            return true;
        }

        void LogSocketError(string operation, Exception error)
        {
            string detail = error is WebSocketException webSocketError ? DescribeWebSocketError(webSocketError) :
                error is OperationCanceledException ? "cancelled or timed out" : error.GetType().Name;
            Exception cause = error.GetBaseException();
            if (cause is SocketException socketError)
                detail += $" ({socketError.SocketErrorCode})";
            if (operation == "connect")
            {
                if (m_LastConnectionError == detail)
                    return;
                m_LastConnectionError = detail;
            }
            Debug.LogWarning($"[TactSuit] Player WebSocket {operation} failed: {detail}.");
        }

        static string DescribeWebSocketError(WebSocketException error) =>
            error.WebSocketErrorCode == WebSocketError.Success ? "no WebSocket error code reported" : error.WebSocketErrorCode.ToString();

        static async Task<string> ReceiveStatus(ClientWebSocket socket, CancellationToken token)
        {
            var chunk = new byte[2048];
            using var message = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(chunk), token).ConfigureAwait(false);
                if (result.MessageType != WebSocketMessageType.Text || message.Length + result.Count > 65536)
                    return null;
                message.Write(chunk, 0, result.Count);
            } while (!result.EndOfMessage);
            return Encoding.UTF8.GetString(message.GetBuffer(), 0, (int)message.Length);
        }

        [Serializable] sealed class PlayerStatus { public string[] ConnectedPositions = null; }
        [Serializable] struct StopCommand { public string type, key; }
        [Serializable] sealed class Command { public string type, key; public Frame Frame; }
        [Serializable] sealed class Frame
        {
            public string position;
            public int durationMillis;
            public PathPoint[] pathPoints;
            public int[] dotPoints = Array.Empty<int>();
        }
        [Serializable] struct PathPoint { public float x, y; public int intensity, motorCount; }
    }
}
