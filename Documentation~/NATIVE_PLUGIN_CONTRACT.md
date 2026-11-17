# MediaSFU Unity Native Plugin Contract

`MediaSfuNativePluginWebRtcEngine` loads the native WebRTC bridge supplied by `com.mediasfu.mediasoup-client-unity`.

Use this contract when you are integrating a native Unity media backend for WebRTC, mediasoup send transports, mediasoup receive transports, local media capture, or remote video frame rendering.

## Plugin Name Resolution

| Unity target | Plugin name |
| --- | --- |
| iOS player builds | `__Internal` |
| Windows, macOS, Android, and Unity Editor | `MediaSFUNativeBridge` |

## Required Exports

The native bridge must export these C symbols:

```c
void* MediaSfuUnityCreateWebRtcEngine(const char* payloadJson);
void MediaSfuUnityDestroyWebRtcEngine(void* engineHandle);
char* MediaSfuUnityInvokeWebRtcEngine(void* engineHandle, const char* operationName, const char* payloadJson);
void MediaSfuUnityFreeString(char* responsePointer);
```

Rules:

- `MediaSfuUnityCreateWebRtcEngine` returns a non-null opaque engine handle on success.
- `MediaSfuUnityInvokeWebRtcEngine` returns a heap-allocated UTF-8 JSON string.
- Unity calls `MediaSfuUnityFreeString` once for every non-null response pointer.
- `MediaSfuUnityDestroyWebRtcEngine` releases the engine handle and native resources.

## Create Payload

`MediaSfuUnityCreateWebRtcEngine` receives:

```json
{
  "configurationJson": "{...}",
  "enableVerboseLogging": false,
  "integrationMode": "unity-native-bridge"
}
```

`configurationJson` is reserved for backend-specific configuration.

## Response Envelope

Every operation response uses this shape:

```json
{
  "success": true,
  "error": "",
  "detail": "",
  "result": {}
}
```

Rules:

- `success=false` marks the operation as failed.
- `detail` should contain a useful native-side error message.
- `result` may be omitted or null for void operations.

## Operation Names

The Unity runtime invokes these operations:

- `describeBackend`
- `loadDeviceRtpCapabilities`
- `initializeSendTransport`
- `createSendTransportConnectParameters`
- `completeSendTransportConnect`
- `createProduceRequest`
- `bindProducer`
- `pauseProducer`
- `resumeProducer`
- `closeProducer`
- `initializeReceiveTransport`
- `createReceiveTransportConnectParameters`
- `completeReceiveTransportConnect`
- `bindConsumer`
- `closeConsumer`
- `getRemoteVideoFrameInfo`
- `copyRemoteVideoFrame`

Optional network relay operations (see [Network Relay Operations](#network-relay-operations)):

- `getTransportIceState`
- `updateIceServers`
- `restartIce`

## Backend Description

`describeBackend` lets Unity inspect the installed bridge before room media starts.

Successful `result`:

```json
{
  "description": "MediaSFU Unity native bridge",
  "backendKind": "webrtc",
  "platform": "windows",
  "supportsAudio": true,
  "supportsVideo": true,
  "supportsScreenShare": true,
  "supportsWhiteboard": false,
  "supportsReceive": true
}
```

Capability values are platform-specific. The managed helper uses them to surface setup errors earlier and to avoid starting unsupported media lanes.

## Send Transport Flow

1. Unity calls `loadDeviceRtpCapabilities` with the router RTP capabilities JSON returned by MediaSFU.
2. Unity calls `initializeSendTransport` with ICE, DTLS, SCTP, and raw transport data.
3. Unity calls `createSendTransportConnectParameters`.
4. The host app sends those DTLS parameters through the MediaSFU socket flow.
5. Unity calls `completeSendTransportConnect` after server acknowledgment.
6. Unity calls `createProduceRequest`.
7. The host app sends the produce request through the MediaSFU socket flow.
8. Unity calls `bindProducer` with the returned producer id.

## Receive Transport Flow

1. Unity receives a remote producer event from MediaSFU.
2. Unity calls `initializeReceiveTransport` with the remote producer and receive transport data.
3. Unity calls `createReceiveTransportConnectParameters`.
4. The host app sends those DTLS parameters through the MediaSFU socket flow.
5. Unity calls `completeReceiveTransportConnect` after server acknowledgment.
6. The host app sends the consume request through the MediaSFU socket flow.
7. Unity calls `bindConsumer` with the returned consumer payload.
8. Unity calls `getRemoteVideoFrameInfo` and `copyRemoteVideoFrame` when a Unity texture needs the latest remote frame.

## Network Relay Operations

Some networks (corporate firewalls, hotels, some VPNs) block the UDP and TCP ports MediaSFU media servers use. When the server offers a TURN relay, Unity restarts ICE once through that relay if a transport is still unconnected after the server's wait, and raises `ErrorOccurred` with the `NetworkBlocked` operation if the network still blocks the call. The server decides whether a relay is offered and how long to wait; there is no client setting.

A bridge opts in by implementing three operations. Each payload names the transport:

```json
{ "direction": "send", "transportId": "server-transport-id" }
```

`direction` is `send` or `recv`.

| Operation | Extra payload field | Result |
|---|---|---|
| `getTransportIceState` | none | `{ "connectionState": "connecting", "candidateType": "relay", "protocol": "udp", "relayProtocol": "tls" }` |
| `updateIceServers` | `iceServersJson`: JSON array of `{ "urls", "username", "credential" }` | none |
| `restartIce` | `iceParametersJson`: the new remote ICE parameters | none |

- `connectionState` uses the WebRTC values (`new`, `checking`, `connecting`, `connected`, `completed`, `disconnected`, `failed`, `closed`). `candidateType`, `protocol`, and `relayProtocol` describe the selected local candidate and may be empty when unknown.
- `updateIceServers` must keep the TURN `username` and `credential`. A bridge that cannot apply them should fail the operation; Unity then skips the relay restart instead of asking the server for new ICE parameters.
- `initializeSendTransport` and `initializeReceiveTransport` also carry a top-level `iceServersJson` beside `transport`. It is non-empty only when the server asks for the relay from the start; pass those servers to the peer connection configuration for that transport.
- A bridge that answers these operations with `native_bridge_unknown_operation` or `native_bridge_unimplemented_operation` keeps the earlier behavior: no relay restart and no blocked-network message.

## Frame Copy

Remote video rendering uses BGRA frame copies into a Unity-owned buffer.

Frame copy is an optional platform capability during the preview period. The packaged Windows bridge exposes `MediaSfuUnityCopyRemoteVideoFrame`; the packaged Android bridge does not yet expose it. A target without that export can still use supported signaling and media operations, but must not attach `MediaSfuNativePluginRemoteVideoView` until it supplies an equivalent frame-copy implementation.

`getRemoteVideoFrameInfo` result:

```json
{
  "producerId": "remote-producer-id",
  "width": 640,
  "height": 360,
  "stride": 2560,
  "byteCount": 921600,
  "sequence": 42,
  "hasFrame": true
}
```

`copyRemoteVideoFrame` returns the number of copied bytes and should only copy into the buffer size provided by Unity.
