using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Text;
using System.Threading.Tasks;
using UnityEngine;

namespace MediaSFU.Unity.Samples
{
    /// <summary>
    /// A small video call: create or join a room, see your camera and everyone else's, mute, leave.
    /// Add it to any GameObject in an empty scene and press Play. The UI is drawn with IMGUI, so the
    /// scene needs nothing else.
    /// </summary>
    [AddComponentMenu("MediaSFU/Video Call Quickstart")]
    public sealed class MediaSfuVideoCallQuickstart : MonoBehaviour
    {
        [Header("Connection")]
        [Tooltip("Leave empty to call MediaSFU Cloud with the API key below. Set it to your own backend " +
                 "(which adds the key) and leave the key empty for apps you ship.")]
        [SerializeField] private string baseUrl = string.Empty;
        [SerializeField] private string apiUserName = string.Empty;
        [Tooltip("For local development only. A shipped player cannot keep this secret.")]
        [SerializeField] private string apiKey = string.Empty;

        [Header("Call")]
        [SerializeField] private string roomName = string.Empty;
        [SerializeField] private string displayName = "unityplayer";
        [SerializeField] private bool startWithCamera = true;
        [SerializeField] private bool startWithMicrophone = true;

        [Header("Video")]
        [Tooltip("Shows your own camera with a Unity WebCamTexture. Some cameras can only be opened once, " +
                 "and then the tile says so while the call still sends your video.")]
        [SerializeField] private bool showSelfView = true;
        [SerializeField] private bool flipRemoteVideoVertically = true;
        [SerializeField] private int maxRemoteTiles = 6;

        private readonly ConcurrentQueue<Action> mainThreadWork = new ConcurrentQueue<Action>();
        private readonly List<RemoteTile> remoteTiles = new List<RemoteTile>();

        private MediaSfuClient client;
        private MediaSfuNativePluginWebRtcEngine engine;
        private IMediaSfuWebRtcDevice device;
        private WebCamTexture selfView;
        private float selfViewStartedAt;
        private bool busy;
        private bool inCall;
        private bool microphoneOn;
        private bool cameraOn;
        private string status = "Not in a call.";
        private string lastError = string.Empty;
        private float leaveAt = -1f;
        private string screenshotPath = string.Empty;
        private bool screenshotTaken;
        private bool useTestPatternVideo;

        public bool InCall => inCall;

        public string Status => status;

        public int RenderingRemoteTileCount
        {
            get
            {
                var count = 0;
                foreach (var tile in remoteTiles)
                {
                    if (tile.Texture != null)
                    {
                        count++;
                    }
                }

                return count;
            }
        }

        private sealed class RemoteTile
        {
            public string ProducerId;
            public string ParticipantId;
            public string Label;
            public Texture2D Texture;
            public byte[] Buffer;
            public long Sequence = -1;
            public bool Unreadable;
            public float AddedAt;
            public int Diagnostics;
        }

        private void Awake()
        {
            ApplyCommandLine();
            if (Camera.main == null)
            {
                var cameraObject = new GameObject("Main Camera") { tag = "MainCamera" };
                var sceneCamera = cameraObject.AddComponent<Camera>();
                sceneCamera.clearFlags = CameraClearFlags.SolidColor;
                sceneCamera.backgroundColor = new Color(0.05f, 0.07f, 0.09f);
            }
        }

        private void Update()
        {
            while (mainThreadWork.TryDequeue(out var work))
            {
                work();
            }

            foreach (var tile in remoteTiles)
            {
                RefreshRemoteTile(tile);
            }

            if (selfView != null && !selfView.didUpdateThisFrame && Time.unscaledTime - selfViewStartedAt > 4f &&
                selfView.width <= 16)
            {
                StopSelfView();
                status = "Camera is on. Self view is not available because the call is using the camera.";
            }

            if (inCall && leaveAt > 0f && Time.unscaledTime >= leaveAt)
            {
                leaveAt = -1f;
                _ = LeaveAsync();
            }
        }

