using System;
using UnityEngine;

namespace MediaSFU.Unity.Samples
{
    [AddComponentMenu("MediaSFU/Native Plugin Remote Video View")]
    public sealed class MediaSfuNativePluginRemoteVideoView : MonoBehaviour
    {
        [SerializeField] private MediaSfuBasicRoomFlow roomFlow;
        [SerializeField] private Renderer targetRenderer;
        [SerializeField] private bool autoFollowRemoteVideoTrack = true;
        [SerializeField] private bool includeScreenShareTracks = true;
        [SerializeField] private string preferredParticipantId = string.Empty;
        [SerializeField] private string remoteProducerId = string.Empty;
        [SerializeField] private float diagnosticLogIntervalSeconds = 2f;
        [SerializeField] private Color waitingColor = new Color(0.03f, 0.04f, 0.06f, 1f);

        private MediaSfuClient subscribedClient;
        private Texture2D videoTexture;
        private Texture2D waitingTexture;
        private byte[] frameBuffer;
        private long latestFrameSequence = -1;
        private float nextDiagnosticLogTime;
        private bool hasLoggedFrameReady;

        public Texture Texture => videoTexture != null ? videoTexture : waitingTexture;

        public string RemoteProducerId => remoteProducerId;

        private void Reset()
        {
            roomFlow = GetComponent<MediaSfuBasicRoomFlow>();
            targetRenderer = GetComponent<Renderer>();
        }

        private void OnEnable()
        {
            EnsureClientSubscription();
            EnsureWaitingSurface();
        }

        private void Update()
        {
            EnsureClientSubscription();
            TryRefreshFrame();
        }

        private void OnDisable()
        {
            ReplaceClientSubscription(null);
        }

        private void OnDestroy()
        {
            ReplaceClientSubscription(null);
            DestroyTexture();
            DestroyWaitingTexture();
        }

        public void SetRemoteProducerId(string producerId)
        {
            remoteProducerId = producerId ?? string.Empty;
            latestFrameSequence = -1;
            hasLoggedFrameReady = false;
            nextDiagnosticLogTime = 0f;
            DestroyTexture();
            EnsureWaitingSurface();

            if (!string.IsNullOrWhiteSpace(remoteProducerId))
            {
                Debug.Log($"[MediaSFU RemoteVideoView] Following remote video producer={remoteProducerId}.", this);
            }
        }

        public bool TryRefreshFrame()
        {
            if (roomFlow == null)
            {
                return false;
            }

            var engine = roomFlow.NativePluginWebRtcEngine;
            if (engine == null || string.IsNullOrWhiteSpace(remoteProducerId))
            {
                EnsureWaitingSurface();
                return false;
            }

            MediaSfuNativePluginRemoteVideoFrameInfo frameInfo;
            try
            {
                frameInfo = engine.GetRemoteVideoFrameInfo(remoteProducerId);
            }
            catch (Exception error)
            {
                return DisableWithWarning($"Failed to query MediaSFU remote video frame metadata: {error.Message}");
            }

            if (frameInfo == null ||
                !frameInfo.Available ||
                frameInfo.ByteCount <= 0 ||
                frameInfo.Width <= 0 ||
                frameInfo.Height <= 0)
            {
                LogFrameDiagnostic("metadata not ready", frameInfo);
                return false;
            }

            if (videoTexture != null && frameInfo.Sequence == latestFrameSequence)
            {
                return false;
            }

            var expectedByteCount = (long)frameInfo.Width * frameInfo.Height * 4;
            if (frameInfo.ByteCount != expectedByteCount)
            {
                LogFrameDiagnostic($"unexpected BGRA byte count expected={expectedByteCount}", frameInfo);
                return false;
            }

            EnsureTexture(frameInfo.Width, frameInfo.Height, frameInfo.ByteCount);

            int copiedByteCount;
            try
            {
                copiedByteCount = engine.CopyRemoteVideoFrame(remoteProducerId, frameBuffer);
            }
            catch (Exception error)
            {
                return DisableWithWarning($"Failed to copy MediaSFU remote video frame bytes: {error.Message}");
            }

            if (copiedByteCount != frameBuffer.Length)
            {
                LogFrameDiagnostic($"native copy returned {copiedByteCount} bytes expected={frameBuffer.Length}", frameInfo);
                return false;
            }

            videoTexture.LoadRawTextureData(frameBuffer);
            videoTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            latestFrameSequence = frameInfo.Sequence;

            if (targetRenderer != null)
            {
                targetRenderer.material.mainTexture = videoTexture;
                SetRendererColor(Color.white);
            }

            if (!hasLoggedFrameReady)
            {
                hasLoggedFrameReady = true;
                Debug.Log($"[MediaSFU RemoteVideoView] Rendering remote video frame. {DescribeFrameInfo(frameInfo)}", this);
            }

            return true;
        }

