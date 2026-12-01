using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace MediaSFU.Unity
{
    /// <summary>
    /// A media socket that did not connect (SDK parity spec §4). <see cref="Phase"/> says where it stopped,
    /// <see cref="Reason"/> and <see cref="Stage"/> carry the server's <c>connection-rejected</c> verdict, and
    /// <see cref="Retryable"/> is false only for refusals that the same credentials cannot pass.
    /// <see cref="MediaSfuMediaSocketErrors.Describe(Exception)"/> gives a sentence for the user.
    /// </summary>
    public sealed class MediaSfuMediaSocketConnectException : Exception
    {
        public MediaSfuMediaSocketConnectException(
            MediaSfuMediaSocketConnectPhase phase,
            long elapsedMs,
            MediaSfuConnectionRejectionReason? reason = null,
            string stage = null,
            bool? online = null,
            string transportError = null,
            string link = null,
            Exception innerException = null)
            : base(MediaSfuMediaSocketErrors.Format(phase, elapsedMs, reason, stage, online, transportError), innerException)
        {
            Phase = phase;
            ElapsedMs = Math.Max(0, elapsedMs);
            Reason = phase == MediaSfuMediaSocketConnectPhase.Rejected
                ? reason ?? MediaSfuConnectionRejectionReason.RejectedBeforeConnectionSuccess
                : (MediaSfuConnectionRejectionReason?)null;
            Stage = stage ?? string.Empty;
            Online = online;
            TransportError = transportError ?? string.Empty;
            Link = MediaSfuClient.RedactSocketPacketPreview(link ?? string.Empty);
            Retryable = !(Reason.HasValue && MediaSfuMediaSocketErrors.IsPermanent(Reason.Value));
        }

        public MediaSfuMediaSocketConnectPhase Phase { get; }

        /// <summary>The server's reason (phase <see cref="MediaSfuMediaSocketConnectPhase.Rejected"/> only).</summary>
        public MediaSfuConnectionRejectionReason? Reason { get; }

        /// <summary>The server's admission stage, for example <c>api-check-rejected</c>.</summary>
        public string Stage { get; }

        public long ElapsedMs { get; }

        /// <summary>Whether the device reported a network; null when unknown.</summary>
        public bool? Online { get; }

        /// <summary>The underlying error or disconnect reason, for example <c>io server disconnect</c>.</summary>
        public string TransportError { get; }

        /// <summary>The socket address, with credentials removed.</summary>
        public string Link { get; }

        /// <summary>False for invalid credentials, no meeting minutes and invalid requests: never retry those.</summary>
        public bool Retryable { get; }

        /// <summary>The wire name of <see cref="Reason"/>, or empty.</summary>
        public string ReasonCode => Reason.HasValue ? MediaSfuMediaSocketErrors.ToWireReason(Reason.Value) : string.Empty;
    }

    /// <summary>Helpers for media socket connection errors.</summary>
    public static class MediaSfuMediaSocketErrors
    {
        /// <summary>How long a connection may take to reach <c>connection-success</c>.</summary>
        public const int ConnectTimeoutMs = 12000;

        /// <summary>How long a consume server that refused for good is skipped.</summary>
        public const int RefusedEndpointSkipMs = 60000;

        public const string FallbackMessage = "Unable to connect. Check your credentials and try again.";

        private static readonly Dictionary<string, MediaSfuConnectionRejectionReason> WireReasons =
            new Dictionary<string, MediaSfuConnectionRejectionReason>(StringComparer.Ordinal)
            {
                ["invalid-credentials"] = MediaSfuConnectionRejectionReason.InvalidCredentials,
                ["meeting-minutes-unavailable"] = MediaSfuConnectionRejectionReason.MeetingMinutesUnavailable,
                ["api-check-failed"] = MediaSfuConnectionRejectionReason.ApiCheckFailed,
                ["invalid-request"] = MediaSfuConnectionRejectionReason.InvalidRequest,
                ["rejected-before-connection-success"] = MediaSfuConnectionRejectionReason.RejectedBeforeConnectionSuccess
            };

        /// <summary>Maps any server reason onto a known one; unknown reasons become <c>rejected-before-connection-success</c>.</summary>
        public static MediaSfuConnectionRejectionReason NormalizeReason(string reason)
        {
            return reason != null && WireReasons.TryGetValue(reason, out var known)
                ? known
                : MediaSfuConnectionRejectionReason.RejectedBeforeConnectionSuccess;
        }

        public static string ToWireReason(MediaSfuConnectionRejectionReason reason)
        {
            foreach (var pair in WireReasons)
            {
                if (pair.Value == reason)
                {
                    return pair.Key;
                }
            }

            return "rejected-before-connection-success";
        }

        public static bool IsPermanent(MediaSfuConnectionRejectionReason reason)
        {
            return reason == MediaSfuConnectionRejectionReason.InvalidCredentials ||
                   reason == MediaSfuConnectionRejectionReason.MeetingMinutesUnavailable ||
                   reason == MediaSfuConnectionRejectionReason.InvalidRequest;
        }

        /// <summary>False only for a rejection that cannot pass with the same credentials.</summary>
        public static bool IsRetryable(Exception error)
        {
            return !(error is MediaSfuMediaSocketConnectException typed) || typed.Retryable;
        }

        /// <summary>The technical one-liner; transport failures keep the "Error connecting to media socket:" prefix.</summary>
        public static string Format(
            MediaSfuMediaSocketConnectPhase phase,
            long elapsedMs,
            MediaSfuConnectionRejectionReason? reason,
            string stage,
            bool? online,
            string transportError)
        {
            var facts = new List<string>
            {
                "phase: " + ToWirePhase(phase),
                "after " + Math.Max(0, elapsedMs).ToString(CultureInfo.InvariantCulture) + " ms"
            };
            if (online.HasValue)
            {
                facts.Add("online: " + (online.Value ? "true" : "false"));
            }

            if (!string.IsNullOrWhiteSpace(stage))
            {
                facts.Add("stage: " + stage);
            }

            var tail = " (" + string.Join(", ", facts) + ")";
            var transport = string.IsNullOrWhiteSpace(transportError) ? "unknown" : transportError;
            switch (phase)
            {
                case MediaSfuMediaSocketConnectPhase.Rejected:
                    return "Media server rejected the connection: " +
                           ToWireReason(reason ?? MediaSfuConnectionRejectionReason.RejectedBeforeConnectionSuccess) + tail;
                case MediaSfuMediaSocketConnectPhase.Timeout:
                    return "Timed out connecting to media socket" + tail;
                case MediaSfuMediaSocketConnectPhase.AfterOpen:
                    return "Media socket closed before the room was ready: " + transport + tail;
                default:
                    return "Error connecting to media socket: " + transport + tail;
            }
        }

        public static string ToWirePhase(MediaSfuMediaSocketConnectPhase phase)
        {
            switch (phase)
            {
                case MediaSfuMediaSocketConnectPhase.AfterOpen:
                    return "after-open";
                case MediaSfuMediaSocketConnectPhase.Rejected:
                    return "rejected";
                case MediaSfuMediaSocketConnectPhase.Timeout:
                    return "timeout";
                default:
                    return "before-open";
            }
        }

        /// <summary>A sentence for the user. Other errors give <paramref name="fallback"/>.</summary>
        public static string Describe(Exception error, string fallback = FallbackMessage)
        {
            if (!(error is MediaSfuMediaSocketConnectException typed))
            {
                return fallback;
            }

            if (typed.Phase == MediaSfuMediaSocketConnectPhase.Rejected)
            {
                switch (typed.Reason)
                {
                    case MediaSfuConnectionRejectionReason.InvalidCredentials:
                        return "The room did not accept these credentials. Check the room ID and your access, or rejoin the room.";
                    case MediaSfuConnectionRejectionReason.MeetingMinutesUnavailable:
                        return "This room cannot start because its account has no meeting minutes left. Contact the room host.";
                    case MediaSfuConnectionRejectionReason.InvalidRequest:
                        return "The connection request was incomplete or invalid. Check the room details and try again.";
                    case MediaSfuConnectionRejectionReason.ApiCheckFailed:
                        return "The media server could not verify this room right now. Please try again shortly.";
                    default:
                        return "The media server closed the connection before the room was ready. Please try again.";
                }
            }

            if (typed.Online == false)
            {
                return "You appear to be offline. Check your internet connection and try again.";
            }

            switch (typed.Phase)
            {
                case MediaSfuMediaSocketConnectPhase.BeforeOpen:
                    return "Could not reach the media server. Check your network or firewall and try again.";
                case MediaSfuMediaSocketConnectPhase.Timeout:
                    return "Connecting to the media server timed out. Please try again.";
                default:
                    return "The media server closed the connection before the room was ready. Please try again.";
            }
        }

        /// <summary>The device's network state where the platform reports it; null when unknown.</summary>
        internal static bool? CurrentOnlineState()
        {
            try
            {
                return System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable();
            }
            catch
            {
                return null;
            }
        }

        /// <summary>Remembers consume servers that refused for good, so domain updates do not retry them for 60 s.</summary>
        internal sealed class RefusedEndpoints
        {
            private readonly object _gate = new object();
            private readonly Dictionary<string, long> _skipUntil = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);

            public void Refuse(string endpoint, long nowMs)
            {
                if (string.IsNullOrWhiteSpace(endpoint))
                {
                    return;
                }

                lock (_gate)
                {
                    _skipUntil[endpoint] = nowMs + RefusedEndpointSkipMs;
                }
            }

            public bool IsSkipped(string endpoint, long nowMs)
            {
                if (string.IsNullOrWhiteSpace(endpoint))
                {
                    return false;
                }

                lock (_gate)
                {
                    if (!_skipUntil.TryGetValue(endpoint, out var until))
                    {
                        return false;
                    }

                    if (nowMs < until)
                    {
                        return true;
                    }

                    _skipUntil.Remove(endpoint);
                    return false;
                }
            }

            public void Clear()
            {
                lock (_gate)
                {
                    _skipUntil.Clear();
                }
            }
        }
    }

    /// <summary>
    /// Remembered room credentials (SDK parity spec §10). After every REST create or join the client keeps
    /// <c>{ roomName, userName, secret, link, publicURL }</c> for 24 hours. The next join for the same room and name
    /// sends it as <c>rejoinSecret</c>; an older server that still answers "already taken" gets the stored credential
    /// reused instead.
    /// </summary>
    public static class MediaSfuRejoinCredentials
    {
        public const string SessionReplacedMessage = "You joined from another tab or device.";

        public const long MaxAgeMs = 24L * 60L * 60L * 1000L;

        private const string KeyPrefix = "mediasfu:rejoin:";
        private static readonly Regex SecretPattern = new Regex("^[a-fA-F0-9]{64}$", RegexOptions.Compiled);

        /// <summary>The process-wide in-memory store that clients use unless their options name another.</summary>
        public static IMediaSfuKeyValueStore DefaultStore { get; } = new MediaSfuMemoryKeyValueStore();

        public static string KeyFor(string roomName, string userName)
        {
            return KeyPrefix +
                   (roomName ?? string.Empty).Trim().ToLowerInvariant() + ":" +
                   (userName ?? string.Empty).Trim().ToLowerInvariant();
        }

        public static void Remember(IMediaSfuKeyValueStore store, MediaSfuRejoinCredential credential, long? nowMs = null)
        {
            if (store == null ||
                credential == null ||
                string.IsNullOrWhiteSpace(credential.RoomName) ||
                string.IsNullOrWhiteSpace(credential.UserName) ||
                string.IsNullOrWhiteSpace(credential.Secret) ||
                !SecretPattern.IsMatch(credential.Secret))
            {
                return;
            }

            var stored = new MediaSfuRejoinCredential
            {
                RoomName = credential.RoomName,
                UserName = credential.UserName,
                Secret = credential.Secret,
                Link = credential.Link ?? string.Empty,
                PublicUrl = credential.PublicUrl ?? string.Empty,
                StoredAtEpochMs = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()
            };

            try
            {
                store.Set(KeyFor(stored.RoomName, stored.UserName), Json.JsonSerializer.Serialize(stored));
            }
            catch
            {
                // Storage is best effort.
            }
        }

        /// <summary>The stored credential for this room and name, or null (none, expired, unreadable).</summary>
        public static MediaSfuRejoinCredential Read(
            IMediaSfuKeyValueStore store,
            string roomName,
            string userName,
            long? nowMs = null)
        {
            if (store == null || string.IsNullOrWhiteSpace(roomName) || string.IsNullOrWhiteSpace(userName))
            {
                return null;
            }

            var key = KeyFor(roomName, userName);
            try
            {
                var raw = store.Get(key);
                if (string.IsNullOrWhiteSpace(raw))
                {
                    return null;
                }

                var value = Json.JsonSerializer.Deserialize<MediaSfuRejoinCredential>(raw);
                var now = nowMs ?? DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
                if (value == null ||
                    string.IsNullOrWhiteSpace(value.Secret) ||
                    now - value.StoredAtEpochMs > MaxAgeMs)
                {
                    store.Remove(key);
                    return null;
                }

                return value;
            }
            catch
            {
                return null;
            }
        }

        public static void Forget(IMediaSfuKeyValueStore store, string roomName, string userName)
        {
            if (store == null || string.IsNullOrWhiteSpace(roomName) || string.IsNullOrWhiteSpace(userName))
            {
                return;
            }

            try
            {
                store.Remove(KeyFor(roomName, userName));
            }
            catch
            {
                // Storage is best effort.
            }
        }

        /// <summary>True for the server's "Name is already taken." refusal (or its <c>name-in-use-live</c> code).</summary>
        public static bool IsNameTakenRefusal(string error, string body)
        {
            return ContainsIgnoreCase(error, "already taken") ||
                   ContainsIgnoreCase(body, "already taken") ||
                   ContainsIgnoreCase(body, "name-in-use-live");
        }

        private static bool ContainsIgnoreCase(string value, string fragment)
        {
            return !string.IsNullOrEmpty(value) && value.IndexOf(fragment, StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }

    /// <summary>A thread-safe in-memory <see cref="IMediaSfuKeyValueStore"/>.</summary>
    public sealed class MediaSfuMemoryKeyValueStore : IMediaSfuKeyValueStore
    {
        private readonly object _gate = new object();
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);

        public string Get(string key)
        {
            lock (_gate)
            {
                return key != null && _values.TryGetValue(key, out var value) ? value : null;
            }
        }

        public void Set(string key, string value)
        {
            if (key == null)
            {
                return;
            }

            lock (_gate)
            {
                _values[key] = value;
            }
        }

        public void Remove(string key)
        {
            if (key == null)
            {
                return;
            }

            lock (_gate)
            {
                _values.Remove(key);
            }
        }
    }
}