        private void LateUpdate()
        {
            if (screenshotTaken || string.IsNullOrEmpty(screenshotPath))
            {
                return;
            }

            // Saved once remote video shows, or just before an automatic leave so a run always leaves a picture.
            var leavingSoon = inCall && leaveAt > 0f && leaveAt - Time.unscaledTime < 2f;
            if (RenderingRemoteTileCount > 0 || leavingSoon)
            {
                screenshotTaken = true;
                ScreenCapture.CaptureScreenshot(screenshotPath);
                Debug.Log(RenderingRemoteTileCount > 0
                    ? $"[MediaSFU Quickstart] Saved a screenshot with remote video to {screenshotPath}."
                    : $"[MediaSFU Quickstart] Saved a screenshot before leaving, with no remote video showing, to {screenshotPath}.");
            }
        }

        private void OnDestroy()
        {
            StopSelfView();
            ClearRemoteTiles();
            client?.Dispose();
            client = null;
            device?.Dispose();
            device = null;
            engine = null;
        }

        public Task CreateRoomAsync()
        {
            return StartCallAsync(createRoom: true);
        }

        public Task JoinRoomAsync()
        {
            return StartCallAsync(createRoom: false);
        }

        public async Task SetMicrophoneAsync(bool enabled)
        {
            if (client == null)
            {
                return;
            }

            var result = await client.SetMicrophoneEnabledAsync(enabled);
            if (Report(enabled ? "Microphone on" : "Microphone muted", result))
            {
                microphoneOn = enabled;
            }
        }

        public async Task SetCameraAsync(bool enabled)
        {
            if (client == null)
            {
                return;
            }

            var result = await client.SetCameraEnabledAsync(enabled);
            if (!Report(enabled ? "Camera on" : "Camera off", result))
            {
                return;
            }

            cameraOn = enabled;
            if (enabled)
            {
                StartSelfView();
            }
            else
            {
                StopSelfView();
            }
        }

        public async Task LeaveAsync()
        {
            if (client == null)
            {
                return;
            }

            busy = true;
            try
            {
                // A host leaving with endRoomOnHostExit: false keeps the room open for the others.
                var result = await client.LeaveRoomAsync(endRoomOnHostExit: false);
                Report("Left the call", result);
            }
            finally
            {
                StopSelfView();
                ClearRemoteTiles();
                client.Dispose();
                client = null;
                device?.Dispose();
                device = null;
                engine = null;
                inCall = false;
                microphoneOn = false;
                cameraOn = false;
                busy = false;
            }

            // After dispose returns, so scripted runs can tell a clean leave from a crash or hang.
            Debug.Log("[MediaSFU Quickstart] Left the call; media engine released.");
        }

        private async Task StartCallAsync(bool createRoom)
        {
            if (busy || inCall)
            {
                return;
            }

            busy = true;
            lastError = string.Empty;
            try
            {
                if (!CreateClient())
                {
                    return;
                }

                var name = CleanDisplayName(displayName);
                status = createRoom ? "Creating a room..." : $"Joining {roomName}...";
                var room = createRoom
                    ? await client.CreateRoomAsync(new MediaSfuCreateRoomRequest
                    {
                        UserName = name,
                        DurationMinutes = 30,
                        Capacity = 10,
                        EventType = MediaSfuEventType.Conference
                    })
                    : await client.JoinRoomAsync(new MediaSfuJoinRoomRequest
                    {
                        MeetingId = roomName.Trim(),
                        UserName = name
                    });
                if (!Report(createRoom ? "Room created" : "Joined", room))
                {
                    return;
                }

                roomName = room.Value.RoomName;
                status = $"Connecting to {roomName}...";
                if (!Report("Connected", await client.ConnectMediaAsync()))
                {
                    return;
                }

                inCall = true;
                status = $"In {roomName}. Share this room name so others can join.";
                Debug.Log($"[MediaSFU Quickstart] In room {roomName} as {name}.");

                if (startWithMicrophone)
                {
                    await SetMicrophoneAsync(true);
                }

                if (startWithCamera)
                {
                    await SetCameraAsync(true);
                }
            }
            catch (Exception error)
            {
                Fail(error.Message);
            }
            finally
            {
                busy = false;
            }
        }

