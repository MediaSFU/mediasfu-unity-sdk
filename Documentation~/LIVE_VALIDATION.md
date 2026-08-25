# MediaSFU Unity Runtime Validation

Validate the Unity SDK in the same Editor version and player targets that your application ships. This preview provides repeatable editor-independent contract checks plus a runtime checklist for room and media acceptance.

## Editor-independent checks

From the package root, run:

```sh
node ./Tests/Static/native-release-readiness.test.mjs
```

This checks the backward-compatible host-leave default, leave-without-ending behavior, semantic host end, and the headless state/media surface. It does not claim that a native plugin loaded or that a real room carried media.

## Unity project setup

1. Install the tagged companion media package before the tagged MediaSFU Unity package.
2. Import the **Basic Room Flow** sample through Unity Package Manager.
3. Add `MediaSfuBasicRoomFlow` to a scene and attach the companion native WebRTC engine.
4. Keep cloud API credentials out of committed scenes. Use your backend proxy for distributed apps.
5. Join the room from a second supported client and complete the [media runtime checklist](MEDIA_RUNTIME_CHECKLIST.md).

For a self-hosted deployment, point the client to your own MediaSFU Open server. MediaSFU Open is a locally/self-hosted media server, not another hosted Cloud tier.

## Preview platform boundary

The packaged Windows native bridge exposes the remote-frame copy ABI used by the sample renderer. The packaged Android bridge supports the create/invoke path but does not include remote-video texture frame copying in this preview. Treat each player target as a separate acceptance surface.

## Evidence to retain

Record the Unity version, player target, package tags, native backend description, two-participant room lifecycle, media directions exercised, clean leave/end behavior, console output, and a screenshot or short recording of the accepted scene. Never include API keys or private room credentials in evidence.
