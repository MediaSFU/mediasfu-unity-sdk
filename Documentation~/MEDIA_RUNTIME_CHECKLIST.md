# MediaSFU Unity Media Validation Checklist

Use this checklist when validating real audio, video, screen share, and remote playback in a Unity scene.

For `0.1.0-preview.4`, run the complete remote-frame checklist on Windows. The packaged Android bridge does not yet include remote-video texture frame copying; Android create/invoke checks do not prove remote rendering.

## Prerequisites

- `com.mediasfu.mediasoup-client-unity` is installed before `com.mediasfu.unity`.
- The target platform has the matching native plugin binary under `Runtime/Plugins/`.
- Camera and microphone permissions are enabled for the Unity player target.
- A scene attaches `MediaSfuNativePluginWebRtcEngine.TryCreateWebRtcDevice(...)` or another `IMediaSfuWebRtcDevice`.
- MediaSFU Cloud credentials or a self-hosted MediaSFU Open backend are configured outside committed source.

## Room Setup

- [ ] Host creates or joins a room.
- [ ] Host calls `ConnectMediaAsync()`.
- [ ] A second client joins the same room.
- [ ] Both clients see both participants.
- [ ] Chat works after both clients connect.

## Audio

- [ ] Unity starts microphone with `SetMicrophoneEnabledAsync(true)`.
- [ ] The remote client receives Unity audio.
- [ ] Unity mutes and unmutes successfully.
- [ ] A remote client starts audio and Unity receives it.

## Video

- [ ] Unity starts camera with `SetCameraEnabledAsync(true)`.
- [ ] The remote client receives Unity video.
- [ ] Unity stops and restarts camera successfully.
- [ ] A remote client starts camera and Unity renders the remote video frame.

## Screen Share

- [ ] Unity starts screen share when supported by the target backend.
- [ ] The remote client receives the screen producer.
- [ ] A remote client starts screen share and Unity consumes the track.
- [ ] Stop and restart behavior is stable.

## Room Controls

- [ ] Host approval requests work for restricted audio, video, or screen share lanes.
- [ ] Recording start, pause, resume, and stop work while media is active.
- [ ] Poll create, vote, and end work while participants are connected.
- [ ] Participant removal and host end-meeting behavior cleanly close the session.

## Pass Criteria

- [ ] Unity can produce and consume microphone audio.
- [ ] Unity can produce and consume camera video.
- [ ] Unity can render at least one remote video frame.
- [ ] Participant state remains aligned with actual media behavior.
- [ ] Tested media paths complete without falling back to `Deferred`.

## Evidence To Capture

- room name
- Unity player platform and version
- native plugin backend info
- Unity Console output
- remote client audio/video observation
- screenshot or recording of Unity remote video rendering
