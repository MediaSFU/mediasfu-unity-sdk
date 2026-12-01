using System;
using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    /// <summary>SDK parity spec §3, §4 and §10: connection errors, takeovers and remembered room credentials.</summary>
    public sealed class MediaSfuRejoinAndConnectTests
    {
        private const string SecretA = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
        private const string SecretB = "0f0e0d0c0b0a09080706050403020100ffeeddccbbaa99887766554433221100";

        // ---- remembered credentials

        [Test]
        public void CredentialsAreKeptPerRoomAndNameCaseInsensitively()
        {
            var store = new MediaSfuMemoryKeyValueStore();
            MediaSfuRejoinCredentials.Remember(store, Credential("s1234567", "Alice", SecretA), nowMs: 1000);

            Assert.That(MediaSfuRejoinCredentials.KeyFor("S1234567", "ALICE"), Is.EqualTo("mediasfu:rejoin:s1234567:alice"));
            Assert.That(MediaSfuRejoinCredentials.Read(store, "S1234567", "alice", nowMs: 2000)?.Secret, Is.EqualTo(SecretA));
            Assert.That(MediaSfuRejoinCredentials.Read(store, "s1234567", "bob", nowMs: 2000), Is.Null);
            Assert.That(MediaSfuRejoinCredentials.Read(store, "s7654321", "alice", nowMs: 2000), Is.Null);
        }

        [Test]
        public void CredentialsExpireAfter24Hours()
        {
            var store = new MediaSfuMemoryKeyValueStore();
            MediaSfuRejoinCredentials.Remember(store, Credential("s1234567", "alice", SecretA), nowMs: 0);

            Assert.That(MediaSfuRejoinCredentials.Read(store, "s1234567", "alice", nowMs: MediaSfuRejoinCredentials.MaxAgeMs), Is.Not.Null);
            Assert.That(MediaSfuRejoinCredentials.Read(store, "s1234567", "alice", nowMs: MediaSfuRejoinCredentials.MaxAgeMs + 1), Is.Null);
            Assert.That(store.Get(MediaSfuRejoinCredentials.KeyFor("s1234567", "alice")), Is.Null, "an expired entry is removed");
        }

        [Test]
        public void OnlyRoomCredentialsAreRemembered()
        {
            var store = new MediaSfuMemoryKeyValueStore();
            MediaSfuRejoinCredentials.Remember(store, Credential("s1234567", "alice", "not-a-token"));

            Assert.That(MediaSfuRejoinCredentials.Read(store, "s1234567", "alice"), Is.Null);
        }

        [Test]
        public void StorageFailuresAreIgnored()
        {
            var store = new ThrowingStore();

            MediaSfuRejoinCredentials.Remember(store, Credential("s1234567", "alice", SecretA));
            Assert.That(MediaSfuRejoinCredentials.Read(store, "s1234567", "alice"), Is.Null);
            MediaSfuRejoinCredentials.Forget(store, "s1234567", "alice");
        }

        [Test]
        public void TheJoinSendsTheRememberedCredentialAsRejoinSecret()
        {
            var stored = Credential("s1234567", "alice", SecretA);

            var payload = MediaSfuClient.AddRejoinSecret(new Dictionary<string, object>(), string.Empty, stored);
            Assert.That(payload["rejoinSecret"], Is.EqualTo(SecretA));

            var explicitSecret = MediaSfuClient.AddRejoinSecret(new Dictionary<string, object>(), SecretB, stored);
            Assert.That(explicitSecret["rejoinSecret"], Is.EqualTo(SecretB), "the caller's secret wins");

            var none = MediaSfuClient.AddRejoinSecret(new Dictionary<string, object>(), "short", null);
            Assert.That(none.ContainsKey("rejoinSecret"), Is.False);
        }

        [Test]
        public void ARestJoinRemembersItsCredentialAndSendsItNextTime()
        {
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(Ok("s1234567", SecretA));
            handler.Responses.Enqueue(Ok("s1234567", SecretB));
            using var client = NewClient(handler, new MediaSfuMemoryKeyValueStore());

            var first = Join(client, "s1234567", "alice");
            var second = Join(client, "s1234567", "alice");

            Assert.That(first.Success, Is.True);
            Assert.That(second.Success, Is.True);
            Assert.That(handler.Bodies[0], Does.Not.Contain("rejoinSecret"));
            Assert.That(handler.Bodies[1], Does.Contain("\"rejoinSecret\":\"" + SecretA + "\""));
            Assert.That(client.CurrentRoom.Secret, Is.EqualTo(SecretB));
        }

        [Test]
        public void AnOlderServersAlreadyTakenReusesTheStoredCredential()
        {
            var store = new MediaSfuMemoryKeyValueStore();
            MediaSfuRejoinCredentials.Remember(store, Credential("s1234567", "alice", SecretA));
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(
                new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent("{\"error\":\"Name is already taken.\"}", Encoding.UTF8, "application/json")
                });
            using var client = NewClient(handler, store);
            var errors = new List<MediaSfuErrorEvent>();
            client.ErrorOccurred += errors.Add;

            var result = Join(client, "s1234567", "alice");

            Assert.That(result.Success, Is.True);
            Assert.That(client.CurrentRoom.RoomName, Is.EqualTo("s1234567"));
            Assert.That(client.CurrentRoom.Secret, Is.EqualTo(SecretA));
            Assert.That(errors, Is.Empty);
        }

        [Test]
        public void WithoutAStoredCredentialAlreadyTakenStaysARefusal()
        {
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(
                new HttpResponseMessage(HttpStatusCode.BadRequest)
                {
                    Content = new StringContent(
                        "{\"error\":\"Name is already taken.\",\"code\":\"name-in-use-live\"}",
                        Encoding.UTF8,
                        "application/json")
                });
            using var client = NewClient(handler, new MediaSfuMemoryKeyValueStore());

            var result = Join(client, "s1234567", "alice");

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Does.Contain("already taken"));
        }

        // ---- takeover

        [Test]
        public void ATakeoverIsShownOnceAndItsDisconnectRaisesNothingElse()
        {
            using var client = NewClient(new FakeRoomsHandler(), null);
            client.UseRoomForTesting(new MediaSfuRoom { RoomName = "s1234567", Secret = SecretA }, "alice", "0");
            var notices = new List<MediaSfuSessionReplacedEvent>();
            var errors = new List<MediaSfuErrorEvent>();
            client.SessionReplaced += notices.Add;
            client.ErrorOccurred += errors.Add;

            const string payload = "{\"roomName\":\"s1234567\",\"member\":\"alice\",\"reason\":\"joined-elsewhere\",\"sessionSeq\":1764300000123}";
            client.ReceiveSocketEventForTesting("session-replaced", payload);
            client.ReceiveSocketEventForTesting("session-replaced", payload);

            Assert.That(notices, Has.Count.EqualTo(1));
            Assert.That(notices[0].Message, Is.EqualTo("You joined from another tab or device."));
            Assert.That(notices[0].Reason, Is.EqualTo("joined-elsewhere"));
            Assert.That(notices[0].SessionSeq, Is.EqualTo((long?)1764300000123L));
            Assert.That(errors, Has.Count.EqualTo(1));
            Assert.That(errors[0].UserMessage, Is.EqualTo(MediaSfuRejoinCredentials.SessionReplacedMessage));
            Assert.That(client.WasSessionReplaced(), Is.True);
        }

        // ---- connection-rejected and typed connect errors

        [TestCase("invalid-credentials", MediaSfuConnectionRejectionReason.InvalidCredentials, false)]
        [TestCase("meeting-minutes-unavailable", MediaSfuConnectionRejectionReason.MeetingMinutesUnavailable, false)]
        [TestCase("invalid-request", MediaSfuConnectionRejectionReason.InvalidRequest, false)]
        [TestCase("api-check-failed", MediaSfuConnectionRejectionReason.ApiCheckFailed, true)]
        [TestCase("something-new", MediaSfuConnectionRejectionReason.RejectedBeforeConnectionSuccess, true)]
        public void RejectionReasonsMapAndOnlyThePermanentOnesAreFinal(
            string wire,
            MediaSfuConnectionRejectionReason expected,
            bool retryable)
        {
            var reason = MediaSfuMediaSocketErrors.NormalizeReason(wire);
            var error = new MediaSfuMediaSocketConnectException(MediaSfuMediaSocketConnectPhase.Rejected, 92, reason, "api-check-rejected");

            Assert.That(reason, Is.EqualTo(expected));
            Assert.That(error.Retryable, Is.EqualTo(retryable));
            Assert.That(MediaSfuMediaSocketErrors.IsRetryable(error), Is.EqualTo(retryable));
        }

        [Test]
        public void ErrorMessagesKeepTheSearchablePrefixes()
        {
            var rejected = new MediaSfuMediaSocketConnectException(
                MediaSfuMediaSocketConnectPhase.Rejected,
                92,
                MediaSfuConnectionRejectionReason.InvalidCredentials,
                "api-check-rejected");
            var offline = new MediaSfuMediaSocketConnectException(
                MediaSfuMediaSocketConnectPhase.BeforeOpen,
                312,
                online: false,
                transportError: "websocket error");

            Assert.That(
                rejected.Message,
                Is.EqualTo("Media server rejected the connection: invalid-credentials (phase: rejected, after 92 ms, stage: api-check-rejected)"));
            Assert.That(
                offline.Message,
                Is.EqualTo("Error connecting to media socket: websocket error (phase: before-open, after 312 ms, online: false)"));
            Assert.That(rejected.ReasonCode, Is.EqualTo("invalid-credentials"));
        }

        [Test]
        public void UserSentencesFollowThePhaseAndReason()
        {
            Assert.That(
                MediaSfuMediaSocketErrors.Describe(
                    new MediaSfuMediaSocketConnectException(
                        MediaSfuMediaSocketConnectPhase.Rejected,
                        1,
                        MediaSfuConnectionRejectionReason.MeetingMinutesUnavailable)),
                Is.EqualTo("This room cannot start because its account has no meeting minutes left. Contact the room host."));
            Assert.That(
                MediaSfuMediaSocketErrors.Describe(
                    new MediaSfuMediaSocketConnectException(MediaSfuMediaSocketConnectPhase.BeforeOpen, 1, online: false)),
                Does.StartWith("You appear to be offline."));
            Assert.That(
                MediaSfuMediaSocketErrors.Describe(new MediaSfuMediaSocketConnectException(MediaSfuMediaSocketConnectPhase.BeforeOpen, 1)),
                Does.StartWith("Could not reach the media server."));
            Assert.That(
                MediaSfuMediaSocketErrors.Describe(new MediaSfuMediaSocketConnectException(MediaSfuMediaSocketConnectPhase.Timeout, 12000)),
                Does.Contain("timed out"));
            Assert.That(
                MediaSfuMediaSocketErrors.Describe(new InvalidOperationException("x")),
                Is.EqualTo(MediaSfuMediaSocketErrors.FallbackMessage));
        }

        [Test]
        public void AdmissionWaitsForConnectionSuccessAndReadsTheRejection()
        {
            Assert.That(Classify("42/media,[\"connection-success\",{\"socketId\":\"abc\"}]"), Is.EqualTo(MediaSfuClient.AdmissionPacket.Success));
            Assert.That(Classify("42[\"connection-success\",{\"socketId\":\"abc\"}]"), Is.EqualTo(MediaSfuClient.AdmissionPacket.Success));
            Assert.That(Classify("2"), Is.EqualTo(MediaSfuClient.AdmissionPacket.Ping));
            Assert.That(Classify("41/media,"), Is.EqualTo(MediaSfuClient.AdmissionPacket.Disconnect));
            Assert.That(Classify("44/media,{\"message\":\"x\"}"), Is.EqualTo(MediaSfuClient.AdmissionPacket.ConnectError));
            Assert.That(Classify("42/media,[\"allMembers\",{}]"), Is.EqualTo(MediaSfuClient.AdmissionPacket.Other));

            var verdict = MediaSfuClient.ClassifyAdmissionPacket(
                "42/media,[\"connection-rejected\",{\"reason\":\"invalid-credentials\",\"stage\":\"api-check-rejected\"}]",
                out var reason,
                out var stage);
            Assert.That(verdict, Is.EqualTo(MediaSfuClient.AdmissionPacket.Rejected));
            Assert.That(reason, Is.EqualTo("invalid-credentials"));
            Assert.That(stage, Is.EqualTo("api-check-rejected"));
        }

        [Test]
        public void ARefusedConsumeServerIsSkippedFor60Seconds()
        {
            var refused = new MediaSfuMediaSocketErrors.RefusedEndpoints();
            refused.Refuse("sc00901", 1000);

            Assert.That(refused.IsSkipped("SC00901", 1000 + 59999), Is.True);
            Assert.That(refused.IsSkipped("sc00901", 1000 + 60000), Is.False);
            Assert.That(refused.IsSkipped("sc00902", 1000), Is.False);
        }

        [Test]
        public void TheConnectTimeoutIs12Seconds()
        {
            Assert.That(new MediaSfuClientOptions().SocketConnectTimeoutMs, Is.EqualTo(12000));
        }

        // ---- helpers

        private static MediaSfuClient.AdmissionPacket Classify(string packet)
        {
            return MediaSfuClient.ClassifyAdmissionPacket(packet, out _, out _);
        }

        private static MediaSfuRejoinCredential Credential(string room, string user, string secret)
        {
            return new MediaSfuRejoinCredential { RoomName = room, UserName = user, Secret = secret, Link = "https://media.example.test" };
        }

        private static MediaSfuClient NewClient(HttpMessageHandler handler, IMediaSfuKeyValueStore store)
        {
            var options = new MediaSfuClientOptions { BaseUrl = "https://rooms.example.test", RejoinCredentialStore = store };
            return new MediaSfuClient(options, handler);
        }

        private static MediaSfuOperationResult<MediaSfuRoom> Join(MediaSfuClient client, string room, string user)
        {
            return client.JoinRoomAsync(new MediaSfuJoinRoomRequest { MeetingId = room, UserName = user }).GetAwaiter().GetResult();
        }

        private static HttpResponseMessage Ok(string room, string secret)
        {
            return new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(
                    "{\"roomName\":\"" + room + "\",\"secret\":\"" + secret + "\",\"link\":\"https://media.example.test\"}",
                    Encoding.UTF8,
                    "application/json")
            };
        }

        private sealed class FakeRoomsHandler : HttpMessageHandler
        {
            public Queue<HttpResponseMessage> Responses { get; } = new Queue<HttpResponseMessage>();

            public List<string> Bodies { get; } = new List<string>();

            protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                Bodies.Add(request.Content == null ? string.Empty : await request.Content.ReadAsStringAsync().ConfigureAwait(false));
                return Responses.Count > 0 ? Responses.Dequeue() : new HttpResponseMessage(HttpStatusCode.InternalServerError);
            }
        }

        private sealed class ThrowingStore : IMediaSfuKeyValueStore
        {
            public string Get(string key) => throw new InvalidOperationException("storage unavailable");

            public void Set(string key, string value) => throw new InvalidOperationException("storage unavailable");

            public void Remove(string key) => throw new InvalidOperationException("storage unavailable");
        }
    }
}
