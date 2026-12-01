using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Net.WebSockets;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using MediaSFU.Unity.Json;

namespace MediaSFU.Unity
{
    /// <summary>
    /// The Oct–Nov 2026 protocol features (SDK parity spec §2–4, §10, breakout rooms v2, webinar panelists, active
    /// speaker and request-list events). Kept apart from the main client file so the wire behaviour is easy to find.
    /// </summary>
    public sealed partial class MediaSfuClient
    {
        /// <summary>A takeover notice followed by its disconnect counts as one event for this long.</summary>
        public const int SessionReplacedWindowMs = 15000;

        /// <summary>The breakout warning comes this long before the server ends the rooms.</summary>
        public const int BreakoutWarningMs = 60000;

        public const string BreakoutWarningMessage = "Returning to the main room in 60 seconds";

        public const string BreakoutTimeUpMessage = "Breakout rooms have ended: time is up";

        /// <summary>A backup node's own announcement of a stream gets this long to win (SDK parity spec §2).</summary>
        public const int ConsumerBackupPreferMs = 1500;

        /// <summary>WebRTC audio levels at or below this count as silence for the active speaker.</summary>
        public const float ActiveSpeakerNoiseFloor = 0.02f;

        /// <summary>The webinar panelist limit the web SDK uses.</summary>
        public const int DefaultMaxPanelists = 10;

        private const long AudioLevelStaleMs = 3000;
        private static readonly Regex Token64Pattern = new Regex("^[a-fA-F0-9]{64}$", RegexOptions.Compiled);

        // The socket whose receive loop is dispatching the current event (dispatch is synchronous on that thread).
        [ThreadStatic]
        private static SocketTransportSession t_dispatchingSession;

