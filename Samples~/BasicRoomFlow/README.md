# Basic Room Flow Sample

The Basic Room Flow sample shows how to wire `MediaSfuClient` into a Unity scene.

Use `Runtime/MediaSfuBasicRoomFlow.cs` on a GameObject to create or join a MediaSFU room, connect signaling, send chat, control local media, attach a WebRTC device, and expose room state through inspector-friendly fields and `UnityEvent` hooks.

## What It Demonstrates

- MediaSFU Cloud and self-hosted backend configuration.
- Room create and join.
- Socket.IO media connection with `ConnectMediaAsync()`.
- Microphone, camera, and screen-share controls.
- Chat send and receive.
- Recording controls.
- Waiting-room and media-request responses.
- Poll, breakout-room, whiteboard, and participant state snapshots.
- Native plugin media attachment through `AttachNativePluginWebRtcEngine(...)`.
- Remote video texture updates through `MediaSfuNativePluginRemoteVideoView`.

## Scene Setup

1. Add `MediaSfuBasicRoomFlow` to a GameObject.
2. Add API username, API key, room name or meeting ID, and display name in the inspector.
3. Leave `baseUrl` empty for MediaSFU Cloud, or set it to your own backend, which adds the API key.
4. Install `com.mediasfu.mediasoup-client-unity` when testing real media.
5. Attach the native plugin engine from your own code: call `AttachNativePluginWebRtcEngine()`, for example from a button.
6. On a target whose native bridge exposes remote-frame copying, add `MediaSfuNativePluginRemoteVideoView` to a renderer when you want remote video in the scene. The packaged Windows bridge exposes this ABI; Android remote-video texture rendering is not included in this preview.

## Minimal Join Flow

```csharp
var client = new MediaSfuClient(
    new MediaSfuClientOptions
    {
        ConnectionMode = MediaSfuConnectionMode.Cloud,
        Credentials = new MediaSfuCredentials
        {
            ApiUserName = apiUserName,
            ApiKey = apiKey
        }
    }
);

client.ConnectionStateChanged += state => { /* update UI */ };
client.ErrorOccurred += error => { /* show error */ };

var join = await client.JoinRoomAsync(
    new MediaSfuJoinRoomRequest
    {
        MeetingId = roomName,
        UserName = displayName,
        IsLevel = "0"
    }
);

if (join.Success)
{
    await client.ConnectMediaAsync();
}
```

## Real Media

Real microphone, camera, screen share, and remote playback are supplied by the companion `com.mediasfu.mediasoup-client-unity` package.

```csharp
var deviceResult = MediaSfuNativePluginWebRtcEngine.TryCreateWebRtcDevice();
if (deviceResult.Success)
{
    client.AttachWebRtcDevice(deviceResult.Value);
}
```

For apps you distribute, keep credentials outside committed scenes and inject them through your own app configuration or backend.
