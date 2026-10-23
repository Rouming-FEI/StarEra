using System;
using System.IO;
using System.Text;
namespace StarEra.Updates
{
    internal static class UpdateFiles
    {
        internal static void RequirePath(string path)
        {
            for (var item = new DirectoryInfo(Path.GetFullPath(path)); item != null; item = item.Parent)
                if (item.Exists && (item.Attributes & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Update paths must not contain links.");
            if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Update files must not be links.");
        }
        internal static string ReadState(string path)
        {
            RequirePath(path);
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (stream.Length < 1 || stream.Length > 4096) throw new IOException("Invalid update state size.");
            using var reader = new StreamReader(stream, new UTF8Encoding(false, true), false);
            return reader.ReadToEnd();
        }
        internal static void WriteState(string path, string text)
        {
            RequirePath(path);
            string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                byte[] bytes = Encoding.ASCII.GetBytes(text);
                using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                { stream.Write(bytes, 0, bytes.Length); stream.Flush(true); }
                if (File.Exists(path)) File.Replace(temporary, path, null);
                else File.Move(temporary, path);
            }
            finally { if (File.Exists(temporary)) File.Delete(temporary); }
        }
        internal static void CopyPackage(string source, string target)
        {
            RequirePath(source); RequirePath(target);
            Directory.CreateDirectory(target);
            foreach (string name in new[] { "manifest.txt", "manifest.sig", "hud.lua" })
            {
                string from = Path.Combine(source, name); RequirePath(from);
                using var input = new FileStream(from, FileMode.Open, FileAccess.Read, FileShare.Read);
                int limit = name == "manifest.sig" ? 384 : name == "manifest.txt" ? 4096 : 65536;
                if (input.Length < 1 || input.Length > limit) throw new IOException("Invalid staged file size.");
                using var output = new FileStream(Path.Combine(target, name), FileMode.CreateNew, FileAccess.Write, FileShare.None);
                input.CopyTo(output, 8192); output.Flush(true);
                if (output.Length > limit) throw new IOException("Staged file grew.");
            }
            string content = Path.Combine(source, "content");
            if (Directory.Exists(content))
            {
                using var snapshot = ContentSnapshot.Open(content);
                foreach (string name in snapshot.Paths)
                {
                    string destination = Path.Combine(target, "content", name);
                    Directory.CreateDirectory(Path.GetDirectoryName(destination));
                    using var input = new FileStream(Path.Combine(content, name), FileMode.Open, FileAccess.Read, FileShare.Read);
                    using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                    input.CopyTo(output, 8192); output.Flush(true);
                }
            }
        }
        internal static void DeleteOwned(string path)
        {
            if (!Directory.Exists(path)) return;
            RequirePath(path);
            // Check each entry before recursion; never traverse a junction during cleanup.
            foreach (string item in Directory.GetFileSystemEntries(path))
            {
                if ((File.GetAttributes(item) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked update entry cannot be cleaned.");
                if (Directory.Exists(item)) DeleteOwned(item); else File.Delete(item);
            }
            Directory.Delete(path);
        }
    }
}
