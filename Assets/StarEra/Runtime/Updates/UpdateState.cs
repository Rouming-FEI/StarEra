using System;
using System.Globalization;
namespace StarEra.Updates
{
    internal sealed class UpdateState
    {
        internal string Active = "builtin", Previous = "builtin", Rejected = "";
        internal int Confirmed;
        internal bool Pending;
        internal static bool IsId(string value)
        {
            if (value == "builtin") return true;
            if (value == null || value.Length != 64) return false;
            foreach (char c in value) if (!(c >= 'a' && c <= 'f' || c >= '0' && c <= '9')) return false;
            return true;
        }
        internal string Encode() => "starera-state/1\nactive=" + Active + "\nprevious=" + Previous
            + "\nconfirmed=" + Confirmed.ToString(CultureInfo.InvariantCulture) + "\npending=" + (Pending ? "1" : "0")
            + "\n\nrejected=" + Rejected + "\n";
        internal static UpdateState Parse(string text)
        {
            string[] lines = text.Split('\n');
            if (lines.Length != 8 || lines[0] != "starera-state/1" || lines[7] != "") throw new FormatException("Invalid update state.");
            string Field(int i, string key)
            {
                if (!lines[i].StartsWith(key + "=", StringComparison.Ordinal)) throw new FormatException("Invalid state field.");
                return lines[i].Substring(key.Length + 1);
            }
            var state = new UpdateState { Active = Field(1, "active"), Previous = Field(2, "previous"), Rejected = Field(6, "rejected") };
            string number = Field(3, "confirmed"), pending = Field(4, "pending");
            // Version 1 reserves line 5 for future state without accepting arbitrary data.
            if (!IsId(state.Active) || !IsId(state.Previous) || state.Rejected != "" && !IsId(state.Rejected)
                || !int.TryParse(number, NumberStyles.None, CultureInfo.InvariantCulture, out state.Confirmed)
                || state.Confirmed < 0 || number != state.Confirmed.ToString(CultureInfo.InvariantCulture)
                || pending != "0" && pending != "1" || lines[5] != "") throw new FormatException("Invalid update state values.");
            state.Pending = pending == "1"; return state;
        }
    }
}