        private bool CreateClient()
        {
            client?.Dispose();
            device?.Dispose();

            // A generated test picture instead of the camera, for scripted runs on machines with no free camera.
            var created = MediaSfuNativePluginWebRtcEngine.TryCreateEngine(useTestPatternVideo
                ? new MediaSfuNativePluginWebRtcEngineOptions { ConfigurationJson = "{\"videoSource\":\"testPattern\"}" }
                : null);
            if (!created.Success || created.Value == null)
            {
                Fail($"The MediaSFU media engine could not start on this platform: {created.Error} {created.Detail}");
                return false;
            }

            engine = created.Value;
            device = new MediaSfuWebRtcEngineDevice(engine);
            client = new MediaSfuClient(new MediaSfuClientOptions
            {
                ConnectionMode = MediaSfuConnectionMode.Cloud,
                BaseUrl = baseUrl.Trim(),
                Credentials = new MediaSfuCredentials
                {
                    ApiUserName = apiUserName.Trim(),
                    ApiKey = apiKey.Trim()
                }
            });
            client.AttachWebRtcDevice(device);

            // Client events can arrive on a worker thread, so hand them to Update().
            client.TrackAdded += e => mainThreadWork.Enqueue(() => OnTrackAdded(e));
            client.TrackRemoved += e => mainThreadWork.Enqueue(() => OnTrackRemoved(e));
            client.RoomChanged += e => mainThreadWork.Enqueue(() => RefreshTileLabels(e.CurrentRoom));
            client.ErrorOccurred += e => mainThreadWork.Enqueue(() => Debug.LogWarning(
                $"[MediaSFU Quickstart] {e.Operation}: {e.Message}"));
            client.ConnectionStateChanged += e => mainThreadWork.Enqueue(() =>
            {
                if (inCall && (e.CurrentState == MediaSfuConnectionState.Disconnected ||
                               e.CurrentState == MediaSfuConnectionState.Failed))
                {
                    status = $"Connection {e.CurrentState}.";
                }
            });
            return true;
        }

        private void OnTrackAdded(MediaSfuTrackEvent trackEvent)
        {
            var track = trackEvent?.Track;
            if (track == null || !track.IsRemote ||
                (track.Kind != MediaSfuTrackKind.Video && track.Kind != MediaSfuTrackKind.Screen) ||
                string.IsNullOrEmpty(track.TrackId) || remoteTiles.Exists(t => t.ProducerId == track.TrackId) ||
                remoteTiles.Count >= Mathf.Max(1, maxRemoteTiles))
            {
                return;
            }

            remoteTiles.Add(new RemoteTile
            {
                ProducerId = track.TrackId,
                ParticipantId = track.ParticipantId,
                Label = LabelFor(trackEvent.Participant, track),
                AddedAt = Time.unscaledTime
            });
            Debug.Log($"[MediaSFU Quickstart] Remote {track.Kind} from {LabelFor(trackEvent.Participant, track)}.");
        }

        private void OnTrackRemoved(MediaSfuTrackEvent trackEvent)
        {
            var producerId = trackEvent?.Track?.TrackId;
            var tile = remoteTiles.Find(t => t.ProducerId == producerId);
            if (tile == null)
            {
                return;
            }

            DestroyTexture(tile);
            remoteTiles.Remove(tile);
        }

