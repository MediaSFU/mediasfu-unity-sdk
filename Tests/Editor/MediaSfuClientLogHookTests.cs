using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;

namespace MediaSFU.Unity.Tests
{
    public sealed class MediaSfuClientLogHookTests
    {
        private static MediaSfuClient NewClient(Action<string> log) => new MediaSfuClient(new MediaSfuClientOptions
        {
            ConnectionMode = MediaSfuConnectionMode.Cloud,
            Credentials = new MediaSfuCredentials { ApiUserName = "accountname", ApiKey = new string('f', 64) },
            Log = log,
        });

        [Test]
        public void LogLinesGoToTheConfiguredReceiver()
        {
            var lines = new List<string>();
            using (var client = NewClient(lines.Add))
            {
                client.WriteLog("MediaSfu consume step");
            }

            Assert.That(lines, Is.EqualTo(new[] { "MediaSfu consume step" }));
        }

        [Test]
        public void WithoutAReceiverLinesStillGoToTheConsole()
        {
            var previous = Console.Out;
            var captured = new StringWriter();
            Console.SetOut(captured);
            try
            {
                using (var client = NewClient(null))
                {
                    client.WriteLog("MediaSfu console line");
                }
            }
            finally
            {
                Console.SetOut(previous);
            }

            Assert.That(captured.ToString(), Does.Contain("MediaSfu console line"));
        }

        [Test]
        public void AFailingReceiverDoesNotBreakTheCaller()
        {
            using (var client = NewClient(_ => throw new InvalidOperationException("receiver failed")))
            {
                Assert.DoesNotThrow(() => client.WriteLog("MediaSfu line"));
            }
        }
    }
}