        private readonly object _protocolGate = new object();
        private readonly MediaSfuMediaSocketErrors.RefusedEndpoints _refusedConsumeEndpoints =
            new MediaSfuMediaSocketErrors.RefusedEndpoints();
        private readonly Dictionary<string, AudioLevelSample> _audioLevels =
            new Dictionary<string, AudioLevelSample>(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _screenAudioProducerIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private long _sessionReplacedAtMs;
        private MediaSfuSessionReplacedEvent _lastSessionReplaced;
        private string _activeSpeakerName = string.Empty;
        private Timer _breakoutWarningTimer;
        private long? _breakoutWarningDeadline;

        /// <summary>
        /// A newer connection of this participant took over (another tab, device or app). Show
        /// <see cref="MediaSfuSessionReplacedEvent.Message"/> with a "Use this one" action that calls
        /// <see cref="UseThisOneAsync"/>; do not rejoin automatically. The disconnect that follows raises no error.
        /// </summary>
        public event Action<MediaSfuSessionReplacedEvent> SessionReplaced;

        /// <summary>The breakout timer started, changed, cleared, reached its 60 s warning or ended the rooms.</summary>
        public event Action<MediaSfuBreakoutTimerEvent> BreakoutTimerChanged;

        /// <summary>The webinar panelists or the focus mode changed.</summary>
        public event Action<MediaSfuPanelistsEvent> PanelistsChanged;

        /// <summary>The local participant was added to or removed from the panelists, or muted by focus mode.</summary>
        public event Action<MediaSfuPanelistNoticeEvent> PanelistNotice;

        /// <summary>The received microphone levels, after each <see cref="ReportAudioLevels"/> or monitor tick.</summary>
        public event Action<IReadOnlyList<MediaSfuAudioLevel>> AudioLevelsChanged;

        /// <summary>The loudest remote participant changed (empty name: nobody above the noise floor).</summary>
        public event Action<MediaSfuActiveSpeakerEvent> ActiveSpeakerChanged;

        /// <summary>The pending participant requests (microphone, camera, screen share, chat) changed.</summary>
        public event Action<MediaSfuRoomRequestsChangedEvent> RoomRequestsChanged;

        /// <summary>The waiting room list changed.</summary>
        public event Action<MediaSfuWaitingRoomChangedEvent> WaitingRoomChanged;

        /// <summary>The last takeover notice for this room, or null.</summary>
        public MediaSfuSessionReplacedEvent LastSessionReplaced
        {
            get
            {
                lock (_protocolGate)
                {
                    return _lastSessionReplaced;
                }
            }
        }

        /// <summary>The loudest remote participant now, or empty.</summary>
        public string ActiveSpeakerName
        {
            get
            {
                lock (_protocolGate)
                {
                    return _activeSpeakerName;
                }
            }
        }

        /// <summary>The latest received microphone levels (levels older than 3 s are left out).</summary>
        public IReadOnlyList<MediaSfuAudioLevel> AudioLevels
        {
            get
            {
                lock (_protocolGate)
                {
                    return SnapshotAudioLevels(NowMs());
                }
            }
        }

        /// <summary>Tests: a client whose REST calls go to <paramref name="handler"/>.</summary>
        internal MediaSfuClient(MediaSfuClientOptions options, System.Net.Http.HttpMessageHandler handler)
        {
            Options = options ?? throw new ArgumentNullException(nameof(options));
            _httpClient = new System.Net.Http.HttpClient(handler ?? throw new ArgumentNullException(nameof(handler)));
            _ownsHttpClient = true;
        }

        /// <summary>Tests: make <paramref name="room"/> the current room, as a REST create or join does.</summary>
        internal void UseRoomForTesting(MediaSfuRoom room, string localUserName, string localIsLevel)
        {
            _lastLocalUserName = localUserName ?? string.Empty;
            _lastLocalIsLevel = localIsLevel ?? string.Empty;
            SetCurrentRoom(room);
        }

        /// <summary>Tests: handle a socket event as the receive loop does.</summary>
        internal void ReceiveSocketEventForTesting(string eventName, string payloadJson)
        {
            DispatchSocketEvent(
                new SocketEventPacket
                {
                    EventName = eventName ?? string.Empty,
                    PayloadJson = payloadJson ?? "null",
                    RawPayload = "[\"" + eventName + "\"," + (payloadJson ?? "null") + "]"
                });
        }

        /// <summary>True when this connection was taken over within <paramref name="withinMs"/>.</summary>
        public bool WasSessionReplaced(int withinMs = SessionReplacedWindowMs)
        {
            var at = Interlocked.Read(ref _sessionReplacedAtMs);
            return at > 0 && NowMs() - at <= withinMs;
        }

        /// <summary>
        /// "Use this one": take the room back from the other tab or device, with the credentials this connection used.
        /// A deliberate join sends no session sequence, so the server lets it take over.
        /// </summary>
        public Task<MediaSfuOperationResult<bool>> UseThisOneAsync(CancellationToken cancellationToken = default)
        {
            EnsureNotDisposed();
            Interlocked.Exchange(ref _sessionReplacedAtMs, 0);
            return ConnectMediaAsync(cancellationToken);
        }

        private static long NowMs()
        {
            return DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        }

        private static bool IsToken64(string value)
        {
            return !string.IsNullOrWhiteSpace(value) && Token64Pattern.IsMatch(value);
        }

        private void ResetProtocolStateForRoom()
        {
            _refusedConsumeEndpoints.Clear();
            Interlocked.Exchange(ref _sessionReplacedAtMs, 0);
            lock (_protocolGate)
            {
                _lastSessionReplaced = null;
                _audioLevels.Clear();
                _activeSpeakerName = string.Empty;
                _screenAudioProducerIds.Clear();
            }

            CancelBreakoutWarning();
        }

        // ---------------------------------------------------------------- rejoin (spec §10)

        private MediaSfuRejoinCredential ReadStoredRejoinCredential(string roomName, string userName)
        {
            return MediaSfuRejoinCredentials.Read(Options.RejoinCredentialStore, roomName, userName);
        }

        private void RememberRejoinCredential(MediaSfuRoom room, string userName)
        {
            if (room == null || !IsToken64(room.Secret))
            {
                return;
            }

            MediaSfuRejoinCredentials.Remember(
                Options.RejoinCredentialStore,
                new MediaSfuRejoinCredential
                {
                    RoomName = room.RoomName,
                    UserName = userName,
                    Secret = room.Secret,
                    Link = room.Link,
                    PublicUrl = room.PublicUrl
                });
        }

        /// <summary>The join payload, with <c>rejoinSecret</c> from the request or the remembered credential.</summary>
        internal static Dictionary<string, object> AddRejoinSecret(
            Dictionary<string, object> payload,
            string requestSecret,
            MediaSfuRejoinCredential stored)
        {
            var secret = IsToken64(requestSecret) ? requestSecret : stored?.Secret;
            if (payload != null && IsToken64(secret))
            {
                payload["rejoinSecret"] = secret;
            }

            return payload;
        }

        private MediaSfuRoom BuildRoomFromRejoinCredential(
            MediaSfuRejoinCredential stored,
            string localUserName,
            string localIsLevel)
        {
            if (stored == null || !IsToken64(stored.Secret))
            {
                return null;
            }

            var body = JsonSerializer.Serialize(
                new Dictionary<string, object>
                {
                    ["roomName"] = stored.RoomName,
                    ["secret"] = stored.Secret,
                    ["link"] = stored.Link ?? string.Empty,
                    ["publicURL"] = stored.PublicUrl ?? string.Empty,
                    ["userName"] = string.IsNullOrWhiteSpace(localUserName) ? stored.UserName : localUserName
                });
            return TryParseRoom(body, localUserName, localIsLevel);
        }

        private void HandleSocketSessionReplaced(string payloadJson)
        {
            var dispatching = t_dispatchingSession;
            if (dispatching != null && ReferenceEquals(dispatching, _consumeSocketTransportSession))
            {
                // Consumer sockets may get it too; the room socket's notice is the one that counts.
                return;
            }

            var notice = new MediaSfuSessionReplacedEvent();
            if (!string.IsNullOrWhiteSpace(payloadJson) && payloadJson != "null")
            {
                try
                {
                    using var document = JsonDocument.Parse(payloadJson);
                    var root = document.RootElement;
                    if (root.ValueKind == JsonValueKind.Object)
                    {
                        notice.RoomName = TryGetString(root, "roomName") ?? string.Empty;
                        notice.Member = TryGetString(root, "member") ?? string.Empty;
                        notice.Reason = TryGetString(root, "reason") ?? string.Empty;
                        notice.SessionSeq = TryGetLong(root, "sessionSeq");
                    }
                }
                catch (JsonException)
                {
                }
            }

            if (string.IsNullOrWhiteSpace(notice.RoomName))
            {
                notice.RoomName = CurrentRoom?.RoomName ?? string.Empty;
            }

            var alreadyShown = WasSessionReplaced();
            Interlocked.Exchange(ref _sessionReplacedAtMs, NowMs());
            lock (_protocolGate)
            {
                _lastSessionReplaced = notice;
            }

            if (alreadyShown)
            {
                return;
            }

            SessionReplaced?.Invoke(notice);
            ErrorOccurred?.Invoke(
                new MediaSfuErrorEvent
                {
                    Operation = "SessionReplaced",
                    Message = notice.Message,
                    Detail = payloadJson ?? string.Empty,
                    UserMessage = notice.Message
                });
        }

        /// <summary>The join ack refused this connection because a newer one took over.</summary>
        internal sealed class SessionReplacedJoinException : InvalidOperationException
        {
            public SessionReplacedJoinException()
                : base(MediaSfuRejoinCredentials.SessionReplacedMessage)
            {
            }
        }

        // ---------------------------------------------------------------- connect errors (spec §3–4)

        private sealed class ConnectionRejectedSignal : Exception
        {
            public ConnectionRejectedSignal(string reason, string stage)
                : base("connection-rejected")
            {
                Reason = reason ?? string.Empty;
                Stage = stage ?? string.Empty;
            }

            public string Reason { get; }

            public string Stage { get; }
        }

        private sealed class SocketClosedBeforeReadySignal : Exception
        {
            public SocketClosedBeforeReadySignal(string transportError)
                : base(transportError)
            {
            }
        }

        /// <summary>
        /// Probe, open and admit one media socket, failing with <see cref="MediaSfuMediaSocketConnectException"/>.
        /// </summary>
        private async Task<(MediaSfuSocketHandshake Handshake, SocketTransportSession Session)> ConnectMediaSocketAsync(
            SocketConnectionTarget target,
            CancellationToken cancellationToken)
        {
            var stopwatch = Stopwatch.StartNew();
            var opened = false;
            var link = target?.BaseUrl ?? string.Empty;
            var timeoutMs = Options.SocketConnectTimeoutMs > 0
                ? Options.SocketConnectTimeoutMs
                : MediaSfuMediaSocketErrors.ConnectTimeoutMs;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeout.CancelAfter(timeoutMs);
            try
            {
                var handshake = await ProbeSocketHandshakeAsync(target, timeout.Token).ConfigureAwait(false);
                var session = await ConnectSocketTransportAsync(target, handshake, timeout.Token, () => opened = true)
                    .ConfigureAwait(false);
                return (handshake, session);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (ConnectionRejectedSignal rejected)
            {
                throw new MediaSfuMediaSocketConnectException(
                    MediaSfuMediaSocketConnectPhase.Rejected,
                    stopwatch.ElapsedMilliseconds,
                    MediaSfuMediaSocketErrors.NormalizeReason(rejected.Reason),
                    rejected.Stage,
                    MediaSfuMediaSocketErrors.CurrentOnlineState(),
                    "io server disconnect",
                    link);
            }
            catch (OperationCanceledException error)
            {
                throw new MediaSfuMediaSocketConnectException(
                    MediaSfuMediaSocketConnectPhase.Timeout,
                    stopwatch.ElapsedMilliseconds,
                    online: MediaSfuMediaSocketErrors.CurrentOnlineState(),
                    transportError: "timeout",
                    link: link,
                    innerException: error);
            }
            catch (Exception error)
            {
                throw new MediaSfuMediaSocketConnectException(
                    opened ? MediaSfuMediaSocketConnectPhase.AfterOpen : MediaSfuMediaSocketConnectPhase.BeforeOpen,
                    stopwatch.ElapsedMilliseconds,
                    online: MediaSfuMediaSocketErrors.CurrentOnlineState(),
                    transportError: error is SocketClosedBeforeReadySignal ? error.Message : DescribeTransportError(error),
                    link: link,
                    innerException: error is SocketClosedBeforeReadySignal ? null : error);
            }
        }

        private static string DescribeTransportError(Exception error)
        {
            if (error is WebSocketException)
            {
                return "websocket error: " + error.Message;
            }

            return string.IsNullOrWhiteSpace(error?.Message) ? "transport error" : error.Message;
        }

        /// <summary>
        /// After the namespace connect, wait for the server's admission: <c>connection-success</c>, or
        /// <c>connection-rejected { reason, stage }</c> followed by a disconnect. Other early packets are kept for the
        /// receive loop.
        /// </summary>
        private async Task WaitForConnectionSuccessAsync(
            ClientWebSocket socket,
            Queue<string> earlyPackets,
            CancellationToken cancellationToken)
        {
            while (true)
            {
                var packet = await ReceiveNextTextPacketAsync(socket, cancellationToken).ConfigureAwait(false);
                var verdict = ClassifyAdmissionPacket(packet, out var reason, out var stage);
                switch (verdict)
                {
                    case AdmissionPacket.Ping:
                        await SendSocketPacketAsync(socket, "3", cancellationToken).ConfigureAwait(false);
                        break;
                    case AdmissionPacket.Success:
                        return;
                    case AdmissionPacket.Rejected:
                        try
                        {
                            await SendSocketPacketAsync(socket, "41", CancellationToken.None).ConfigureAwait(false);
                        }
                        catch
                        {
                            // The server closes it anyway.
                        }

                        throw new ConnectionRejectedSignal(reason, stage);
                    case AdmissionPacket.Disconnect:
                        throw new SocketClosedBeforeReadySignal("io server disconnect");
                    case AdmissionPacket.ConnectError:
                        throw new SocketClosedBeforeReadySignal("connect error: " + RedactSocketPacketPreview(packet));
                    case AdmissionPacket.Close:
                        throw new SocketClosedBeforeReadySignal("transport close");
                    case AdmissionPacket.Other:
                        earlyPackets?.Enqueue(packet);
                        break;
                }
            }
        }

        internal enum AdmissionPacket
        {
            Ignore,
            Ping,
            Success,
            Rejected,
            Disconnect,
            ConnectError,
            Close,
            Other
        }

        internal static AdmissionPacket ClassifyAdmissionPacket(string packet, out string reason, out string stage)
        {
            reason = string.Empty;
            stage = string.Empty;
            if (string.IsNullOrWhiteSpace(packet))
            {
                return AdmissionPacket.Ignore;
            }

            if (packet == "2")
            {
                return AdmissionPacket.Ping;
            }

            if (packet == "1")
            {
                return AdmissionPacket.Close;
            }

            if (packet.StartsWith("41", StringComparison.Ordinal))
            {
                return AdmissionPacket.Disconnect;
            }

            if (packet.StartsWith("44", StringComparison.Ordinal))
            {
                return AdmissionPacket.ConnectError;
            }

            if (!packet.StartsWith("42", StringComparison.Ordinal))
            {
                return packet.StartsWith("43", StringComparison.Ordinal) ? AdmissionPacket.Other : AdmissionPacket.Ignore;
            }

            SocketEventPacket socketEvent;
            try
            {
                socketEvent = ParseSocketEventPacket(packet.Substring(2));
            }
            catch
            {
                return AdmissionPacket.Other;
            }

            if (string.Equals(socketEvent.EventName, "connection-success", StringComparison.Ordinal))
            {
                return AdmissionPacket.Success;
            }

            if (!string.Equals(socketEvent.EventName, "connection-rejected", StringComparison.Ordinal))
            {
                return AdmissionPacket.Other;
            }

            try
            {
                using var document = JsonDocument.Parse(socketEvent.PayloadJson);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    reason = TryGetString(document.RootElement, "reason") ?? string.Empty;
                    stage = TryGetString(document.RootElement, "stage") ?? string.Empty;
                }
            }
            catch (JsonException)
            {
            }

            return AdmissionPacket.Rejected;
        }

        private void PublishConnectError(string operation, Exception error)
        {
            var typed = error as MediaSfuMediaSocketConnectException;
            var userMessage = error is SessionReplacedJoinException
                ? MediaSfuRejoinCredentials.SessionReplacedMessage
                : typed != null
                    ? MediaSfuMediaSocketErrors.Describe(typed)
                    : string.Empty;
            ErrorOccurred?.Invoke(
                new MediaSfuErrorEvent
                {
                    Operation = operation,
                    Message = error?.Message ?? string.Empty,
                    Detail = error?.ToString() ?? string.Empty,
                    MediaSocketError = typed,
                    UserMessage = userMessage
                });
        }

        /// <summary>Connect the consume socket to the first candidate that has not refused for good in the last 60 s.</summary>
        private async Task<SocketTransportSession> ConnectConsumeSocketAsync(
            IReadOnlyList<string> candidates,
            CancellationToken cancellationToken)
        {
            Exception lastError = null;
            foreach (var candidate in candidates)
            {
                if (_refusedConsumeEndpoints.IsSkipped(candidate, NowMs()))
                {
                    continue;
                }

                try
                {
                    var target = BuildConsumeSocketConnectionTarget(candidate);
                    var connected = await ConnectMediaSocketAsync(target, cancellationToken).ConfigureAwait(false);
                    connected.Session.RemoteNode = candidate;
                    return connected.Session;
                }
                catch (MediaSfuMediaSocketConnectException error) when (!error.Retryable)
                {
                    _refusedConsumeEndpoints.Refuse(candidate, NowMs());
                    lastError = error;
                }
            }

            if (lastError != null)
            {
                throw lastError;
            }

            throw new InvalidOperationException("Every consume server refused this room in the last 60 seconds.");
        }

        // ---------------------------------------------------------------- consumer backup (spec §2)

        /// <summary><c>alt_domains</c> (flat, or nested under <c>data</c>) as busy node → backup node; <c>x: x</c> is left out.</summary>
        internal static Dictionary<string, string> ParseConsumerBackupMap(string altDomainsJson)
        {
            var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(altDomainsJson))
            {
                return map;
            }

            try
            {
                using var document = JsonDocument.Parse(altDomainsJson);
                var root = document.RootElement;
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return map;
                }

                if (root.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
                {
                    root = data;
                }

                foreach (var property in root.EnumerateObject())
                {
                    if (property.Value.ValueKind != JsonValueKind.String)
                    {
                        continue;
                    }

                    var backup = property.Value.GetString();
                    if (string.IsNullOrWhiteSpace(property.Name) ||
                        string.IsNullOrWhiteSpace(backup) ||
                        string.Equals(property.Name, backup, StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    map[property.Name] = backup;
                }
            }
            catch (JsonException)
            {
            }

            return map;
        }

        /// <summary>
        /// How long to hold a <c>new-pipe-producer</c> from <paramref name="announcingNode"/>: 1500 ms when that node
        /// has a backup with a connected socket (its own announcement of the same id should win), else 0.
        /// Translation producers are never held.
        /// </summary>
        internal static int ConsumerBackupPreferDelayMs(
            string announcingNode,
            IReadOnlyDictionary<string, string> backupMap,
            ICollection<string> connectedNodes,
            bool isTranslationProducer)
        {
            if (isTranslationProducer ||
                string.IsNullOrWhiteSpace(announcingNode) ||
                backupMap == null ||
                connectedNodes == null ||
                !backupMap.TryGetValue(announcingNode, out var backup) ||
                string.IsNullOrWhiteSpace(backup))
            {
                return 0;
            }

            foreach (var node in connectedNodes)
            {
                if (string.Equals(node, backup, StringComparison.OrdinalIgnoreCase))
                {
                    return ConsumerBackupPreferMs;
                }
            }

            return 0;
        }

        private int ResolveConsumerBackupDelayMs(bool isTranslationProducer)
        {
            var announcing = t_dispatchingSession?.RemoteNode;
            if (string.IsNullOrWhiteSpace(announcing))
            {
                return 0;
            }

            var connected = new List<string>();
            var consume = _consumeSocketTransportSession;
            if (consume != null &&
                !ReferenceEquals(consume, t_dispatchingSession) &&
                consume.Socket?.State == WebSocketState.Open &&
                !string.IsNullOrWhiteSpace(consume.RemoteNode))
            {
                connected.Add(consume.RemoteNode);
            }

            return ConsumerBackupPreferDelayMs(
                announcing,
                ParseConsumerBackupMap(CurrentRoom?.ConsumingDomains?.AltDomainsJson),
                connected,
                isTranslationProducer);
        }

        // ---------------------------------------------------------------- breakout rooms v2

        /// <summary>The host's plan, checked with the server's own reasons; null when it is fine.</summary>
        internal static string ValidateBreakoutRooms(
            IReadOnlyList<List<MediaSfuBreakoutParticipant>> rooms,
            int? itemPageLimit,
            bool allowEmptyRooms)
        {
            if (rooms == null || rooms.Count == 0)
            {
                return "Add at least one breakout room";
            }

            var limit = itemPageLimit.HasValue && itemPageLimit.Value > 0 ? itemPageLimit.Value : int.MaxValue;
            var seen = new Dictionary<string, int>(StringComparer.Ordinal);
            var assigned = 0;
            for (var index = 0; index < rooms.Count; index += 1)
            {
                var room = rooms[index] ?? new List<MediaSfuBreakoutParticipant>();
                var label = "Room " + (index + 1).ToString(CultureInfo.InvariantCulture);
                if (room.Count == 0 && !allowEmptyRooms)
                {
                    return label + " is empty";
                }

                if (room.Count > limit)
                {
                    return label + " has more than " + limit.ToString(CultureInfo.InvariantCulture) + " participants";
                }

                foreach (var participant in room)
                {
                    var name = participant?.DisplayName?.Trim();
                    if (string.IsNullOrEmpty(name))
                    {
                        return label + " has a participant without a valid name";
                    }

                    if (seen.TryGetValue(name, out var other))
                    {
                        return other == index + 1
                            ? name + " is listed twice in " + label
                            : name + " is in both Room " + other.ToString(CultureInfo.InvariantCulture) + " and " + label;
                    }

                    seen[name] = index + 1;
                    assigned += 1;
                }
            }

            return !allowEmptyRooms && assigned == 0 ? "Assign at least one participant" : null;
        }

        /// <summary>The server's deadline on this device's clock: <c>endsAt + (now - serverNow)</c>.</summary>
        internal static long? ToLocalBreakoutDeadline(long? serverEndsAt, long? serverNow, long nowMs)
        {
            if (!serverEndsAt.HasValue || serverEndsAt.Value <= 0)
            {
                return null;
            }

            var skew = serverNow.HasValue && serverNow.Value > 0 ? nowMs - serverNow.Value : 0;
            return serverEndsAt.Value + skew;
        }

        /// <summary>A whole number (also epoch ms past int range) from a number or numeric string.</summary>
        internal static long? TryGetLong(JsonElement element, params string[] propertyNames)
        {
            foreach (var propertyName in propertyNames)
            {
                if (!element.TryGetProperty(propertyName, out var property))
                {
                    continue;
                }

                var text = property.ValueKind == JsonValueKind.Number
                    ? property.GetRawText()
                    : property.ValueKind == JsonValueKind.String
                        ? property.GetString()
                        : null;
                if (string.IsNullOrWhiteSpace(text))
                {
                    continue;
                }

                if (long.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var whole))
                {
                    return whole;
                }

                if (double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var real) &&
                    !double.IsNaN(real) &&
                    !double.IsInfinity(real) &&
                    Math.Abs(real) < 9.0e15)
                {
                    return (long)Math.Round(real);
                }
            }

            return null;
        }