        private void EnsureClientSubscription()
        {
            var nextClient = roomFlow == null ? null : roomFlow.Client;
            if (!ReferenceEquals(subscribedClient, nextClient))
            {
                ReplaceClientSubscription(nextClient);
            }
        }

        private void ReplaceClientSubscription(MediaSfuClient nextClient)
        {
            if (subscribedClient != null)
            {
                subscribedClient.TrackAdded -= HandleTrackAdded;
                subscribedClient.TrackRemoved -= HandleTrackRemoved;
            }

            subscribedClient = nextClient;

            if (subscribedClient != null)
            {
                subscribedClient.TrackAdded += HandleTrackAdded;
                subscribedClient.TrackRemoved += HandleTrackRemoved;
            }
        }

        private void HandleTrackAdded(MediaSfuTrackEvent trackEvent)
        {
            if (!autoFollowRemoteVideoTrack || trackEvent?.Track == null)
            {
                return;
            }

            var track = trackEvent.Track;
            if (!track.IsRemote)
            {
                return;
            }

            var isSupportedTrack = track.Kind == MediaSfuTrackKind.Video ||
                (includeScreenShareTracks && track.Kind == MediaSfuTrackKind.Screen);
            if (!isSupportedTrack)
            {
                return;
            }

            if (!string.IsNullOrWhiteSpace(preferredParticipantId) &&
                !string.Equals(track.ParticipantId, preferredParticipantId, StringComparison.Ordinal))
            {
                return;
            }

            remoteProducerId = track.TrackId ?? string.Empty;
            latestFrameSequence = -1;
            hasLoggedFrameReady = false;
            nextDiagnosticLogTime = 0f;
            DestroyTexture();
            EnsureWaitingSurface();

            Debug.Log(
                $"[MediaSFU RemoteVideoView] TrackAdded selected producer={remoteProducerId} participant={track.ParticipantId} kind={track.Kind}.",
                this);
        }

        private void HandleTrackRemoved(MediaSfuTrackEvent trackEvent)
        {
            if (trackEvent?.Track == null)
            {
                return;
            }

            if (!string.Equals(trackEvent.Track.TrackId, remoteProducerId, StringComparison.Ordinal))
            {
                return;
            }

            remoteProducerId = string.Empty;
            latestFrameSequence = -1;
            hasLoggedFrameReady = false;

            DestroyTexture();
            EnsureWaitingSurface();
        }

        private void EnsureTexture(int width, int height, int byteCount)
        {
            if (frameBuffer == null || frameBuffer.Length != byteCount)
            {
                frameBuffer = new byte[byteCount];
            }

            if (videoTexture != null && videoTexture.width == width && videoTexture.height == height)
            {
                return;
            }

            DestroyTexture();
            videoTexture = new Texture2D(width, height, TextureFormat.BGRA32, mipChain: false, linear: false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear,
            };
        }

        private void DestroyTexture()
        {
            if (videoTexture == null)
            {
                return;
            }

            if (targetRenderer != null && targetRenderer.material.mainTexture == videoTexture)
            {
                targetRenderer.material.mainTexture = null;
            }

            if (Application.isPlaying)
            {
                Destroy(videoTexture);
            }
            else
            {
                DestroyImmediate(videoTexture);
            }

            videoTexture = null;
        }

