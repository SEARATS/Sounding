// Sounding · CSV capture decoding
//
// Purpose
//   Decode the one-record-per-line CSV used by stored observations.
// Responsibilities
//   Resolve compatible headers and enforce the field encodings used by the capture reader.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace Sounding
{
    internal sealed class CaptureCsv
    {
        private readonly Dictionary<string, int> columns = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<string> cells = new List<string>();
        private readonly StringBuilder quoted = new StringBuilder();
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        /// <summary>Requires the known columns and indexes all names so compatible versions can reorder or add fields.</summary>
        internal CaptureCsv(string? header, string required)
        {
            Split(header ?? throw new InvalidDataException("Missing CSV header."));
            for (int i = 0; i < cells.Count; i++)
                if (cells[i].Length == 0 || !columns.TryAdd(cells[i], i))
                    throw new InvalidDataException("Empty or duplicate column.");
            foreach (var name in required.Split(','))
                if (!columns.ContainsKey(name)) throw new InvalidDataException("Missing column " + name);
        }

        /// <summary>Loads one record and requires the same field count as the header.</summary>
        internal void Read(string line)
        {
            Split(line);
            if (cells.Count != columns.Count) throw new InvalidDataException("Wrong number of fields.");
        }

        /// <summary>Decodes one physical line, including empty fields and doubled quotes.</summary>
        private void Split(string line)
        {
            cells.Clear();
            int pos = 0;
            while (true)
            {
                if (pos < line.Length && line[pos] == '"')
                {
                    quoted.Clear();
                    pos++;
                    while (true)
                    {
                        if (pos == line.Length) throw new InvalidDataException("Unterminated field.");
                        char c = line[pos++];
                        if (c != '"') quoted.Append(c);
                        else if (pos == line.Length || line[pos] != '"') break;
                        else { pos++; quoted.Append('"'); }
                    }
                    cells.Add(quoted.ToString());
                }
                else
                {
                    int start = pos;
                    while (pos < line.Length && line[pos] != ',')
                        if (line[pos++] == '"') throw new InvalidDataException("Unexpected quote.");
                    cells.Add(line.Substring(start, pos - start));
                }
                if (pos == line.Length) return;
                if (line[pos++] != ',') throw new InvalidDataException("Missing field delimiter.");
            }
        }

        internal string this[string name] => cells[columns[name]];
        /// <summary>Parses an invariant signed integer with no surrounding whitespace.</summary>
        internal long Long(string name) => long.Parse(this[name], NumberStyles.AllowLeadingSign, Invariant);
        /// <summary>Parses an invariant unsigned integer with no surrounding whitespace.</summary>
        internal ulong Unsigned(string name) => ulong.Parse(this[name], NumberStyles.None, Invariant);
        /// <summary>Reads a signed integer or treats an empty field as missing.</summary>
        internal long? Optional(string name) => this[name].Length == 0 ? (long?)null : Long(name);

        /// <summary>Reads a finite invariant number or treats an empty field as missing.</summary>
        internal double? Real(string name)
        {
            if (this[name].Length == 0) return null;
            double d = double.Parse(this[name], NumberStyles.Float, Invariant);
            if (!double.IsFinite(d)) throw new InvalidDataException("Non-finite " + name);
            return d;
        }

        /// <summary>Requires an exact declared enum name, including case.</summary>
        internal T Token<T>(string name) where T : struct, Enum =>
            Enum.TryParse<T>(this[name], out var value) && Enum.IsDefined(typeof(T), value) && value.ToString() == this[name]
                ? value : throw new InvalidDataException("Unknown " + name);

        /// <summary>Requires either a nonnegative reading or an explicit reason for a missing value.</summary>
        internal CounterValue Counter(string name, string reason)
        {
            long? value = Optional(name);
            if (value >= 0 && this[reason].Length == 0) return new CounterValue(value.Value);
            if (!value.HasValue)
            {
                var missing = Token<Missing>(reason);
                if (missing != Missing.None) return CounterValue.Absent(missing);
            }
            throw new InvalidDataException("Inconsistent value and reason for " + name);
        }
    }
}
