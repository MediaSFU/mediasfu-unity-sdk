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

## Sign language in every conversation

<a href="https://mediasfu.com/sign-language"><img align="right" width="220" src="https://mediasfu.com/images/usecases/sign-assist-signer-560.webp" alt="A woman signs hello to her camera"></a>

Deaf and hearing people meet in the same room, each in their own language.

- **Speech becomes signing.** A 3D avatar signs what people say, in American (ASL) or British Sign Language (BSL).
- **Signing becomes captions and a voice (beta).** Someone signs ASL to an ordinary camera, one sign at a time for now. Everyone reads it, and can hear it, in English or over 90 other languages.
- **One field on your server.** Your players' room doesn't change. The avatar arrives as one more person with video, the captions as a stream your server can read.

```js
// On your server, with your account's API key
import { randomUUID } from 'node:crypto';

const response = await fetch('https://mediasfu.com/v1/rooms/', {
  method: 'POST',
  headers: {
    'Content-Type': 'application/json',
    Authorization: `Bearer ${process.env.MEDIASFU_API_USERNAME}:${process.env.MEDIASFU_API_KEY}`,
    'Idempotency-Key': randomUUID(),
  },
  body: JSON.stringify({
    action: 'create', userName: 'dana', duration: 60, capacity: 10, eventType: 'conference',
    signAssist: {
      signers: ['dana'],
      avatar: true,
      voice: true, // also speak what is signed
      outputLanguage: 'es', // captions and voice from signing; English when left out
    },
  }),
});
const room = await response.json(); // room.signAssist.state is "joining" or "joined"
```

`signers` are the user names whose signing is read. For BSL, use `signLanguage: 'bfi'` with `signers: []`: the avatar signs
what is said.

In meetings from $0.06 a minute for the avatar alone. This example, with one person signing, the avatar and the voice, is
$0.25 a minute. On any paid plan, and we turn it on for your account when you ask. [All prices](https://mediasfu.com/docs/usage/sign-assist-pricing/)

**[See it](https://mediasfu.com/sign-language)** · **[API](https://mediasfu.com/sign-language-api)** · **[Guide](https://mediasfu.com/docs/usage/sign-assist/)** · **[Request access](https://mediasfu.com/support)**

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

The order matters: the second package asks for the first by version number, and Unity cannot fetch that from Git by itself.

### First call, without code

In **Package Manager > MediaSFU Unity SDK > Samples**, import **Video Call Quickstart**. Add **MediaSFU > Video Call
Quickstart** to an empty GameObject, fill in the connection fields, and press Play on Windows. You can create or join a
room, see everybody, mute and leave. Its [guide](Samples~/VideoCallQuickstart/README.md) explains each field.

### Where it runs

| Target | Today |
| --- | --- |
| Windows x64 | Everything in this package, in the Editor and in a player |
| macOS | Apple silicon only |
| iOS | The media plugin is included. Test on a device |
| Android | Sound and sending. Remote video is not shown yet, and the app also needs MediaSFU's Android SDK |
| Linux | Build the media plugin yourself |
| WebGL | No media plugin. Use a MediaSFU web SDK |

When you develop from source, add each package from disk and open its `package.json`.

Cloud mode uses `https://mediasfu.com/v1/rooms` by default.

For production apps, keep the MediaSFU API key on your server: set `MediaSfuClientOptions.BaseUrl` to your backend and leave the key empty. Your backend receives `POST /v1/rooms`, adds the key and returns MediaSFU's reply unchanged. Supplying a key directly in a local Unity scene is convenient for local development or staging validation, but a shipped player is a client application and cannot keep that key secret. Explore request/response shapes in the [MediaSFU Sandbox](https://www.mediasfu.com/sandbox) and obtain API access from [MediaSFU](https://www.mediasfu.com/).

MediaSFU Open means **your own locally/self-hosted MediaSFU media server**. Set `ConnectionMode = MediaSfuConnectionMode.CommunityEdition` and `LocalLink` for that server; it is not another hosted MediaSFU Cloud tier.

## Quick start

This joins a room and connects. Sound and picture need the [media bridge](#media-bridge) as well. Put it into an `async`
method, for example `private async void Start()`:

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
        UserName = "player1", // 2 to 10 letters or digits, starting with a letter
        IsLevel = "0"
    }
);

if (!join.Success)
{
    UnityEngine.Debug.LogError($"{join.Error} {join.Detail}");
    return;
}

var connect = await client.ConnectMediaAsync();
if (!connect.Success)
{
    UnityEngine.Debug.LogError($"{connect.Error} {connect.Detail}");
}
```

SDK events can arrive on another thread than Unity's. Put what they bring into a queue, and touch your scene from
`Update()`. To see the SDK's own log lines in the Console, set `Log = UnityEngine.Debug.Log` in `MediaSfuClientOptions`.

### Sign-language assistant (MediaSFU Cloud)

In the release after `0.1.0-preview.4`.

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
