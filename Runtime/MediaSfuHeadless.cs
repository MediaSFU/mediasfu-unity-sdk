using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Threading;
using System.Threading.Tasks;

namespace MediaSFU.Unity
{
    /// <summary>Describes whether a high-level feature has a verified Unity contract.</summary>
    public sealed class MediaSfuCapability
    {
        public MediaSfuCapability(bool available, string reason = "")
        {
            Available = available;
            Reason = reason ?? string.Empty;
        }

        public bool Available { get; }

        public string Reason { get; }
    }

    public sealed class MediaSfuHeadlessCapabilities
    {
        public MediaSfuCapability RoomSession { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability ParticipantModeration { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability Recording { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability Polls { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability BreakoutRooms { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability Whiteboard { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability MediaResolution { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability AllAudioTracks { get; } = new MediaSfuCapability(true);
        public MediaSfuCapability TrackRendering { get; } = new MediaSfuCapability(
            true,
            "Resolve a track here, then bind its TrackId through the configured remote-media adapter or the Native Plugin Remote Video View sample.");
        public MediaSfuCapability MediaDevices { get; } = new MediaSfuCapability(
            false,
            "Device enumeration belongs to the configured Unity local-media backend; the SDK has no common device contract.");
        public MediaSfuCapability ViewerMode { get; } = new MediaSfuCapability(
            false,
            "Viewer is a participant role, but no distinct viewer-session protocol is exposed by the Unity SDK.");
        public MediaSfuCapability HlsPlayback { get; } = new MediaSfuCapability(
            false,
            "HLS is represented only as recording capability; no Unity playback contract is exposed.");
    }

    /// <summary>Immutable metadata for a live local or remote media track.</summary>
    public sealed class MediaSfuHeadlessTrack
    {
        public MediaSfuHeadlessTrack(
            string trackId,
            string participantId,
            string participantName,
            MediaSfuTrackKind kind,
            bool isRemote,
            bool isMuted,
            string mediaTag = "")
        {
            TrackId = trackId ?? string.Empty;
            ParticipantId = participantId ?? string.Empty;
            ParticipantName = participantName ?? string.Empty;
            Kind = kind;
            IsRemote = isRemote;
            IsMuted = isMuted;
            MediaTag = mediaTag ?? string.Empty;
        }

        public string TrackId { get; }
        public string ParticipantId { get; }
        public string ParticipantName { get; }
        public MediaSfuTrackKind Kind { get; }
        public bool IsRemote { get; }
        public bool IsMuted { get; }

        /// <summary><c>screen-audio</c> for a screen share's sound (never the participant's microphone); else empty.</summary>
        public string MediaTag { get; }

        public bool IsScreenAudio => string.Equals(MediaTag, "screen-audio", StringComparison.OrdinalIgnoreCase);

        internal static MediaSfuHeadlessTrack Copy(MediaSfuHeadlessTrack track)
        {
            return track == null
                ? null
                : new MediaSfuHeadlessTrack(
                    track.TrackId,
                    track.ParticipantId,
                    track.ParticipantName,
                    track.Kind,
                    track.IsRemote,
                    track.IsMuted,
                    track.MediaTag);
        }
    }

    public sealed class MediaSfuHeadlessReadiness
    {
        public MediaSfuHeadlessReadiness(
            MediaSfuConnectionState connectionState,
            bool hasRoom,
            bool roomValidated,
            bool mediaControlsReady)
        {
            ConnectionState = connectionState;
            HasRoom = hasRoom;
            RoomValidated = roomValidated;
            MediaControlsReady = mediaControlsReady;
        }

        public MediaSfuConnectionState ConnectionState { get; }
        public bool Connected => ConnectionState == MediaSfuConnectionState.Connected || ConnectionState == MediaSfuConnectionState.InRoom;
        public bool HasRoom { get; }
        public bool RoomValidated { get; }
        public bool MediaControlsReady { get; }
    }

    public sealed class MediaSfuHeadlessParticipant
    {
        public MediaSfuHeadlessParticipant(MediaSfuParticipant participant)
        {
            ParticipantId = participant?.ParticipantId ?? string.Empty;
            DisplayName = participant?.DisplayName ?? string.Empty;
            Role = participant?.Role ?? MediaSfuParticipantRole.Participant;
            IsLocal = participant?.IsLocal == true;
            AudioOn = participant?.AudioOn == true;
            VideoOn = participant?.VideoOn == true;
            ScreenOn = participant?.ScreenOn == true;
            AudioTrackId = participant?.AudioTrackId ?? string.Empty;
            VideoTrackId = participant?.VideoTrackId ?? string.Empty;
            ScreenTrackId = participant?.ScreenTrackId ?? string.Empty;
            ScreenAudioTrackId = participant?.ScreenAudioTrackId ?? string.Empty;
        }

        public string ParticipantId { get; }
        public string DisplayName { get; }
        public MediaSfuParticipantRole Role { get; }
        public bool IsLocal { get; }
        public bool AudioOn { get; }
        public bool VideoOn { get; }
        public bool ScreenOn { get; }
        public string AudioTrackId { get; }
        public string VideoTrackId { get; }
        public string ScreenTrackId { get; }
        public string ScreenAudioTrackId { get; }
    }

    public sealed class MediaSfuHeadlessPoll
    {
        public MediaSfuHeadlessPoll(MediaSfuPoll poll)
        {
            PollId = poll?.PollId ?? string.Empty;
            Question = poll?.Question ?? string.Empty;
            Type = poll?.Type ?? string.Empty;
            Status = poll?.Status ?? string.Empty;
            Options = new ReadOnlyCollection<string>(new List<string>(poll?.Options ?? new List<string>()));
            Votes = new ReadOnlyCollection<int>(new List<int>(poll?.Votes ?? new List<int>()));
            Voters = new ReadOnlyDictionary<string, int>(
                new Dictionary<string, int>(poll?.Voters ?? new Dictionary<string, int>()));
        }

        public string PollId { get; }
        public string Question { get; }
        public string Type { get; }
        public string Status { get; }
        public IReadOnlyList<string> Options { get; }
        public IReadOnlyList<int> Votes { get; }
        public IReadOnlyDictionary<string, int> Voters { get; }
    }

    /// <summary>An immutable copy of the Unity client's high-level observable room state.</summary>
    public sealed class MediaSfuHeadlessSnapshot
    {
        private MediaSfuHeadlessSnapshot(
            MediaSfuHeadlessReadiness readiness,
            string roomName,
            IReadOnlyList<MediaSfuHeadlessParticipant> participants,
            IReadOnlyList<MediaSfuHeadlessPoll> polls,
            MediaSfuHeadlessPoll activePoll,
            bool recordingStarted,
            bool recordingPaused,
            bool breakoutStarted,
            bool breakoutEnded,
            IReadOnlyList<IReadOnlyList<string>> breakoutRooms,
            bool whiteboardStarted,
            bool whiteboardEnded,
            IReadOnlyDictionary<string, bool> whiteboardUsers,
            int waitingParticipantCount,
            int pendingRequestCount,
            string audioSetting,
            string videoSetting,
            string screenShareSetting,
            string chatSetting,
            MediaSfuHeadlessCapabilities capabilities,
            IReadOnlyList<MediaSfuHeadlessTrack> mediaTracks)
        {
            Readiness = readiness;
            RoomName = roomName;
            Participants = participants;
            Polls = polls;
            ActivePoll = activePoll;
            RecordingStarted = recordingStarted;
            RecordingPaused = recordingPaused;
            BreakoutStarted = breakoutStarted;
            BreakoutEnded = breakoutEnded;
            BreakoutRooms = breakoutRooms;
            WhiteboardStarted = whiteboardStarted;
            WhiteboardEnded = whiteboardEnded;
            WhiteboardUsers = whiteboardUsers;
            WaitingParticipantCount = waitingParticipantCount;
            PendingRequestCount = pendingRequestCount;
            AudioSetting = audioSetting;
            VideoSetting = videoSetting;
            ScreenShareSetting = screenShareSetting;
            ChatSetting = chatSetting;
            Capabilities = capabilities;
            MediaTracks = mediaTracks;
        }

        public MediaSfuHeadlessReadiness Readiness { get; }
        public string RoomName { get; }
        public IReadOnlyList<MediaSfuHeadlessParticipant> Participants { get; }
        public IReadOnlyList<MediaSfuHeadlessPoll> Polls { get; }
        public MediaSfuHeadlessPoll ActivePoll { get; }
        public bool RecordingStarted { get; }
        public bool RecordingPaused { get; }
        public bool BreakoutStarted { get; }
        public bool BreakoutEnded { get; }
        public IReadOnlyList<IReadOnlyList<string>> BreakoutRooms { get; }
        public bool WhiteboardStarted { get; }
        public bool WhiteboardEnded { get; }
        public IReadOnlyDictionary<string, bool> WhiteboardUsers { get; }
        public int WaitingParticipantCount { get; }
        public int PendingRequestCount { get; }
        public string AudioSetting { get; }
        public string VideoSetting { get; }
        public string ScreenShareSetting { get; }
        public string ChatSetting { get; }
        public MediaSfuHeadlessCapabilities Capabilities { get; }
        public IReadOnlyList<MediaSfuHeadlessTrack> MediaTracks { get; }

        /// <summary>The loudest remote participant (from reported audio levels), or empty.</summary>
        public string ActiveSpeakerName { get; private set; } = string.Empty;

        /// <summary>True when a newer connection of this participant took over in the last 15 s.</summary>
        public bool SessionReplaced { get; private set; }

        /// <summary>The pending microphone, camera, screen share and chat requests.</summary>
        public IReadOnlyList<MediaSfuRoomRequest> PendingRequests { get; private set; } = Array.Empty<MediaSfuRoomRequest>();

        /// <summary>Webinar panelists.</summary>
        public IReadOnlyList<MediaSfuPanelist> Panelists { get; private set; } = Array.Empty<MediaSfuPanelist>();

        public bool PanelistsFocused { get; private set; }

        /// <summary>The breakout deadline on this device's clock (Unix ms); null without a timer.</summary>
        public long? BreakoutEndsAtEpochMs { get; private set; }

        public int? BreakoutTimerSeconds { get; private set; }

        /// <summary><c>host</c> or <c>timer</c> once breakouts ended; empty otherwise.</summary>
        public string BreakoutEndReason { get; private set; } = string.Empty;

        /// <summary>Every active audio track, including audio for participants rendered on video tiles.</summary>
        public IReadOnlyList<MediaSfuHeadlessTrack> AllAudioTracks
        {
            get
            {
                var audio = new List<MediaSfuHeadlessTrack>();
                foreach (var track in MediaTracks)
                {
                    if (track.Kind == MediaSfuTrackKind.Audio)
                    {
                        audio.Add(track);
                    }
                }

                return new ReadOnlyCollection<MediaSfuHeadlessTrack>(audio);
            }
        }

        public static MediaSfuHeadlessSnapshot Capture(
            MediaSfuConnectionState connectionState,
            MediaSfuRoom room,
            bool roomValidated,
            MediaSfuHeadlessCapabilities capabilities = null,
            IEnumerable<MediaSfuHeadlessTrack> mediaTracks = null,
            string activeSpeakerName = "",
            bool sessionReplaced = false)
        {
            var participantCopies = new List<MediaSfuHeadlessParticipant>();
            foreach (var participant in room?.Participants ?? new List<MediaSfuParticipant>())
            {
                participantCopies.Add(new MediaSfuHeadlessParticipant(participant));
            }

            var pollCopies = new List<MediaSfuHeadlessPoll>();
            foreach (var poll in room?.Polls ?? new List<MediaSfuPoll>())
            {
                pollCopies.Add(new MediaSfuHeadlessPoll(poll));
            }

            var breakoutCopies = new List<IReadOnlyList<string>>();
            foreach (var breakoutRoom in room?.Breakout?.Rooms ?? new List<List<MediaSfuBreakoutParticipant>>())
            {
                var names = new List<string>();
                foreach (var participant in breakoutRoom ?? new List<MediaSfuBreakoutParticipant>())
                {
                    names.Add(participant?.DisplayName ?? string.Empty);
                }
                breakoutCopies.Add(new ReadOnlyCollection<string>(names));
            }

            var whiteboardUserCopies = new Dictionary<string, bool>();
            foreach (var user in room?.Whiteboard?.Users ?? new List<MediaSfuWhiteboardUser>())
            {
                if (user != null)
                {
                    whiteboardUserCopies[user.Name ?? string.Empty] = user.UseBoard;
                }
            }

            var mediaReady = room != null && room.MembersReceived;
            var trackCopies = new List<MediaSfuHeadlessTrack>();
            foreach (var track in mediaTracks ?? Array.Empty<MediaSfuHeadlessTrack>())
            {
                var copy = MediaSfuHeadlessTrack.Copy(track);
                if (copy != null)
                {
                    trackCopies.Add(copy);
                }
            }

            var requestCopies = new List<MediaSfuRoomRequest>();
            foreach (var request in room?.PendingRequests ?? new List<MediaSfuRoomRequest>())
            {
                if (request != null)
                {
                    requestCopies.Add(
                        new MediaSfuRoomRequest
                        {
                            RequestId = request.RequestId,
                            Icon = request.Icon,
                            DisplayName = request.DisplayName,
                            UserName = request.UserName,
                            RawPayload = request.RawPayload
                        });
                }
            }

            var snapshot = new MediaSfuHeadlessSnapshot(
                new MediaSfuHeadlessReadiness(connectionState, room != null, roomValidated, mediaReady),
                room?.RoomName ?? string.Empty,
                new ReadOnlyCollection<MediaSfuHeadlessParticipant>(participantCopies),
                new ReadOnlyCollection<MediaSfuHeadlessPoll>(pollCopies),
                room?.ActivePoll == null ? null : new MediaSfuHeadlessPoll(room.ActivePoll),
                room?.Recording?.RecordStarted == true,
                room?.Recording?.RecordPaused == true,
                room?.Breakout?.Started == true,
                room?.Breakout?.Ended == true,
                new ReadOnlyCollection<IReadOnlyList<string>>(breakoutCopies),
                room?.Whiteboard?.Started == true,
                room?.Whiteboard?.Ended == true,
                new ReadOnlyDictionary<string, bool>(whiteboardUserCopies),
                room?.WaitingRoomParticipants?.Count ?? 0,
                room?.PendingRequests?.Count ?? 0,
                room?.AudioSetting ?? string.Empty,
                room?.VideoSetting ?? string.Empty,
                room?.ScreenshareSetting ?? string.Empty,
                room?.ChatSetting ?? string.Empty,
                capabilities ?? new MediaSfuHeadlessCapabilities(),
                new ReadOnlyCollection<MediaSfuHeadlessTrack>(trackCopies));
            snapshot.ActiveSpeakerName = activeSpeakerName ?? string.Empty;
            snapshot.SessionReplaced = sessionReplaced;
            snapshot.PendingRequests = new ReadOnlyCollection<MediaSfuRoomRequest>(requestCopies);
            snapshot.Panelists = new ReadOnlyCollection<MediaSfuPanelist>(MediaSfuClient.ClonePanelists(room?.Panelists));
            snapshot.PanelistsFocused = room?.PanelistsFocused == true;
            snapshot.BreakoutEndsAtEpochMs = room?.Breakout?.EndsAtEpochMs;
            snapshot.BreakoutTimerSeconds = room?.Breakout?.TimerSeconds;
            snapshot.BreakoutEndReason = room?.Breakout?.EndReason ?? string.Empty;
            return snapshot;
        }
    }

    /// <summary>
    /// UI-independent query/action facade. It delegates only to verified <see cref="MediaSfuClient"/>
    /// contracts and returns copied snapshots that cannot go stale through later room mutation.
    /// </summary>
    public sealed class MediaSfuHeadlessController : IDisposable
    {
        private readonly MediaSfuClient _client;
        private readonly object _tracksGate = new object();
        private readonly Dictionary<string, MediaSfuHeadlessTrack> _tracks =
            new Dictionary<string, MediaSfuHeadlessTrack>(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        public MediaSfuHeadlessController(MediaSfuClient client)
        {
            _client = client ?? throw new ArgumentNullException(nameof(client));
            Capabilities = new MediaSfuHeadlessCapabilities();
            _client.TrackAdded += HandleTrackAdded;
            _client.TrackRemoved += HandleTrackRemoved;
            _client.RoomChanged += HandleRoomChanged;
            RefreshTracksFromRoom(_client.CurrentRoom);
        }

        public MediaSfuHeadlessCapabilities Capabilities { get; }

        public MediaSfuHeadlessSnapshot CaptureSnapshot()
        {
            var validation = _client.LastRoomValidation;
            var validated = validation != null && string.IsNullOrWhiteSpace(validation.Reason) && !validation.Banned;
            return MediaSfuHeadlessSnapshot.Capture(
                _client.ConnectionState,
                _client.CurrentRoom,
                validated,
                Capabilities,
                CopyTracks(),
                _client.ActiveSpeakerName,
                _client.WasSessionReplaced());
        }

        /// <summary>A newer connection of this participant took over; offer "Use this one" (<see cref="UseThisOneAsync"/>).</summary>
        public event Action<MediaSfuSessionReplacedEvent> SessionReplaced
        {
            add => _client.SessionReplaced += value;
            remove => _client.SessionReplaced -= value;
        }

        public event Action<MediaSfuBreakoutTimerEvent> BreakoutTimerChanged
        {
            add => _client.BreakoutTimerChanged += value;
            remove => _client.BreakoutTimerChanged -= value;
        }

        public event Action<MediaSfuPanelistsEvent> PanelistsChanged
        {
            add => _client.PanelistsChanged += value;
            remove => _client.PanelistsChanged -= value;
        }

        public event Action<MediaSfuPanelistNoticeEvent> PanelistNotice
        {
            add => _client.PanelistNotice += value;
            remove => _client.PanelistNotice -= value;
        }

        public event Action<IReadOnlyList<MediaSfuAudioLevel>> AudioLevelsChanged
        {
            add => _client.AudioLevelsChanged += value;
            remove => _client.AudioLevelsChanged -= value;
        }

        public event Action<MediaSfuActiveSpeakerEvent> ActiveSpeakerChanged
        {
            add => _client.ActiveSpeakerChanged += value;
            remove => _client.ActiveSpeakerChanged -= value;
        }

        public event Action<MediaSfuRoomRequestsChangedEvent> RoomRequestsChanged
        {
            add => _client.RoomRequestsChanged += value;
            remove => _client.RoomRequestsChanged -= value;
        }

        public event Action<MediaSfuWaitingRoomChangedEvent> WaitingRoomChanged
        {
            add => _client.WaitingRoomChanged += value;
            remove => _client.WaitingRoomChanged -= value;
        }

        public Task<MediaSfuOperationResult<bool>> UseThisOneAsync(CancellationToken cancellationToken = default)
            => _client.UseThisOneAsync(cancellationToken);

        public Task<MediaSfuOperationResult<bool>> UpdateBreakoutTimerAsync(MediaSfuBreakoutTimerRequest request, CancellationToken cancellationToken = default)
            => _client.UpdateBreakoutTimerAsync(request, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> UpdatePanelistsAsync(IEnumerable<MediaSfuPanelist> panelists, CancellationToken cancellationToken = default)
            => _client.UpdatePanelistsAsync(panelists, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> AddPanelistAsync(MediaSfuPanelist participant, int maxPanelists = MediaSfuClient.DefaultMaxPanelists, CancellationToken cancellationToken = default)
            => _client.AddPanelistAsync(participant, maxPanelists, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> RemovePanelistAsync(MediaSfuPanelist participant, CancellationToken cancellationToken = default)
            => _client.RemovePanelistAsync(participant, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> FocusPanelistsAsync(bool muteOthersMic = false, bool muteOthersCamera = false, CancellationToken cancellationToken = default)
            => _client.FocusPanelistsAsync(muteOthersMic, muteOthersCamera, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> UnfocusPanelistsAsync(CancellationToken cancellationToken = default)
            => _client.UnfocusPanelistsAsync(cancellationToken);

        public void ReportAudioLevel(string producerId, float level)
            => _client.ReportAudioLevel(producerId, level);

        public IDisposable StartAudioLevelMonitor(Func<string, string> statsJsonForProducer, int intervalMs = 1000)
            => _client.StartAudioLevelMonitor(statsJsonForProducer, intervalMs);

        /// <summary>
        /// Resolves participant media by membership id first, display name second, and TrackId
        /// directly last. This mirrors the SDK helpers' producer-id resolution semantics.
        /// </summary>
        public MediaSfuHeadlessTrack ResolveParticipantMedia(
            string participantId = "",
            string participantName = "",
            MediaSfuTrackKind kind = MediaSfuTrackKind.Video)
        {
            var room = _client.CurrentRoom;
            MediaSfuParticipant participant = null;
            foreach (var candidate in room?.Participants ?? new List<MediaSfuParticipant>())
            {
                if (!string.IsNullOrWhiteSpace(participantId) &&
                    string.Equals(candidate?.ParticipantId, participantId, StringComparison.OrdinalIgnoreCase))
                {
                    participant = candidate;
                    break;
                }
            }

            if (participant == null && !string.IsNullOrWhiteSpace(participantName))
            {
                foreach (var candidate in room?.Participants ?? new List<MediaSfuParticipant>())
                {
                    if (string.Equals(candidate?.DisplayName, participantName, StringComparison.OrdinalIgnoreCase))
                    {
                        participant = candidate;
                        break;
                    }
                }
            }

            var producerId = ResolveParticipantTrackId(participant, kind);
            lock (_tracksGate)
            {
                if (!string.IsNullOrWhiteSpace(producerId) && _tracks.TryGetValue(producerId, out var producerTrack))
                {
                    return MediaSfuHeadlessTrack.Copy(producerTrack);
                }

                if (!string.IsNullOrWhiteSpace(participantId) && _tracks.TryGetValue(participantId, out var directTrack))
                {
                    return directTrack.Kind == kind ? MediaSfuHeadlessTrack.Copy(directTrack) : null;
                }

                foreach (var track in _tracks.Values)
                {
                    if (track.Kind != kind)
                    {
                        continue;
                    }

                    var idMatches = !string.IsNullOrWhiteSpace(participantId) &&
                        string.Equals(track.ParticipantId, participantId, StringComparison.OrdinalIgnoreCase);
                    var nameMatches = !string.IsNullOrWhiteSpace(participantName) &&
                        string.Equals(track.ParticipantName, participantName, StringComparison.OrdinalIgnoreCase);
                    if (idMatches || nameMatches)
                    {
                        return MediaSfuHeadlessTrack.Copy(track);
                    }
                }
            }

            return null;
        }

        public IReadOnlyList<MediaSfuHeadlessTrack> GetAllAudioTracks()
        {
            var audio = new List<MediaSfuHeadlessTrack>();
            foreach (var track in CopyTracks())
            {
                if (track.Kind == MediaSfuTrackKind.Audio)
                {
                    audio.Add(track);
                }
            }

            return new ReadOnlyCollection<MediaSfuHeadlessTrack>(audio);
        }

        public Task<MediaSfuOperationResult<bool>> SetMicrophoneEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
            => _client.SetMicrophoneEnabledAsync(enabled, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> SetCameraEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
            => _client.SetCameraEnabledAsync(enabled, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> SetScreenShareEnabledAsync(bool enabled, CancellationToken cancellationToken = default)
            => _client.SetScreenShareEnabledAsync(enabled, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> RequestMediaPermissionAsync(MediaSfuTrackKind kind, CancellationToken cancellationToken = default)
            => _client.RequestMediaPermissionAsync(kind, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> ControlParticipantMediaAsync(MediaSfuParticipant participant, MediaSfuHostControlType type, CancellationToken cancellationToken = default)
            => _client.ControlParticipantMediaAsync(participant, type, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> StartRecordingAsync(MediaSfuUserRecordingParams parameters = null, CancellationToken cancellationToken = default)
            => _client.StartRecordingAsync(parameters, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> PauseRecordingAsync(CancellationToken cancellationToken = default)
            => _client.PauseRecordingAsync(cancellationToken);

        public Task<MediaSfuOperationResult<bool>> ResumeRecordingAsync(MediaSfuUserRecordingParams parameters = null, CancellationToken cancellationToken = default)
            => _client.ResumeRecordingAsync(parameters, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> StopRecordingAsync(CancellationToken cancellationToken = default)
            => _client.StopRecordingAsync(cancellationToken);

        public Task<MediaSfuOperationResult<bool>> StartOrUpdateBreakoutRoomsAsync(MediaSfuBreakoutRoomsRequest request, CancellationToken cancellationToken = default)
            => _client.StartOrUpdateBreakoutRoomsAsync(request, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> StopBreakoutRoomsAsync(CancellationToken cancellationToken = default)
            => _client.StopBreakoutRoomsAsync(cancellationToken);

        public Task<MediaSfuOperationResult<bool>> StartOrUpdateWhiteboardAsync(MediaSfuWhiteboardSessionRequest request, CancellationToken cancellationToken = default)
            => _client.StartOrUpdateWhiteboardAsync(request, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> StopWhiteboardAsync(CancellationToken cancellationToken = default)
            => _client.StopWhiteboardAsync(cancellationToken);

        public Task<MediaSfuOperationResult<bool>> CreatePollAsync(MediaSfuPollCreateRequest request, CancellationToken cancellationToken = default)
            => _client.CreatePollAsync(request, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> VotePollAsync(MediaSfuPollVoteRequest request, CancellationToken cancellationToken = default)
            => _client.VotePollAsync(request, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> EndPollAsync(string pollId, CancellationToken cancellationToken = default)
            => _client.EndPollAsync(pollId, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> LeaveRoomAsync(CancellationToken cancellationToken = default)
            => _client.LeaveRoomAsync(cancellationToken);

        public Task<MediaSfuOperationResult<bool>> LeaveRoomAsync(
            bool endRoomOnHostExit,
            CancellationToken cancellationToken = default)
            => _client.LeaveRoomAsync(endRoomOnHostExit, cancellationToken);

        public Task<MediaSfuOperationResult<bool>> EndMeetingAsync(CancellationToken cancellationToken = default)
            => _client.EndMeetingAsync(cancellationToken);

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _client.TrackAdded -= HandleTrackAdded;
            _client.TrackRemoved -= HandleTrackRemoved;
            _client.RoomChanged -= HandleRoomChanged;
            lock (_tracksGate)
            {
                _tracks.Clear();
            }
        }

        private void HandleTrackAdded(MediaSfuTrackEvent trackEvent)
        {
            var track = trackEvent?.Track;
            if (track == null || string.IsNullOrWhiteSpace(track.TrackId))
            {
                return;
            }

            var participantName = trackEvent.Participant?.DisplayName ?? string.Empty;
            lock (_tracksGate)
            {
                _tracks[track.TrackId] = new MediaSfuHeadlessTrack(
                    track.TrackId,
                    track.ParticipantId,
                    participantName,
                    track.Kind,
                    track.IsRemote,
                    track.IsMuted,
                    track.MediaTag);
            }
        }

        private void HandleTrackRemoved(MediaSfuTrackEvent trackEvent)
        {
            var trackId = trackEvent?.Track?.TrackId;
            if (string.IsNullOrWhiteSpace(trackId))
            {
                return;
            }

            lock (_tracksGate)
            {
                _tracks.Remove(trackId);
            }
        }

        private void HandleRoomChanged(MediaSfuRoomChangedEvent roomChanged)
        {
            lock (_tracksGate)
            {
                _tracks.Clear();
            }

            RefreshTracksFromRoom(roomChanged?.CurrentRoom);
        }

        private void RefreshTracksFromRoom(MediaSfuRoom room)
        {
            foreach (var participant in room?.Participants ?? new List<MediaSfuParticipant>())
            {
                AddParticipantTrack(participant, participant?.AudioTrackId, MediaSfuTrackKind.Audio);
                AddParticipantTrack(participant, participant?.VideoTrackId, MediaSfuTrackKind.Video);
                AddParticipantTrack(participant, participant?.ScreenTrackId, MediaSfuTrackKind.Screen);
                AddParticipantTrack(participant, participant?.ScreenAudioTrackId, MediaSfuTrackKind.Audio, "screen-audio");
            }
        }

        private void AddParticipantTrack(
            MediaSfuParticipant participant,
            string trackId,
            MediaSfuTrackKind kind,
            string mediaTag = "")
        {
            if (participant == null || string.IsNullOrWhiteSpace(trackId))
            {
                return;
            }

            lock (_tracksGate)
            {
                _tracks[trackId] = new MediaSfuHeadlessTrack(
                    trackId,
                    participant.ParticipantId,
                    participant.DisplayName,
                    kind,
                    !participant.IsLocal,
                    kind == MediaSfuTrackKind.Audio && string.IsNullOrEmpty(mediaTag) && !participant.AudioOn,
                    mediaTag);
            }
        }

        private IReadOnlyList<MediaSfuHeadlessTrack> CopyTracks()
        {
            var copies = new List<MediaSfuHeadlessTrack>();
            lock (_tracksGate)
            {
                foreach (var track in _tracks.Values)
                {
                    copies.Add(MediaSfuHeadlessTrack.Copy(track));
                }
            }

            return new ReadOnlyCollection<MediaSfuHeadlessTrack>(copies);
        }

        private static string ResolveParticipantTrackId(MediaSfuParticipant participant, MediaSfuTrackKind kind)
        {
            if (participant == null)
            {
                return string.Empty;
            }

            return kind switch
            {
                MediaSfuTrackKind.Audio => participant.AudioTrackId,
                MediaSfuTrackKind.Screen => participant.ScreenTrackId,
                _ => participant.VideoTrackId
            };
        }
    }
}
