using System;
using System.Collections.Generic;

namespace MediaSFU.Unity
{
    /// <summary>Where a media socket connection attempt stopped (SDK parity spec §4).</summary>
    public enum MediaSfuMediaSocketConnectPhase
    {
        /// <summary>The transport never opened: offline, DNS, TLS, firewall or the server is down.</summary>
        BeforeOpen,

        /// <summary>The transport opened, then closed or failed before the server sent <c>connection-success</c>.</summary>
        AfterOpen,

        /// <summary>The server refused the connection and said why (<c>connection-rejected</c>).</summary>
        Rejected,

        /// <summary>Nothing settled within 12 seconds.</summary>
        Timeout
    }

    /// <summary>Reasons a media server sends with <c>connection-rejected</c> (SDK parity spec §3).</summary>
    public enum MediaSfuConnectionRejectionReason
    {
        /// <summary>Unknown reasons map here. Retryable.</summary>
        RejectedBeforeConnectionSuccess,

        /// <summary>The room did not accept the credentials. Not retryable: rejoin the room through your backend.</summary>
        InvalidCredentials,

        /// <summary>The room's account has no meeting minutes left. Not retryable.</summary>
        MeetingMinutesUnavailable,

        /// <summary>The media server could not check the room right now. Retryable.</summary>
        ApiCheckFailed,

        /// <summary>The connection request was incomplete or invalid. Not retryable.</summary>
        InvalidRequest
    }

    /// <summary>A server takeover notice: this connection was replaced by a newer one (SDK parity spec §10).</summary>
    [Serializable]
    public sealed class MediaSfuSessionReplacedEvent
    {
        public string RoomName { get; set; } = string.Empty;

        public string Member { get; set; } = string.Empty;

        /// <summary><c>joined-elsewhere</c> (a newer connection took over) or <c>newer-session</c>.</summary>
        public string Reason { get; set; } = string.Empty;

        public long? SessionSeq { get; set; }

        /// <summary>"You joined from another tab or device."</summary>
        public string Message { get; set; } = MediaSfuRejoinCredentials.SessionReplacedMessage;
    }

    /// <summary>A room credential remembered after a REST create or join, for 24 hours.</summary>
    [Serializable]
    public sealed class MediaSfuRejoinCredential
    {
        public string RoomName { get; set; } = string.Empty;

        public string UserName { get; set; } = string.Empty;

        public string Secret { get; set; } = string.Empty;

        public string Link { get; set; } = string.Empty;

        public string PublicUrl { get; set; } = string.Empty;

        public long StoredAtEpochMs { get; set; }
    }

    /// <summary>
    /// A small string store for remembered room credentials. The SDK uses an in-memory store by default, which lasts as
    /// long as the process. To keep credentials across app restarts, back it with your own storage, for example
    /// <c>PlayerPrefs.GetString</c>, <c>SetString</c> and <c>DeleteKey</c>. Exceptions thrown by a store are ignored.
    /// </summary>
    public interface IMediaSfuKeyValueStore
    {
        /// <summary>The stored value, or null when there is none.</summary>
        string Get(string key);

        void Set(string key, string value);

        void Remove(string key);
    }

    /// <summary>The server's breakout timer as this client sees it (breakout rooms v2).</summary>
    [Serializable]
    public sealed class MediaSfuBreakoutTimerEvent
    {
        /// <summary>The deadline on this device's clock (Unix ms), corrected for clock skew; null when no timer runs.</summary>
        public long? EndsAtEpochMs { get; set; }

        /// <summary>The timer length the host set, in seconds, when known.</summary>
        public int? TimerSeconds { get; set; }

        /// <summary>Milliseconds left when the event was raised; null when no timer runs.</summary>
        public long? RemainingMs { get; set; }

        /// <summary>True for the one-off warning 60 seconds before the rooms end.</summary>
        public bool IsWarning { get; set; }

        /// <summary>On the end of breakouts: <c>host</c> or <c>timer</c>. Empty otherwise.</summary>
        public string EndReason { get; set; } = string.Empty;

        /// <summary>A sentence to show: the warning or "time is up" notice; empty for plain updates.</summary>
        public string Message { get; set; } = string.Empty;
    }

    /// <summary>Changes the running breakout timer. Set exactly one of the three.</summary>
    [Serializable]
    public sealed class MediaSfuBreakoutTimerRequest
    {
        /// <summary>Extend (or shorten, when negative) the running timer.</summary>
        public int? AddSeconds { get; set; }

        /// <summary>Set a new timer length from now (60 s to 8 h).</summary>
        public int? DurationSeconds { get; set; }

        /// <summary>Remove the timer; the rooms then run until the host stops them.</summary>
        public bool Clear { get; set; }
    }

    /// <summary>A webinar panelist.</summary>
    [Serializable]
    public sealed class MediaSfuPanelist
    {
        public string Id { get; set; } = string.Empty;

        public string Name { get; set; } = string.Empty;
    }

    /// <summary>The webinar panelists and focus mode (raised on <c>panelistsUpdated</c> and <c>panelistFocusChanged</c>).</summary>
    [Serializable]
    public sealed class MediaSfuPanelistsEvent
    {
        public List<MediaSfuPanelist> Panelists { get; set; } = new List<MediaSfuPanelist>();

        public bool Focused { get; set; }

        public bool MuteOthersMic { get; set; }

        public bool MuteOthersCamera { get; set; }
    }

    /// <summary>A panelist notice for the local participant.</summary>
    [Serializable]
    public sealed class MediaSfuPanelistNoticeEvent
    {
        /// <summary><c>added</c>, <c>removed</c> or <c>media-muted</c>.</summary>
        public string Kind { get; set; } = string.Empty;

        public string Message { get; set; } = string.Empty;
    }

    /// <summary>One participant's received microphone level.</summary>
    [Serializable]
    public sealed class MediaSfuAudioLevel
    {
        public string ParticipantName { get; set; } = string.Empty;

        public string ProducerId { get; set; } = string.Empty;

        /// <summary>WebRTC audio level, 0 (silence) to 1 (loudest).</summary>
        public float Level { get; set; }
    }

    /// <summary>The loudest participant changed. An empty name means nobody is speaking.</summary>
    [Serializable]
    public sealed class MediaSfuActiveSpeakerEvent
    {
        public string ParticipantName { get; set; } = string.Empty;

        public string PreviousParticipantName { get; set; } = string.Empty;

        public float Level { get; set; }
    }

    /// <summary>The pending participant requests changed (microphone, camera, screen share or chat requests).</summary>
    [Serializable]
    public sealed class MediaSfuRoomRequestsChangedEvent
    {
        public List<MediaSfuRoomRequest> Requests { get; set; } = new List<MediaSfuRoomRequest>();

        public List<MediaSfuRoomRequest> Added { get; set; } = new List<MediaSfuRoomRequest>();

        public List<MediaSfuRoomRequest> Removed { get; set; } = new List<MediaSfuRoomRequest>();
    }

    /// <summary>The waiting room list changed.</summary>
    [Serializable]
    public sealed class MediaSfuWaitingRoomChangedEvent
    {
        public List<MediaSfuWaitingRoomParticipant> Participants { get; set; } = new List<MediaSfuWaitingRoomParticipant>();
    }
}
