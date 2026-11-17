using System;
using System.Globalization;
using System.Text;
namespace StarEra.Updates
{
    public sealed class UpdateManifest
    {
        public string KeyId { get; }
        public int Sequence { get; }
        public string MinimumClient { get; }
        public int Protocol { get; }
        public int Presentation { get; }
        public string Resources { get; }
        public int HudBytes { get; }
        public string HudSha256 { get; }
        private UpdateManifest(string[] lines)
        {
            KeyId = Field(lines[1], "key");
            if (KeyId.Length == 0 || KeyId.Length > 32) throw new FormatException("Invalid key ID.");
            foreach (char value in KeyId)
                if (!(value >= 'a' && value <= 'z' || value >= 'A' && value <= 'Z'
                    || value >= '0' && value <= '9' || value == '-')) throw new FormatException("Invalid key ID.");
            Sequence = Number(Field(lines[2], "sequence"), 1, int.MaxValue);
            MinimumClient = Field(lines[3], "minimumClient"); Version(MinimumClient);
            Protocol = Number(Field(lines[4], "protocol"), 1, int.MaxValue);
            Presentation = Number(Field(lines[5], "presentation"), 1, int.MaxValue);
            Resources = Hash(Field(lines[6], "resources"));
            HudBytes = Number(Field(lines[7], "hudBytes"), 1, 65536);
            HudSha256 = Hash(Field(lines[8], "hudSha256"));
        }
        public static UpdateManifest Parse(byte[] bytes)
        {
            if (bytes == null) throw new ArgumentNullException(nameof(bytes));
            if (bytes.Length == 0 || bytes.Length > 4096) throw new FormatException("Manifest size is invalid.");
            foreach (byte value in bytes)
                if (value != 10 && (value < 32 || value > 126)) throw new FormatException("Manifest requires ASCII and LF.");
            string[] lines = Encoding.ASCII.GetString(bytes).Split('\n');
            if (lines.Length != 10 || lines[0] != "starera-update/1" || lines[9] != "")
                throw new FormatException("Invalid manifest layout.");
            return new UpdateManifest(lines);
        }
        public void RequireCompatible(string client, int protocol, int presentation, string resources)
        {
            int[] actual = Version(client), minimum = Version(MinimumClient);
            bool older = false;
            for (int index = 0; index < 3; index++)
            {
                if (actual[index] == minimum[index]) continue;
                older = actual[index] < minimum[index]; break;
            }
            if (older || protocol != Protocol || presentation != Presentation
                || !string.Equals(resources, Resources, StringComparison.Ordinal))
                throw new InvalidOperationException("Update package is incompatible with this client.");
        }
        private static string Field(string line, string key)
        {
            string prefix = key + "=";
            if (!line.StartsWith(prefix, StringComparison.Ordinal)) throw new FormatException("Invalid field: " + key);
            return line.Substring(prefix.Length);
        }
        private static int Number(string text, int minimum, int maximum)
        {
            if (text.Length == 0 || text.Length > 10 || text.Length > 1 && text[0] == '0')
                throw new FormatException("Invalid canonical integer.");
            foreach (char value in text)
                if (value < '0' || value > '9') throw new FormatException("Invalid canonical integer.");
            if (!int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                || number < minimum || number > maximum) throw new FormatException("Integer outside allowed range.");
            return number;
        }
        private static int[] Version(string text)
        {
            if (text == null || text.Length > 32) throw new FormatException("Invalid client version.");
            string[] parts = text.Split('.');
            if (parts.Length != 3) throw new FormatException("Client version requires three components.");
            return new[] { Number(parts[0], 0, int.MaxValue), Number(parts[1], 0, int.MaxValue), Number(parts[2], 0, int.MaxValue) };
        }
        private static string Hash(string text)
        {
            if (text.Length != 64) throw new FormatException("Invalid SHA-256 value.");
            foreach (char value in text)
                if (!(value >= '0' && value <= '9' || value >= 'a' && value <= 'f'))
                    throw new FormatException("SHA-256 requires lowercase hex.");
            return text;
        }
    }
}
