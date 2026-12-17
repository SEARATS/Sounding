// Sounding · Recording text validation
//
// Purpose
//   Validate shareable descriptions and investigation text at input boundaries.
// Responsibilities
//   Enforce field limits, check for local identifiers and path-like text, and
//   reject malformed or multiline input while preserving accepted Unicode text.
// Design references
//   Sections 05 and 15–18 of the development specification.

using System;
using System.Globalization;

namespace Sounding
{
    internal static class RecordingText
    {
        private static readonly string User = Environment.UserName;
        private static readonly string Machine = Environment.MachineName;

        /// <summary>
        /// Checks a nonblank value against the field's text-element limit and the storage limit
        /// of eight UTF-16 code units per allowed element. The empty string follows the field's optionality.
        /// </summary>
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
            // Only count text elements when the UTF-16 length alone cannot establish that the value fits.
            return value.Length <= limit || StringInfo.ParseCombiningCharacters(value).Length <= limit;

            bool Identifies(string name) => name.Length > 0 &&
                value.IndexOf(name, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Recognizes selected delimiters before a slash. Other punctuation can hide an embedded path.</summary>
        private static bool StartsPath(char previous) => char.IsWhiteSpace(previous) ||
            ":=([{`\"'\u2018\u201c".IndexOf(previous) >= 0;
    }
}
