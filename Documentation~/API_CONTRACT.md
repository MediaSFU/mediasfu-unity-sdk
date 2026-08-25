# MediaSFU Unity API Reference

This reference summarizes the public C# surface exposed by `com.mediasfu.unity`.

Namespace:

```csharp
MediaSFU.Unity
```

Main entry point:

```csharp
var client = new MediaSfuClient(new MediaSfuClientOptions { ... });
```

## Client Setup

`MediaSfuClientOptions` configures the backend and credentials used by the SDK.

| Option | Purpose |
| --- | --- |
| `ConnectionMode` | Select MediaSFU Cloud, MediaSFU Open / self-hosted, or hybrid behavior. |
| `Credentials` | MediaSFU Cloud API username and API key. |
| `BaseUrl` | Optional custom `/v1/rooms` endpoint or self-hosted server root. Leave empty for MediaSFU Cloud. |
| `LocalLink` | Self-hosted MediaSFU Open server root for community/self-hosted flows. |
| `ConnectMediaSfu` | Enables MediaSFU Cloud room creation and join behavior. |

## Room Lifecycle

| Method | Purpose |
| --- | --- |
| `CreateRoomAsync(MediaSfuCreateRoomRequest)` | Create a MediaSFU room. |
| `JoinRoomAsync(MediaSfuJoinRoomRequest)` | Join an existing MediaSFU room. |
| `ConnectMediaAsync()` | Connect the Socket.IO signaling session and prepare media routing. |
| `LeaveRoomAsync()` | Leave the current room and close local session state. |
| `EndMeetingAsync()` | End the meeting as host and notify remote participants. |
| `BuildSocketConnectionPlan()` | Inspect the resolved socket endpoint after create or join. |

## Media Lifecycle

Real microphone, camera, screen share, and remote playback require a media backend such as `com.mediasfu.mediasoup-client-unity`.

| Method | Purpose |
| --- | --- |
| `AttachWebRtcDevice(IMediaSfuWebRtcDevice)` | Attach one media device that handles publish and playback. |
| `AttachLocalMediaBackend(IMediaSfuLocalMediaBackend)` | Attach a local publish backend for microphone, camera, and screen share. |
| `AttachRemoteMediaBridge(IMediaSfuRemoteMediaBridge)` | Attach a remote playback bridge for consume flows. |
| `SetMicrophoneEnabledAsync(bool)` | Start, stop, mute, or unmute local microphone behavior. |
| `SetCameraEnabledAsync(bool)` | Start or stop local camera behavior. |
| `SetScreenShareEnabledAsync(bool)` | Start or stop local screen sharing. |
| `RequestMediaPermissionAsync(MediaSfuTrackKind)` | Request host approval when the room policy requires it. |

## Headless State And Media

Create `MediaSfuHeadlessController` around an active `MediaSfuClient` when your Unity scene supplies all presentation and controls.

| Member | Purpose |
| --- | --- |
| `CaptureSnapshot()` | Pure read that returns a copied, immutable room/participant/poll/media snapshot. Capture again to observe later state. |
| `ResolveParticipantMedia(id, name, kind)` | Resolve membership ID or display name to current producer/track metadata; also accepts a track ID directly. |
| `GetAllAudioTracks()` | Return every active audio track, including audio owned by participants shown in video layouts. |
| `MediaTracks` / `AllAudioTracks` on the snapshot | Immutable track collections suitable for deterministic scene rendering. |
| `Dispose()` | Release the controller's room and track event subscriptions. |

Resolved media is metadata. Bind its `TrackId` through the configured companion mediasoup/WebRTC adapter; use `MediaSfuNativePluginRemoteVideoView` as the sample renderer for decoded video frames.

## mediasoup Transport Helpers

These helpers expose the socket-side mediasoup operations needed by Unity media backends.