        private void RefreshRemoteTile(RemoteTile tile)
        {
            if (engine == null || tile.Unreadable)
            {
                return;
            }

            // No frame after 10 and 30 seconds: log what the media engine reports, to tell "nothing is arriving"
            // (the sender's camera or the network) from "frames arrive but can't be read". Stats are only fetched
            // then: they cost a round trip to the engine's signaling thread, too much for every frame.
            var logDiagnostics = tile.Sequence < 0 && tile.Diagnostics < 2 &&
                                 Time.unscaledTime - tile.AddedAt > (tile.Diagnostics == 0 ? 10f : 30f);

            MediaSfuNativePluginRemoteVideoFrameInfo info;
            try
            {
                info = engine.GetRemoteVideoFrameInfo(tile.ProducerId, includeStats: logDiagnostics);
            }
            catch (Exception error)
            {
                Debug.LogWarning($"[MediaSFU Quickstart] Remote video for {tile.Label} is not readable: {error.Message}");
                tile.Unreadable = true;
                return;
            }

            if (logDiagnostics)
            {
                tile.Diagnostics++;
                Debug.LogWarning(info == null
                    ? $"[MediaSFU Quickstart] No video yet from {tile.Label}: the engine has no frame information."
                    : $"[MediaSFU Quickstart] No video yet from {tile.Label}: available={info.Available} " +
                      $"size={info.Width}x{info.Height} paused={info.ConsumerPaused} renderer={info.RendererAttached} " +
                      $"connection={info.ConnectionState} stats={Preview(info.ConsumerStatsJson)}");
            }

            if (info == null || !info.Available || info.Width <= 0 || info.Height <= 0 ||
                info.Sequence == tile.Sequence || info.ByteCount != info.Width * info.Height * 4)
            {
                return;
            }

            if (tile.Texture == null || tile.Texture.width != info.Width || tile.Texture.height != info.Height)
            {
                DestroyTexture(tile);
                tile.Texture = new Texture2D(info.Width, info.Height, TextureFormat.BGRA32, false)
                {
                    wrapMode = TextureWrapMode.Clamp
                };
                tile.Buffer = new byte[info.ByteCount];
            }

            if (engine.CopyRemoteVideoFrame(tile.ProducerId, tile.Buffer) != tile.Buffer.Length)
            {
                return;
            }

            tile.Texture.LoadRawTextureData(tile.Buffer);
            tile.Texture.Apply(false);
            if (tile.Sequence < 0)
            {
                Debug.Log($"[MediaSFU Quickstart] Rendering {tile.Label} at {info.Width}x{info.Height}.");
            }

            tile.Sequence = info.Sequence;
        }

        private void RefreshTileLabels(MediaSfuRoom room)
        {
            if (room?.Participants == null)
            {
                return;
            }

            foreach (var tile in remoteTiles)
            {
                // Piped producers can arrive without a name, so also match the producer against room state.
                var participant = room.Participants.Find(p =>
                    (!string.IsNullOrEmpty(tile.ParticipantId) && p.ParticipantId == tile.ParticipantId) ||
                    p.VideoTrackId == tile.ProducerId || p.ScreenTrackId == tile.ProducerId);
                if (participant != null && !string.IsNullOrEmpty(participant.DisplayName))
                {
                    tile.Label = participant.DisplayName;
                }
            }
        }

        private void StartSelfView()
        {
            if (!showSelfView || selfView != null || WebCamTexture.devices.Length == 0)
            {
                return;
            }

            selfView = new WebCamTexture(WebCamTexture.devices[0].name, 640, 360, 30);
            selfView.Play();
            selfViewStartedAt = Time.unscaledTime;
        }

        private void StopSelfView()
        {
            if (selfView == null)
            {
                return;
            }

            selfView.Stop();
            Destroy(selfView);
            selfView = null;
        }

        private void ClearRemoteTiles()
        {
            foreach (var tile in remoteTiles)
            {
                DestroyTexture(tile);
            }

            remoteTiles.Clear();
        }

        private static void DestroyTexture(RemoteTile tile)
        {
            if (tile.Texture != null)
            {
                Destroy(tile.Texture);
                tile.Texture = null;
            }
        }

        private bool Report<T>(string what, MediaSfuOperationResult<T> result)
        {
            if (result != null && result.Success)
            {
                status = what + ".";
                return true;
            }

            Fail($"{what} failed: {result?.Error} {result?.Detail}".Trim());
            return false;
        }

        private void Fail(string message)
        {
            lastError = message;
            status = "Something went wrong. See the message below.";
            Debug.LogError("[MediaSFU Quickstart] " + message);
        }

        private static string LabelFor(MediaSfuParticipant participant, MediaSfuTrack track)
        {
            var name = participant != null && !string.IsNullOrEmpty(participant.DisplayName)
                ? participant.DisplayName
                : "Guest";
            return track.Kind == MediaSfuTrackKind.Screen ? name + " (screen)" : name;
        }

