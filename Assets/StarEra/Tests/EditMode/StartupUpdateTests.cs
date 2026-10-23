using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using StarEra.Updates;
namespace StarEra.Tests
{
    public class StartupUpdateTests
    {
        private string root;
        private RSA signer;
        [OneTimeSetUp] public void Signer() => signer = new RSACryptoServiceProvider(3072) { PersistKeyInCsp = false };
        [OneTimeTearDown] public void Close() => signer.Dispose();
        [SetUp] public void Open() { root = Path.Combine(Path.GetTempPath(), "StarEra-Startup-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root); }
        [TearDown] public void Clean() { if (Directory.Exists(root)) Directory.Delete(root, true); }
        private UpdateTransaction Store(Action<string> check = null, Action<string> preflight = null, bool defer = false) => new UpdateTransaction(root,
            path => LocalUpdatePackage.Read(path, "release-1", signer.ExportParameters(false), "0.1.0", 2, 1,
                UpdateManifestTests.ContentHash), preflight ?? (_ => { }), check, 30, defer);
        private void Incoming(int sequence, string script = "valid")
        {
            string path = Path.Combine(root, "incoming"); Directory.CreateDirectory(path);
            byte[] hud = Encoding.UTF8.GetBytes(script);
            string digest;
            using (var hash = SHA256.Create()) digest = BitConverter.ToString(hash.ComputeHash(hud)).Replace("-", "").ToLowerInvariant();
            byte[] manifest = Encoding.ASCII.GetBytes("starera-update/1\nkey=release-1\nsequence=" + sequence
                + "\nminimumClient=0.1.0\nprotocol=2\npresentation=1\nresources=" + UpdateManifestTests.ContentHash
                + "\nhudBytes=" + hud.Length + "\nhudSha256=" + digest + "\n");
            File.WriteAllBytes(Path.Combine(path, "manifest.txt"), manifest);
            File.WriteAllBytes(Path.Combine(path, "manifest.sig"), signer.SignData(manifest, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1));
            File.WriteAllBytes(Path.Combine(path, "hud.lua"), hud);
        }
        [Test] public void FirstLaunchPreflightsBuiltin()
        {
            int calls = 0;
            var selected = Store(preflight: script => { Assert.That(script, Is.EqualTo("built-in")); calls++; }).Select("built-in");
            Assert.That(selected.Sequence, Is.Zero); Assert.That(calls, Is.EqualTo(1));
        }
        [Test] public void ActivatesVerifiedSnapshotAndRetainsPreviousOnRestart()
        {
            Incoming(1); var first = Store().Select("built-in");
            Assert.That(first.Sequence, Is.EqualTo(1)); Assert.That(first.Script, Is.EqualTo("valid"));
            Incoming(2, "new"); var second = Store().Select("built-in");
            Assert.That(second.Sequence, Is.EqualTo(2));
            Directory.Delete(Path.Combine(root, "incoming"), true);
            Assert.That(Store().Select("built-in").Script, Is.EqualTo("new"));
            Assert.That(Directory.GetDirectories(Path.Combine(root, "packages")).Length, Is.EqualTo(2));
        }
        [Test] public void BadLuaKeepsPreviousAndDoesNotRetryRejectedCandidate()
        {
            Incoming(1); Store().Select("built-in"); Incoming(2, "bad"); int calls = 0;
            Action<string> check = script => { if (script == "bad") { calls++; throw new InvalidOperationException("syntax"); } };
            Assert.That(Store(preflight: check).Select("built-in").Sequence, Is.EqualTo(1));
            Assert.That(Store(preflight: check).Select("built-in").Sequence, Is.EqualTo(1));
            Assert.That(calls, Is.EqualTo(1));
        }
        [Test] public void DowngradeAndDuplicateDoNotExecuteCandidate()
        {
            Incoming(2); Store().Select("built-in"); Incoming(1, "old");
            Assert.That(Store().Select("built-in").Sequence, Is.EqualTo(2));
        }
        [Test] public void TamperedActiveFallsBackToPrevious()
        {
            Incoming(1, "one"); Store().Select("built-in"); Incoming(2, "two"); var active = Store().Select("built-in");
            Directory.Delete(Path.Combine(root, "incoming"), true);
            string archived = null;
            foreach (string path in Directory.GetDirectories(Path.Combine(root, "packages")))
                if (LocalUpdatePackage.Read(path, "release-1", signer.ExportParameters(false), "0.1.0", 2, 1,
                    UpdateManifestTests.ContentHash).Id == active.Id) archived = path;
            Assert.That(archived, Is.Not.Null);
            File.WriteAllText(Path.Combine(archived, "hud.lua"), "changed");
            Assert.That(Store().Select("built-in").Script, Is.EqualTo("one"));
        }
        [TestCase("staged")][TestCase("archived")][TestCase("pending")][TestCase("confirmed")]
        public void FailureAtEachTransactionBoundaryPreservesConfirmedVersion(string boundary)
        {
            Incoming(1, "one"); Store().Select("built-in"); Incoming(2, "two");
            Store(stage => { if (stage == boundary) throw new IOException("injected"); }).Select("built-in");
            Directory.Delete(Path.Combine(root, "incoming"), true);
            Assert.That(Store().Select("built-in").Script, Is.EqualTo("one"));
        }
        [Test] public void LockedStorePreventsStartup()
        {
            using var held = new FileStream(Path.Combine(root, "startup.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
            Assert.Throws<IOException>(() => Store().Select("built-in"));
        }
        [Test] public void InvalidBuiltinCannotSilentlyStart()
        { Assert.Throws<InvalidOperationException>(() => Store(preflight: _ => throw new InvalidOperationException()).Select("built-in")); }
        [Test] public void InterruptedResourceActivationRollsBackOnNextStartup()
        {
            Incoming(1, "new");
            using (var interrupted = Store(defer: true)) interrupted.Select("built-in");
            Assert.That(Store(defer: true).Select("built-in").Id, Is.EqualTo("builtin"));
        }
        [Test] public void ResourceConfirmationPersistsChosenVersion()
        {
            Incoming(1, "new"); var store = Store(defer: true); var selection = store.Select("built-in");
            store.Confirm(selection.Id);
            Assert.That(Store(defer: true).Select("built-in").Sequence, Is.EqualTo(1));
        }
        [Test] public void PendingActivationOwnsLockUntilResourceConfirmation()
        {
            Incoming(1, "new"); using var first = Store(defer: true);
            var selected = first.Select("built-in");
            Assert.Throws<IOException>(() => Store().Select("built-in"));
            first.Confirm(selected.Id);
            Assert.That(Store().Select("built-in").Sequence, Is.EqualTo(1));
        }
    }
}
