# MediaSFU Unity SDK

**MediaSFU Unity SDK** is the Unity 2022.3+ C# SDK for building MediaSFU-powered video conferencing, live streaming, webinars, broadcast, screen sharing, chat, recording, whiteboard, and interactive 3D room experiences with MediaSFU Cloud or a self-hosted MediaSFU Open server.

---

<p align="center">
  <img src="https://www.mediasfu.com/logo192.png" width="100" alt="MediaSFU Logo">
</p>

<p align="center">
  <a href="https://www.mediasfu.com/">
    <img src="https://img.shields.io/badge/Website-4285F4?style=for-the-badge&logo=google-chrome&logoColor=white" alt="Website" />
  </a>
  <a href="https://www.mediasfu.com/forums">
    <img src="https://img.shields.io/badge/Community-Forum-blue?style=for-the-badge&logo=discourse&logoColor=white" alt="Community Forum" />
  </a>
  <a href="https://github.com/MediaSFU">
    <img src="https://img.shields.io/badge/GitHub-181717?style=for-the-badge&logo=github&logoColor=white" alt="GitHub" />
  </a>
</p>

<p align="center">
  <a href="https://opensource.org/licenses/MIT">
    <img src="https://img.shields.io/badge/License-MIT-yellow.svg?style=flat-square" alt="License: MIT" />
  </a>
  <a href="https://unity.com/releases/editor/whats-new/2022.3.0">
    <img src="https://img.shields.io/badge/Unity-2022.3%2B-black?style=flat-square&logo=unity&logoColor=white" alt="Unity 2022.3+" />
  </a>
  <a href="https://mediasoup.org/">
    <img src="https://img.shields.io/badge/mediasoup-WebRTC-00A7E1?style=flat-square" alt="mediasoup WebRTC" />
  </a>
</p>

---

MediaSFU Unity is the Unity SDK for creating, joining, and managing MediaSFU rooms from C# while keeping the scene, camera, UI, and rendering experience inside your Unity project.

Use this package when you want MediaSFU room orchestration in a Unity app, game, simulator, training tool, virtual event surface, or interactive 3D experience. The SDK handles room creation, room join flow, Socket.IO signaling, room state, moderation, recording controls, and transport orchestration.

Real audio, video, screen capture, encoding, decoding, and playback come from the companion `com.mediasfu.mediasoup-client-unity` package.

## Package roles

- `com.mediasfu.unity`: room orchestration, session state, and Unity-facing workflow.
- `com.mediasfu.mediasoup-client-unity`: mediasoup/WebRTC bridge and native plugin integration.

## Install

Install the packages through Unity Package Manager with Git URLs:

```text
https://github.com/MediaSFU/mediasfu-mediasoup-client-unity.git#0.1.0-preview.3
https://github.com/MediaSFU/mediasfu-unity-sdk.git#0.1.0-preview.4
```

Then:

1. Add `com.mediasfu.mediasoup-client-unity`.
2. Add `com.mediasfu.unity`.
3. Use `MediaSfuClientOptions.BaseUrl` only when you are targeting a self-hosted or custom backend.

When you develop from source, add each package from disk and open its `package.json`.

Cloud mode uses `https://mediasfu.com/v1/rooms` by default.

