using System.Collections.Generic;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    /// <summary>Webinar panelists, consumer backup preference, screen audio, audio levels and request-list events.</summary>
    public sealed class MediaSfuPanelistsAndEventsTests
    {
        private const string Secret = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

        // ---- panelists

        [Test]
        public void PanelistBroadcastsUpdateTheRoomAndRaiseOneEvent()
        {
            using var client = NewClient("ann", "0");
            var changes = new List<MediaSfuPanelistsEvent>();
            client.PanelistsChanged += changes.Add;

            client.ReceiveSocketEventForTesting("panelistsUpdated", "{\"panelists\":[{\"id\":\"p1\",\"name\":\"ann\"},{\"id\":\"p2\",\"name\":\"bo\"}]}");
            client.ReceiveSocketEventForTesting("panelistsUpdated", "{\"panelists\":[{\"id\":\"p1\",\"name\":\"ann\"},{\"id\":\"p2\",\"name\":\"bo\"}]}");
            client.ReceiveSocketEventForTesting(
                "panelistFocusChanged",
                "{\"focusEnabled\":true,\"muteOthersMic\":true,\"muteOthersCamera\":false,\"panelists\":[{\"id\":\"p1\",\"name\":\"ann\"}]}");

            Assert.That(changes, Has.Count.EqualTo(2), "the repeated list is not a change");
            Assert.That(client.CurrentRoom.Panelists, Has.Count.EqualTo(1));
            Assert.That(client.CurrentRoom.PanelistsFocused, Is.True);
            Assert.That(client.CurrentRoom.PanelistsMuteOthersMic, Is.True);
            Assert.That(changes[1].Focused, Is.True);
        }

        [Test]
        public void PanelistNoticesUseTheServerMessageOrTheDefault()
        {
            using var client = NewClient("ann", "0");
            var notices = new List<MediaSfuPanelistNoticeEvent>();
            client.PanelistNotice += notices.Add;

            client.ReceiveSocketEventForTesting("addedAsPanelist", "{}");
            client.ReceiveSocketEventForTesting("removedFromPanelists", "{\"message\":\"Thanks for presenting\"}");
            client.ReceiveSocketEventForTesting("controlMedia", "{\"type\":\"video\",\"action\":\"mute\",\"reason\":\"Focus mode\"}");

            Assert.That(notices, Has.Count.EqualTo(3));
            Assert.That(notices[0].Message, Is.EqualTo("You have been added as a panelist"));
            Assert.That(notices[1].Message, Is.EqualTo("Thanks for presenting"));
            Assert.That(notices[2].Kind, Is.EqualTo("media-muted"));
            Assert.That(notices[2].Message, Is.EqualTo("Your camera has been muted. Focus mode"));
        }

        [Test]
        public void OnlyTheHostManagesPanelistsAndTheLimitHolds()
        {
            using var guest = NewClient("ann", "0");
            var refused = guest.AddPanelistAsync(new MediaSfuPanelist { Id = "p2", Name = "bo" }).GetAwaiter().GetResult();
            Assert.That(refused.Success, Is.False);
            Assert.That(refused.Error, Is.EqualTo("Only the host can manage panelists."));

            using var host = NewClient("host", "2");
            host.ReceiveSocketEventForTesting("panelistsUpdated", "{\"panelists\":[{\"id\":\"p1\",\"name\":\"ann\"}]}");
            var duplicate = host.AddPanelistAsync(new MediaSfuPanelist { Id = "p1", Name = "ann" }).GetAwaiter().GetResult();
            Assert.That(duplicate.Error, Is.EqualTo("ann is already a panelist."));
            var full = host.AddPanelistAsync(new MediaSfuPanelist { Id = "p2", Name = "bo" }, maxPanelists: 1).GetAwaiter().GetResult();
            Assert.That(full.Error, Is.EqualTo("Maximum of 1 panelists allowed."));
        }

        // ---- consumer backup preference (spec §2)

        [Test]
        public void TheBackupMapReadsFlatOrNestedAndLeavesOutSelfMappings()
        {
            var flat = MediaSfuClient.ParseConsumerBackupMap("{\"sc00901\":\"sc00902\",\"sc00903\":\"sc00903\"}");
            var nested = MediaSfuClient.ParseConsumerBackupMap("{\"data\":{\"sc00901\":\"sc00902\"}}");

            Assert.That(flat, Has.Count.EqualTo(1));
            Assert.That(flat["sc00901"], Is.EqualTo("sc00902"));
            Assert.That(nested["SC00901"], Is.EqualTo("sc00902"));
            Assert.That(MediaSfuClient.ParseConsumerBackupMap("not json"), Is.Empty);
        }

        [Test]
        public void ABusyNodeWaitsOnlyWhenItsBackupIsConnected()
        {
            var map = new Dictionary<string, string> { ["sc00901"] = "sc00902" };

            Assert.That(MediaSfuClient.ConsumerBackupPreferDelayMs("sc00901", map, new List<string> { "sc00902" }, false), Is.EqualTo(1500));
            Assert.That(MediaSfuClient.ConsumerBackupPreferDelayMs("sc00901", map, new List<string>(), false), Is.EqualTo(0));
            Assert.That(MediaSfuClient.ConsumerBackupPreferDelayMs("sc00902", map, new List<string> { "sc00902" }, false), Is.EqualTo(0));
            Assert.That(MediaSfuClient.ConsumerBackupPreferDelayMs("sc00901", map, new List<string> { "sc00902" }, true), Is.EqualTo(0), "translation is never held");
        }

        [Test]
        public void UpdateConsumingDomainsReadsTheAltDomainsWireKey()
        {
            using var client = NewClient("ann", "0");

            client.ReceiveSocketEventForTesting(
                "updateConsumingDomains",
                "{\"domains\":[\"sc00901\"],\"alt_domains\":{\"sc00901\":\"sc00902\"}}");

            Assert.That(client.CurrentRoom.ConsumingDomains.HasAltDomains, Is.True);
            Assert.That(client.CurrentRoom.ConsumingDomains.AltDomainsJson, Does.Contain("sc00902"));
        }

        // ---- screen audio (spec §1, listener)

        [Test]
        public void ScreenAudioIsAnAudioTrackOfTheSharerAndNeverTheirMicrophone()
        {
            using var client = NewClient("ann", "0");
            client.ReceiveSocketEventForTesting(
                "allMembers",
                "{\"members\":[{\"name\":\"ann\",\"id\":\"a\"},{\"name\":\"bo\",\"id\":\"b\",\"ScreenOn\":true,\"ScreenID\":\"scr1\",\"ScreenAudioID\":\"sa1\"}]}");
            var bo = client.CurrentRoom.Participants.Find(p => p.DisplayName == "bo");

            Assert.That(bo, Is.Not.Null);
            Assert.That(bo.ScreenAudioTrackId, Is.EqualTo("sa1"));
            Assert.That(bo.AudioTrackId, Is.Empty);
            Assert.That(bo.AudioOn, Is.False);
        }

        // ---- audio levels and active speaker

        [Test]
        public void TheInboundAudioLevelIsReadFromTheStatsReport()
        {
            const string array = "[{\"type\":\"transport\"},{\"type\":\"inbound-rtp\",\"kind\":\"audio\",\"audioLevel\":0.42}]";
            const string keyed = "{\"RTCInboundRTPAudioStream_1\":{\"type\":\"inbound-rtp\",\"kind\":\"audio\",\"audioLevel\":0.1}}";
            const string video = "[{\"type\":\"inbound-rtp\",\"kind\":\"video\",\"framesDecoded\":3}]";

            Assert.That(MediaSfuClient.TryParseInboundAudioLevel(array, out var a), Is.True);
            Assert.That(a, Is.EqualTo(0.42f));
            Assert.That(MediaSfuClient.TryParseInboundAudioLevel(keyed, out var k), Is.True);
            Assert.That(k, Is.EqualTo(0.1f));
            Assert.That(MediaSfuClient.TryParseInboundAudioLevel(video, out _), Is.False);
            Assert.That(MediaSfuClient.TryParseInboundAudioLevel("", out _), Is.False);
        }

        [Test]
        public void TheActiveSpeakerIsTheLoudestRemoteMicrophoneAboveTheNoiseFloor()
        {
            using var client = NewClient("ann", "0");
            client.ReceiveSocketEventForTesting(
                "allMembers",
                "{\"members\":[{\"name\":\"ann\",\"audioID\":\"m0\"},{\"name\":\"bo\",\"audioID\":\"m1\"},{\"name\":\"cy\",\"audioID\":\"m2\",\"ScreenAudioID\":\"sa2\"}]}");
            var speakers = new List<MediaSfuActiveSpeakerEvent>();
            client.ActiveSpeakerChanged += speakers.Add;

            client.ReportAudioLevels(
                new[]
                {
                    new KeyValuePair<string, float>("m0", 0.9f),
                    new KeyValuePair<string, float>("m1", 0.3f),
                    new KeyValuePair<string, float>("m2", 0.01f),
                    new KeyValuePair<string, float>("sa2", 1.0f)
                });

            Assert.That(client.ActiveSpeakerName, Is.EqualTo("bo"), "own mic, screen audio and silence never count");
            Assert.That(speakers, Has.Count.EqualTo(1));

            client.ReportAudioLevel("m1", 0.0f);
            Assert.That(client.ActiveSpeakerName, Is.Empty);
            Assert.That(speakers, Has.Count.EqualTo(2));
            Assert.That(speakers[1].PreviousParticipantName, Is.EqualTo("bo"));
        }

        // ---- room requests and waiting room

        [Test]
        public void RequestListChangesNameWhatWasAddedAndRemoved()
        {
            var a = new MediaSfuRoomRequest { RequestId = "1", Icon = "fa-microphone", UserName = "bo" };
            var b = new MediaSfuRoomRequest { RequestId = "2", Icon = "fa-video", UserName = "cy" };

            var change = MediaSfuClient.DiffRoomRequests(new List<MediaSfuRoomRequest> { a }, new List<MediaSfuRoomRequest> { b });

            Assert.That(change.Added, Has.Count.EqualTo(1));
            Assert.That(change.Added[0].UserName, Is.EqualTo("cy"));
            Assert.That(change.Removed[0].UserName, Is.EqualTo("bo"));
            Assert.That(change.Requests, Has.Count.EqualTo(1));
            Assert.That(MediaSfuClient.DiffRoomRequests(new List<MediaSfuRoomRequest> { a }, new List<MediaSfuRoomRequest> { a }), Is.Null);
        }

        [Test]
        public void ARequestFromTheServerRaisesRoomRequestsChanged()
        {
            using var client = NewClient("host", "2");
            var changes = new List<MediaSfuRoomRequestsChangedEvent>();
            client.RoomRequestsChanged += changes.Add;

            client.ReceiveSocketEventForTesting(
                "participantRequested",
                "{\"userRequest\":{\"id\":\"bo\",\"name\":\"bo\",\"icon\":\"fa-microphone\",\"username\":\"bo\"}}");

            Assert.That(changes, Has.Count.EqualTo(1));
            Assert.That(changes[0].Added, Has.Count.EqualTo(1));
        }

        [Test]
        public void TheHeadlessSnapshotCarriesTheNewState()
        {
            using var client = NewClient("ann", "0");
            client.ReceiveSocketEventForTesting("panelistsUpdated", "{\"panelists\":[{\"id\":\"p1\",\"name\":\"ann\"}]}");
            using var controller = new MediaSfuHeadlessController(client);

            var snapshot = controller.CaptureSnapshot();

            Assert.That(snapshot.Panelists, Has.Count.EqualTo(1));
            Assert.That(snapshot.SessionReplaced, Is.False);
            Assert.That(snapshot.ActiveSpeakerName, Is.Empty);
            Assert.That(snapshot.BreakoutEndsAtEpochMs, Is.Null);
        }

        private static MediaSfuClient NewClient(string user, string level)
        {
            var client = new MediaSfuClient(new MediaSfuClientOptions { BaseUrl = "https://rooms.example.test" }, new NoNetwork());
            client.UseRoomForTesting(
                new MediaSfuRoom
                {
                    RoomName = "s1234567",
                    Secret = Secret,
                    Participants = new List<MediaSfuParticipant>
                    {
                        new MediaSfuParticipant
                        {
                            ParticipantId = user,
                            DisplayName = user,
                            Role = level == "2" ? MediaSfuParticipantRole.Host : MediaSfuParticipantRole.Participant,
                            IsLocal = true
                        }
                    }
                },
                user,
                level);
            return client;
        }

        private sealed class NoNetwork : System.Net.Http.HttpMessageHandler
        {
            protected override System.Threading.Tasks.Task<System.Net.Http.HttpResponseMessage> SendAsync(
                System.Net.Http.HttpRequestMessage request,
                System.Threading.CancellationToken cancellationToken)
            {
                throw new System.InvalidOperationException("no network in tests");
            }
        }
    }
}
