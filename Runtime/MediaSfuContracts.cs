using System;
using System.Collections.Generic;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace MediaSFU.Unity
{
    public delegate bool MediaSfuServerCertificateValidationCallback(
        Uri requestUri,
        X509Certificate certificate,
        X509Chain chain,
        SslPolicyErrors sslPolicyErrors);

    public enum MediaSfuConnectionMode
    {
        Cloud,
        CommunityEdition,
        Hybrid
    }

    public enum MediaSfuSessionAction
    {
        Create,
        Join
    }

    public enum MediaSfuEventType
    {
        Conference,
        Webinar,
        Chat,
        Broadcast,
        None
    }

    public enum MediaSfuConnectionState
    {
        Idle,
        CreatingRoom,
        JoiningRoom,
        ValidatingRoom,
        ConnectingSocket,
        Connected,
        InRoom,
        Reconnecting,
        Disconnected,
        Failed
    }

    public enum MediaSfuParticipantRole
    {
        Host,
        CoHost,
        Participant,
        Viewer
    }

    public enum MediaSfuTrackKind
    {
        Audio,
        Video,
        Screen,
        Whiteboard
    }

    public enum MediaSfuHostControlType
    {
        Audio,
        Video,
        ScreenShare,
        Chat,
        All
    }

    public enum MediaSfuSafeRoomAction
    {
        Warn,
        Kick,
        Hold
    }

    public enum MediaSfuBufferType
    {
        All,
        Audio,
        Video
    }

    public enum MediaSfuOperationStatus
    {
        Success,
        Failure,
        Deferred
    }

    [Serializable]
    public sealed class MediaSfuClientOptions
    {
        public MediaSfuConnectionMode ConnectionMode { get; set; } = MediaSfuConnectionMode.Cloud;

        public MediaSfuCredentials Credentials { get; set; } = new MediaSfuCredentials();

        public string BaseUrl { get; set; } = string.Empty;

        public string LocalLink { get; set; } = string.Empty;

        public bool ConnectMediaSfu { get; set; } = true;

        public bool AutoReconnect { get; set; } = true;

        /// <summary>How long a media socket may take to reach <c>connection-success</c> (SDK parity spec §4: 12 s).</summary>
        public int SocketConnectTimeoutMs { get; set; } = MediaSfuMediaSocketErrors.ConnectTimeoutMs;

        public int SocketAckTimeoutMs { get; set; } = 30000;

        public MediaSfuServerCertificateValidationCallback ServerCertificateValidationCallback { get; set; }

        /// <summary>
        /// Where room credentials are remembered for 24 hours, so a second join with the same name in the same room
        /// re-admits the same participant (SDK parity spec §10). Defaults to a process-wide in-memory store; set your
        /// own (for example over PlayerPrefs) to keep them across restarts, or null to turn this off.
        /// </summary>
        [NonSerialized]
        private IMediaSfuKeyValueStore _rejoinCredentialStore = MediaSfuRejoinCredentials.DefaultStore;

        public IMediaSfuKeyValueStore RejoinCredentialStore
        {
            get => _rejoinCredentialStore;
            set => _rejoinCredentialStore = value;
        }

        /// <summary>
        /// Optional receiver for the client's diagnostic log lines (signalling traces, consume and reconnect steps).
        /// Null, the default, keeps writing them to Console as before. Engines whose Console output is not captured
        /// (Godot, plain .NET hosts) can route the lines into their own log, filter them, or drop them.
        /// </summary>
        [field: NonSerialized]
        public Action<string> Log { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuCredentials
    {
        public string ApiUserName { get; set; } = string.Empty;

        public string ApiKey { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuCreateRoomRequest
    {
        public string UserName { get; set; } = "tester";

        public int DurationMinutes { get; set; } = 60;

        public int Capacity { get; set; } = 100;

        public long? ScheduledDateEpochMillis { get; set; }

        public string SecureCode { get; set; } = string.Empty;

        public MediaSfuEventType EventType { get; set; } = MediaSfuEventType.Conference;

        public string RoomName { get; set; } = string.Empty;

        public string AdminPasscode { get; set; } = string.Empty;

        public string IsLevel { get; set; } = string.Empty;

        public MediaSfuMeetingRoomParameters MeetingRoomParameters { get; set; }

        public MediaSfuRecordingParameters RecordingParameters { get; set; }

        public bool RecordOnly { get; set; }

        public bool SafeRoom { get; set; }

        public bool AutoStartSafeRoom { get; set; }

        public MediaSfuSafeRoomAction SafeRoomAction { get; set; } = MediaSfuSafeRoomAction.Kick;

        public bool DataBuffer { get; set; }

        public MediaSfuBufferType BufferType { get; set; } = MediaSfuBufferType.All;

        public bool SupportSip { get; set; }

        public string DirectionSip { get; set; } = string.Empty;

        public bool PreferPcma { get; set; }

        public bool SupportTranslation { get; set; }

        public string TranslationConfigNickName { get; set; } = string.Empty;

        public bool SupportFlexRoom { get; set; }

        public bool SupportMaxRoom { get; set; }

        /// <summary>
        /// Ask for the sign-language assistant (MediaSFU Cloud, production API key). <c>new MediaSfuSignAssistOptions()</c>
        /// reads the creating user's signing. Billed per started minute from the account's sign credit only. Without
        /// enough credit the create fails with <see cref="MediaSfuOperationResult{T}.Code"/> <c>SIGN_CREDITS_REQUIRED</c>
        /// unless <see cref="MediaSfuSignAssistOptions.Required"/> is false; then the room opens and
        /// <see cref="MediaSfuRoom.SignAssist"/> says why the assistant did not come. Null: not asked.
        /// </summary>
        public MediaSfuSignAssistOptions SignAssist { get; set; }

        /// <summary>
        /// Fields to send beside the typed ones, for server fields this SDK does not type yet. A typed field that is sent
        /// wins; <c>action</c>, <c>userName</c>, <c>meetingID</c> and the credentials can never be set here. The server
        /// validates them. Null: none.
        /// </summary>
        public Dictionary<string, object> Extra { get; set; }
    }

    /// <summary>What a room create may ask of the sign-language assistant. Unset fields use the server's defaults.</summary>
    [Serializable]
    public sealed class MediaSfuSignAssistOptions
    {
        /// <summary>
        /// Participant names (2-10 letters or digits, starting with a letter; at most 4) whose signing is read. Null:
        /// the creating user. An empty list with the avatar on is avatar-only.
        /// </summary>
        public List<string> Signers { get; set; }

        /// <summary>Show the signing avatar. Default true.</summary>
        public bool? Avatar { get; set; }

        /// <summary>Speak what the signers sign into the room. Needs at least one signer. Default false.</summary>
        public bool? Voice { get; set; }

        /// <summary>Refuse the whole create when the assistant cannot come. Default true.</summary>
        public bool? Required { get; set; }
    }

    /// <summary>The <c>signAssist</c> block of a create answer. A refused assistant carries only State and Reason.</summary>
    [Serializable]
    public sealed class MediaSfuSignAssistResult
    {
        /// <summary>"joining", "joined", "ended" or "refused".</summary>
        public string State { get; set; } = string.Empty;

        public string Member { get; set; } = string.Empty;

        /// <summary>Per started minute, in US dollars, from sign credit.</summary>
        public double? RatePerMinuteUsd { get; set; }

        public int? MaxMinutes { get; set; }

        public bool? Avatar { get; set; }

        public List<string> Signers { get; set; } = new List<string>();

        public bool? Voice { get; set; }

        /// <summary>Why the assistant did not come (State "refused"), for example <c>SIGN_CREDITS_REQUIRED</c>.</summary>
        public string Reason { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuJoinRoomRequest
    {
        public string MeetingId { get; set; } = string.Empty;

        public string UserName { get; set; } = "tester";

        public string AdminPasscode { get; set; } = string.Empty;

        public string IsLevel { get; set; } = "0";

        /// <summary>Fields to send beside the typed ones (see <see cref="MediaSfuCreateRoomRequest.Extra"/>). Null: none.</summary>
        public Dictionary<string, object> Extra { get; set; }

        /// <summary>
        /// A 64-hex room credential this user received earlier for the same room and name. Leave empty: the client
        /// sends the remembered one from <see cref="MediaSfuClientOptions.RejoinCredentialStore"/> by itself.
        /// </summary>
        public string RejoinSecret { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuMeetingRoomParameters
    {
        public int ItemPageLimit { get; set; }

        public string MediaType { get; set; } = string.Empty;

        public bool AddCoHost { get; set; }

        public string TargetOrientation { get; set; } = string.Empty;

        public string TargetOrientationHost { get; set; } = string.Empty;

        public string TargetResolution { get; set; } = string.Empty;

        public string TargetResolutionHost { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public string AudioSetting { get; set; } = string.Empty;

        public string VideoSetting { get; set; } = string.Empty;

        public string ScreenshareSetting { get; set; } = string.Empty;

        public string ChatSetting { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuRecordingParameters
    {
        public int RecordingAudioPausesLimit { get; set; }

        public bool RecordingAudioSupport { get; set; }

        public int RecordingAudioPeopleLimit { get; set; }

        public int RecordingAudioParticipantsTimeLimit { get; set; }

        public int RecordingVideoPausesLimit { get; set; }

        public bool RecordingVideoSupport { get; set; }

        public int RecordingVideoPeopleLimit { get; set; }

        public int RecordingVideoParticipantsTimeLimit { get; set; }

        public bool RecordingAllParticipantsSupport { get; set; }

        public bool RecordingVideoParticipantsSupport { get; set; }

        public bool RecordingAllParticipantsFullRoomSupport { get; set; }

        public bool RecordingVideoParticipantsFullRoomSupport { get; set; }

        public string RecordingPreferredOrientation { get; set; } = string.Empty;

        public bool RecordingSupportForOtherOrientation { get; set; }

        public bool RecordingMultiFormatsSupport { get; set; }

        public bool RecordingHlsSupport { get; set; }

        public int? RecordingAudioPausesCount { get; set; }

        public int? RecordingVideoPausesCount { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuPoll
    {
        public string PollId { get; set; } = string.Empty;

        public string Question { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public List<string> Options { get; set; } = new List<string>();

        public List<int> Votes { get; set; } = new List<int>();

        public string Status { get; set; } = string.Empty;

        public Dictionary<string, int> Voters { get; set; } = new Dictionary<string, int>();
    }

    [Serializable]
    public sealed class MediaSfuPollCreateRequest
    {
        public string Question { get; set; } = string.Empty;

        public string Type { get; set; } = "singleChoice";

        public List<string> Options { get; set; } = new List<string>();
    }

    [Serializable]
    public sealed class MediaSfuPollVoteRequest
    {
        public string PollId { get; set; } = string.Empty;

        public int OptionIndex { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuBreakoutParticipant
    {
        public string DisplayName { get; set; } = string.Empty;

        public int? BreakRoom { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuBreakoutRoomsRequest
    {
        public List<List<MediaSfuBreakoutParticipant>> Rooms { get; set; } = new List<List<MediaSfuBreakoutParticipant>>();

        public string NewParticipantAction { get; set; } = "autoAssignNewRoom";

        /// <summary>Optional server timer for a start, 60 s to 8 h. The server ends the rooms when it runs out.</summary>
        public int? DurationSeconds { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuBreakoutState
    {
        public List<List<MediaSfuBreakoutParticipant>> Rooms { get; set; } = new List<List<MediaSfuBreakoutParticipant>>();

        public bool Started { get; set; }

        public bool Ended { get; set; }

        public int HostNewRoom { get; set; } = -1;

        public string Status { get; set; } = string.Empty;

        /// <summary>The server's deadline on this device's clock (Unix ms, skew-corrected); null without a timer.</summary>
        public long? EndsAtEpochMs { get; set; }

        /// <summary>The timer length the host set, in seconds; null without a timer.</summary>
        public int? TimerSeconds { get; set; }

        /// <summary>Why breakouts ended: <c>host</c> or <c>timer</c>; empty while they run.</summary>
        public string EndReason { get; set; } = string.Empty;

        /// <summary>The breakout room the host is in (-1: the main room).</summary>
        public int HostBreakoutRoom { get; set; } = -1;
    }

    [Serializable]
    public sealed class MediaSfuConsumingDomainsState
    {
        public List<string> Domains { get; set; } = new List<string>();

        public bool HasAltDomains { get; set; }

        public string AltDomainsJson { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuWhiteboardPoint
    {
        public float X { get; set; }

        public float Y { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuWhiteboardShape
    {
        public string Type { get; set; } = string.Empty;

        public float? X { get; set; }

        public float? Y { get; set; }

        public float? X1 { get; set; }

        public float? Y1 { get; set; }

        public float? X2 { get; set; }

        public float? Y2 { get; set; }

        public List<MediaSfuWhiteboardPoint> Points { get; set; } = new List<MediaSfuWhiteboardPoint>();

        public string Color { get; set; } = string.Empty;

        public float Thickness { get; set; } = 6f;

        public string LineType { get; set; } = string.Empty;

        public string Text { get; set; } = string.Empty;

        public string FontFamily { get; set; } = string.Empty;

        public float FontSize { get; set; } = 20f;

        public string ImageSrc { get; set; } = string.Empty;

        public string Signature { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuWhiteboardUser
    {
        public string Name { get; set; } = string.Empty;

        public bool UseBoard { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuWhiteboardSessionRequest
    {
        public List<MediaSfuWhiteboardUser> Users { get; set; } = new List<MediaSfuWhiteboardUser>();
    }

    [Serializable]
    public sealed class MediaSfuWhiteboardState
    {
        public string LastAction { get; set; } = string.Empty;

        public bool Started { get; set; }

        public bool Ended { get; set; }

        public bool CanStart { get; set; }

        public bool UseImageBackground { get; set; }

        public List<MediaSfuWhiteboardUser> Users { get; set; } = new List<MediaSfuWhiteboardUser>();

        public List<MediaSfuWhiteboardShape> Shapes { get; set; } = new List<MediaSfuWhiteboardShape>();

        public List<List<MediaSfuWhiteboardShape>> RedoStack { get; set; } = new List<List<MediaSfuWhiteboardShape>>();

        public List<List<MediaSfuWhiteboardShape>> UndoStack { get; set; } = new List<List<MediaSfuWhiteboardShape>>();
    }

    [Serializable]
    public sealed class MediaSfuRoom
    {
        public string RoomName { get; set; } = string.Empty;

        /// <summary>The sign-language assistant's state, when the create asked for it; otherwise null.</summary>
        public MediaSfuSignAssistResult SignAssist { get; set; }

        public string PublicUrl { get; set; } = string.Empty;

        public string Link { get; set; } = string.Empty;

        public string Secret { get; set; } = string.Empty;

        public string SecureCode { get; set; } = string.Empty;

        public string ApiUserName { get; set; } = string.Empty;

        public string CoHost { get; set; } = string.Empty;

        public List<MediaSfuCoHostResponsibility> CoHostResponsibilities { get; set; } = new List<MediaSfuCoHostResponsibility>();

        public List<MediaSfuRoomRequest> PendingRequests { get; set; } = new List<MediaSfuRoomRequest>();

        public List<MediaSfuWaitingRoomParticipant> WaitingRoomParticipants { get; set; } = new List<MediaSfuWaitingRoomParticipant>();

        public int PendingModerationCount { get; set; }

        public string LastWaitingParticipantName { get; set; } = string.Empty;

        public string AudioSetting { get; set; } = string.Empty;

        public string VideoSetting { get; set; } = string.Empty;

        public string ScreenshareSetting { get; set; } = string.Empty;

        public string ChatSetting { get; set; } = string.Empty;

        public bool HostRestrictedAudio { get; set; }

        public bool HostRestrictedVideo { get; set; }

        public bool HostRestrictedScreenshare { get; set; }

        public bool HostRestrictedChat { get; set; }

        public bool ConfirmHereRequested { get; set; }

        public int? MeetingTimeRemainingMs { get; set; }

        public bool AdminRestrictSetting { get; set; }

        public MediaSfuRecordingParameters RecordingParameters { get; set; } = new MediaSfuRecordingParameters();

        public MediaSfuRecordingState Recording { get; set; } = new MediaSfuRecordingState();

        public MediaSfuLocalRequestState LocalRequests { get; set; } = new MediaSfuLocalRequestState();

        public MediaSfuRequestResponse LastRequestResponse { get; set; }

        public List<MediaSfuPoll> Polls { get; set; } = new List<MediaSfuPoll>();

        public MediaSfuPoll ActivePoll { get; set; }

        public bool PollModalVisible { get; set; }

        public string LastPollStatus { get; set; } = string.Empty;

        public MediaSfuBreakoutState Breakout { get; set; } = new MediaSfuBreakoutState();

        public bool MembersReceived { get; set; }

        public string ScreenProducerId { get; set; } = string.Empty;

        public bool ShareScreenStarted { get; set; }

        public bool DeferScreenReceived { get; set; }

        public MediaSfuConsumingDomainsState ConsumingDomains { get; set; } = new MediaSfuConsumingDomainsState();

        public MediaSfuWhiteboardState Whiteboard { get; set; } = new MediaSfuWhiteboardState();

        /// <summary>Webinar panelists, as the server last sent them.</summary>
        public List<MediaSfuPanelist> Panelists { get; set; } = new List<MediaSfuPanelist>();

        /// <summary>True while the host focuses the webinar on its panelists.</summary>
        public bool PanelistsFocused { get; set; }

        public bool PanelistsMuteOthersMic { get; set; }

        public bool PanelistsMuteOthersCamera { get; set; }

        public List<MediaSfuParticipant> Participants { get; set; } = new List<MediaSfuParticipant>();
    }

    [Serializable]
    public sealed class MediaSfuSocketConnectionPlan
    {
        public string BaseUrl { get; set; } = string.Empty;

        public string Namespace { get; set; } = "/";

        public string RoomName { get; set; } = string.Empty;

        public int ConnectTimeoutMs { get; set; }

        public int AckTimeoutMs { get; set; }

        public bool UsesSecureTransport { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuSocketHandshake
    {
        public string TransportUrl { get; set; } = string.Empty;

        public string SessionId { get; set; } = string.Empty;

        public List<string> Upgrades { get; set; } = new List<string>();

        public int PingIntervalMs { get; set; }

        public int PingTimeoutMs { get; set; }

        public int MaxPayload { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuRoomValidation
    {
        public bool HasRtpCapabilities { get; set; }

        public string RtpCapabilitiesJson { get; set; } = string.Empty;

        public List<string> RoomRecvIps { get; set; } = new List<string>();

        public string SecureCode { get; set; } = string.Empty;

        public bool RecordOnly { get; set; }

        public bool IsHost { get; set; }

        public bool SafeRoom { get; set; }

        public bool AutoStartSafeRoom { get; set; }

        public bool SafeRoomStarted { get; set; }

        public bool SafeRoomEnded { get; set; }

        public string Reason { get; set; } = string.Empty;

        public bool Banned { get; set; }

        public bool Suspended { get; set; }

        public bool NoAdmin { get; set; }

        /// <summary>The controller's session sequence from the join ack (SDK parity spec §10); null on older servers.</summary>
        public long? SessionSeq { get; set; }

        /// <summary>True when the server announces <c>session-replaced</c> on takeovers.</summary>
        public bool SupportsSessionReplace { get; set; }

        /// <summary>True when the join was refused because a newer connection of this participant took over.</summary>
        public bool SessionReplaced { get; set; }

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuSocketAck
    {
        public string Namespace { get; set; } = "/";

        public int AckId { get; set; }

        public string PayloadJson { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuSocketEvent
    {
        public string Namespace { get; set; } = "/";

        public string EventName { get; set; } = string.Empty;

        public int? AckId { get; set; }

        public string PayloadJson { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuChatMessage
    {
        public string Sender { get; set; } = string.Empty;

        public List<string> Receivers { get; set; } = new List<string>();

        public string Message { get; set; } = string.Empty;

        public string Timestamp { get; set; } = string.Empty;

        public bool Group { get; set; }

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuRemoteProducerEvent
    {
        public string ProducerId { get; set; } = string.Empty;

        public string IsLevel { get; set; } = string.Empty;

        public bool IsPipeProducer { get; set; }

        public string TranslationMetaJson { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuRemoteProducerClosedEvent
    {
        public string RemoteProducerId { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuParticipant
    {
        public string ParticipantId { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public MediaSfuParticipantRole Role { get; set; } = MediaSfuParticipantRole.Participant;

        public bool IsLocal { get; set; }

        public bool AudioOn { get; set; }

        public bool VideoOn { get; set; }

        public bool ScreenOn { get; set; }

        public string AudioTrackId { get; set; } = string.Empty;

        public string VideoTrackId { get; set; } = string.Empty;

        public string ScreenTrackId { get; set; } = string.Empty;

        /// <summary>The sharer's screen-audio producer id (roster <c>ScreenAudioID</c>); empty otherwise.</summary>
        public string ScreenAudioTrackId { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuRoomRequest
    {
        public string RequestId { get; set; } = string.Empty;

        public string Icon { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuWaitingRoomParticipant
    {
        public string ParticipantId { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuRequestResponse
    {
        public string RequestId { get; set; } = string.Empty;

        public string Icon { get; set; } = string.Empty;

        public string DisplayName { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        public string Action { get; set; } = string.Empty;

        public string Type { get; set; } = string.Empty;

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuLocalRequestState
    {
        public string AudioRequestState { get; set; } = "none";

        public string VideoRequestState { get; set; } = "none";

        public string ScreenshareRequestState { get; set; } = "none";

        public string ChatRequestState { get; set; } = "none";

        public long? AudioRequestRetryAtEpochMs { get; set; }

        public long? VideoRequestRetryAtEpochMs { get; set; }

        public long? ScreenshareRequestRetryAtEpochMs { get; set; }

        public long? ChatRequestRetryAtEpochMs { get; set; }

        public bool AudioActionGranted { get; set; }

        public bool VideoActionGranted { get; set; }

        public bool ScreenshareActionGranted { get; set; }

        public bool ChatActionGranted { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuRecordingMainSpecs
    {
        public string MediaOptions { get; set; } = "video";

        public string AudioOptions { get; set; } = "all";

        public string VideoOptions { get; set; } = "all";

        public string VideoType { get; set; } = "fullDisplay";

        public bool VideoOptimized { get; set; }

        public string RecordingDisplayType { get; set; } = "media";

        public bool AddHls { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuRecordingDisplaySpecs
    {
        public bool NameTags { get; set; } = true;

        public string BackgroundColor { get; set; } = "#000000";

        public string NameTagsColor { get; set; } = "#ffffff";

        public string OrientationVideo { get; set; } = "landscape";
    }

    [Serializable]
    public sealed class MediaSfuRecordingTextSpecs
    {
        public bool AddText { get; set; }

        public string CustomText { get; set; } = string.Empty;

        public string CustomTextPosition { get; set; } = string.Empty;

        public string CustomTextColor { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuUserRecordingParams
    {
        public MediaSfuRecordingMainSpecs MainSpecs { get; set; } = new MediaSfuRecordingMainSpecs();

        public MediaSfuRecordingDisplaySpecs DisplaySpecs { get; set; } = new MediaSfuRecordingDisplaySpecs();

        public MediaSfuRecordingTextSpecs TextSpecs { get; set; } = new MediaSfuRecordingTextSpecs();

        public string RawPayload { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuRecordingState
    {
        public string State { get; set; } = "green";

        public string LastNoticeState { get; set; } = string.Empty;

        public string LastStopReason { get; set; } = string.Empty;

        public string ProgressTime { get; set; } = "00:00:00";

        public int RecordElapsedTimeSeconds { get; set; }

        public long? RecordStartTimeEpochMs { get; set; }

        public int PauseCount { get; set; }

        public int? TimeLeftSeconds { get; set; }

        public bool RecordStarted { get; set; }

        public bool RecordPaused { get; set; }

        public bool RecordStopped { get; set; }

        public bool CanLaunchRecord { get; set; }

        public bool CanPauseResume { get; set; }

        public bool ShowRecordButtons { get; set; }

        public bool IsTimerRunning { get; set; }

        public MediaSfuUserRecordingParams UserRecordingParams { get; set; } = new MediaSfuUserRecordingParams();
    }

    [Serializable]
    public sealed class MediaSfuCoHostResponsibility
    {
        public string Name { get; set; } = string.Empty;

        public bool Value { get; set; }

        public bool Dedicated { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuTrack
    {
        public string TrackId { get; set; } = string.Empty;

        public string ParticipantId { get; set; } = string.Empty;

        public MediaSfuTrackKind Kind { get; set; }

        public bool IsRemote { get; set; }

        public bool IsMuted { get; set; }

        /// <summary><c>screen-audio</c> for a screen share's sound (an audio track that is never the microphone); else empty.</summary>
        public string MediaTag { get; set; } = string.Empty;
    }

    [Serializable]
    public sealed class MediaSfuOperationResult<T>
    {
        private MediaSfuOperationResult(MediaSfuOperationStatus status, T value, string error, string detail,
            string code = "", int? httpStatus = null)
        {
            Status = status;
            Value = value;
            Error = error;
            Detail = detail;
            Code = code ?? string.Empty;
            HttpStatus = httpStatus;
        }

        /// <summary>The server's refusal code, when it sent one (for example <c>SIGN_CREDITS_REQUIRED</c>); else empty.</summary>
        public string Code { get; }

        /// <summary>The HTTP status of a refused request; null when no answer came.</summary>
        public int? HttpStatus { get; }

        public MediaSfuOperationStatus Status { get; }

        public T Value { get; }

        public string Error { get; }

        public string Detail { get; }

        /// <summary>
        /// The server's whole JSON reply, as received, on success and on refusal: read reply fields this SDK does not
        /// type yet. Objects are dictionaries, arrays are lists. Null when no JSON object came back.
        /// </summary>
        public IReadOnlyDictionary<string, object> Raw { get; private set; }

        public bool Success => Status == MediaSfuOperationStatus.Success;

        /// <summary>The same result, carrying the server's reply as <see cref="Raw"/>.</summary>
        internal MediaSfuOperationResult<T> WithRaw(IReadOnlyDictionary<string, object> raw)
        {
            Raw = raw;
            return this;
        }

        public static MediaSfuOperationResult<T> FromSuccess(T value)
        {
            return new MediaSfuOperationResult<T>(MediaSfuOperationStatus.Success, value, string.Empty, string.Empty);
        }

        public static MediaSfuOperationResult<T> FromSuccess(T value, string detail)
        {
            return new MediaSfuOperationResult<T>(MediaSfuOperationStatus.Success, value, string.Empty, detail ?? string.Empty);
        }

        public static MediaSfuOperationResult<T> FromFailure(string error, string detail = "")
        {
            return new MediaSfuOperationResult<T>(MediaSfuOperationStatus.Failure, default(T), error ?? string.Empty, detail ?? string.Empty);
        }

        /// <summary>A refused request with the server's code and the HTTP status.</summary>
        public static MediaSfuOperationResult<T> FromFailure(string error, string detail, string code, int? httpStatus)
        {
            return new MediaSfuOperationResult<T>(MediaSfuOperationStatus.Failure, default(T), error ?? string.Empty,
                detail ?? string.Empty, code, httpStatus);
        }

        public static MediaSfuOperationResult<T> FromDeferredContract(string detail)
        {
            return new MediaSfuOperationResult<T>(MediaSfuOperationStatus.Deferred, default(T), string.Empty, detail ?? string.Empty);
        }
    }

    [Serializable]
    public sealed class MediaSfuConnectionStateChangedEvent
    {
        public MediaSfuConnectionState PreviousState { get; set; }

        public MediaSfuConnectionState CurrentState { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuRoomChangedEvent
    {
        public MediaSfuRoom PreviousRoom { get; set; }

        public MediaSfuRoom CurrentRoom { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuParticipantEvent
    {
        public string RoomName { get; set; } = string.Empty;

        public MediaSfuParticipant Participant { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuTrackEvent
    {
        public string RoomName { get; set; } = string.Empty;

        public MediaSfuParticipant Participant { get; set; }

        public MediaSfuTrack Track { get; set; }
    }

    [Serializable]
    public sealed class MediaSfuErrorEvent
    {
        public string Operation { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;

        public string Detail { get; set; } = string.Empty;

        /// <summary>Set when a media socket did not connect: phase, server reason, stage and whether to retry.</summary>
        public MediaSfuMediaSocketConnectException MediaSocketError { get; set; }

        /// <summary>A sentence to show the user, when the SDK has one (connection errors, takeovers).</summary>
        public string UserMessage { get; set; } = string.Empty;
    }
}
