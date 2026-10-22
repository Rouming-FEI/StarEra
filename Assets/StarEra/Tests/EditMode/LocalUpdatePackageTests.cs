using System;
using System.Diagnostics;
using System.IO;
using System.Security.Cryptography;
using NUnit.Framework;
using StarEra.Updates;

namespace StarEra.Tests
{
    public class LocalUpdatePackageTests
    {
        private RSA signer;
        private string root, directory, link;
        [OneTimeSetUp] public void Open() =>
            signer = new RSACryptoServiceProvider(3072) { PersistKeyInCsp = false };
        [OneTimeTearDown] public void Close() => signer?.Dispose();
        [SetUp]
        public void CreatePackage()
        {
            root = Path.Combine(Path.GetTempPath(), "StarEra-UpdateTests-" + Guid.NewGuid().ToString("N"));
            directory = Path.Combine(root, "package"); Directory.CreateDirectory(directory);
            var hud = SignedUpdatePackageTests.Hud;
            var manifest = SignedUpdatePackageTests.Manifest(hud);
            File.WriteAllBytes(Path.Combine(directory, "manifest.txt"), manifest);
            File.WriteAllBytes(Path.Combine(directory, "manifest.sig"),
                signer.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            File.WriteAllBytes(Path.Combine(directory, "hud.lua"), hud);
        }
        [TearDown]
        public void Clean()
        {
            if (link != null && Directory.Exists(link)) Directory.Delete(link);
            link = null;
            string resolved = Path.GetFullPath(root), parent = Path.GetFullPath(Path.GetTempPath());
            Assert.That(resolved.StartsWith(parent, StringComparison.OrdinalIgnoreCase), Is.True);
            Assert.That(Path.GetFileName(resolved).StartsWith("StarEra-UpdateTests-", StringComparison.Ordinal), Is.True);
            if (Directory.Exists(resolved)) Directory.Delete(resolved, true);
        }
        private SignedUpdatePackage Read(string path = null) => LocalUpdatePackage.Read(path ?? directory,
            "release-1", signer.ExportParameters(false), "0.1.0", 2, 1, UpdateManifestTests.ContentHash);

        [Test]
        public void KeepsVerifiedTextAfterFilesAreDeleted()
        {
            var package = Read(); string script = package.Script;
            Directory.Delete(directory, true);
            Assert.That(package.Script, Is.EqualTo(script));
            Assert.That(script, Does.Contain("function health"));
        }
        [TestCase("extra")]
        [TestCase("folder")]
        [TestCase("missing")]
        [TestCase("empty")]
        [TestCase("oversize")]
        [TestCase("case")]
        public void RejectsUnexpectedDirectoryContents(string change)
        {
            if (change == "extra") File.WriteAllText(Path.Combine(directory, "extra"), "");
            if (change == "folder") Directory.CreateDirectory(Path.Combine(directory, "folder"));
            if (change == "missing") File.Delete(Path.Combine(directory, "hud.lua"));
            if (change == "empty") File.WriteAllBytes(Path.Combine(directory, "hud.lua"), Array.Empty<byte>());
            if (change == "oversize") File.WriteAllBytes(Path.Combine(directory, "hud.lua"), new byte[65537]);
            if (change == "case") File.Move(Path.Combine(directory, "manifest.txt"), Path.Combine(directory, "Manifest.txt"));
            Assert.Catch<IOException>(() => Read());
        }
        [Test]
        public void RejectsAFileWithAnExistingWriterAndReleasesEarlierStreams()
        {
            using (var writer = new FileStream(Path.Combine(directory, "hud.lua"), FileMode.Open,
                FileAccess.Write, FileShare.ReadWrite))
                Assert.Catch<IOException>(() => Read());
            // A failed read must not retain handles to the earlier manifest and signature.
            File.Delete(Path.Combine(directory, "manifest.txt"));
            File.Delete(Path.Combine(directory, "manifest.sig"));
        }
        [Test]
        public void RejectsTamperedSignedFilesAndReleasesAllStreams()
        {
            File.WriteAllText(Path.Combine(directory, "hud.lua"), "tampered");
            Assert.Throws<CryptographicException>(() => Read());
            Directory.Delete(directory, true);
        }
        [Test]
        public void RejectsPackageAndAncestorJunctions()
        {
            link = Path.Combine(root, "link");
            var start = new ProcessStartInfo
            {
                FileName = "rtk", UseShellExecute = false, CreateNoWindow = true,
                Arguments = "proxy pwsh -NoProfile -NonInteractive -Command \"New-Item -ItemType Junction -Path '"
                    + link.Replace("'", "''") + "' -Target '" + directory.Replace("'", "''") + "' | Out-Null\""
            };
            using (var process = Process.Start(start))
            {
                Assert.That(process.WaitForExit(15000), Is.True, "Junction creation timed out.");
                Assert.That(process.ExitCode, Is.Zero, "Junction fixture could not be created.");
            }
            Assert.Catch<IOException>(() => Read(link));
            string nested = Path.Combine(directory, "nested");
            Directory.CreateDirectory(nested);
            foreach (string name in new[] { "manifest.txt", "manifest.sig", "hud.lua" })
                File.Copy(Path.Combine(directory, name), Path.Combine(nested, name));
            Assert.That(Read(nested).Manifest.Sequence, Is.EqualTo(1));
            Assert.Catch<IOException>(() => Read(Path.Combine(link, "nested")));
        }
    }
}
