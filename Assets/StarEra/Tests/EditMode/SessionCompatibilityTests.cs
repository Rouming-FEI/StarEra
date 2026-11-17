using NUnit.Framework;
using StarEra.Networking;
namespace StarEra.Tests
{
    public class SessionCompatibilityTests
    {
        [Test] public void ServerRequiresAbiResourcesAndMinimumScript()
        {
            string content = new string('a', 64);
            var server = new SessionCompatibility(1, 0, content, 2);
            Assert.That(server.Accepts(new SessionCompatibility(1, 2, content)), Is.True);
            Assert.That(server.Accepts(new SessionCompatibility(1, 1, content)), Is.False);
            Assert.That(server.Accepts(new SessionCompatibility(2, 2, content)), Is.False);
            Assert.That(server.Accepts(new SessionCompatibility(1, 2, new string('b', 64))), Is.False);
        }
        [Test] public void InvalidMetadataCannotEnterWireConfiguration()
        {
            Assert.Throws<System.ArgumentException>(() => new SessionCompatibility(0, 0, new string('0', 64)));
            Assert.Throws<System.ArgumentException>(() => new SessionCompatibility(1, -1, new string('0', 64)));
            Assert.Throws<System.ArgumentException>(() => new SessionCompatibility(1, 0, "../content"));
            Assert.Throws<System.ArgumentException>(() => new SessionCompatibility(1, 0, new string('A', 64)));
        }
    }
}
