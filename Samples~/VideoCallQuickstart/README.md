# Video Call Quickstart

A small video call in one component: create or join a room, see your camera and everyone else's, mute, and leave.
The UI is drawn with Unity's IMGUI, so the scene needs nothing but this component.

## Open and run

1. Use Unity 2022.3 LTS with Windows build support. The packaged Windows bridge renders remote video; the Android
   bridge doesn't copy remote frames yet in this preview.
2. In Package Manager, add `com.mediasfu.mediasoup-client-unity` first, then `com.mediasfu.unity`
   (Git URLs in the package README, or **Add package from disk** for a local checkout).
3. Open **Package Manager > MediaSFU Unity SDK > Samples** and import **Video Call Quickstart**.
4. Create an empty scene, add an empty GameObject, and add **MediaSFU > Video Call Quickstart** to it.
5. Fill in the connection fields in the inspector (see below).
6. Press Play on Windows, or build a Windows player (**File > Build And Run**, target Windows x86_64). The media
   engine is a native plugin that loads in both.

Type your name, then press **New room**, or type a room name and press **Join**. When you're in, share the room name
so others can join from the MediaSFU web app or another player. **Mute**, **Stop camera** and **Leave** are in the
top bar.

## Connection

| Field | What to put there |
| --- | --- |
| `baseUrl` | Empty to call MediaSFU Cloud directly. For an app you ship, the URL of your own backend: it receives `POST /v1/rooms` with the create or join body, adds your API key and returns MediaSFU's reply unchanged. |
| `apiUserName`, `apiKey` | Your MediaSFU API username and key, for local development against MediaSFU Cloud only. Leave both empty when `baseUrl` points at your backend. |
| `roomName` | A room to join, or empty to create one. |
| `displayName` | Letters, digits and underscores. Other characters become underscores. |

Never commit a scene that holds a real API key. A player you hand out can't keep it secret: use your backend instead.
Once a room is created or joined, the media connection signs in with the room's own secret, the same as the web
SDK, so the API key never reaches the media servers.

## Run a built player from the command line

The component reads a few optional arguments, so a build can join a room without editing the scene:

```bash
MediaSFUVideoCall.exe --mediasfu-base-url=https://your-backend.example --mediasfu-name=ada --mediasfu-create
MediaSFUVideoCall.exe --mediasfu-base-url=https://your-backend.example --mediasfu-room=s1234567 --mediasfu-name=bo --mediasfu-join
```

- `--mediasfu-leave-after=<seconds>` leaves that many seconds after the player starts.
- `--mediasfu-screenshot=<file.png>` saves one screenshot once remote video is showing, or just before an automatic
  leave if none showed.
- `--mediasfu-camera=off` joins with the camera off. `--mediasfu-self-view=off` skips the self-view capture. `--mediasfu-video-source=test-pattern` sends a generated test picture instead of the camera (Windows), for scripted runs on machines without a free camera.

API keys are never read from the command line, because other programs can see it.

If a remote tile shows no video after 10 seconds, and again after 30, the player logs a `No video yet from ...`
line with what the media engine reports for it: connection state, whether the consumer is paused, and the receive
counters (packets, bytes, frames decoded). Zero packets means nothing is arriving, for example from the sender's
camera; packets without decoded frames point at decoding or rendering.

## Self view

Your own tile uses a Unity `WebCamTexture`. Some Windows cameras can only be opened by one capture at a time; then
the media engine keeps the camera, your video still goes to the room, and the tile says **You (sending video)**.
Turn `showSelfView` off if you don't want the second capture at all.

## What to read next

- `Samples~/BasicRoomFlow` covers the rest of the room surface: chat, recording, waiting room, polls, breakout rooms
  and whiteboard.
- `Documentation~/MEDIA_RUNTIME_CHECKLIST.md` lists what to check before you ship on a platform.
