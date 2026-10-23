using System;
using System.Security.Cryptography;
namespace StarEra.Updates
{
    [Serializable]
    public sealed class StartupTrust
    {
        public string keyId, modulus, exponent, client, resources;
        public int protocol, presentation, minimumScript;
        public RSAParameters PublicKey => new RSAParameters { Modulus = Convert.FromBase64String(modulus), Exponent = Convert.FromBase64String(exponent) };
        public void Validate()
        {
            if (protocol != 2 || presentation != 1 || minimumScript < 0 || !Version.TryParse(client, out var version)
                || version.Build < 0 || keyId == null || keyId.Length < 1 || keyId.Length > 32
                || resources == null || resources.Length != 64) throw new FormatException("Invalid startup trust configuration.");
            foreach (char c in keyId) if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-')) throw new FormatException("Invalid signing key ID.");
            foreach (char c in resources) if (!(c >= '0' && c <= '9' || c >= 'a' && c <= 'f')) throw new FormatException("Invalid content identity.");
            var key = PublicKey;
            if (key.Modulus.Length != 384 || key.Modulus[0] < 128 || key.Exponent.Length < 1 || key.Exponent.Length > 4)
                throw new FormatException("RSA-3072 public key is required.");
            using var rsa = RSA.Create(); rsa.ImportParameters(key);
        }
    }
}