        /// <summary>The timer fields of a breakout broadcast or ack.</summary>
        internal sealed class BreakoutTimerUpdate
        {
            public bool HasTimerFields { get; set; }

            public long? EndsAt { get; set; }

            public long? ServerNow { get; set; }

            public int? TimerSeconds { get; set; }

            public static BreakoutTimerUpdate From(JsonElement root)
            {
                var update = new BreakoutTimerUpdate();
                if (root.ValueKind != JsonValueKind.Object)
                {
                    return update;
                }

                update.HasTimerFields = root.TryGetProperty("endsAt", out _) || root.TryGetProperty("timerSeconds", out _);
                var endsAt = TryGetLong(root, "endsAt");
                update.EndsAt = endsAt.HasValue && endsAt.Value > 0 ? endsAt : null;
                update.ServerNow = TryGetLong(root, "serverNow");
                var timerSeconds = TryGetLong(root, "timerSeconds");
                update.TimerSeconds = timerSeconds.HasValue && timerSeconds.Value > 0 && timerSeconds.Value <= int.MaxValue
                    ? (int)timerSeconds.Value
                    : (int?)null;
                return update;
            }
        }

        /// <summary>Apply the timer of a breakout update (from the server) to the room, then raise the event.</summary>
        private void ApplyBreakoutTimer(BreakoutTimerUpdate update, bool ended, string endReason)
        {
            if (CurrentRoom == null || update == null)
            {
                return;
            }

            if (!ended && !update.HasTimerFields)
            {
                return;
            }

            var now = NowMs();
            var deadline = ended ? null : ToLocalBreakoutDeadline(update.EndsAt, update.ServerNow, now);
            var timerSeconds = ended ? null : update.TimerSeconds;
            var before = CurrentRoom?.Breakout;
            var changed = before == null ||
                          before.EndsAtEpochMs != deadline ||
                          before.TimerSeconds != timerSeconds ||
                          ended && !string.Equals(before.EndReason, endReason ?? string.Empty, StringComparison.Ordinal);

            UpdateCurrentRoomState(
                nextRoom =>
                {
                    var breakout = nextRoom.Breakout ?? (nextRoom.Breakout = new MediaSfuBreakoutState());
                    breakout.EndsAtEpochMs = deadline;
                    breakout.TimerSeconds = timerSeconds;
                    if (ended)
                    {
                        breakout.EndReason = endReason ?? string.Empty;
                    }
                });

            if (ended)
            {
                CancelBreakoutWarning();
                if (changed)
                {
                    var timeUp = string.Equals(endReason, "timer", StringComparison.OrdinalIgnoreCase);
                    BreakoutTimerChanged?.Invoke(
                        new MediaSfuBreakoutTimerEvent
                        {
                            EndReason = endReason ?? string.Empty,
                            Message = timeUp ? BreakoutTimeUpMessage : string.Empty
                        });
                }

                return;
            }

            ScheduleBreakoutWarning(deadline, now);
            if (changed)
            {
                BreakoutTimerChanged?.Invoke(
                    new MediaSfuBreakoutTimerEvent
                    {
                        EndsAtEpochMs = deadline,
                        TimerSeconds = timerSeconds,
                        RemainingMs = deadline.HasValue ? Math.Max(0, deadline.Value - now) : (long?)null
                    });
            }
        }

