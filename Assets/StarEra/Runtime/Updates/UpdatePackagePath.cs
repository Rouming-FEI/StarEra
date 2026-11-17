using System;
using System.IO;
namespace StarEra.Updates
{
    internal static class UpdatePackagePath
    {
        internal static string Get(string packages, string id)
        {
            if (!UpdateState.IsId(id) || id == "builtin") throw new ArgumentException("A complete package ID is required.");
            // Base64url preserves all 256 identity bits while saving 21 path characters.
            var bytes = new byte[32];
            for (int i = 0; i < bytes.Length; i++) bytes[i] = Convert.ToByte(id.Substring(i * 2, 2), 16);
            string compact = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return Path.Combine(packages, compact);
        }
        internal static string Decode(string name)
        {
            if (name == null || name.Length != 43) return null;
            foreach (char c in name)
                if (!(c >= 'A' && c <= 'Z' || c >= 'a' && c <= 'z' || c >= '0' && c <= '9' || c == '-' || c == '_')) return null;
            try
            {
                byte[] bytes = Convert.FromBase64String(name.Replace('-', '+').Replace('_', '/') + "=");
                if (bytes.Length != 32 || Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_') != name) return null;
                return BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
            }
            catch (FormatException) { return null; }
        }
    }
}
