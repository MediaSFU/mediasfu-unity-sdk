using System.Linq;
using NUnit.Framework;
using ClientTrackKind = MediaSFU.MediasoupClientUnity.Contracts.MediaSfuTrackKind;

namespace MediaSFU.Unity.Tests
{
    public sealed class MediaSfuNativeEngineMediaTests
    {
        // The shape of a MediaSFU router's capabilities: H264 first, then VP8 and VP9, each with its RTX codec.
        private const string RouterCapabilities =
            "{\"codecs\":[" +
            "{\"kind\":\"audio\",\"mimeType\":\"audio/opus\",\"preferredPayloadType\":100,\"clockRate\":48000,\"channels\":2}," +
            "{\"kind\":\"video\",\"mimeType\":\"video/H264\",\"preferredPayloadType\":125,\"clockRate\":90000," +
            "\"parameters\":{\"packetization-mode\":1,\"profile-level-id\":\"42c00b\"}}," +
            "{\"kind\":\"video\",\"mimeType\":\"video/rtx\",\"preferredPayloadType\":126,\"clockRate\":90000,\"parameters\":{\"apt\":125}}," +
            "{\"kind\":\"video\",\"mimeType\":\"video/VP8\",\"preferredPayloadType\":96,\"clockRate\":90000}," +
            "{\"kind\":\"video\",\"mimeType\":\"video/rtx\",\"preferredPayloadType\":97,\"clockRate\":90000,\"parameters\":{\"apt\":96}}," +
            "{\"kind\":\"video\",\"mimeType\":\"video/VP9\",\"preferredPayloadType\":98,\"clockRate\":90000,\"parameters\":{\"profile-id\":0}}," +
            "{\"kind\":\"video\",\"mimeType\":\"video/rtx\",\"preferredPayloadType\":99,\"clockRate\":90000,\"parameters\":{\"apt\":98}}" +
            "],\"headerExtensions\":[{\"kind\":\"video\",\"uri\":\"urn:ietf:params:rtp-hdrext:sdes:mid\",\"preferredId\":1}]}";

        [Test]
        public void TheDeviceSendsVp8FirstAndKeepsEveryCodecForReceiving()
        {
            var reordered = MediaSfuVideoCodecPreference.ReorderRouterCapabilities(RouterCapabilities);

            var vp8 = reordered.IndexOf("\"video/VP8\"");
            var vp9 = reordered.IndexOf("\"video/VP9\"");
            var h264 = reordered.IndexOf("\"video/H264\"");
            Assert.That(vp8, Is.GreaterThan(0));
            Assert.That(vp8, Is.LessThan(vp9));
            Assert.That(vp9, Is.LessThan(h264));
            Assert.That(reordered, Does.Contain("\"audio/opus\""));
            Assert.That(reordered, Does.Contain("\"profile-level-id\":\"42c00b\""));
            Assert.That(reordered, Does.Contain("urn:ietf:params:rtp-hdrext:sdes:mid"));
        }

        [Test]
        public void EachRtxCodecStaysRightAfterTheCodecItRepairs()
        {
            var reordered = MediaSfuVideoCodecPreference.ReorderRouterCapabilities(RouterCapabilities);

            AssertFollows(reordered, "\"preferredPayloadType\":96", "\"apt\":96");
            AssertFollows(reordered, "\"preferredPayloadType\":98", "\"apt\":98");
            AssertFollows(reordered, "\"preferredPayloadType\":125", "\"apt\":125");
        }

        [Test]
        public void TheOrderIsTheSameEveryTimeSoSendAndReceiveLoadIdenticalCapabilities()
        {
            var once = MediaSfuVideoCodecPreference.ReorderRouterCapabilities(RouterCapabilities);
            var twice = MediaSfuVideoCodecPreference.ReorderRouterCapabilities(RouterCapabilities);

            Assert.That(twice, Is.EqualTo(once));
            Assert.That(MediaSfuVideoCodecPreference.ReorderRouterCapabilities(once), Is.EqualTo(once));
        }

        [Test]
        public void AnEmptyPreferenceKeepsTheRouterOrder()
        {
            var unchanged = MediaSfuVideoCodecPreference.ReorderRouterCapabilities(RouterCapabilities, new string[0]);

            Assert.That(unchanged, Is.EqualTo(RouterCapabilities));
        }

