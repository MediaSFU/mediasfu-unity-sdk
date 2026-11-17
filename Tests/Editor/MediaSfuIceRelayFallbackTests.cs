using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using MediaSFU.Unity.Json;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    public sealed class MediaSfuIceRelayFallbackTests
    {
        private const string Servers =
            "[{\"urls\":[\"turns:turn-ca.mediasfu.com:443?transport=tcp\"],\"username\":\"1:x\",\"credential\":\"c\"}]";

        [Test]
        public void ReadsTheRelayOfferBesideParamsOnly()
        {
            var beside = MediaSfuIceRelayOffer.FromTransportAcknowledgment(
                "[{\"params\":{\"id\":\"t1\"},\"iceServers\":" + Servers + ",\"iceRelayMode\":\"fallback\",\"iceRelayAfterMs\":8000}]");
            Assert.That(beside.HasIceServers, Is.True);
            Assert.That(beside.IceRelayMode, Is.EqualTo("fallback"));
            Assert.That(beside.IceRelayAfterMs, Is.EqualTo(8000));
            Assert.That(beside.CreatesTransportWithRelay, Is.False);

            var inside = MediaSfuIceRelayOffer.FromTransportAcknowledgment(
                "{\"params\":{\"id\":\"t1\",\"iceServers\":" + Servers + ",\"iceRelayMode\":\"always\"}}");
            Assert.That(inside.HasIceServers, Is.False);
            Assert.That(inside.CreatesTransportWithRelay, Is.False);

            var older = MediaSfuIceRelayOffer.FromTransportAcknowledgment("{\"params\":{\"id\":\"t1\"}}");
            Assert.That(older.HasIceServers, Is.False);
            Assert.That(older.IceRelayMode, Is.Empty);
        }

        [Test]
        public void AddsTheRelayAtCreationOnlyInAlwaysMode()
        {
            Assert.That(
                MediaSfuIceRelayOffer.FromTransportAcknowledgment(
                    "{\"params\":{},\"iceServers\":" + Servers + ",\"iceRelayMode\":\"always\"}").CreatesTransportWithRelay,
                Is.True);
            Assert.That(
                MediaSfuIceRelayOffer.FromTransportAcknowledgment(
                    "{\"params\":{},\"iceServers\":[],\"iceRelayMode\":\"always\"}").CreatesTransportWithRelay,
                Is.False);
        }

        [Test]
        public void TheRelayOfferNeverTravelsInsideTheTransportPayload()
        {
            var transport = new MediaSfuWebRtcTransport
            {
                Id = "t1",
                IceRelayOffer = new MediaSfuIceRelayOffer { IceServersJson = Servers, IceRelayMode = "always" },
                IceRelaySignalling = new MediaSfuIceRelaySignalling()
            };

            var json = JsonSerializer.Serialize(
                transport,
                new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase });

            Assert.That(json, Does.Contain("\"id\":\"t1\""));
            Assert.That(json.Contains("turn-ca"), Is.False);
            Assert.That(json.Contains("iceRelay"), Is.False);
        }

        [Test]
        public void DoesNothingWhenIceConnectsInTime()
        {
            var fixture = new Fixture(Offer("fallback"));
            fixture.Control.StateAt = ms => ms < 3000 ? "connecting" : "connected";

            fixture.Run();

            Assert.That(fixture.Signalling.Restarts, Has.Count.EqualTo(0));
            Assert.That(fixture.Signalling.Reports, Has.Count.EqualTo(0));
            Assert.That(fixture.Blocked, Is.EqualTo(0));
        }

        [Test]
        public void RestartsIceOnceWithTheRelayAfterEightSecondsThenReportsTheRelayCandidate()
        {
            var fixture = new Fixture(Offer("fallback", 8000));
            fixture.Control.StateAt = _ => "connecting";
            fixture.Control.StateAfterRestart = sinceRestartMs => sinceRestartMs < 1500 ? "connecting" : "connected";
            fixture.Signalling.Answers.Enqueue("[{\"iceParameters\":{\"usernameFragment\":\"n\"},\"iceServers\":" + Servers + "}]");

            fixture.Run();

            Assert.That(fixture.Signalling.Restarts, Has.Count.EqualTo(1));
            var restart = fixture.Signalling.Restarts[0];
            Assert.That(restart.AtMs, Is.GreaterThanOrEqualTo(8000));
            Assert.That(restart.AtMs < 8300, Is.True, "restart asked at " + restart.AtMs + " ms");
            Assert.That(restart.Payload["transportId"], Is.EqualTo("t1"));
            Assert.That(restart.Payload["relay"], Is.EqualTo(true));
            // Offered servers first (before the server is asked), then the fresh ones from the restart answer.
            Assert.That(fixture.Control.UpdatedIceServers, Has.Count.EqualTo(2));
            Assert.That(fixture.Control.UpdatedIceServers[0], Is.EqualTo(Servers));
            Assert.That(fixture.Control.UpdatedIceServersAtMs[0] <= restart.AtMs, Is.True);
            Assert.That(fixture.Control.UpdatedIceServers[1].Contains("turn-ca.mediasfu.com"), Is.True);
            Assert.That(fixture.Control.RestartedIceParameters, Has.Count.EqualTo(1));
            Assert.That(fixture.Control.RestartedIceParameters[0], Is.EqualTo("{\"usernameFragment\":\"n\"}"));

            Assert.That(fixture.Signalling.Reports, Has.Count.EqualTo(1));
            var report = fixture.Signalling.Reports[0];
            Assert.That(report["phase"], Is.EqualTo("connected"));
            Assert.That(report["direction"], Is.EqualTo("send"));
            Assert.That(report["transportId"], Is.EqualTo("t1"));
            Assert.That(report["candidateType"], Is.EqualTo("relay"));
            Assert.That(report["relayProtocol"], Is.EqualTo("tls"));
            Assert.That(fixture.Blocked, Is.EqualTo(0));
        }

        [Test]
        public void TellsTheUserTheNetworkIsBlockingWhenTheRelayRestartDoesNotConnect()
        {
            var fixture = new Fixture(Offer("fallback"), MediaSfuTransportDirection.Receive);
            fixture.Control.StateAt = _ => "connecting";
            fixture.Control.StateAfterRestart = _ => "connecting";
            fixture.Signalling.Answers.Enqueue("{\"iceParameters\":{},\"iceServers\":" + Servers + "}");

            fixture.Run();

            Assert.That(fixture.Blocked, Is.EqualTo(1));
            Assert.That(string.Join(",", fixture.Signalling.Reports.Select(r => r["phase"])), Is.EqualTo("blocked"));
            Assert.That(fixture.Signalling.Reports[0]["direction"], Is.EqualTo("recv"));
            Assert.That(fixture.Clock.NowMs >= 8000 + 12000, Is.True, "blocked at " + fixture.Clock.NowMs + " ms");
        }

        [Test]
        public void RetriesOnceWhenTheServerThrottlesARestart()
        {
            var fixture = new Fixture(Offer("fallback"));
            fixture.Control.StateAt = _ => "connecting";
            fixture.Control.StateAfterRestart = _ => "connected";
            fixture.Signalling.Answers.Enqueue("{\"error\":\"Recovery already attempted; retry later\"}");
            fixture.Signalling.Answers.Enqueue("{\"iceParameters\":{\"usernameFragment\":\"n\"}}");

            fixture.Run();

            Assert.That(fixture.Signalling.Restarts, Has.Count.EqualTo(2));
            Assert.That(
                fixture.Signalling.Restarts[1].AtMs - fixture.Signalling.Restarts[0].AtMs,
                Is.GreaterThanOrEqualTo(2100));
            // No servers in the restart answer: the offer's servers, applied before the ask, stay in use.
            Assert.That(fixture.Control.UpdatedIceServers, Has.Count.EqualTo(1));
            Assert.That(fixture.Control.UpdatedIceServers[0], Is.EqualTo(Servers));
            Assert.That(fixture.Control.RestartedIceParameters, Has.Count.EqualTo(1));
            Assert.That(fixture.Blocked, Is.EqualTo(0));
        }

        [Test]
        public void WithoutARelayOfferStillSaysTheNetworkIsBlocking()
        {
            var fixture = new Fixture(new MediaSfuIceRelayOffer());
            fixture.Control.StateAt = _ => "new";
            fixture.Clock.OnDelay = () => fixture.Watcher?.NotifyTransportConnect();

            fixture.Run();

            Assert.That(fixture.Signalling.Restarts, Has.Count.EqualTo(0));
            Assert.That(fixture.Blocked, Is.EqualTo(1));
            Assert.That(
                string.Join(",", fixture.Signalling.Reports.Select(r => r["phase"])),
                Is.EqualTo("unavailable,blocked"));
        }

        [Test]
        public void AnEngineThatRefusesTheRelayServersNeverAsksTheServerToRestart()
        {
            var fixture = new Fixture(Offer("fallback"));
            fixture.Control.StateAt = _ => "connecting";
            fixture.Control.RefuseIceServers = true;

            fixture.Run();

            Assert.That(fixture.Signalling.Restarts, Has.Count.EqualTo(0));
            Assert.That(fixture.Control.RestartedIceParameters, Has.Count.EqualTo(0));
            Assert.That(fixture.Blocked, Is.EqualTo(1));
            Assert.That(
                string.Join(",", fixture.Signalling.Reports.Select(r => r["phase"])),
                Is.EqualTo("unavailable,blocked"));
        }

        [Test]
        public void EnginesWithoutIceStateKeepThePreviousBehaviour()
        {
            var fixture = new Fixture(Offer("fallback"));
            fixture.Control.StateAt = _ => null;

            fixture.Run();

            Assert.That(fixture.Signalling.Restarts, Has.Count.EqualTo(0));
            Assert.That(fixture.Signalling.Reports, Has.Count.EqualTo(0));
            Assert.That(fixture.Blocked, Is.EqualTo(0));
        }

        [Test]
        public void StopsWhenTheMediaSocketIsReplaced()
        {
            var fixture = new Fixture(Offer("fallback"));
            fixture.Control.StateAt = _ => "connecting";
            fixture.Signalling.Current = () => fixture.Clock.NowMs < 5000;

            fixture.Run();

            Assert.That(fixture.Signalling.Restarts, Has.Count.EqualTo(0));
            Assert.That(fixture.Blocked, Is.EqualTo(0));
        }

        [Test]
        public void IsNotAttachedWithoutEngineIceControlOrAMediaSocket()
        {
            var transport = new MediaSfuWebRtcTransport { Id = "t1", IceRelayOffer = Offer("fallback") };
            Assert.That(
                MediaSfuIceRelayFallback.Attach(new FakeControl(new Clock()), transport, MediaSfuTransportDirection.Send, () => true),
                Is.Null);

            transport.IceRelaySignalling = new FakeSignalling(new Clock()).ToSignalling(() => { });
            Assert.That(
                MediaSfuIceRelayFallback.Attach(new object(), transport, MediaSfuTransportDirection.Send, () => true),
                Is.Null);
        }

        [Test]
        public void BlockedMessageMatchesTheWireContract()
        {
            Assert.That(
                MediaSfuIceRelayFallback.NetworkBlockedMessage,
                Is.EqualTo("Your network is blocking the call connection. Try another network (a phone hotspot works) or turn off your VPN, then rejoin."));
        }

        private static MediaSfuIceRelayOffer Offer(string mode, int afterMs = 0)
        {
            return new MediaSfuIceRelayOffer { IceServersJson = Servers, IceRelayMode = mode, IceRelayAfterMs = afterMs };
        }

        private sealed class Fixture
        {
            private readonly MediaSfuIceRelayOffer _offer;
            private readonly MediaSfuTransportDirection _direction;
            private int _blocked;

            public Fixture(MediaSfuIceRelayOffer offer, MediaSfuTransportDirection direction = MediaSfuTransportDirection.Send)
            {
                _offer = offer;
                _direction = direction;
                Clock = new Clock();
                Control = new FakeControl(Clock);
                Signalling = new FakeSignalling(Clock);
            }

            public Clock Clock { get; }

            public FakeControl Control { get; }

            public FakeSignalling Signalling { get; }

            public MediaSfuIceRelayFallback Watcher { get; private set; }

            public int Blocked => Volatile.Read(ref _blocked);

            public void Run()
            {
                var transport = new MediaSfuWebRtcTransport
                {
                    Id = "t1",
                    IceRelayOffer = _offer,
                    IceRelaySignalling = Signalling.ToSignalling(() => Interlocked.Increment(ref _blocked))
                };

                Watcher = MediaSfuIceRelayFallback.Attach(
                    Control,
                    transport,
                    _direction,
                    () => true,
                    Clock.Delay,
                    Clock.UtcNow);
                Assert.That(Watcher, Is.Not.Null);
                Assert.That(Watcher.Completion.Wait(TimeSpan.FromSeconds(10)), Is.True, "relay watcher did not finish");
            }
        }

        private sealed class Clock
        {
            private static readonly DateTime Origin = new DateTime(2026, 11, 17, 0, 0, 0, DateTimeKind.Utc);
            private long _nowTicks;

            public double NowMs => TimeSpan.FromTicks(Interlocked.Read(ref _nowTicks)).TotalMilliseconds;

            public Action OnDelay { get; set; }

            public DateTime UtcNow()
            {
                return Origin.AddTicks(Interlocked.Read(ref _nowTicks));
            }

            public Task Delay(TimeSpan delay, CancellationToken cancellationToken)
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (NowMs > 600000)
                {
                    throw new InvalidOperationException("virtual clock ran past 10 minutes");
                }

                Interlocked.Add(ref _nowTicks, delay.Ticks);
                OnDelay?.Invoke();
                return Task.CompletedTask;
            }
        }

        private sealed class FakeControl : IMediaSfuIceRelayTransportControl
        {
            private readonly Clock _clock;
            private double? _restartedAtMs;

            public FakeControl(Clock clock)
            {
                _clock = clock;
            }

            public Func<double, string> StateAt { get; set; } = _ => "new";

            public Func<double, string> StateAfterRestart { get; set; }

            public bool RefuseIceServers { get; set; }

            public List<string> UpdatedIceServers { get; } = new List<string>();

            public List<double> UpdatedIceServersAtMs { get; } = new List<double>();

            public List<string> RestartedIceParameters { get; } = new List<string>();

            public Task<MediaSfuTransportIceState> GetTransportIceStateAsync(
                MediaSfuTransportDirection direction,
                string transportId,
                CancellationToken cancellationToken = default)
            {
                var state = _restartedAtMs.HasValue && StateAfterRestart != null
                    ? StateAfterRestart(_clock.NowMs - _restartedAtMs.Value)
                    : StateAt(_clock.NowMs);
                return Task.FromResult(
                    state == null
                        ? null
                        : new MediaSfuTransportIceState
                        {
                            ConnectionState = state,
                            CandidateType = _restartedAtMs.HasValue ? "relay" : "host",
                            Protocol = "udp",
                            RelayProtocol = _restartedAtMs.HasValue ? "tls" : string.Empty
                        });
            }

            public Task UpdateIceServersAsync(
                MediaSfuTransportDirection direction,
                string transportId,
                string iceServersJson,
                CancellationToken cancellationToken = default)
            {
                if (RefuseIceServers)
                {
                    throw new NotSupportedException("TURN credentials are not supported by this engine.");
                }

                UpdatedIceServers.Add(iceServersJson);
                UpdatedIceServersAtMs.Add(_clock.NowMs);
                return Task.CompletedTask;
            }

            public Task RestartIceAsync(
                MediaSfuTransportDirection direction,
                string transportId,
                string iceParametersJson,
                CancellationToken cancellationToken = default)
            {
                RestartedIceParameters.Add(iceParametersJson);
                _restartedAtMs = _clock.NowMs;
                return Task.CompletedTask;
            }
        }

        private sealed class FakeSignalling
        {
            private readonly Clock _clock;

            public FakeSignalling(Clock clock)
            {
                _clock = clock;
            }

            public Queue<string> Answers { get; } = new Queue<string>();

            public List<(double AtMs, Dictionary<string, object> Payload)> Restarts { get; } =
                new List<(double AtMs, Dictionary<string, object> Payload)>();

            public List<Dictionary<string, object>> Reports { get; } = new List<Dictionary<string, object>>();

            public Func<bool> Current { get; set; } = () => true;

            public MediaSfuIceRelaySignalling ToSignalling(Action onBlocked)
            {
                return new MediaSfuIceRelaySignalling
                {
                    EmitWithAckAsync = (eventName, payload, cancellationToken) =>
                    {
                        Assert.That(eventName, Is.EqualTo("transport-restart-ice"));
                        Restarts.Add((_clock.NowMs, payload));
                        return Task.FromResult(Answers.Count > 0 ? Answers.Dequeue() : "{}");
                    },
                    EmitAsync = (eventName, payload, cancellationToken) =>
                    {
                        Assert.That(eventName, Is.EqualTo("transport-ice-report"));
                        Reports.Add(payload);
                        return Task.CompletedTask;
                    },
                    IsCurrent = () => Current(),
                    OnNetworkBlocked = onBlocked
                };
            }
        }
    }
}