        private void ScheduleBreakoutWarning(long? deadline, long nowMs)
        {
            lock (_protocolGate)
            {
                if (_breakoutWarningDeadline == deadline && _breakoutWarningTimer != null)
                {
                    return;
                }

                _breakoutWarningTimer?.Dispose();
                _breakoutWarningTimer = null;
                _breakoutWarningDeadline = deadline;
                if (!deadline.HasValue)
                {
                    return;
                }

                var dueMs = deadline.Value - BreakoutWarningMs - nowMs;
                if (dueMs <= 0)
                {
                    return;
                }

                var forDeadline = deadline.Value;
                _breakoutWarningTimer = new Timer(
                    _ => RaiseBreakoutWarning(forDeadline),
                    null,
                    (long)Math.Min(dueMs, int.MaxValue - 1),
                    Timeout.Infinite);
            }
        }

        private void RaiseBreakoutWarning(long forDeadline)
        {
            lock (_protocolGate)
            {
                if (_breakoutWarningDeadline != forDeadline)
                {
                    return;
                }

                _breakoutWarningTimer?.Dispose();
                _breakoutWarningTimer = null;
            }

            var breakout = CurrentRoom?.Breakout;
            if (_disposed || breakout == null || breakout.Ended || breakout.EndsAtEpochMs != forDeadline)
            {
                return;
            }

            BreakoutTimerChanged?.Invoke(
                new MediaSfuBreakoutTimerEvent
                {
                    EndsAtEpochMs = forDeadline,
                    TimerSeconds = breakout.TimerSeconds,
                    RemainingMs = Math.Max(0, forDeadline - NowMs()),
                    IsWarning = true,
                    Message = BreakoutWarningMessage
                });
        }

        private void CancelBreakoutWarning()
        {
            lock (_protocolGate)
            {
                _breakoutWarningTimer?.Dispose();
                _breakoutWarningTimer = null;
                _breakoutWarningDeadline = null;
            }
        }

        /// <summary>
        /// Extend, set or clear the running breakout timer (host only). The server answers with the new deadline and
        /// tells every participant.
        /// </summary>
        public async Task<MediaSfuOperationResult<bool>> UpdateBreakoutTimerAsync(
            MediaSfuBreakoutTimerRequest request,
            CancellationToken cancellationToken = default)
        {
            EnsureNotDisposed();
            const string operation = "UpdateBreakoutTimer";
            if (request == null)
            {
                return MediaSfuOperationResult<bool>.FromFailure(operation + " requires a request.");
            }

            if (!IsLocalParticipantHost())
            {
                return MediaSfuOperationResult<bool>.FromFailure(operation + " requires the local participant to be the host.");
            }

            if (CurrentRoom?.Breakout?.Started != true || CurrentRoom.Breakout.Ended)
            {
                return MediaSfuOperationResult<bool>.FromFailure(operation + " requires running breakout rooms.");
            }

            var choices = (request.Clear ? 1 : 0) + (request.AddSeconds.HasValue ? 1 : 0) + (request.DurationSeconds.HasValue ? 1 : 0);
            if (choices != 1)
            {
                return MediaSfuOperationResult<bool>.FromFailure(
                    operation + " needs exactly one of AddSeconds, DurationSeconds or Clear.");
            }

            var payload = new Dictionary<string, object> { ["roomName"] = CurrentRoom?.RoomName ?? string.Empty };
            if (request.Clear)
            {
                payload["clear"] = true;
            }
            else if (request.AddSeconds.HasValue)
            {
                payload["addSeconds"] = request.AddSeconds.Value;
            }
            else
            {
                payload["durationSeconds"] = request.DurationSeconds.Value;
            }

            return await SendBooleanAckSocketEventWithAckAsync(
                    operation,
                    "updateBreakoutTimer",
                    payload,
                    ack => ApplyBreakoutTimerFromAck(ack, request.Clear),
                    cancellationToken)
                .ConfigureAwait(false);
        }

