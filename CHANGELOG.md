# Changelog

## Unreleased

- **Sign-language assistant on new rooms.** `MediaSfuCreateRoomRequest.SignAssist` takes `MediaSfuSignAssistOptions` (`Signers`, `Avatar`, `Voice`, `Required`; an empty `new MediaSfuSignAssistOptions()` reads the host's signing). `MediaSfuRoom.SignAssist` says whether the assistant is joining, with its per-minute rate, or why it could not come. It runs on MediaSFU Cloud rooms created with the account's API key and is paid from the account's sign credit.
- **Refused requests keep the server's reason.** A failed `CreateRoomAsync` or `JoinRoomAsync` now has `Code` (for example `SIGN_CREDITS_REQUIRED` or `region-unavailable`) and `HttpStatus` on `MediaSfuOperationResult`, beside `Error` and `Detail` as before.
- **Send new server fields and read the whole reply.** `MediaSfuCreateRoomRequest.Extra` and `MediaSfuJoinRoomRequest.Extra` (a `Dictionary<string, object>`) are sent as they are beside the typed fields, so a field MediaSFU adds later works without an SDK update. A typed field that is sent wins, and `Extra` can never set `action`, `userName`, `meetingID` or the credentials. `MediaSfuOperationResult.Raw` is the server's whole JSON reply (dictionaries and lists) on a create or join, on success and on refusal.

## 0.1.0-preview.4

- Requires `com.mediasfu.mediasoup-client-unity` 0.1.0-preview.3. Its Windows bridge sends H264 through Windows, lets you choose the camera, microphone and speaker, hands out the local camera picture for a self view, and records the microphone when nobody else in the call sends audio.
- `MediaSfuClientOptions.Log` (optional): receives the client's diagnostic log lines. Without it, the lines go to `Console` as before. Hosts whose Console output is not captured, such as Godot and plain .NET apps, can route the lines into their own log or drop them. A receiver that throws does not break the call it logs.
- Media sockets now sign in with the room name and the room's own secret (`apiToken`) once a room is created or joined, as the web SDK does. The account API key no longer travels to media servers in the socket URL. A client without a room secret still uses `apiUserName` and `apiKey`.
- Socket URLs written to the log no longer show `apiToken` or `apiKey` values.
- A Cloud client whose `BaseUrl` points at your own backend no longer needs `ApiUserName` or `ApiKey`: the backend adds the key, and the client sends no `Authorization` header when it has none. Calling MediaSFU Cloud directly still requires both.
- Added the **Video Call Quickstart** sample: create or join a room, local and remote video, mute, camera and leave, in one component with no scene setup. For scripted runs, `--mediasfu-video-source=test-pattern` sends a generated picture instead of the camera, and the log says when a leave has released the media engine.
- **Rejoin from another tab or device.**
  - When a newer connection with the same name takes over, `SessionReplaced` fires once. It carries the sentence "You joined from another tab or device.", which is also sent through `ErrorOccurred` with `UserMessage` set. The disconnect that follows raises no further error.
  - The client does not rejoin by itself. `UseThisOneAsync()` takes the room back with the same credentials. A join refused with `sessionReplaced` fails with the same sentence.
  - After every create or join, the room credential is remembered for 24 hours per room and name. The next `JoinRoomAsync` sends it as `rejoinSecret`. If an older server still answers "Name is already taken", the client reuses the stored credential instead of failing.
  - The store is `MediaSfuClientOptions.RejoinCredentialStore`. It is an in-memory store by default. Back it with `PlayerPrefs` to keep credentials across restarts, or set it to null to turn this off. Storage errors are ignored.
  - The join ack's `sessionSeq` and `supportsSessionReplace` are on `LastRoomValidation`.
- **Media socket connection errors.**
  - A media socket now counts as connected only after the server's `connection-success`. The default `SocketConnectTimeoutMs` is now 12 s (it was 15 s).
  - When it fails, `ErrorOccurred` carries a `MediaSfuMediaSocketConnectException` in `MediaSocketError`, with:
    - the phase: before-open, after-open, rejected or timeout;
    - the server's reason and stage from `connection-rejected`;
    - the elapsed time and the network state;
    - `Retryable`.
  - `UserMessage` holds a sentence to show. `MediaSfuMediaSocketErrors.Describe(error)` gives the same sentence.
  - Invalid credentials, no meeting minutes and invalid requests are final (`Retryable` is false). A consume server that refuses for one of these reasons is skipped for 60 s.
  - Messages keep the `Error connecting to media socket:` and `Media server rejected the connection:` prefixes.
- **Backup consume servers now work.**
  - `updateConsumingDomains` is read under its wire key `alt_domains`. Before, the client read `altDomains`, so backup servers were never used. Entries that map a server to itself are ignored.
  - The 1.5 s preference for a connected backup's own announcement is implemented. It has no effect yet, because the client holds one consume socket.
- **Breakout rooms v2.**
  - `MediaSfuBreakoutRoomsRequest.DurationSeconds` starts rooms with a server timer.
  - `UpdateBreakoutTimerAsync` extends, sets or clears the timer.
  - `MediaSfuBreakoutState` has `EndsAtEpochMs` (on this device's clock), `TimerSeconds`, `EndReason` (`host` or `timer`) and `HostBreakoutRoom`.
  - `BreakoutTimerChanged` fires when the timer changes, at the 60-second warning ("Returning to the main room in 60 seconds"), and when the timer ends the rooms ("Breakout rooms have ended: time is up").
  - Plans are checked with the server's reasons before they are sent, for example "Room 2 is empty" or "Ann is in both Room 1 and Room 3".
  - Rooms keep their positions: empty rooms are no longer dropped, which used to shift everyone after them into the wrong room. An edit of running rooms may leave a room empty.
  - Timer-only updates and room updates for the host (including a reconnecting host's room) are applied.
- **Webinar panelists** (host only):
  - methods: `UpdatePanelistsAsync`, `AddPanelistAsync` (at most 10 by default), `RemovePanelistAsync`, `FocusPanelistsAsync` (optionally muting everyone else's microphone or camera) and `UnfocusPanelistsAsync`;
  - room state: `MediaSfuRoom.Panelists`, `PanelistsFocused` and the two mute flags;
  - events: `PanelistsChanged`, and `PanelistNotice` for added, removed or muted by focus mode. A focus-mode mute turns off the local microphone or camera.
- **Active speaker and audio levels.**
  - Report received microphone levels with `ReportAudioLevels`, or poll them with `StartAudioLevelMonitor`. The monitor reads receiver stats, for example the native engine's `GetRemoteVideoFrameInfo(producerId, true).ConsumerStatsJson`, which also serves audio consumers.
  - `AudioLevelsChanged` and `ActiveSpeakerChanged` fire as levels arrive. The active speaker is the loudest remote microphone above the noise floor. `ActiveSpeakerName` holds the current one.
- `RoomRequestsChanged` (with what was added and removed) and `WaitingRoomChanged` fire when those lists change.
- **Screen-share audio from others** arrives as a `TrackAdded` audio track with `MediaTag = "screen-audio"`, from either the producer tag or the roster's `ScreenAudioID`. It never changes the sharer's microphone state and never counts toward the active speaker. Sending screen audio from Unity is not supported.
- The headless controller passes through the new events and methods. Its snapshot adds:
  - the active speaker and whether the session was replaced;
  - the pending requests;
  - the panelists and focus mode;
  - the breakout timer.
- A join ack with `rtpCapabilities: null` now counts as a failed join, as on the web.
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