        // Room member names are letters, digits and underscores.
        private static string CleanDisplayName(string value)
        {
            var builder = new StringBuilder();
            foreach (var character in value ?? string.Empty)
            {
                if (char.IsLetterOrDigit(character) && character < 128)
                {
                    builder.Append(character);
                }
                else if (character == ' ' || character == '-' || character == '_')
                {
                    builder.Append('_');
                }
            }

            return builder.Length == 0 ? "unityplayer" : builder.ToString();
        }

        // Optional player arguments, so a build can be pointed at a room without editing the scene:
        //   --mediasfu-base-url=https://your-backend  --mediasfu-room=s1234567  --mediasfu-name=ada
        //   --mediasfu-create  (or --mediasfu-join)  --mediasfu-leave-after=90  --mediasfu-screenshot=C:\shot.png
        //   --mediasfu-camera=off  --mediasfu-self-view=off  --mediasfu-video-source=test-pattern
        // API keys are never read from the command line: other programs can see it.
        private void ApplyCommandLine()
        {
            string autoStart = null;
            foreach (var argument in Environment.GetCommandLineArgs())
            {
                if (TryRead(argument, "--mediasfu-base-url=", out var value)) baseUrl = value;
                else if (TryRead(argument, "--mediasfu-room=", out value)) roomName = value;
                else if (TryRead(argument, "--mediasfu-name=", out value)) displayName = value;
                else if (TryRead(argument, "--mediasfu-screenshot=", out value)) screenshotPath = value;
                else if (TryRead(argument, "--mediasfu-leave-after=", out value) &&
                         float.TryParse(value, System.Globalization.NumberStyles.Float,
                             System.Globalization.CultureInfo.InvariantCulture, out var seconds))
                {
                    leaveAt = seconds;
                }
                else if (argument == "--mediasfu-camera=off") startWithCamera = false;
                else if (argument == "--mediasfu-self-view=off") showSelfView = false;
                else if (argument == "--mediasfu-video-source=test-pattern") useTestPatternVideo = true;
                else if (argument == "--mediasfu-create") autoStart = "create";
                else if (argument == "--mediasfu-join") autoStart = "join";
            }

            if (autoStart == "create")
            {
                mainThreadWork.Enqueue(() => _ = CreateRoomAsync());
            }
            else if (autoStart == "join")
            {
                mainThreadWork.Enqueue(() => _ = JoinRoomAsync());
            }
        }

        // Picks the receive counters out of the engine's WebRTC stats report (a JSON array of stats objects).
        private static string Preview(string statsJson)
        {
            if (string.IsNullOrEmpty(statsJson))
            {
                return "none";
            }

            try
            {
                var parts = new List<string>();
                foreach (var entry in Newtonsoft.Json.Linq.JArray.Parse(statsJson))
                {
                    if ((string)entry["type"] != "inbound-rtp")
                    {
                        continue;
                    }

                    var fields = new List<string>();
                    foreach (var key in new[] { "kind", "packetsReceived", "bytesReceived", "framesReceived", "framesDecoded",
                                 "framesDropped", "keyFramesDecoded", "decoderImplementation", "pliCount", "nackCount" })
                    {
                        if (entry[key] != null)
                        {
                            fields.Add(key + "=" + entry[key]);
                        }
                    }

                    parts.Add("{" + string.Join(" ", fields) + "}");
                }

                return parts.Count == 0 ? "no inbound-rtp entry" : string.Join(" ", parts);
            }
            catch (Exception)
            {
                return statsJson.Length <= 300 ? statsJson : statsJson.Substring(0, 300) + "...";
            }
        }

        private static bool TryRead(string argument, string prefix, out string value)
        {
            value = argument.StartsWith(prefix, StringComparison.Ordinal) ? argument.Substring(prefix.Length) : null;
            return value != null;
        }

        // ---- UI ----

        private GUIStyle labelStyle;
        private GUIStyle tileLabelStyle;

        private void OnGUI()
        {
            if (labelStyle == null)
            {
                labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 14, wordWrap = true };
                tileLabelStyle = new GUIStyle(GUI.skin.box) { fontSize = 13, alignment = TextAnchor.MiddleCenter };
            }

