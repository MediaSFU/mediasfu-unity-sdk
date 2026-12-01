using System.Collections.Generic;
using MediaSFU.Unity.Json;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    /// <summary>Breakout rooms v2: server timer, validation with the server's reasons, room positions.</summary>
    public sealed class MediaSfuBreakoutV2Tests
    {
        private const string Secret = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";

        [Test]
        public void ValidationGivesTheServersReasons()
        {
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(), null, false), Is.EqualTo("Add at least one breakout room"));
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new[] { "ann" }, new string[0]), null, false), Is.EqualTo("Room 2 is empty"));
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new[] { "ann", "bo", "cy" }), 2, false), Is.EqualTo("Room 1 has more than 2 participants"));
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new[] { "ann", " " }), null, false), Is.EqualTo("Room 1 has a participant without a valid name"));
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new[] { "ann", "ann" }), null, false), Is.EqualTo("ann is listed twice in Room 1"));
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new[] { "ann" }, new[] { "bo" }, new[] { "ann" }), null, false), Is.EqualTo("ann is in both Room 1 and Room 3"));
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new[] { "ann" }, new[] { "bo" }), null, false), Is.Null);
        }

        [Test]
        public void AnEditOfRunningRoomsMayLeaveARoomEmpty()
        {
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new[] { "ann" }, new string[0]), null, true), Is.Null);
            Assert.That(MediaSfuClient.ValidateBreakoutRooms(Rooms(new string[0], new string[0]), null, true), Is.Null);
        }

        [Test]
        public void TheDeadlineIsCorrectedForThisDevicesClock()
        {
            // The server's clock is 5 s ahead of this device: the deadline moves 5 s earlier here.
            Assert.That(MediaSfuClient.ToLocalBreakoutDeadline(1_764_300_600_000, 1_764_300_005_000, 1_764_300_000_000), Is.EqualTo((long?)1_764_300_595_000));
            Assert.That(MediaSfuClient.ToLocalBreakoutDeadline(1_764_300_600_000, null, 1), Is.EqualTo((long?)1_764_300_600_000));
            Assert.That(MediaSfuClient.ToLocalBreakoutDeadline(null, 1, 1), Is.Null);
        }

        [Test]
        public void EpochMillisecondsParseBeyondTheIntRange()
        {
            using var document = JsonDocument.Parse("{\"endsAt\":1764300600000,\"asText\":\"1764300600000\",\"real\":1764300600000.0}");
            Assert.That(MediaSfuClient.TryGetLong(document.RootElement, "endsAt"), Is.EqualTo((long?)1764300600000L));
            Assert.That(MediaSfuClient.TryGetLong(document.RootElement, "asText"), Is.EqualTo((long?)1764300600000L));
            Assert.That(MediaSfuClient.TryGetLong(document.RootElement, "real"), Is.EqualTo((long?)1764300600000L));
            Assert.That(MediaSfuClient.TryGetLong(document.RootElement, "missing"), Is.Null);
        }

        [Test]
        public void ABroadcastWithATimerSetsTheDeadlineAndRaisesTheEvent()
        {
            using var client = HostClient();
            var timers = new List<MediaSfuBreakoutTimerEvent>();
            client.BreakoutTimerChanged += timers.Add;
            var now = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();

            client.ReceiveSocketEventForTesting(
                "breakoutRoomUpdated",
                "{\"status\":\"started\",\"breakoutRooms\":[[{\"name\":\"ann\",\"breakRoom\":0}],[{\"name\":\"bo\",\"breakRoom\":1}]]," +
                "\"endsAt\":" + (now + 600000) + ",\"serverNow\":" + now + ",\"timerSeconds\":600,\"hostBreakoutRoom\":1}");

            var breakout = client.CurrentRoom.Breakout;
            Assert.That(breakout.Started, Is.True);
            Assert.That(breakout.Rooms, Has.Count.EqualTo(2));
            Assert.That(breakout.Rooms[1][0].DisplayName, Is.EqualTo("bo"));
            Assert.That(breakout.TimerSeconds, Is.EqualTo((int?)600));
            Assert.That(breakout.EndsAtEpochMs.HasValue, Is.True);
            Assert.That(breakout.HostBreakoutRoom, Is.EqualTo(1));
            Assert.That(timers, Has.Count.EqualTo(1));
            Assert.That(timers[0].RemainingMs.Value, Is.GreaterThan(590000));
        }

        [Test]
        public void ATimerOnlyUpdateChangesNothingButTheTimer()
        {
            using var client = HostClient();
            var now = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            client.ReceiveSocketEventForTesting(
                "breakoutRoomUpdated",
                "{\"status\":\"started\",\"breakoutRooms\":[[{\"name\":\"ann\",\"breakRoom\":0}]]}");

            client.ReceiveSocketEventForTesting(
                "breakoutRoomUpdated",
                "{\"timerOnly\":true,\"endsAt\":" + (now + 120000) + ",\"serverNow\":" + now + ",\"timerSeconds\":120}");

            Assert.That(client.CurrentRoom.Breakout.Rooms, Has.Count.EqualTo(1));
            Assert.That(client.CurrentRoom.Breakout.TimerSeconds, Is.EqualTo((int?)120));
        }

        [Test]
        public void TheEndByTheTimerSaysTimeIsUpAndClearsTheTimer()
        {
            using var client = HostClient();
            var timers = new List<MediaSfuBreakoutTimerEvent>();
            var now = System.DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            client.ReceiveSocketEventForTesting(
                "breakoutRoomUpdated",
                "{\"status\":\"started\",\"breakoutRooms\":[[{\"name\":\"ann\",\"breakRoom\":0}]],\"endsAt\":" + (now + 60000) +
                ",\"serverNow\":" + now + ",\"timerSeconds\":60}");
            client.BreakoutTimerChanged += timers.Add;

            client.ReceiveSocketEventForTesting("breakoutRoomUpdated", "{\"status\":\"ended\",\"endReason\":\"timer\",\"breakoutRooms\":[]}");

            var breakout = client.CurrentRoom.Breakout;
            Assert.That(breakout.Ended, Is.True);
            Assert.That(breakout.EndReason, Is.EqualTo("timer"));
            Assert.That(breakout.EndsAtEpochMs, Is.Null);
            Assert.That(timers, Has.Count.EqualTo(1));
            Assert.That(timers[0].Message, Is.EqualTo("Breakout rooms have ended: time is up"));
        }

        [Test]
        public void ARoomUpdateForTheHostKeepsTheRoomsAndMovesTheHost()
        {
            using var client = HostClient();
            client.ReceiveSocketEventForTesting(
                "breakoutRoomUpdated",
                "{\"status\":\"started\",\"breakoutRooms\":[[{\"name\":\"ann\",\"breakRoom\":0}],[{\"name\":\"bo\",\"breakRoom\":1}]]}");

            client.ReceiveSocketEventForTesting("breakoutRoomUpdated", "{\"forHost\":true,\"newRoom\":0}");

            Assert.That(client.CurrentRoom.Breakout.HostNewRoom, Is.EqualTo(0));
            Assert.That(client.CurrentRoom.Breakout.Rooms, Has.Count.EqualTo(2));
        }

        [Test]
        public void ATimerRequestNeedsRunningRoomsAndExactlyOneChange()
        {
            using var client = HostClient();

            var notRunning = client.UpdateBreakoutTimerAsync(new MediaSfuBreakoutTimerRequest { AddSeconds = 60 }).GetAwaiter().GetResult();
            Assert.That(notRunning.Success, Is.False);

            client.ReceiveSocketEventForTesting("breakoutRoomUpdated", "{\"status\":\"started\",\"breakoutRooms\":[[{\"name\":\"ann\",\"breakRoom\":0}]]}");
            var twoChanges = client.UpdateBreakoutTimerAsync(new MediaSfuBreakoutTimerRequest { AddSeconds = 60, Clear = true }).GetAwaiter().GetResult();
            Assert.That(twoChanges.Success, Is.False);
            Assert.That(twoChanges.Error, Does.Contain("exactly one"));
        }

        [Test]
        public void StartRefusesAnEmptyRoomWithTheServersReason()
        {
            using var client = HostClient();

            var result = client.StartOrUpdateBreakoutRoomsAsync(
                    new MediaSfuBreakoutRoomsRequest
                    {
                        Rooms = new List<List<MediaSfuBreakoutParticipant>>
                        {
                            new List<MediaSfuBreakoutParticipant> { new MediaSfuBreakoutParticipant { DisplayName = "ann" } },
                            new List<MediaSfuBreakoutParticipant>()
                        },
                        DurationSeconds = 600
                    })
                .GetAwaiter()
                .GetResult();

            Assert.That(result.Success, Is.False);
            Assert.That(result.Error, Is.EqualTo("Room 2 is empty"));
        }

        private static MediaSfuClient HostClient()
        {
            var client = new MediaSfuClient(new MediaSfuClientOptions { BaseUrl = "https://rooms.example.test" }, new NoNetwork());
            client.UseRoomForTesting(
                new MediaSfuRoom
                {
                    RoomName = "s1234567",
                    Secret = Secret,
                    Participants = new List<MediaSfuParticipant>
                    {
                        new MediaSfuParticipant { ParticipantId = "host", DisplayName = "host", Role = MediaSfuParticipantRole.Host, IsLocal = true }
                    }
                },
                "host",
                "2");
            return client;
        }

        private static List<List<MediaSfuBreakoutParticipant>> Rooms(params string[][] rooms)
        {
            var list = new List<List<MediaSfuBreakoutParticipant>>();
            foreach (var names in rooms)
            {
                var room = new List<MediaSfuBreakoutParticipant>();
                foreach (var name in names)
                {
                    room.Add(new MediaSfuBreakoutParticipant { DisplayName = name });
                }

                list.Add(room);
            }

            return list;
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