| Method | Purpose |
| --- | --- |
| `CreateMediaWebRtcTransportAsync(MediaSfuWebRtcTransportRequest)` | Create send or receive WebRTC transport parameters. |
| `ConnectMediaWebRtcTransportAsync(MediaSfuTransportConnectRequest)` | Complete DTLS transport connection. |
| `ProduceMediaTrackAsync(MediaSfuProduceRequest)` | Produce a local audio, video, or screen track. |
| `ConsumeMediaTrackAsync(MediaSfuConsumeRequest)` | Create a remote consumer for an available producer. |
| `ResumeConsumerAsync(string)` | Resume a remote consumer after creation. |
| `PauseConsumerAsync(string)` | Pause a remote consumer. |

## Collaboration And Moderation

| Method | Purpose |
| --- | --- |
| `SendChatMessageAsync(string)` | Send room chat. |
| `ControlParticipantMediaAsync(MediaSfuParticipant, MediaSfuHostControlType)` | Apply host media controls to a participant. |
| `RemoveParticipantAsync(MediaSfuParticipant)` | Remove a participant from the room. |
| `RespondToRoomRequestAsync(MediaSfuRoomRequest, bool)` | Approve or reject pending audio, video, screen share, or chat requests. |
| `RespondToWaitingParticipantAsync(MediaSfuWaitingRoomParticipant, bool)` | Allow or deny a waiting-room participant. |
| `UpdateCoHostAsync(string, IReadOnlyList<MediaSfuCoHostResponsibility>)` | Assign or update co-host responsibilities. |
| `CreatePollAsync(MediaSfuPollCreateRequest)` | Create a poll. |
| `VotePollAsync(MediaSfuPollVoteRequest)` | Submit a poll vote. |
| `EndPollAsync(string)` | End an active poll. |
| `StartOrUpdateBreakoutRoomsAsync(MediaSfuBreakoutRoomsRequest)` | Start or update breakout rooms. |
| `StopBreakoutRoomsAsync()` | Stop breakout rooms. |
| `StartOrUpdateWhiteboardAsync(MediaSfuWhiteboardSessionRequest)` | Start or update a whiteboard session. |
| `StopWhiteboardAsync()` | Stop the whiteboard session. |
| `SendWhiteboardActionAsync(string, MediaSfuWhiteboardShape)` | Send an incremental whiteboard action. |
| `UpdateWhiteboardShapesAsync(IReadOnlyList<MediaSfuWhiteboardShape>)` | Replace the whiteboard shape snapshot. |
| `ClearWhiteboardAsync()` | Clear the whiteboard. |
| `ConfirmPresence(bool)` | Acknowledge a host presence prompt. |

## Events

| Event | Purpose |
| --- | --- |
| `ConnectionStateChanged` | Room and socket lifecycle state changed. |
| `RoomChanged` | Current room/session state changed. |
| `ParticipantJoined` | A participant joined the room. |
| `ParticipantLeft` | A participant left the room. |
| `TrackAdded` | A local or remote audio, video, screen, or whiteboard track became available. |
| `TrackRemoved` | A track stopped or was removed. |
| `RemoteProducerAvailable` | A remote producer is available for consume flow. |
| `RemoteProducerClosed` | A remote producer closed. |
| `SocketEventReceived` | Raw Socket.IO event surfaced for advanced integrations. |
| `MessageReceived` | Parsed room chat message received. |
| `ErrorOccurred` | SDK error surfaced to the host app. |

## Result Shape

Async methods return `MediaSfuOperationResult<T>`.

| Status | Meaning |
| --- | --- |
| `Success` | The operation completed. |
| `Failure` | The operation failed with `Error` and `Detail`. |
| `Deferred` | The API is available, but the host app must attach a media backend or complete platform-specific setup first. |

## Typical Flow

```csharp
var client = new MediaSfuClient(options);

var join = await client.JoinRoomAsync(new MediaSfuJoinRoomRequest
{
    MeetingId = "s12345678",
    UserName = "player-one",
    IsLevel = "0"
});

if (!join.Success)
{
    UnityEngine.Debug.LogError(join.Detail);
    return;
}

var deviceResult = MediaSfuNativePluginWebRtcEngine.TryCreateWebRtcDevice();
if (deviceResult.Success)
{
    client.AttachWebRtcDevice(deviceResult.Value);
}

var connect = await client.ConnectMediaAsync();
if (!connect.Success)
{
    UnityEngine.Debug.LogError(connect.Detail);
}
```