            const float pad = 12f;
            GUILayout.BeginArea(new Rect(pad, pad, Screen.width - pad * 2, 96f));
            GUILayout.BeginHorizontal();
            if (!inCall)
            {
                GUI.enabled = !busy;
                GUILayout.Label("Your name", GUILayout.Width(70));
                displayName = GUILayout.TextField(displayName, GUILayout.Width(150));
                GUILayout.Label("Room", GUILayout.Width(40));
                roomName = GUILayout.TextField(roomName, GUILayout.Width(150));
                if (GUILayout.Button("Join", GUILayout.Width(80)) && !string.IsNullOrWhiteSpace(roomName))
                {
                    _ = JoinRoomAsync();
                }

                if (GUILayout.Button("New room", GUILayout.Width(100)))
                {
                    _ = CreateRoomAsync();
                }

                GUI.enabled = true;
            }
            else
            {
                GUI.enabled = !busy;
                GUILayout.Label($"Room {roomName}", labelStyle, GUILayout.Width(170));
                if (GUILayout.Button(microphoneOn ? "Mute" : "Unmute", GUILayout.Width(90)))
                {
                    _ = SetMicrophoneAsync(!microphoneOn);
                }

                if (GUILayout.Button(cameraOn ? "Stop camera" : "Start camera", GUILayout.Width(110)))
                {
                    _ = SetCameraAsync(!cameraOn);
                }

                if (GUILayout.Button("Leave", GUILayout.Width(80)))
                {
                    _ = LeaveAsync();
                }

                GUI.enabled = true;
            }

            GUILayout.EndHorizontal();
            GUILayout.Label(status, labelStyle);
            if (!string.IsNullOrEmpty(lastError))
            {
                GUI.color = new Color(1f, 0.55f, 0.5f);
                GUILayout.Label(lastError, labelStyle);
                GUI.color = Color.white;
            }

            GUILayout.EndArea();

            if (inCall)
            {
                DrawTiles(new Rect(pad, 110f, Screen.width - pad * 2, Screen.height - 110f - pad));
            }
        }

        private void DrawTiles(Rect area)
        {
            var count = 1 + remoteTiles.Count;
            var columns = Mathf.CeilToInt(Mathf.Sqrt(count));
            var rows = Mathf.CeilToInt(count / (float)columns);
            const float gap = 8f;
            var width = (area.width - gap * (columns - 1)) / columns;
            var height = (area.height - gap * (rows - 1)) / rows;

            for (var index = 0; index < count; index++)
            {
                var rect = new Rect(
                    area.x + (index % columns) * (width + gap),
                    area.y + (index / columns) * (height + gap),
                    width,
                    height);
                GUI.Box(rect, GUIContent.none);

                if (index == 0)
                {
                    var selfReady = selfView != null && selfView.width > 16;
                    if (selfReady)
                    {
                        GUI.DrawTexture(rect, selfView, ScaleMode.ScaleToFit);
                    }

                    var selfLabel = !cameraOn ? "You (camera off)" : selfReady ? "You" : "You (sending video)";
                    GUI.Label(new Rect(rect.x, rect.yMax - 24f, rect.width, 24f), selfLabel, tileLabelStyle);
                    continue;
                }

                var tile = remoteTiles[index - 1];
                if (tile.Texture != null)
                {
                    var fitted = Fit(rect, tile.Texture.width, tile.Texture.height);
                    var uv = flipRemoteVideoVertically ? new Rect(0f, 1f, 1f, -1f) : new Rect(0f, 0f, 1f, 1f);
                    GUI.DrawTextureWithTexCoords(fitted, tile.Texture, uv);
                }

                var label = tile.Texture == null ? tile.Label + " (connecting video...)" : tile.Label;
                GUI.Label(new Rect(rect.x, rect.yMax - 24f, rect.width, 24f), label, tileLabelStyle);
            }
        }

        private static Rect Fit(Rect area, int sourceWidth, int sourceHeight)
        {
            var scale = Mathf.Min(area.width / sourceWidth, area.height / sourceHeight);
            var width = sourceWidth * scale;
            var height = sourceHeight * scale;
            return new Rect(area.x + (area.width - width) / 2f, area.y + (area.height - height) / 2f, width, height);
        }
    }
}