        [Test]
        public void ACustomPreferenceIsHonoured()
        {
            var reordered = MediaSfuVideoCodecPreference.ReorderRouterCapabilities(
                RouterCapabilities,
                new[] { "video/VP9" });

            Assert.That(reordered.IndexOf("\"video/VP9\""), Is.LessThan(reordered.IndexOf("\"video/H264\"")));
            // Codecs outside the list keep their router order after the listed one.
            Assert.That(reordered.IndexOf("\"video/H264\""), Is.LessThan(reordered.IndexOf("\"video/VP8\"")));
        }

        [TestCase(null)]
        [TestCase("")]
        [TestCase("not json")]
        [TestCase("[1,2]")]
        [TestCase("{\"headerExtensions\":[]}")]
        public void InputThatIsNotRouterCapabilitiesIsReturnedAsIs(string input)
        {
            Assert.That(MediaSfuVideoCodecPreference.ReorderRouterCapabilities(input), Is.EqualTo(input));
        }

        [Test]
        public void TeardownClosesEveryOpenConsumerThenEveryBoundProducer()
        {
            var registry = new MediaSfuNativeMediaRegistry();
            registry.ProducerBound(ClientTrackKind.Audio);
            registry.ProducerBound(ClientTrackKind.Video);
            registry.ReceiveOpened("remote-audio");
            registry.ReceiveOpened("remote-video");
            registry.ReceiveOpened("remote-video");

            var plan = registry.TakeTeardownPlan();

            Assert.That(plan.ReceiveProducerIds, Is.EqualTo(new[] { "remote-audio", "remote-video" }));
            Assert.That(plan.ProducerKinds, Is.EqualTo(new[] { ClientTrackKind.Audio, ClientTrackKind.Video }));
        }

        [Test]
        public void MediaClosedDuringTheCallIsNotClosedAgainAtTeardown()
        {
            var registry = new MediaSfuNativeMediaRegistry();
            registry.ProducerBound(ClientTrackKind.Audio);
            registry.ProducerBound(ClientTrackKind.Video);
            registry.ReceiveOpened("remote-audio");
            registry.ReceiveOpened("remote-video");

            registry.ProducerClosed(ClientTrackKind.Video);
            registry.ReceiveClosed("remote-audio");
            registry.ReceiveClosed(null);
            registry.ReceiveOpened("");

            var plan = registry.TakeTeardownPlan();

            Assert.That(plan.ReceiveProducerIds, Is.EqualTo(new[] { "remote-video" }));
            Assert.That(plan.ProducerKinds, Is.EqualTo(new[] { ClientTrackKind.Audio }));
        }

        [Test]
        public void TheTeardownPlanIsTakenOnce()
        {
            var registry = new MediaSfuNativeMediaRegistry();
            registry.ProducerBound(ClientTrackKind.Audio);
            registry.ReceiveOpened("remote-audio");

            registry.TakeTeardownPlan();
            var second = registry.TakeTeardownPlan();

            Assert.That(second.ReceiveProducerIds.Any(), Is.False);
            Assert.That(second.ProducerKinds.Any(), Is.False);
        }

        private static void AssertFollows(string json, string primary, string rtx)
        {
            var primaryIndex = json.IndexOf(primary);
            var rtxIndex = json.IndexOf(rtx);
            Assert.That(primaryIndex, Is.GreaterThanOrEqualTo(0), primary);
            Assert.That(rtxIndex, Is.GreaterThan(primaryIndex), rtx);

            // Exactly one codec starts between the two: the RTX codec itself.
            var between = json.Substring(primaryIndex, rtxIndex - primaryIndex);
            Assert.That(CountOf(between, "\"mimeType\""), Is.EqualTo(1), between);
            Assert.That(between, Does.Contain("\"mimeType\":\"video/rtx\""));
        }

        private static int CountOf(string text, string value)
        {
            var count = 0;
            for (var index = text.IndexOf(value); index >= 0; index = text.IndexOf(value, index + value.Length))
            {
                count++;
            }

            return count;
        }
    }
}
