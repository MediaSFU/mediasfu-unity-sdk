using System.Collections.Generic;
using System.Net;
using System.Net.Http;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    /// <summary>Sign assist on room create (sign-assist-developer-v1, Dec 2026).</summary>
    public sealed class MediaSfuSignAssistTests
    {
        [Test]
        public void SignAssistIsTrueWhenNothingIsSetAndOtherwiseOnlyTheSetFields()
        {
            Assert.That(MediaSfuClient.BuildSignAssistValue(new MediaSfuSignAssistOptions()), Is.EqualTo(true));

            var value = (Dictionary<string, object>)MediaSfuClient.BuildSignAssistValue(new MediaSfuSignAssistOptions
            {
                Signers = new List<string> { "host01", "ann" },
                Avatar = false,
                Required = false
            });
            Assert.That(value.Keys, Is.EquivalentTo(new[] { "signers", "avatar", "required" }));
            Assert.That(value["signers"], Is.EqualTo(new List<string> { "host01", "ann" }));
            Assert.That(value["avatar"], Is.EqualTo(false));
        }

        [Test]
        public void CreateSendsSignAssistAndReadsTheAnswerBlock()
        {
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(Json(HttpStatusCode.Created,
                "{\"roomName\":\"s123abc\",\"secret\":\"x\",\"link\":\"https://media.example.test\"," +
                "\"signAssist\":{\"state\":\"joining\",\"member\":\"capsign\",\"ratePerMinuteUsd\":0.22,\"maxMinutes\":60," +
                "\"avatar\":true,\"signers\":[\"host01\"],\"voice\":false}}"));
            var client = NewClient(handler);

            var result = client.CreateRoomAsync(new MediaSfuCreateRoomRequest
            {
                UserName = "host01",
                SignAssist = new MediaSfuSignAssistOptions()
            }).GetAwaiter().GetResult();

            Assert.That(result.Success, Is.True, result.Error);
            StringAssert.Contains("\"signAssist\":true", handler.Bodies[0]);
            Assert.That(result.Value.SignAssist.State, Is.EqualTo("joining"));
            Assert.That(result.Value.SignAssist.RatePerMinuteUsd, Is.EqualTo(0.22).Within(1e-9));
            Assert.That(result.Value.SignAssist.Signers, Is.EqualTo(new List<string> { "host01" }));
        }

        [Test]
        public void CreateWithoutSignAssistSendsNothingAndHasNoBlock()
        {
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(Json(HttpStatusCode.Created, "{\"roomName\":\"s123abc\",\"secret\":\"x\",\"link\":\"https://media.example.test\"}"));

            var result = NewClient(handler).CreateRoomAsync(new MediaSfuCreateRoomRequest { UserName = "host01" }).GetAwaiter().GetResult();

            Assert.That(result.Success, Is.True, result.Error);
            StringAssert.DoesNotContain("signAssist", handler.Bodies[0]);
            Assert.That(result.Value.SignAssist, Is.Null);
        }

        [Test]
        public void ARefusedCreateKeepsTheServerCodeAndStatus()
        {
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(Json((HttpStatusCode)402,
                "{\"error\":\"Not enough sign credit.\",\"code\":\"SIGN_CREDITS_REQUIRED\"}"));

            var result = NewClient(handler).CreateRoomAsync(new MediaSfuCreateRoomRequest
            {
                UserName = "host01",
                SignAssist = new MediaSfuSignAssistOptions()
            }).GetAwaiter().GetResult();

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("Not enough sign credit."));
            Assert.That(result.Code, Is.EqualTo("SIGN_CREDITS_REQUIRED"));
            Assert.That(result.HttpStatus, Is.EqualTo(402));
            Assert.That(result.Raw["code"], Is.EqualTo("SIGN_CREDITS_REQUIRED"));
        }

        // ---- extras in, raw out (mediasfu-request-extra-v1)

        [Test]
        public void CreateSendsExtraWithoutOverridingTypedOrProtectedFieldsAndKeepsTheWholeReply()
        {
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(Json(HttpStatusCode.Created,
                "{\"roomName\":\"s123abc\",\"secret\":\"x\",\"link\":\"https://media.example.test\",\"futureReply\":{\"nested\":[1,2]}}"));

            var result = NewClient(handler).CreateRoomAsync(new MediaSfuCreateRoomRequest
            {
                UserName = "host01",
                Capacity = 4,
                Extra = new Dictionary<string, object>
                {
                    ["futureFlag"] = "on",
                    ["capacity"] = 99,
                    ["action"] = "join",
                    ["userName"] = "mallory",
                    ["apiKey"] = "x"
                }
            }).GetAwaiter().GetResult();

            Assert.That(result.Success, Is.True, result.Error);
            StringAssert.Contains("\"futureFlag\":\"on\"", handler.Bodies[0]);
            StringAssert.Contains("\"capacity\":4", handler.Bodies[0]);
            StringAssert.Contains("\"action\":\"create\"", handler.Bodies[0]);
            StringAssert.Contains("\"userName\":\"host01\"", handler.Bodies[0]);
            StringAssert.DoesNotContain("mallory", handler.Bodies[0]);
            StringAssert.DoesNotContain("apiKey", handler.Bodies[0]);
            var future = (Dictionary<string, object>)result.Raw["futureReply"];
            Assert.That(((List<object>)future["nested"]).Count, Is.EqualTo(2));
        }

        [Test]
        public void JoinSendsExtraAndARefusalKeepsCodeStatusAndRaw()
        {
            var handler = new FakeRoomsHandler();
            handler.Responses.Enqueue(Json((HttpStatusCode)403,
                "{\"error\":\"Room is locked\",\"code\":\"ROOM_LOCKED\",\"futureHint\":\"ask the host\"}"));

            var result = NewClient(handler).JoinRoomAsync(new MediaSfuJoinRoomRequest
            {
                MeetingId = "s123abc",
                UserName = "guest1",
                Extra = new Dictionary<string, object> { ["futureFlag"] = 1, ["meetingID"] = "other" }
            }).GetAwaiter().GetResult();

            StringAssert.Contains("\"futureFlag\":1", handler.Bodies[0]);
            StringAssert.Contains("\"meetingID\":\"s123abc\"", handler.Bodies[0]);
            StringAssert.DoesNotContain("other", handler.Bodies[0]);
            Assert.That(result.Success, Is.False);
            Assert.That(result.Code, Is.EqualTo("ROOM_LOCKED"));
            Assert.That(result.HttpStatus, Is.EqualTo(403));
            Assert.That(result.Raw["futureHint"], Is.EqualTo("ask the host"));
        }

        [Test]
        public void ExtraFillsOnlyUnsentFieldsAndNonJsonRepliesHaveNoRaw()
        {
            var payload = MediaSfuClient.WithExtra(
                new Dictionary<string, object> { ["action"] = "create", ["capacity"] = 4, ["region"] = null },
                new Dictionary<string, object> { ["region"] = "europe", ["capacity"] = 9, ["extra"] = 1 });
            Assert.That(payload["region"], Is.EqualTo("europe"));
            Assert.That(payload["capacity"], Is.EqualTo(4));
            Assert.That(payload.ContainsKey("extra"), Is.False);
            Assert.That(MediaSfuClient.TryParseRawReply("<html>Bad gateway</html>"), Is.Null);
            Assert.That(MediaSfuClient.TryParseRawReply(string.Empty), Is.Null);
        }

        private static MediaSfuClient NewClient(HttpMessageHandler handler)
        {
            var options = new MediaSfuClientOptions
            {
                BaseUrl = "https://rooms.example.test",
                RejoinCredentialStore = new MediaSfuMemoryKeyValueStore()
            };
            return new MediaSfuClient(options, handler);
        }

        private static HttpResponseMessage Json(HttpStatusCode status, string body)
        {
            return new HttpResponseMessage(status) { Content = new StringContent(body, Encoding.UTF8, "application/json") };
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
    }
}
