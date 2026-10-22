using System;
using System.Text;
using NUnit.Framework;
using StarEra.Updates;

namespace StarEra.Tests
{
    public class UpdateManifestTests
    {
        internal static readonly string ContentHash = new string('a', 64);
        internal static readonly string ScriptHash = new string('b', 64);
        internal static string Text => "starera-update/1\nkey=release-1\nsequence=1\nminimumClient=0.1.0\n"
            + "protocol=2\npresentation=1\nresources=" + ContentHash + "\nhudBytes=10\nhudSha256=" + ScriptHash + "\n";
        private static UpdateManifest Parse(string text) => UpdateManifest.Parse(Encoding.UTF8.GetBytes(text));

        [Test]
        public void ReadsEverySignedFieldWithoutMutableProperties()
        {
            var manifest = Parse(Text);
            Assert.That(manifest.KeyId, Is.EqualTo("release-1"));
            Assert.That(manifest.Sequence, Is.EqualTo(1));
            Assert.That(manifest.MinimumClient, Is.EqualTo("0.1.0"));
            Assert.That(manifest.Protocol, Is.EqualTo(2));
            Assert.That(manifest.Presentation, Is.EqualTo(1));
            Assert.That(manifest.Resources, Is.EqualTo(ContentHash));
            Assert.That(manifest.HudBytes, Is.EqualTo(10));
            Assert.That(manifest.HudSha256, Is.EqualTo(ScriptHash));
            foreach (var property in typeof(UpdateManifest).GetProperties())
                Assert.That(property.GetSetMethod(), Is.Null, property.Name);
        }

        [TestCase("key=release-1", "key=")]
        [TestCase("key=release-1", "key=release_1")]
        [TestCase("key=release-1", "key=../key")]
        [TestCase("key=release-1", "key=密钥")]
        [TestCase("sequence=1", "sequence=0")]
        [TestCase("sequence=1", "sequence=01")]
        [TestCase("sequence=1", "sequence=+1")]
        [TestCase("sequence=1", "sequence=2147483648")]
        [TestCase("protocol=2", "protocol=-1")]
        [TestCase("protocol=2", "protocol=0")]
        [TestCase("presentation=1", "presentation=1 ")]
        [TestCase("hudBytes=10", "hudBytes=0")]
        [TestCase("hudBytes=10", "hudBytes=65537")]
        [TestCase("minimumClient=0.1.0", "minimumClient=0.1")]
        [TestCase("minimumClient=0.1.0", "minimumClient=0.1.0.0")]
        [TestCase("minimumClient=0.1.0", "minimumClient=00.1.0")]
        [TestCase("minimumClient=0.1.0", "minimumClient=1.-1.0")]
        [TestCase("minimumClient=0.1.0", "minimumClient=1.2147483648.0")]
        [TestCase("starera-update/1", "starera-update/2")]
        public void RejectsNoncanonicalFields(string original, string replacement)
            => Assert.Throws<FormatException>(() => Parse(Text.Replace(original, replacement)));

        [Test]
        public void RejectsEncodingOrderingAndSizeVariants()
        {
            foreach (string text in new[] { "", Text.TrimEnd('\n'), Text.Replace("\n", "\r\n"),
                "\uFEFF" + Text, Text + "\n", Text + "extra=1\n", Text.Replace("sequence=1\n", ""),
                Text.Replace("key=release-1\nsequence=1", "sequence=1\nkey=release-1"),
                Text.Replace("presentation=1", "protocol=2"), new string('a', 4097),
                Text.Replace(ContentHash, ContentHash.ToUpperInvariant()),
                Text.Replace(ScriptHash, new string('g', 64)), Text.Replace(ContentHash, new string('a', 63)),
                Text.Replace("release-1", new string('a', 33)), Text.Replace("key=", "key=\0") })
                Assert.Throws<FormatException>(() => Parse(text), text);
            Assert.Throws<FormatException>(() => UpdateManifest.Parse(new byte[] { 0xff, 0xfe }));
            Assert.Throws<ArgumentNullException>(() => UpdateManifest.Parse(null));
        }

        [Test]
        public void AcceptsBoundaryNumbersAndComparesClientVersionNumerically()
        {
            var manifest = Parse(Text.Replace("sequence=1", "sequence=2147483647")
                .Replace("hudBytes=10", "hudBytes=65536").Replace("minimumClient=0.1.0", "minimumClient=0.9.9"));
            Assert.That(manifest.Sequence, Is.EqualTo(int.MaxValue));
            Assert.That(manifest.HudBytes, Is.EqualTo(65536));
            Assert.DoesNotThrow(() => manifest.RequireCompatible("0.10.0", 2, 1, ContentHash));
            Assert.DoesNotThrow(() => manifest.RequireCompatible("1.0.0", 2, 1, ContentHash));
            Assert.DoesNotThrow(() => manifest.RequireCompatible("0.9.9", 2, 1, ContentHash));
            Assert.Throws<InvalidOperationException>(() => manifest.RequireCompatible("0.9.8", 2, 1, ContentHash));
        }

        [Test]
        public void RejectsProtocolAbiContentAndInvalidClientVersion()
        {
            var manifest = Parse(Text);
            Assert.Throws<InvalidOperationException>(() => manifest.RequireCompatible("0.1.0", 1, 1, ContentHash));
            Assert.Throws<InvalidOperationException>(() => manifest.RequireCompatible("0.1.0", 2, 2, ContentHash));
            Assert.Throws<InvalidOperationException>(() => manifest.RequireCompatible("0.1.0", 2, 1, ScriptHash));
            Assert.Throws<InvalidOperationException>(() => manifest.RequireCompatible("0.1.0", 2, 1, null));
            Assert.Throws<FormatException>(() => manifest.RequireCompatible("0.01.0", 2, 1, ContentHash));
        }
    }
}