For production apps, keep the MediaSFU API key on your server: proxy room creation and join from your backend, then return only the room response the Unity client needs. Supplying a key directly in a local Unity scene is convenient for local development or staging validation, but a shipped player is a client application and cannot keep that key secret. Explore request/response shapes in the [MediaSFU Sandbox](https://www.mediasfu.com/sandbox) and obtain API access from [MediaSFU](https://www.mediasfu.com/).

MediaSFU Open means **your own locally/self-hosted MediaSFU media server**. Set `ConnectionMode` and `LocalLink`/`BaseUrl` for that server; it is not another hosted MediaSFU Cloud tier.

## Quick start

```csharp
using MediaSFU.Unity;

var client = new MediaSfuClient(
    new MediaSfuClientOptions
    {
        ConnectionMode = MediaSfuConnectionMode.Cloud,
        Credentials = new MediaSfuCredentials
        {
            ApiUserName = "your-api-username",
            ApiKey = "your-64-character-api-key"
        }
    }
);

var join = await client.JoinRoomAsync(
    new MediaSfuJoinRoomRequest
    {
        MeetingId = "s12345678",
        UserName = "player-one",
        IsLevel = "0"
    }
);

if (!join.Success)
{
    UnityEngine.Debug.LogError(join.Detail);
    return;
}

var connect = await client.ConnectMediaAsync();
if (!connect.Success)
{
    UnityEngine.Debug.LogError(connect.Detail);
}
```

### Sign-language assistant (MediaSFU Cloud)

Ask for MediaSFU's sign-language assistant when you create a room. It turns the listed signers' signing into captions
(and into speech with `Voice = true`), and its avatar can sign what is spoken. It is paid per started minute from the
account's sign credit.

```csharp
var created = await client.CreateRoomAsync(new MediaSfuCreateRoomRequest
{
    UserName = "host01",
    SignAssist = new MediaSfuSignAssistOptions { Signers = new List<string> { "host01" }, Required = false }
});
if (!created.Success)
{
    UnityEngine.Debug.LogError($"{created.Code} ({created.HttpStatus}): {created.Error}"); // e.g. SIGN_CREDITS_REQUIRED (402)
}
else
{
    UnityEngine.Debug.Log(created.Value.SignAssist?.State); // joining or joined; refused (with Reason) when Required is false
}
```

When MediaSFU adds a room field, you can use it the day it ships, with no SDK update: put it in `Extra`, and read new
reply fields from `Raw`. The server still checks every field, so `Extra` is no way around a rule.

```csharp
var result = await client.CreateRoomAsync(new MediaSfuCreateRoomRequest
{
    UserName = "host01",
    SignAssist = new MediaSfuSignAssistOptions { Signers = new List<string> { "host01" }, Avatar = true },
    Extra = new Dictionary<string, object> { ["someNewField"] = true } // sent as is beside the typed fields
});
if (result.Raw != null && result.Raw.TryGetValue("someNewReplyField", out var value))
{
    UnityEngine.Debug.Log(value); // any reply field, typed or not; Raw is there on a refusal too, beside Code and HttpStatus
}
```

`MediaSfuJoinRoomRequest.Extra` works the same way. `action`, `userName`, `meetingID` and the credentials can never be
set from `Extra`, and prices and quality are not SDK options: MediaSFU sets them on the server.

## Headless room state and media resolution

`MediaSfuHeadlessController` is the UI-independent integration surface for custom Unity scenes. It captures immutable room snapshots, exposes room actions, resolves participant tracks correctly through membership IDs and producer/track IDs, and returns **all** active audio tracks (including audio belonging to participants shown on video tiles).

```csharp
using var headless = new MediaSfuHeadlessController(client);

var snapshot = headless.CaptureSnapshot();
if (snapshot.Readiness.MediaControlsReady)
{
    var adaVideo = headless.ResolveParticipantMedia(
        participantName: "Ada",
        kind: MediaSfuTrackKind.Video);

    foreach (var audio in headless.GetAllAudioTracks())
    {
        // Bind audio.TrackId through your configured mediasoup/WebRTC adapter.
    }

    // Bind adaVideo.TrackId to your renderer when it is non-null.
}
```

Capture a new snapshot whenever you need current room state; snapshots are intentionally copied and never mutate underneath your UI. Subscribe to `RoomChanged`, `TrackAdded`, and `TrackRemoved` when you want event-driven rendering. Dispose the headless controller when the scene/session ends so those subscriptions are released.

The SDK exposes track metadata and resolution at the high level. The companion media package owns decoded frames and audio playback; use `MediaSfuNativePluginRemoteVideoView` from the sample or your own adapter to render the resolved `TrackId`.

## Preview platform status

This preview includes the C# room, signaling, moderation, transport, headless-state, and media-resolution contracts, together with editor-independent static checks. Native media behavior still depends on the companion plugin and the selected Unity target.

The packaged Windows bridge exposes the remote-frame copy ABI used by `MediaSfuNativePluginRemoteVideoView`. The packaged Android bridge supports the create/invoke media path but does not yet expose remote-frame copying, so Android remote-video texture rendering is not included in this preview. Validate microphone, camera, remote playback, screen capture, leave, and teardown in an Editor/player build for every target you ship by following [Documentation~/MEDIA_RUNTIME_CHECKLIST.md](Documentation~/MEDIA_RUNTIME_CHECKLIST.md).

## Media bridge

To enable microphone, camera, screen share, and remote playback, attach the companion media bridge with `MediaSfuNativePluginWebRtcEngine.TryCreateWebRtcDevice(...)` or provide your own `IMediaSfuWebRtcEngine` implementation.

Unity is a custom-scene integration path rather than a prebuilt meeting UI kit. Start with the sample flow to prove room connection and media, then build the in-scene controls and presentation that fit your product.

## Documentation

- Public setup guide: [MediaSFU Unity SDK docs](https://www.mediasfu.com/docs/sdks/unity)
- MediaSFU website: [mediasfu.com](https://www.mediasfu.com/)
- Companion media client: [mediasfu-mediasoup-client-unity](https://github.com/MediaSFU/mediasfu-mediasoup-client-unity)
- API contract: [Documentation~/API_CONTRACT.md](Documentation~/API_CONTRACT.md)
- Native plugin contract: [Documentation~/NATIVE_PLUGIN_CONTRACT.md](Documentation~/NATIVE_PLUGIN_CONTRACT.md)
- Headless/media API surface: [Documentation~/API_CONTRACT.md](Documentation~/API_CONTRACT.md)

## Repository layout

- `Runtime/`: C# contracts and SDK facade
- `Documentation~/`: public API and native plugin contracts
- `Samples~/`: starter guidance for the first room flow

## Host leave and rejoin

Existing `LeaveRoomAsync()` calls keep their historical behavior and end a host-owned room. A host can leave without ending it by calling `LeaveRoomAsync(endRoomOnHostExit: false)`; `EndMeetingAsync()` always sends `true`. The Basic Room Flow sample exposes both inspector actions.
