using System;
using System.Globalization;

namespace Sounding
{
    internal static class RecordingText
    {
        private static readonly string User = Environment.UserName;
        private static readonly string Machine = Environment.MachineName;

        internal static bool Valid(string value, int limit, bool allowEmpty)
        {
            if (value.Length == 0) return allowEmpty;
            // Bound the work even when a text element contains many combining marks.
            if (value.Length > (long)limit * 8 || string.IsNullOrWhiteSpace(value) ||
                Identifies(User) || Identifies(Machine)) return false;

            for (int i = 0; i < value.Length; i++)
            {
                char c = value[i];
                if (char.IsControl(c) || c == '\u2028' || c == '\u2029' || c == '\\' ||
                    c == '/' && (i == 0 || StartsPath(value[i - 1]))) return false;
                if (char.IsSurrogate(c))
                {
                    if (i + 1 == value.Length || !char.IsSurrogatePair(c, value[i + 1])) return false;
                    i++;
                }
            }
            return value.Length <= limit || StringInfo.ParseCombiningCharacters(value).Length <= limit;

            bool Identifies(string name) => name.Length > 0 &&
                value.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool StartsPath(char previous) => char.IsWhiteSpace(previous) ||
            ":=([{\"'\u2018\u201c".IndexOf(previous) >= 0;
    }
}