        private void ApplyBreakoutTimerFromAck(BooleanSocketAck ack, bool cleared)
        {
            if (ack == null || string.IsNullOrWhiteSpace(ack.RawPayload))
            {
                return;
            }

            try
            {
                using var document = JsonDocument.Parse(ack.RawPayload);
                var update = BreakoutTimerUpdate.From(document.RootElement);
                if (cleared && !update.HasTimerFields)
                {
                    update.HasTimerFields = true;
                }

                ApplyBreakoutTimer(update, ended: false, endReason: null);
            }
            catch (JsonException)
            {
            }
        }

        /// <summary>
        /// <see cref="SendBooleanAckSocketEventAsync"/> with access to the ack, for answers that carry state
        /// (breakout deadlines).
        /// </summary>
        private async Task<MediaSfuOperationResult<bool>> SendBooleanAckSocketEventWithAckAsync(
            string operation,
            string eventName,
            Dictionary<string, object> payload,
            Action<BooleanSocketAck> onSuccess,
            CancellationToken cancellationToken,
            Action<MediaSfuRoom> applySuccess = null)
        {
            if (!HasOpenRoomSocketSession())
            {
                return MediaSfuOperationResult<bool>.FromFailure(
                    $"{operation} requires an active socket connection from ConnectMediaAsync.");
            }

            if (CurrentRoom == null || string.IsNullOrWhiteSpace(CurrentRoom.RoomName))
            {
                return MediaSfuOperationResult<bool>.FromFailure(
                    $"{operation} requires a room from CreateRoomAsync or JoinRoomAsync.");
            }

            try
            {
                var acknowledgment = await EmitBooleanRoomControlSocketEventWithAckAsync(
                        operation,
                        eventName,
                        payload,
                        preferConsumeSession: false,
                        cancellationToken)
                    .ConfigureAwait(false);
                if (!acknowledgment.Success)
                {
                    var reason = string.IsNullOrWhiteSpace(acknowledgment.Reason) ? "unknown reason" : acknowledgment.Reason;
                    return MediaSfuOperationResult<bool>.FromFailure($"{operation} failed: {reason}", acknowledgment.RawPayload);
                }

                if (applySuccess != null)
                {
                    UpdateCurrentRoomState(applySuccess);
                }

                onSuccess?.Invoke(acknowledgment);
                return MediaSfuOperationResult<bool>.FromSuccess(true);
            }
            catch (Exception error)
            {
                PublishError(operation, error.Message, error.ToString());
                return MediaSfuOperationResult<bool>.FromFailure($"{operation} failed: {error.Message}", error.ToString());
            }
        }

        // ---------------------------------------------------------------- webinar panelists

        /// <summary>Replace the webinar panelists (host only).</summary>
        public Task<MediaSfuOperationResult<bool>> UpdatePanelistsAsync(
            IEnumerable<MediaSfuPanelist> panelists,
            CancellationToken cancellationToken = default)
        {
            EnsureNotDisposed();
            const string operation = "UpdatePanelists";
            var failure = CheckPanelistHost(operation);
            if (failure != null)
            {
                return Task.FromResult(failure);
            }

            var list = NormalizePanelists(panelists);
            return SendBooleanAckSocketEventWithAckAsync(
                operation,
                "updatePanelists",
                new Dictionary<string, object>
                {
                    ["panelists"] = list.Select(p => new Dictionary<string, object> { ["id"] = p.Id, ["name"] = p.Name }).ToList(),
                    ["roomName"] = CurrentRoom?.RoomName ?? string.Empty
                },
                null,
                cancellationToken,
                nextRoom => ReplacePanelists(nextRoom, list));
        }

        /// <summary>Add one participant to the panelists (host only; at most <paramref name="maxPanelists"/>).</summary>
        public Task<MediaSfuOperationResult<bool>> AddPanelistAsync(
            MediaSfuPanelist participant,
            int maxPanelists = DefaultMaxPanelists,
            CancellationToken cancellationToken = default)
        {
            EnsureNotDisposed();
            const string operation = "AddPanelist";
            var failure = CheckPanelistHost(operation) ?? CheckPanelistParticipant(operation, participant);
            if (failure != null)
            {
                return Task.FromResult(failure);
            }

            var current = CurrentRoom?.Panelists ?? new List<MediaSfuPanelist>();
            if (current.Any(p => IsSamePanelist(p, participant)))
            {
                return Task.FromResult(
                    MediaSfuOperationResult<bool>.FromFailure($"{participant.Name} is already a panelist."));
            }

            if (maxPanelists > 0 && current.Count >= maxPanelists)
            {
                return Task.FromResult(
                    MediaSfuOperationResult<bool>.FromFailure(
                        $"Maximum of {maxPanelists.ToString(CultureInfo.InvariantCulture)} panelists allowed."));
            }

            var added = new MediaSfuPanelist { Id = PanelistId(participant), Name = participant.Name.Trim() };
            return SendBooleanAckSocketEventWithAckAsync(
                operation,
                "addPanelist",
                new Dictionary<string, object>
                {
                    ["participantId"] = added.Id,
                    ["participantName"] = added.Name,
                    ["roomName"] = CurrentRoom?.RoomName ?? string.Empty
                },
                null,
                cancellationToken,
                nextRoom =>
                {
                    if (!nextRoom.Panelists.Any(p => IsSamePanelist(p, added)))
                    {
                        nextRoom.Panelists.Add(added);
                    }
                });
        }

        /// <summary>Remove one participant from the panelists (host only).</summary>
        public Task<MediaSfuOperationResult<bool>> RemovePanelistAsync(
            MediaSfuPanelist participant,
            CancellationToken cancellationToken = default)
        {
            EnsureNotDisposed();
            const string operation = "RemovePanelist";
            var failure = CheckPanelistHost(operation) ?? CheckPanelistParticipant(operation, participant);
            if (failure != null)
            {
                return Task.FromResult(failure);
            }

            var removed = new MediaSfuPanelist { Id = PanelistId(participant), Name = participant.Name.Trim() };
            return SendBooleanAckSocketEventWithAckAsync(
                operation,
                "removePanelist",
                new Dictionary<string, object>
                {
                    ["participantId"] = removed.Id,
                    ["participantName"] = removed.Name,
                    ["roomName"] = CurrentRoom?.RoomName ?? string.Empty
                },
                null,
                cancellationToken,
                nextRoom => nextRoom.Panelists.RemoveAll(p => IsSamePanelist(p, removed)));
        }

        /// <summary>Focus the webinar on its panelists (host only), optionally muting everyone else's mic or camera.</summary>
        public Task<MediaSfuOperationResult<bool>> FocusPanelistsAsync(
            bool muteOthersMic = false,
            bool muteOthersCamera = false,
            CancellationToken cancellationToken = default)
        {
            return SendPanelistFocusAsync("FocusPanelists", true, muteOthersMic, muteOthersCamera, cancellationToken);
        }

        /// <summary>Show everyone again (host only).</summary>
        public Task<MediaSfuOperationResult<bool>> UnfocusPanelistsAsync(CancellationToken cancellationToken = default)
        {
            return SendPanelistFocusAsync("UnfocusPanelists", false, false, false, cancellationToken);
        }

