using System;
using System.Security.Cryptography;
using System.Text;
using NUnit.Framework;
using StarEra.Updates;

namespace StarEra.Tests
{
    public class SignedUpdatePackageTests
    {
        private RSA signer;
        internal static byte[] Hud => Encoding.UTF8.GetBytes("function health(h,m) return '生命 '..h end\n");
        internal static string Digest(byte[] bytes)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
        internal static byte[] Manifest(byte[] hud) => Encoding.ASCII.GetBytes(UpdateManifestTests.Text
            .Replace("hudBytes=10", "hudBytes=" + hud.Length)
            .Replace(UpdateManifestTests.ScriptHash, Digest(hud)));
        [OneTimeSetUp] public void Open()
        {
            signer = new RSACryptoServiceProvider(3072) { PersistKeyInCsp = false };
            Assert.That(signer.ExportParameters(false).Modulus.Length, Is.EqualTo(384));
        }
        [OneTimeTearDown] public void Close() => signer?.Dispose();
        private byte[] Sign(byte[] bytes) => signer.SignData(bytes, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        private SignedUpdatePackage Verify(byte[] manifest, byte[] signature, byte[] hud) =>
            SignedUpdatePackage.Verify(manifest, signature, hud, "release-1", signer.ExportParameters(false),
                "0.1.0", 2, 1, UpdateManifestTests.ContentHash);

        [Test]
        public void AuthenticatesAndRetainsAnImmutableSnapshot()
        {
            var hud = Hud; var manifest = Manifest(hud); var signature = Sign(manifest);
            string expectedId = Digest(manifest), script = Encoding.UTF8.GetString(hud);
            var package = Verify(manifest, signature, hud);
            Array.Clear(hud, 0, hud.Length); Array.Clear(manifest, 0, manifest.Length); signature[0] ^= 1;
            Assert.That(package.Id, Is.EqualTo(expectedId));
            Assert.That(package.Script, Is.EqualTo(script));
            Assert.That(package.Manifest.Sequence, Is.EqualTo(1));
            foreach (var property in typeof(SignedUpdatePackage).GetProperties())
                Assert.That(property.GetSetMethod(), Is.Null, property.Name);
        }

        [TestCase("manifest")]
        [TestCase("signature")]
        [TestCase("hud")]
        public void RejectsTampering(string part)
        {
            var hud = Hud; var manifest = Manifest(hud); var signature = Sign(manifest);
            if (part == "manifest") manifest[0] ^= 1;
            if (part == "signature") signature[0] ^= 1;
            if (part == "hud") hud[0] ^= 1;
            Assert.Throws<CryptographicException>(() => Verify(manifest, signature, hud));
        }

        [Test]
        public void RejectsWrongKeyAndUntrustedKeyId()
        {
            var hud = Hud; var manifest = Manifest(hud); var signature = Sign(manifest);
            using var other = new RSACryptoServiceProvider(3072) { PersistKeyInCsp = false };
            Assert.Throws<CryptographicException>(() => SignedUpdatePackage.Verify(manifest, signature, hud,
                "release-1", other.ExportParameters(false), "0.1.0", 2, 1, UpdateManifestTests.ContentHash));
            Assert.Throws<CryptographicException>(() => SignedUpdatePackage.Verify(manifest, signature, hud,
                "release-2", signer.ExportParameters(false), "0.1.0", 2, 1, UpdateManifestTests.ContentHash));
        }

        [Test]
        public void AuthenticatesBeforeParsingAnUntrustedManifest()
        {
            var bad = Encoding.ASCII.GetBytes("malformed\n");
            Assert.Throws<CryptographicException>(() => Verify(bad, new byte[384], Hud));
            Assert.Throws<FormatException>(() => Verify(bad, Sign(bad), Hud));
        }

        [Test]
        public void RejectsSignedButIncompatibleManifest()
        {
            var hud = Hud;
            foreach (string text in new[] { "protocol=3", "presentation=2", "minimumClient=0.2.0" })
            {
                string source = Encoding.ASCII.GetString(Manifest(hud));
                string field = text.StartsWith("protocol") ? "protocol=2"
                    : text.StartsWith("presentation") ? "presentation=1" : "minimumClient=0.1.0";
                var manifest = Encoding.ASCII.GetBytes(source.Replace(field, text));
                Assert.Throws<InvalidOperationException>(() => Verify(manifest, Sign(manifest), hud));
            }
        }

        [Test]
        public void RejectsInvalidUtf8AndSignedSizeMismatch()
        {
            var hud = new byte[] { 0xc3, 0x28 }; var manifest = Manifest(hud);
            Assert.Throws<DecoderFallbackException>(() => Verify(manifest, Sign(manifest), hud));
            hud = Hud; manifest = Manifest(hud);
            var wrongLength = Encoding.ASCII.GetBytes(Encoding.ASCII.GetString(manifest)
                .Replace("hudBytes=" + hud.Length, "hudBytes=1"));
            Assert.Throws<CryptographicException>(() => Verify(wrongLength, Sign(wrongLength), hud));
        }

        [Test]
        public void RejectsNullOversizeEmptyAndWrongSignatureLength()
        {
            var hud = Hud; var manifest = Manifest(hud); var signature = Sign(manifest);
            Assert.Throws<ArgumentNullException>(() => Verify(null, signature, hud));
            Assert.Throws<ArgumentNullException>(() => Verify(manifest, null, hud));
            Assert.Throws<ArgumentNullException>(() => Verify(manifest, signature, null));
            foreach (var invalid in new[] { Array.Empty<byte>(), new byte[4097] })
                Assert.Throws<FormatException>(() => Verify(invalid, signature, hud));
            foreach (var invalid in new[] { Array.Empty<byte>(), new byte[65537] })
                Assert.Throws<FormatException>(() => Verify(manifest, signature, invalid));
            Assert.Throws<FormatException>(() => Verify(manifest, new byte[383], hud));
            Assert.Throws<ArgumentException>(() => SignedUpdatePackage.Verify(manifest, signature, hud,
                "release-1", default, "0.1.0", 2, 1, UpdateManifestTests.ContentHash));
        }
    }
}
