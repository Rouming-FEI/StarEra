using System;
using System.Security.Cryptography;
using System.Text;
namespace StarEra.Updates
{
    public sealed class SignedUpdatePackage
    {
        public UpdateManifest Manifest { get; }
        public string Id { get; }
        public string Script { get; }
        public string ContentDirectory { get; private set; }
        internal SignedUpdatePackage WithContent(string directory)
            => new SignedUpdatePackage(Manifest, Id, Script) { ContentDirectory = directory };
        private SignedUpdatePackage(UpdateManifest manifest, string id, string script)
        { Manifest = manifest; Id = id; Script = script; }
        public static SignedUpdatePackage Verify(byte[] manifest, byte[] signature, byte[] hud,
            string keyId, RSAParameters publicKey, string client, int protocol, int presentation, string resources)
        {
            if (manifest == null) throw new ArgumentNullException(nameof(manifest));
            if (signature == null) throw new ArgumentNullException(nameof(signature));
            if (hud == null) throw new ArgumentNullException(nameof(hud));
            if (manifest.Length == 0 || manifest.Length > 4096 || signature.Length != 384
                || hud.Length == 0 || hud.Length > 65536) throw new FormatException("Invalid package size.");
            if (publicKey.Modulus == null || publicKey.Modulus.Length != 384 || publicKey.Modulus[0] < 128
                || publicKey.Exponent == null || publicKey.Exponent.Length == 0 || publicKey.Exponent.Length > 4)
                throw new ArgumentException("A 3072-bit RSA public key is required.", nameof(publicKey));
            // Authenticate and decode the same bounded snapshots; never retain caller-owned arrays.
            manifest = (byte[])manifest.Clone(); signature = (byte[])signature.Clone(); hud = (byte[])hud.Clone();
            using (var verifier = RSA.Create())
            {
                verifier.ImportParameters(new RSAParameters
                {
                    Modulus = (byte[])publicKey.Modulus.Clone(), Exponent = (byte[])publicKey.Exponent.Clone()
                });
                if (!verifier.VerifyData(manifest, signature, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1))
                    throw new CryptographicException("Manifest signature is invalid.");
            }
            var parsed = UpdateManifest.Parse(manifest);
            if (!string.Equals(parsed.KeyId, keyId, StringComparison.Ordinal))
                throw new CryptographicException("Manifest signer ID is not trusted.");
            parsed.RequireCompatible(client, protocol, presentation, resources);
            if (parsed.HudBytes != hud.Length || !string.Equals(parsed.HudSha256, Digest(hud), StringComparison.Ordinal))
                throw new CryptographicException("HUD content differs from the signed manifest.");
            string script = new UTF8Encoding(false, true).GetString(hud);
            return new SignedUpdatePackage(parsed, Digest(manifest), script);
        }
        private static string Digest(byte[] bytes)
        {
            using var hash = SHA256.Create();
            return BitConverter.ToString(hash.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }
    }
}