        private Task<MediaSfuOperationResult<bool>> SendPanelistFocusAsync(
            string operation,
            bool focus,
            bool muteOthersMic,
            bool muteOthersCamera,
            CancellationToken cancellationToken)
        {
            EnsureNotDisposed();
            var failure = CheckPanelistHost(operation);
            if (failure != null)
            {
                return Task.FromResult(failure);
            }

            return SendBooleanAckSocketEventWithAckAsync(
                operation,
                "focusPanelists",
                new Dictionary<string, object>
                {
                    ["roomName"] = CurrentRoom?.RoomName ?? string.Empty,
                    ["focusEnabled"] = focus,
                    ["muteOthersMic"] = focus && muteOthersMic,
                    ["muteOthersCamera"] = focus && muteOthersCamera
                },
                null,
                cancellationToken,
                nextRoom =>
                {
                    nextRoom.PanelistsFocused = focus;
                    nextRoom.PanelistsMuteOthersMic = focus && muteOthersMic;
                    nextRoom.PanelistsMuteOthersCamera = focus && muteOthersCamera;
                });
        }

        private MediaSfuOperationResult<bool> CheckPanelistHost(string operation)
        {
            if (CurrentRoom == null)
            {
                return MediaSfuOperationResult<bool>.FromFailure($"{operation} requires a room.");
            }

            return string.Equals(_lastLocalIsLevel, "2", StringComparison.Ordinal)
                ? null
                : MediaSfuOperationResult<bool>.FromFailure("Only the host can manage panelists.");
        }

        private static MediaSfuOperationResult<bool> CheckPanelistParticipant(string operation, MediaSfuPanelist participant)
        {
            return participant == null || string.IsNullOrWhiteSpace(participant.Name)
                ? MediaSfuOperationResult<bool>.FromFailure($"{operation} requires a participant with a name.")
                : null;
        }

        private static string PanelistId(MediaSfuPanelist panelist)
        {
            return string.IsNullOrWhiteSpace(panelist?.Id) ? panelist?.Name?.Trim() ?? string.Empty : panelist.Id.Trim();
        }

