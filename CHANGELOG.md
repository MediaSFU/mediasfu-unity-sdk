# Changelog

## Unreleased

- Media sockets now sign in with the room name and the room's own secret (`apiToken`) once a room is created or joined, as the web SDK does. The account API key no longer travels to media servers in the socket URL. A client without a room secret still uses `apiUserName` and `apiKey`.
- Socket URLs written to the log no longer show `apiToken` or `apiKey` values.
- A Cloud client whose `BaseUrl` points at your own backend no longer needs `ApiUserName` or `ApiKey`: the backend adds the key, and the client sends no `Authorization` header when it has none. Calling MediaSFU Cloud directly still requires both.
- Added the **Video Call Quickstart** sample: create or join a room, local and remote video, mute, camera and leave, in one component with no scene setup. For scripted runs, `--mediasfu-video-source=test-pattern` sends a generated picture instead of the camera, and the log says when a leave has released the media engine.
- `TrackAdded` now fires for video from web and Flutter participants who turn their camera on after you joined. Before, the video was received but no event fired, so no tile appeared. Those announcements carry no media kind, so the client now uses the kind from the server's consume reply.

## 0.1.0-preview.3

- Added the TURN relay fallback for networks that block MediaSFU media ports. When the server offers a relay, a send or receive transport that is still unconnected after the server's wait restarts ICE once through the relay. If the network still blocks the call, `ErrorOccurred` reports the `NetworkBlocked` operation once per media connection with guidance for the user. Servers without a relay keep the previous behavior apart from that message.
- The relay is server-controlled: transports are created with it only when the server's relay mode is `always`, and there is no client option to force it or change the wait.
- Requires `com.mediasfu.mediasoup-client-unity` 0.1.0-preview.2 or later. With a native bridge that cannot report transport ICE state, including the bridges packaged in that release, media behaves as before.

## 0.1.0-preview.2

- Added a UI-independent headless controller with immutable room snapshots, participant media resolution, and complete active-audio discovery.
- Added explicit host leave-without-ending and semantic end-meeting operations while preserving the legacy host-exit default.
- Expanded the Basic Room Flow sample and editor/static contract coverage.
- Clarified the preview platform boundary for native remote-video frame rendering.

## 0.1.0-preview.1

- Initial MediaSFU Unity SDK package for MediaSFU room creation, room joining, Socket.IO signaling, room state, moderation, recording controls, and Unity media transport orchestration.
- Added companion integration with `com.mediasfu.mediasoup-client-unity` for real WebRTC media production and consumption.
- Added public API, native plugin, validation, and sample room-flow documentation.