        private void EnsureWaitingSurface()
        {
            if (targetRenderer == null || videoTexture != null)
            {
                return;
            }

            if (waitingTexture == null)
            {
                waitingTexture = new Texture2D(2, 2, TextureFormat.RGBA32, mipChain: false, linear: true)
                {
                    name = "MediaSFU Remote Video Waiting Texture",
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Point,
                };
                waitingTexture.SetPixels(new[] { waitingColor, waitingColor, waitingColor, waitingColor });
                waitingTexture.Apply(updateMipmaps: false, makeNoLongerReadable: true);
            }

            targetRenderer.material.mainTexture = waitingTexture;
            SetRendererColor(waitingColor);
        }

        private void DestroyWaitingTexture()
        {
            if (waitingTexture == null)
            {
                return;
            }

            if (targetRenderer != null && targetRenderer.material.mainTexture == waitingTexture)
            {
                targetRenderer.material.mainTexture = null;
            }

            if (Application.isPlaying)
            {
                Destroy(waitingTexture);
            }
            else
            {
                DestroyImmediate(waitingTexture);
            }

            waitingTexture = null;
        }

        private void SetRendererColor(Color color)
        {
            if (targetRenderer == null)
            {
                return;
            }

            var material = targetRenderer.material;
            if (material != null && material.HasProperty("_Color"))
            {
                material.color = color;
            }
        }

        private void LogFrameDiagnostic(string reason, MediaSfuNativePluginRemoteVideoFrameInfo frameInfo)
        {
            if (Application.isPlaying && Time.unscaledTime < nextDiagnosticLogTime)
            {
                return;
            }

            nextDiagnosticLogTime = Time.unscaledTime + Mathf.Max(0.25f, diagnosticLogIntervalSeconds);
            Debug.LogWarning($"[MediaSFU RemoteVideoView] Waiting for remote video frame ({reason}). {DescribeFrameInfo(frameInfo)}", this);
        }

        private string DescribeFrameInfo(MediaSfuNativePluginRemoteVideoFrameInfo frameInfo)
        {
            if (frameInfo == null)
            {
                return $"producer={remoteProducerId} metadata=null";
            }

            return $"producer={remoteProducerId} available={frameInfo.Available} seq={frameInfo.Sequence} size={frameInfo.Width}x{frameInfo.Height} bytes={frameInfo.ByteCount} resolvedBy={frameInfo.ResolvedBy} remoteProducer={frameInfo.RemoteProducerId} consumer={frameInfo.ConsumerId} track={frameInfo.TrackId} kind={frameInfo.ConsumerKind} paused={frameInfo.ConsumerPaused} renderer={frameInfo.RendererAttached} connection={frameInfo.ConnectionState} stats={FormatStatsPreview(frameInfo.ConsumerStatsJson)}";
        }

        private static string FormatStatsPreview(string statsJson)
        {
            if (string.IsNullOrWhiteSpace(statsJson))
            {
                return "empty";
            }

            var compact = statsJson.Replace("\r", string.Empty).Replace("\n", string.Empty);
            var inboundIndex = compact.IndexOf("\"type\":\"inbound-rtp\"", StringComparison.OrdinalIgnoreCase);
            if (inboundIndex < 0)
            {
                inboundIndex = compact.IndexOf("inbound-rtp", StringComparison.OrdinalIgnoreCase);
            }

            if (inboundIndex >= 0)
            {
                return ExtractStatsWindow(compact, inboundIndex, 1200);
            }

            return ExtractStatsWindow(compact, 0, 600);
        }

        private static string ExtractStatsWindow(string value, int startIndex, int maxLength)
        {
            var safeStart = Mathf.Clamp(startIndex, 0, value.Length);
            var length = Mathf.Min(maxLength, value.Length - safeStart);
            var snippet = value.Substring(safeStart, length);
            return length < value.Length - safeStart
                ? snippet + $"...(len={value.Length})"
                : snippet;
        }

        private bool DisableWithWarning(string message)
        {
            Debug.LogWarning(message, this);
            enabled = false;
            return false;
        }
    }
}
