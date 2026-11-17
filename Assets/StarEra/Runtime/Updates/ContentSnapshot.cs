using System;
using System.IO;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
namespace StarEra.Updates
{
    public sealed class ContentSnapshot : IDisposable
    {
        public string Identity { get; private set; }
        public string[] Paths { get; private set; }
        private readonly List<FileStream> held = new List<FileStream>();
        public static ContentSnapshot Open(string directory)
        {
            directory = Path.GetFullPath(directory); UpdateFiles.RequirePath(directory);
            var result = new ContentSnapshot();
            try
            {
                var files = new SortedDictionary<string, string>(StringComparer.Ordinal);
                var pending = new Stack<string>(); pending.Push(directory); long total = 0;
                while (pending.Count != 0)
                {
                    foreach (string path in Directory.GetFileSystemEntries(pending.Pop()))
                    {
                        var attributes = File.GetAttributes(path);
                        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new IOException("Linked content is forbidden.");
                        string relative = path.Substring(directory.Length + 1).Replace('\\', '/');
                        if (relative.Length > 200 || relative.Split('/').Length > 8) throw new IOException("Content path exceeds bounds.");
                        foreach (char c in relative)
                            if (!(c >= 'a' && c <= 'z' || c >= 'A' && c <= 'Z' || c >= '0' && c <= '9'
                                || c == '.' || c == '_' || c == '-' || c == '/')) throw new IOException("Invalid content path.");
                        if ((attributes & FileAttributes.Directory) != 0) { pending.Push(path); continue; }
                        if (files.Count >= 512) throw new IOException("Too many content files.");
                        var input = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                        result.held.Add(input); total += input.Length;
                        if (input.Length > 268435456 || total > 2147483648L) throw new IOException("Content size exceeds bounds.");
                        using var hash = SHA256.Create();
                        files.Add(relative, Hex(hash.ComputeHash(input)));
                    }
                }
                if (!files.ContainsKey("catalog.bin") || !files.ContainsKey("settings.json"))
                    throw new IOException("Complete Addressables runtime content is required.");
                var rows = new StringBuilder();
                foreach (var file in files) rows.Append(file.Key).Append('\n').Append(file.Value).Append('\n');
                using (var hash = SHA256.Create()) result.Identity = Hex(hash.ComputeHash(Encoding.UTF8.GetBytes(rows.ToString())));
                result.Paths = new string[files.Count]; files.Keys.CopyTo(result.Paths, 0);
                return result;
            }
            catch { result.Dispose(); throw; }
        }
        private static string Hex(byte[] bytes) => BitConverter.ToString(bytes).Replace("-", "").ToLowerInvariant();
        public void Dispose() { foreach (var stream in held) stream.Dispose(); held.Clear(); }
    }
}
