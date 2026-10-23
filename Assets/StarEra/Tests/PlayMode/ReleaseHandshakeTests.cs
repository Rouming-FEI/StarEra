using System.Collections;
using System.Diagnostics;
using NUnit.Framework;
using StarEra.Networking;
using Unity.Entities;
using Unity.NetCode;
using UnityEngine.TestTools;
namespace StarEra.Tests
{
    public class ReleaseHandshakeTests
    {
        [UnityTest] public IEnumerator MatchingReleaseJoins() => Connect(0);
        [UnityTest] public IEnumerator OldScriptCannotJoin() => Connect(1);
        [UnityTest] public IEnumerator WrongAbiCannotJoin() => Connect(2);
        [UnityTest] public IEnumerator WrongContentCannotJoin() => Connect(3);
        private static IEnumerator Connect(int mismatch)
        {
            bool background = UnityEngine.Application.runInBackground;
            UnityEngine.Application.runInBackground = true;
            try
            {
                string content = new string('a', 64);
                using var server = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--server", "--port", "0" }),
                    new SessionCompatibility(1, 0, content, 2));
                using var client = NetworkSession.Start(NetworkLaunchOptions.Parse(new[] { "--connect", "127.0.0.1", "--port", server.BoundPort.ToString() }),
                    new SessionCompatibility(mismatch == 2 ? 2 : 1, mismatch == 1 ? 1 : 2, mismatch == 3 ? new string('b', 64) : content));
                var clock = Stopwatch.StartNew();
                while (server.Status.JoinedTotal + server.Status.RejectedTotal == 0 && clock.Elapsed.TotalSeconds < 30) yield return null;
                Assert.That(server.Status.JoinedTotal, Is.EqualTo(mismatch == 0 ? 1 : 0));
                Assert.That(server.Status.RejectedTotal, Is.EqualTo(mismatch == 0 ? 0 : 1));
                if (mismatch != 0)
                {
                    using var inGame = server.World.EntityManager.CreateEntityQuery(typeof(NetworkStreamInGame));
                    Assert.That(inGame.CalculateEntityCount(), Is.Zero);
                }
            }
            finally { UnityEngine.Application.runInBackground = background; }
        }
    }
}
