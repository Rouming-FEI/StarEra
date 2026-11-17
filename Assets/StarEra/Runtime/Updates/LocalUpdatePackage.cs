using System;
using System.IO;
using System.Security.Cryptography;
namespace StarEra.Updates
{
    public static class LocalUpdatePackage
    {
        public static SignedUpdatePackage Read(string directory, string keyId, RSAParameters publicKey,
            string client, int protocol, int presentation, string resources)
            => ReadCore(directory, keyId, publicKey, client, protocol, presentation, resources, false);
        public static SignedUpdatePackage ReadStartup(string directory, StartupTrust trust)
        {
            string content = Path.Combine(Path.GetFullPath(directory), "content");
            if (!Directory.Exists(content)) return Read(directory, trust.keyId, trust.PublicKey,
                trust.client, trust.protocol, trust.presentation, trust.resources);
            using var snapshot = ContentSnapshot.Open(content);
            return ReadCore(directory, trust.keyId, trust.PublicKey, trust.client, trust.protocol,
                trust.presentation, snapshot.Identity, true).WithContent(content);
        }
        private static SignedUpdatePackage ReadCore(string directory, string keyId, RSAParameters publicKey,
            string client, int protocol, int presentation, string resources, bool content)
        {
            if (directory == null) throw new ArgumentNullException(nameof(directory));
            string full = Path.GetFullPath(directory);
            for (var ancestor = new DirectoryInfo(full); ancestor != null; ancestor = ancestor.Parent)
                if ((ancestor.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new IOException("Package directory must not contain links.");
            int count = 0;
            foreach (string entry in Directory.EnumerateFileSystemEntries(full))
            {
                string name = Path.GetFileName(entry);
                if (++count > (content ? 4 : 3)) throw new IOException("Too many package entries.");
                if (content && name == "content") continue;
                if (name != "manifest.txt" && name != "manifest.sig" && name != "hud.lua")
                    throw new IOException("Unexpected package entry.");
                RequireFile(entry);
            }
            if (count != (content ? 4 : 3)) throw new IOException("Package file list is incomplete.");
            using var manifest = Open(Path.Combine(full, "manifest.txt"));
            using var signature = Open(Path.Combine(full, "manifest.sig"));
            using var hud = Open(Path.Combine(full, "hud.lua"));
            return SignedUpdatePackage.Verify(ReadBytes(manifest, 4096), ReadBytes(signature, 384, 384),
                ReadBytes(hud, 65536), keyId, publicKey, client, protocol, presentation, resources);
        }
        private static void RequireFile(string path)
        {
            if ((File.GetAttributes(path) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                throw new IOException("Package entries must be regular files.");
        }
        private static FileStream Open(string path)
        {
            RequireFile(path);
            return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        private static byte[] ReadBytes(FileStream stream, int limit, int exact = 0)
        {
            long length = stream.Length;
            if (length < 1 || length > limit || exact != 0 && length != exact)
                throw new IOException("Package file length is invalid.");
            var bytes = new byte[(int)length];
            int offset = 0;
            while (offset < bytes.Length)
            {
                int read = stream.Read(bytes, offset, bytes.Length - offset);
                if (read == 0) throw new IOException("Package file was truncated.");
                offset += read;
            }
            if (stream.ReadByte() != -1) throw new IOException("Package file grew during reading.");
            return bytes;
        }
    }
}
