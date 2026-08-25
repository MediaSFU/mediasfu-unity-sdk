using System.Collections.Generic;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    public sealed class MediaSfuHeadlessTests
    {
        [Test]
        public void CaptureCopiesParticipantPollAndRoomState()
        {
            var participant = new MediaSfuParticipant
            {
                ParticipantId = "p1",
                DisplayName = "Ada",
                AudioOn = true
            };
            var poll = new MediaSfuPoll
            {
                PollId = "poll-1",
                Question = "Before",
                Options = new List<string> { "A", "B" }
            };
            var room = new MediaSfuRoom
            {
                RoomName = "room-before",
                MembersReceived = true,
                Participants = new List<MediaSfuParticipant> { participant },
                Polls = new List<MediaSfuPoll> { poll }
            };

            var snapshot = MediaSfuHeadlessSnapshot.Capture(
                MediaSfuConnectionState.InRoom,
                room,
                true,
                mediaTracks: new[]
                {
                    new MediaSfuHeadlessTrack("audio-p1", "p1", "Ada", MediaSfuTrackKind.Audio, true, false),
                    new MediaSfuHeadlessTrack("video-p1", "p1", "Ada", MediaSfuTrackKind.Video, true, false)
                });

            participant.DisplayName = "Changed";
            poll.Question = "After";
            poll.Options.Add("C");
            room.RoomName = "room-after";
            room.Participants.Clear();

            Assert.That(snapshot.RoomName, Is.EqualTo("room-before"));
            Assert.That(snapshot.Participants[0].DisplayName, Is.EqualTo("Ada"));
            Assert.That(snapshot.Polls[0].Question, Is.EqualTo("Before"));
            Assert.That(snapshot.Polls[0].Options, Has.Count.EqualTo(2));
            Assert.That(snapshot.Readiness.MediaControlsReady, Is.True);
            Assert.That(snapshot.MediaTracks, Has.Count.EqualTo(2));
            Assert.That(snapshot.AllAudioTracks, Has.Count.EqualTo(1));
            Assert.That(snapshot.AllAudioTracks[0].TrackId, Is.EqualTo("audio-p1"));
        }

        [Test]
        public void UnsupportedViewerAndPlaybackCapabilitiesExplainWhy()
        {
            var capabilities = new MediaSfuHeadlessCapabilities();

            Assert.That(capabilities.ViewerMode.Available, Is.False);
            Assert.That(capabilities.ViewerMode.Reason, Is.Not.Empty);
            Assert.That(capabilities.HlsPlayback.Available, Is.False);
            Assert.That(capabilities.HlsPlayback.Reason, Does.Contain("playback"));
            Assert.That(capabilities.MediaResolution.Available, Is.True);
            Assert.That(capabilities.AllAudioTracks.Available, Is.True);
        }
    }
}
