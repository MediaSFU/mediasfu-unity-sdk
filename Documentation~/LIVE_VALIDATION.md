# MediaSFU Unity Validation

Use this guide to validate `com.mediasfu.unity` against MediaSFU Cloud or a self-hosted MediaSFU Open deployment.

The validation scripts are optional. They are useful when you want repeatable checks for room lifecycle, Socket.IO signaling, media routing, and Unity player packaging.

## Scripts

| Script | Purpose |
| --- | --- |
| `scripts/run_unity_live_validation.sh` | Batchmode room and socket validation. |
| `scripts/run_unity_runtime_backend_probe.sh` | Batchmode native plugin capability probe. |
| `scripts/run_unity_runtime_media_validation.sh` | Batchmode media validation for produce and consume flows. |
| `scripts/run_unity_runtime_media_soak.sh` | Repeat the runtime media validation several times. |
| `scripts/open_unity_runtime_validation.sh` | Open the validation project and scene in Unity Editor. |

Point scripts at your validation Unity project with `MEDIASFU_UNITY_PROJECT_PATH` or `--project-path`.

## Room And Socket Validation

From the repository root:

```sh
export MEDIASFU_UNITY_API_USERNAME="your-api-username"
export MEDIASFU_UNITY_API_KEY="your-64-character-api-key"
bash ./scripts/run_unity_live_validation.sh
```

Common overrides:

```sh
bash ./scripts/run_unity_live_validation.sh \
  --unity-app "/Applications/Unity/Hub/Editor/2022.3.62f3/Unity.app" \
  --project-path "path/to/UnityValidationProject" \
  --base-url "https://mediasfu.com" \
  --timeout-seconds 60
```

Leave `--base-url` unset for MediaSFU Cloud defaults. Set it only for a custom or self-hosted backend.

## Native Backend Probe

Run this before media validation when you want to confirm Unity can load the native bridge:

```sh
bash ./scripts/run_unity_runtime_backend_probe.sh
```

The probe does not need cloud credentials.

## Runtime Media Validation

After room and socket validation passes, run:

```sh
bash ./scripts/run_unity_runtime_media_validation.sh
```

For repeatability:

```sh
bash ./scripts/run_unity_runtime_media_soak.sh --runs 3
```

The runtime media path validates microphone, camera, remote consume, chat after media setup, host approval flows, screen sharing, recording controls, co-host updates, polls, participant removal, and host end-meeting behavior.

## Expected Success Signal

Successful room validation includes:

- `Unity live validation passed with room ...`
- `MediaSFU Unity package validation passed.`

Successful soak runs print one `RUN N result=pass ...` line per pass and finish with `SUMMARY pass=... fail=0 logs_dir=...`.

## Manual Editor Flow

Open the runtime validation scene:

```sh
bash ./scripts/open_unity_runtime_validation.sh
```

The scene can create or join a room, attach the native plugin backend, start microphone and camera, consume remote tracks, send chat, and exercise moderation controls.

## CI Notes

Unity validation requires a licensed Unity installation. For CI, use a self-hosted runner with:

- Unity 2022.3 installed and activated
- target build support installed for the platforms you validate
- `MEDIASFU_UNITY_API_USERNAME` and `MEDIASFU_UNITY_API_KEY` configured as secrets