        private static bool IsSamePanelist(MediaSfuPanelist left, MediaSfuPanelist right)
        {
            if (left == null || right == null)
            {
                return false;
            }

            return !string.IsNullOrWhiteSpace(left.Id) && string.Equals(left.Id, PanelistId(right), StringComparison.Ordinal) ||
                   string.Equals(left.Name?.Trim(), right.Name?.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        private static List<MediaSfuPanelist> NormalizePanelists(IEnumerable<MediaSfuPanelist> panelists)
        {
            var list = new List<MediaSfuPanelist>();
            if (panelists == null)
            {
                return list;
            }

            foreach (var panelist in panelists)
            {
                if (panelist == null || string.IsNullOrWhiteSpace(panelist.Name))
                {
                    continue;
                }

                var normalized = new MediaSfuPanelist { Id = PanelistId(panelist), Name = panelist.Name.Trim() };
                if (!list.Any(p => IsSamePanelist(p, normalized)))
                {
                    list.Add(normalized);
                }
            }

            return list;
        }

        private static void ReplacePanelists(MediaSfuRoom room, IEnumerable<MediaSfuPanelist> panelists)
        {
            room.Panelists.Clear();
            foreach (var panelist in panelists)
            {
                room.Panelists.Add(new MediaSfuPanelist { Id = panelist.Id, Name = panelist.Name });
            }
        }

        internal static List<MediaSfuPanelist> ParsePanelists(JsonElement element)
        {
            var list = new List<MediaSfuPanelist>();
            if (element.ValueKind != JsonValueKind.Array)
            {
                return list;
            }

            foreach (var item in element.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    continue;
                }

                var name = TryGetString(item, "name") ?? string.Empty;
                var id = TryGetString(item, "id") ?? string.Empty;
                if (string.IsNullOrWhiteSpace(name) && string.IsNullOrWhiteSpace(id))
                {
                    continue;
                }

                list.Add(new MediaSfuPanelist { Id = id, Name = name });
            }

            return list;
        }

        private void HandleSocketPanelistsUpdated(string payloadJson)
        {
            if (CurrentRoom == null || !TryParseObject(payloadJson, out var document))
            {
                return;
            }

            using (document)
            {
                var root = document.RootElement;
                if (!root.TryGetProperty("panelists", out var panelistsElement))
                {
                    return;
                }

                var panelists = ParsePanelists(panelistsElement);
                UpdateCurrentRoomState(nextRoom => ReplacePanelists(nextRoom, panelists));
            }
        }

        private void HandleSocketPanelistFocusChanged(string payloadJson)
        {
            if (CurrentRoom == null || !TryParseObject(payloadJson, out var document))
            {
                return;
            }

            using (document)
            {
                var root = document.RootElement;
                var focused = TryGetBool(root, "focusEnabled") ?? false;
                var muteMic = TryGetBool(root, "muteOthersMic") ?? false;
                var muteCamera = TryGetBool(root, "muteOthersCamera") ?? false;
                List<MediaSfuPanelist> panelists = null;
                if (root.TryGetProperty("panelists", out var panelistsElement))
                {
                    panelists = ParsePanelists(panelistsElement);
                }

                UpdateCurrentRoomState(
                    nextRoom =>
                    {
                        nextRoom.PanelistsFocused = focused;
                        nextRoom.PanelistsMuteOthersMic = focused && muteMic;
                        nextRoom.PanelistsMuteOthersCamera = focused && muteCamera;
                        if (panelists != null)
                        {
                            ReplacePanelists(nextRoom, panelists);
                        }
                    });
            }
        }

        private void HandleSocketPanelistNotice(string payloadJson, string kind, string fallbackMessage)
        {
            var message = fallbackMessage;
            if (TryParseObject(payloadJson, out var document))
            {
                using (document)
                {
                    var text = TryGetString(document.RootElement, "message");
                    if (!string.IsNullOrWhiteSpace(text))
                    {
                        message = text;
                    }
                }
            }

            PanelistNotice?.Invoke(new MediaSfuPanelistNoticeEvent { Kind = kind, Message = message });
        }

        /// <summary>The host's focus mode muted this participant's microphone or camera: turn it off if it is on.</summary>
        private void HandleSocketControlMedia(string payloadJson)
        {
            if (CurrentRoom == null || !TryParseObject(payloadJson, out var document))
            {
                return;
            }

            string type;
            string action;
            string reason;
            using (document)
            {
                var root = document.RootElement;
                type = (TryGetString(root, "type") ?? string.Empty).Trim().ToLowerInvariant();
                action = (TryGetString(root, "action") ?? string.Empty).Trim().ToLowerInvariant();
                reason = TryGetString(root, "reason") ?? string.Empty;
            }

            if (action != "mute" || type != "audio" && type != "video")
            {
                return;
            }

            var local = FindLocalParticipant();
            var isOn = type == "audio" ? local?.AudioOn == true : local?.VideoOn == true;
            if (isOn)
            {
                _ = type == "audio"
                    ? SetMicrophoneEnabledAsync(false)
                    : SetCameraEnabledAsync(false);
            }

            var device = type == "audio" ? "microphone" : "camera";
            var message = ("Your " + device + " has been muted. " + reason).Trim();
            PanelistNotice?.Invoke(new MediaSfuPanelistNoticeEvent { Kind = "media-muted", Message = message });
        }

        private static bool TryParseObject(string payloadJson, out JsonDocument document)
        {
            document = null;
            if (string.IsNullOrWhiteSpace(payloadJson) || payloadJson == "null")
            {
                return false;
            }

            try
            {
                document = JsonDocument.Parse(payloadJson);
                if (document.RootElement.ValueKind == JsonValueKind.Object)
                {
                    return true;
                }

                document.Dispose();
                document = null;
                return false;
            }
            catch (JsonException)
            {
                document = null;
                return false;
            }
        }

        // ---------------------------------------------------------------- protocol events and room diffs

        /// <summary>Events this file handles. Returns true when the event was one of them.</summary>
        private bool DispatchProtocolSocketEvent(SocketEventPacket socketEvent)
        {
            switch (socketEvent.EventName)
            {
                case "session-replaced":
                    HandleSocketSessionReplaced(socketEvent.PayloadJson);
                    return true;
                case "panelistsUpdated":
                    HandleSocketPanelistsUpdated(socketEvent.PayloadJson);
                    return true;
                case "panelistFocusChanged":
                    HandleSocketPanelistFocusChanged(socketEvent.PayloadJson);
                    return true;
                case "addedAsPanelist":
                    HandleSocketPanelistNotice(socketEvent.PayloadJson, "added", "You have been added as a panelist");
                    return true;
                case "removedFromPanelists":
                    HandleSocketPanelistNotice(socketEvent.PayloadJson, "removed", "You have been removed from panelists");
                    return true;
                case "controlMedia":
                    HandleSocketControlMedia(socketEvent.PayloadJson);
                    return true;
                default:
                    return false;
            }
        }

        private void PublishProtocolRoomDiffs(MediaSfuRoom previousRoom, MediaSfuRoom currentRoom)
        {
            if (previousRoom == null || currentRoom == null)
            {
                return;
            }

            var requestsChanged = DiffRoomRequests(previousRoom.PendingRequests, currentRoom.PendingRequests);
            if (requestsChanged != null)
            {
                RoomRequestsChanged?.Invoke(requestsChanged);
            }

            if (!AreWaitingRoomParticipantListsEquivalent(previousRoom.WaitingRoomParticipants, currentRoom.WaitingRoomParticipants))
            {
                WaitingRoomChanged?.Invoke(
                    new MediaSfuWaitingRoomChangedEvent
                    {
                        Participants = currentRoom.WaitingRoomParticipants.Select(CloneWaitingRoomParticipant).ToList()
                    });
            }

            if (!ArePanelistStatesEquivalent(previousRoom, currentRoom))
            {
                PanelistsChanged?.Invoke(
                    new MediaSfuPanelistsEvent
                    {
                        Panelists = ClonePanelists(currentRoom.Panelists),
                        Focused = currentRoom.PanelistsFocused,
                        MuteOthersMic = currentRoom.PanelistsMuteOthersMic,
                        MuteOthersCamera = currentRoom.PanelistsMuteOthersCamera
                    });
            }
        }

        private static string RoomRequestKey(MediaSfuRoomRequest request)
        {
            if (request == null)
            {
                return string.Empty;
            }

            return ((request.RequestId ?? string.Empty) + "|" + (request.Icon ?? string.Empty) + "|" +
                    (request.UserName ?? request.DisplayName ?? string.Empty)).ToLowerInvariant();
        }

        /// <summary>The change between two request lists, or null when they hold the same requests.</summary>
        internal static MediaSfuRoomRequestsChangedEvent DiffRoomRequests(
            IReadOnlyList<MediaSfuRoomRequest> previous,
            IReadOnlyList<MediaSfuRoomRequest> current)
        {
            previous = previous ?? new List<MediaSfuRoomRequest>();
            current = current ?? new List<MediaSfuRoomRequest>();
            var before = new HashSet<string>(previous.Select(RoomRequestKey));
            var after = new HashSet<string>(current.Select(RoomRequestKey));
            var added = current.Where(r => !before.Contains(RoomRequestKey(r))).ToList();
            var removed = previous.Where(r => !after.Contains(RoomRequestKey(r))).ToList();
            if (added.Count == 0 && removed.Count == 0 && previous.Count == current.Count)
            {
                return null;
            }

            return new MediaSfuRoomRequestsChangedEvent
            {
                Requests = current.Select(CloneRoomRequest).ToList(),
                Added = added.Select(CloneRoomRequest).ToList(),
                Removed = removed.Select(CloneRoomRequest).ToList()
            };
        }

        internal static List<MediaSfuPanelist> ClonePanelists(IEnumerable<MediaSfuPanelist> panelists)
        {
            return panelists == null
                ? new List<MediaSfuPanelist>()
                : panelists.Where(p => p != null).Select(p => new MediaSfuPanelist { Id = p.Id, Name = p.Name }).ToList();
        }

        private static bool ArePanelistStatesEquivalent(MediaSfuRoom left, MediaSfuRoom right)
        {
            if (left.PanelistsFocused != right.PanelistsFocused ||
                left.PanelistsMuteOthersMic != right.PanelistsMuteOthersMic ||
                left.PanelistsMuteOthersCamera != right.PanelistsMuteOthersCamera)
            {
                return false;
            }

            var a = left.Panelists ?? new List<MediaSfuPanelist>();
            var b = right.Panelists ?? new List<MediaSfuPanelist>();
            if (a.Count != b.Count)
            {
                return false;
            }

            for (var index = 0; index < a.Count; index += 1)
            {
                if (!string.Equals(a[index]?.Id, b[index]?.Id, StringComparison.Ordinal) ||
                    !string.Equals(a[index]?.Name, b[index]?.Name, StringComparison.Ordinal))
                {
                    return false;
                }
            }

            return true;
        }

        private static void CopyProtocolRoomFields(MediaSfuRoom source, MediaSfuRoom target)
        {
            target.Panelists = ClonePanelists(source.Panelists);
            target.PanelistsFocused = source.PanelistsFocused;
            target.PanelistsMuteOthersMic = source.PanelistsMuteOthersMic;
            target.PanelistsMuteOthersCamera = source.PanelistsMuteOthersCamera;
        }

        // ---------------------------------------------------------------- screen audio (spec §1, listener side)

        /// <summary>True for a screen share's sound: tagged on the wire, or named as the sharer's <c>ScreenAudioID</c>.</summary>
        private bool IsScreenAudioProducer(string producerId, string mediaTag)
        {
            if (string.IsNullOrWhiteSpace(producerId))
            {
                return false;
            }

            if (string.Equals(mediaTag, "screen-audio", StringComparison.OrdinalIgnoreCase))
            {
                lock (_protocolGate)
                {
                    _screenAudioProducerIds.Add(producerId);
                }

                return true;
            }

            lock (_protocolGate)
            {
                if (_screenAudioProducerIds.Contains(producerId))
                {
                    return true;
                }
            }

            return FindScreenAudioSharer(producerId) != null;
        }

        private MediaSfuParticipant FindScreenAudioSharer(string producerId)
        {
            var participants = CurrentRoom?.Participants;
            if (participants == null || string.IsNullOrWhiteSpace(producerId))
            {
                return null;
            }

            foreach (var participant in participants)
            {
                if (string.Equals(participant?.ScreenAudioTrackId, producerId, StringComparison.OrdinalIgnoreCase))
                {
                    return participant;
                }
            }

            return null;
        }

        private void ForgetScreenAudioProducer(string producerId)
        {
            if (string.IsNullOrWhiteSpace(producerId))
            {
                return;
            }

            lock (_protocolGate)
            {
                _screenAudioProducerIds.Remove(producerId);
                _audioLevels.Remove(producerId);
            }
        }

        /// <summary>A TrackAdded for a screen share's sound: an audio track of the sharer, never their microphone.</summary>
        private void PublishScreenAudioTrackAdded(string producerId, string participantName)
        {
            var sharer = FindScreenAudioSharer(producerId) ??
                         FindParticipantByName(participantName) ??
                         CurrentRoom?.Participants?.FirstOrDefault(p => p != null && p.ScreenOn && !p.IsLocal);
            TrackAdded?.Invoke(
                new MediaSfuTrackEvent
                {
                    RoomName = CurrentRoom?.RoomName ?? string.Empty,
                    Participant = sharer,
                    Track = new MediaSfuTrack
                    {
                        TrackId = producerId,
                        ParticipantId = sharer?.ParticipantId ?? participantName ?? string.Empty,
                        Kind = MediaSfuTrackKind.Audio,
                        IsRemote = sharer?.IsLocal != true,
                        IsMuted = false,
                        MediaTag = "screen-audio"
                    }
                });
        }

        // ---------------------------------------------------------------- audio levels and active speaker

        private struct AudioLevelSample
        {
            public string ParticipantName;
            public float Level;
            public long AtMs;
        }

        /// <summary>Report one received microphone level (0..1), for example from your own audio analysis.</summary>
        public void ReportAudioLevel(string producerId, float level)
        {
            ReportAudioLevels(new[] { new KeyValuePair<string, float>(producerId, level) });
        }

        /// <summary>
        /// Report received microphone levels (producer id → WebRTC audio level 0..1). Screen-share audio is ignored.
        /// Raises <see cref="AudioLevelsChanged"/>, and <see cref="ActiveSpeakerChanged"/> when the loudest changes.
        /// </summary>
        public void ReportAudioLevels(IEnumerable<KeyValuePair<string, float>> levels)
        {
            if (levels == null || CurrentRoom == null)
            {
                return;
            }

            var now = NowMs();
            var accepted = new List<KeyValuePair<string, AudioLevelSample>>();
            foreach (var pair in levels)
            {
                if (string.IsNullOrWhiteSpace(pair.Key) || IsScreenAudioProducer(pair.Key, null))
                {
                    continue;
                }

                var owner = FindParticipantByAudioTrack(pair.Key);
                if (owner == null || owner.IsLocal)
                {
                    continue;
                }

                var level = float.IsNaN(pair.Value) ? 0f : Math.Max(0f, Math.Min(1f, pair.Value));
                accepted.Add(
                    new KeyValuePair<string, AudioLevelSample>(
                        pair.Key,
                        new AudioLevelSample { ParticipantName = owner.DisplayName, Level = level, AtMs = now }));
            }

            if (accepted.Count == 0)
            {
                return;
            }

            IReadOnlyList<MediaSfuAudioLevel> snapshot;
            MediaSfuActiveSpeakerEvent speakerChange = null;
            lock (_protocolGate)
            {
                foreach (var pair in accepted)
                {
                    _audioLevels[pair.Key] = pair.Value;
                }

                snapshot = SnapshotAudioLevels(now);
                var loudest = PickActiveSpeaker(snapshot, ActiveSpeakerNoiseFloor);
                var name = loudest?.ParticipantName ?? string.Empty;
                if (!string.Equals(name, _activeSpeakerName, StringComparison.OrdinalIgnoreCase))
                {
                    speakerChange = new MediaSfuActiveSpeakerEvent
                    {
                        ParticipantName = name,
                        PreviousParticipantName = _activeSpeakerName,
                        Level = loudest?.Level ?? 0f
                    };
                    _activeSpeakerName = name;
                }
            }

            AudioLevelsChanged?.Invoke(snapshot);
            if (speakerChange != null)
            {
                ActiveSpeakerChanged?.Invoke(speakerChange);
            }
        }

        private List<MediaSfuAudioLevel> SnapshotAudioLevels(long nowMs)
        {
            var list = new List<MediaSfuAudioLevel>();
            var stale = new List<string>();
            foreach (var pair in _audioLevels)
            {
                if (nowMs - pair.Value.AtMs > AudioLevelStaleMs)
                {
                    stale.Add(pair.Key);
                    continue;
                }

                list.Add(
                    new MediaSfuAudioLevel
                    {
                        ProducerId = pair.Key,
                        ParticipantName = pair.Value.ParticipantName,
                        Level = pair.Value.Level
                    });
            }

            foreach (var key in stale)
            {
                _audioLevels.Remove(key);
            }

            return list;
        }

        /// <summary>The loudest level above the noise floor, or null.</summary>
        internal static MediaSfuAudioLevel PickActiveSpeaker(IEnumerable<MediaSfuAudioLevel> levels, float noiseFloor)
        {
            MediaSfuAudioLevel best = null;
            if (levels == null)
            {
                return null;
            }

            foreach (var level in levels)
            {
                if (level == null || string.IsNullOrWhiteSpace(level.ParticipantName) || level.Level <= noiseFloor)
                {
                    continue;
                }

                if (best == null || level.Level > best.Level)
                {
                    best = level;
                }
            }

            return best;
        }

        private MediaSfuParticipant FindParticipantByAudioTrack(string producerId)
        {
            var participants = CurrentRoom?.Participants;
            if (participants == null)
            {
                return null;
            }

            foreach (var participant in participants)
            {
                if (string.Equals(participant?.AudioTrackId, producerId, StringComparison.OrdinalIgnoreCase))
                {
                    return participant;
                }
            }

            return null;
        }

        /// <summary>
        /// The <c>audioLevel</c> of the inbound audio RTP entry in a WebRTC stats report (array of stats objects, or an
        /// object keyed by stats id). False when the report has none.
        /// </summary>
        internal static bool TryParseInboundAudioLevel(string statsJson, out float level)
        {
            level = 0f;
            if (string.IsNullOrWhiteSpace(statsJson))
            {
                return false;
            }

            try
            {
                using var document = JsonDocument.Parse(statsJson);
                var root = document.RootElement;
                IEnumerable<JsonElement> entries;
                if (root.ValueKind == JsonValueKind.Array)
                {
                    entries = root.EnumerateArray().ToList();
                }
                else if (root.ValueKind == JsonValueKind.Object)
                {
                    entries = root.TryGetProperty("type", out _)
                        ? new List<JsonElement> { root }
                        : root.EnumerateObject().Select(p => p.Value).ToList();
                }
                else
                {
                    return false;
                }

                foreach (var entry in entries)
                {
                    if (entry.ValueKind != JsonValueKind.Object ||
                        !string.Equals(TryGetString(entry, "type"), "inbound-rtp", StringComparison.Ordinal))
                    {
                        continue;
                    }

                    var kind = TryGetString(entry, "kind", "mediaType");
                    if (!string.IsNullOrWhiteSpace(kind) && !string.Equals(kind, "audio", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var value = TryGetFloat(entry, "audioLevel");
                    if (value.HasValue)
                    {
                        level = Math.Max(0f, Math.Min(1f, value.Value));
                        return true;
                    }
                }
            }
            catch (JsonException)
            {
            }

            return false;
        }

        /// <summary>
        /// Poll received microphone levels every <paramref name="intervalMs"/> and feed them to
        /// <see cref="ReportAudioLevels"/>. <paramref name="statsJsonForProducer"/> returns the WebRTC stats report of
        /// the consumer for a producer id, for example
        /// <c>id =&gt; engine.GetRemoteVideoFrameInfo(id, true)?.ConsumerStatsJson</c> on the native engine (it serves
        /// audio consumers too). Dispose the result to stop.
        /// </summary>
        public IDisposable StartAudioLevelMonitor(Func<string, string> statsJsonForProducer, int intervalMs = 1000)
        {
            if (statsJsonForProducer == null)
            {
                throw new ArgumentNullException(nameof(statsJsonForProducer));
            }

            var period = Math.Max(100, intervalMs);
            var busy = 0;
            var timer = new Timer(
                _ =>
                {
                    if (Interlocked.Exchange(ref busy, 1) == 1)
                    {
                        return;
                    }

                    try
                    {
                        PollAudioLevels(statsJsonForProducer);
                    }
                    catch
                    {
                        // A failed poll waits for the next tick.
                    }
                    finally
                    {
                        Interlocked.Exchange(ref busy, 0);
                    }
                },
                null,
                period,
                period);
            return new AudioLevelMonitor(timer);
        }

        private void PollAudioLevels(Func<string, string> statsJsonForProducer)
        {
            var participants = CurrentRoom?.Participants;
            if (_disposed || participants == null)
            {
                return;
            }

            var levels = new List<KeyValuePair<string, float>>();
            foreach (var participant in participants.ToList())
            {
                if (participant == null ||
                    participant.IsLocal ||
                    !participant.AudioOn ||
                    string.IsNullOrWhiteSpace(participant.AudioTrackId))
                {
                    continue;
                }

                string stats;
                try
                {
                    stats = statsJsonForProducer(participant.AudioTrackId);
                }
                catch
                {
                    continue;
                }

                if (TryParseInboundAudioLevel(stats, out var level))
                {
                    levels.Add(new KeyValuePair<string, float>(participant.AudioTrackId, level));
                }
            }

            if (levels.Count > 0)
            {
                ReportAudioLevels(levels);
            }
        }

        private sealed class AudioLevelMonitor : IDisposable
        {
            private Timer _timer;

            public AudioLevelMonitor(Timer timer)
            {
                _timer = timer;
            }

            public void Dispose()
            {
                Interlocked.Exchange(ref _timer, null)?.Dispose();
            }
        }
    }
}
