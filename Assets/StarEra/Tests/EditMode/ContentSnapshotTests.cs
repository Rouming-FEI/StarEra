using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using StarEra.Updates;
namespace StarEra.Tests
{
    public class ContentSnapshotTests
    {
        private string root;
        [SetUp] public void Open()
        {
            root = Path.Combine(Path.GetTempPath(), "StarEra-Content-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            File.WriteAllText(Path.Combine(root, "catalog.bin"), "catalog");
            File.WriteAllText(Path.Combine(root, "settings.json"), "{}");
        }
        [TearDown] public void Clean() { if (Directory.Exists(root)) Directory.Delete(root, true); }
        [Test] public void IdentityUsesOrdinalRelativePathsAndExactFileHashes()
        {
            string Digest(byte[] bytes) { using var hash = SHA256.Create(); return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant(); }
            string rows = "catalog.bin\n" + Digest(Encoding.UTF8.GetBytes("catalog")) + "\nsettings.json\n" + Digest(Encoding.UTF8.GetBytes("{}")) + "\n";
            using var content = ContentSnapshot.Open(root);
            Assert.That(content.Identity, Is.EqualTo(Digest(Encoding.UTF8.GetBytes(rows))));
            Assert.That(content.Paths, Is.EqualTo(new[] { "catalog.bin", "settings.json" }));
        }
        [Test] public void LocksVerifiedFilesUntilSessionDisposes()
        {
            using (ContentSnapshot.Open(root)) Assert.Catch<IOException>(() => File.WriteAllText(Path.Combine(root, "catalog.bin"), "changed"));
            Assert.DoesNotThrow(() => File.WriteAllText(Path.Combine(root, "catalog.bin"), "changed"));
        }
        [Test] public void IncompleteContentCannotBeActivated()
        { File.Delete(Path.Combine(root, "catalog.bin")); Assert.Catch<IOException>(() => ContentSnapshot.Open(root)); }
        [Test] public void InvalidPathAndExcessiveEntryCountAreRejected()
        {
            File.WriteAllText(Path.Combine(root, "with space"), "x");
            Assert.Catch<IOException>(() => ContentSnapshot.Open(root));
            File.Delete(Path.Combine(root, "with space"));
            for (int i = 0; i < 511; i++) File.WriteAllText(Path.Combine(root, "entry" + i), "x");
            Assert.Catch<IOException>(() => ContentSnapshot.Open(root));
        }
    }
}
