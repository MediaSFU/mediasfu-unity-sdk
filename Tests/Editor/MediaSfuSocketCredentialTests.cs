using System;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    public sealed class MediaSfuSocketCredentialTests
    {
        private const string RoomSecret = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90";
        private const string AccountKey = "ffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffffff";
        private const string MediaEndpoint = "https://media.example.test/media";

        [Test]
        public void AJoinedRoomAuthenticatesWithItsSecretAndNeverSendsTheAccountKey()
        {
            var room = new MediaSfuRoom { RoomName = "s1234567", Secret = RoomSecret, ApiUserName = "accountname" };

            var url = MediaSfuClient.AppendSocketCredentialQuery(MediaEndpoint, room, "accountname", AccountKey);

            Assert.That(url, Does.Contain("apiUserName=s1234567"));
            Assert.That(url, Does.Contain("apiToken=" + RoomSecret));
            Assert.That(url, Does.Not.Contain(AccountKey));
            Assert.That(url, Does.Not.Contain("apiKey="));
        }

        [Test]
        public void WithoutARoomSecretTheConfiguredKeyIsStillUsed()
        {
            var room = new MediaSfuRoom { RoomName = "s1234567", Secret = string.Empty, ApiUserName = "accountname" };

            var url = MediaSfuClient.AppendSocketCredentialQuery(MediaEndpoint, room, "accountname", AccountKey);

            Assert.That(url, Does.Contain("apiUserName=accountname"));
            Assert.That(url, Does.Contain("apiKey=" + AccountKey));
            Assert.That(url, Does.Not.Contain("apiToken="));
        }

        [Test]
        public void ASecretThatIsNotAToken64IsNotTrusted()
        {
            var room = new MediaSfuRoom { RoomName = "s1234567", Secret = "short-secret", ApiUserName = "accountname" };

            var url = MediaSfuClient.AppendSocketCredentialQuery(MediaEndpoint, room, "accountname", AccountKey);

            Assert.That(url, Does.Not.Contain("apiToken="));
            Assert.That(url, Does.Contain("apiKey=" + AccountKey));
        }

        [Test]
        public void KeepsAnExistingQueryAndAddsNothingWithoutCredentials()
        {
            var withQuery = MediaSfuClient.AppendSocketCredentialQuery(
                MediaEndpoint + "?EIO=4",
                new MediaSfuRoom { RoomName = "s1234567", Secret = RoomSecret },
                string.Empty,
                string.Empty);
            Assert.That(withQuery, Does.StartWith(MediaEndpoint + "?EIO=4&"));

            var bare = MediaSfuClient.AppendSocketCredentialQuery(MediaEndpoint, null, string.Empty, string.Empty);
            Assert.That(bare, Is.EqualTo(MediaEndpoint));
        }

        [Test]
        public void ACloudClientBehindItsOwnBackendNeedsNoKey()
        {
            Assert.That(
                MediaSfuClient.UsesOwnRoomsBackend(new MediaSfuClientOptions
                {
                    ConnectionMode = MediaSfuConnectionMode.Cloud,
                    BaseUrl = "https://rooms.example.test"
                }),
                Is.True);
            Assert.That(
                MediaSfuClient.UsesOwnRoomsBackend(new MediaSfuClientOptions { ConnectionMode = MediaSfuConnectionMode.Cloud }),
                Is.False);
            Assert.That(
                MediaSfuClient.UsesOwnRoomsBackend(new MediaSfuClientOptions
                {
                    ConnectionMode = MediaSfuConnectionMode.Hybrid,
                    BaseUrl = "https://rooms.example.test"
                }),
                Is.False);
        }

        [Test]
        public void LoggedSocketUrlsHideTheRoomSecretAndTheKey()
        {
            var logged = MediaSfuClient.RedactSocketPacketPreview(
                "wss://media.example.test/socket.io/?EIO=4&apiUserName=s1234567&apiToken=" + RoomSecret + "&apiKey=" + AccountKey);

            Assert.That(logged, Does.Contain("apiUserName=s1234567"));
            Assert.That(logged, Does.Not.Contain(RoomSecret));
            Assert.That(logged, Does.Not.Contain(AccountKey));
        }

        [Test]
        public void MediaSfuCloudDirectStillRequiresTheKey()
        {
            using var client = new MediaSfuClient(new MediaSfuClientOptions { ConnectionMode = MediaSfuConnectionMode.Cloud });

            // Unity's NUnit has no Assert.ThrowsAsync: wait on the task instead.
            Assert.Throws<InvalidOperationException>(() =>
                client.JoinRoomAsync(new MediaSfuJoinRoomRequest { MeetingId = "s1234567", UserName = "player" })
                    .GetAwaiter().GetResult());
        }
    }
}
