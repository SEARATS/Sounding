// Sounding · Revision-specific method evidence
//
// Purpose
//   Resolve each synthetic observation using the registration and coverage at entry.
// Responsibilities
//   Preserve selected definitions, possible targets, and ownership uncertainty in final recordings.
// Threading and performance
//   The main thread projects metadata at publication and ingests numeric spans during reduction.
//   A sealed history contains no reflection objects and is safe for the final writer.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Sounding
{
    internal sealed class MethodHistory
    {
        // This bounded synthetic detail is independent of the planned probe buffers.
        private const int MaxRevisions = 64, MaxSpans = 4096, MaxMetadata = 1024 * 1024;
        private readonly List<Segment> segments = new List<Segment>();
        private readonly List<(int Segment, int Slot, long Start, long End)> spans =
            new List<(int, int, long, long)>();
        internal IReadOnlyList<Segment> Segments => segments.AsReadOnly();
        private int metadataBytes;
        private bool sealedForWrites;
        private long totalDuration;

        /// <summary>One immutable publication, with dense slots local to this revision only.</summary>
        internal sealed class Segment
        {
            internal int Revision { get; }
            internal int Coverage { get; }
            internal long Start { get; }
            internal JsonElement Evidence { get; }
            internal JsonElement Methods => Evidence.GetProperty("methods");

            /// <summary>Retains a detached snapshot and the coverage epoch derived from its selected keys.</summary>
            internal Segment(JsonElement evidence, int coverage)
            {
                Evidence = evidence;
                Revision = evidence.GetProperty("revision").GetInt32();
                Start = evidence.GetProperty("start").GetInt64();
                Coverage = coverage;
            }
        }

#if !SOUNDING_READER
        /// <summary>Publishes a scan and the ordered set of bodies covered from this tick onward.</summary>
        /// <param name="catalog">The newly scanned, immutable catalog.</param>
        /// <param name="start">First eligible entry tick in the capture clock.</param>
        /// <param name="selected">Covered bodies from this scan, in slot order. Empty means no coverage.</param>
        /// <returns>The binding to retain with entries, including calls that exit after another publication.</returns>
        internal Segment Publish(MethodCatalog catalog, long start, params CatalogBody[] selected)
        {
            Require(!sealedForWrites && segments.Count < MaxRevisions && selected.Length <= 256);
            var members = new HashSet<CatalogBody>(catalog.Bodies);
            Require(selected.All(members.Contains));
            using var buffer = new MemoryStream();
            using (var json = new Utf8JsonWriter(buffer))
            {
                json.WriteStartObject();
                json.WriteNumber("revision", catalog.Revision);
                json.WriteNumber("start", start);
                json.WriteString("scanned_utc", catalog.ScannedUtc);
                json.WriteBoolean("limited", catalog.Limited);
                json.WriteNumber("errors", catalog.Errors);
                json.WriteStartArray("methods");
                foreach (var body in selected)
                {
                    WriteBody(json, body);
                    Require(json.BytesCommitted + json.BytesPending <= MaxMetadata - metadataBytes);
                }
                json.WriteEndArray();
                json.WriteEndObject();
            }
            using var document = JsonDocument.Parse(buffer.ToArray());
            return AddSegment(document.RootElement);
        }

        /// <summary>Projects the loaded identity and its evidence without carrying runtime handles to the writer.</summary>
        private static void WriteBody(Utf8JsonWriter json, CatalogBody body)
        {
            void Identity(MethodIdentity method)
            {
                json.WriteString("module", method.ModuleId);
                json.WriteNumber("token", method.Token);
                json.WriteString("type", method.DeclaringType);
                json.WriteString("signature", method.Signature);
            }
            json.WriteStartObject();
            Identity(body.Identity);
            json.WriteString("basis", body.Ownership.Basis.ToString());
            json.WriteString("owner", body.Ownership.Owner?.Type.FullName);
            json.WriteStartArray("candidates");
            foreach (var entry in body.Ownership.Candidates) json.WriteStringValue(entry.Type.FullName);
            json.WriteEndArray();
            json.WriteStartArray("patches");
            foreach (var patch in body.Patches)
            {
                json.WriteStartObject();
                Identity(patch.Target);
                json.WriteString("role", patch.Role.ToString());
                json.WriteString("claim", patch.Owner);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
#endif

        /// <summary>Checks effective module and definition identity independently of the display text.</summary>
        private static (Guid, int) Key(JsonElement method)
        {
            var module = method.GetProperty("module").GetGuid();
            int token = method.GetProperty("token").GetInt32();
            Require(module != Guid.Empty && token > 0x06000000 && token <= 0x06ffffff &&
                !string.IsNullOrEmpty(method.GetProperty("type").GetString()) &&
                !string.IsNullOrEmpty(method.GetProperty("signature").GetString()));
            return (module, token);
        }

        /// <summary>Recomputes coverage by set equality so reordering slots cannot create a false change.</summary>
        private Segment AddSegment(JsonElement value)
        {
            int bytes = System.Text.Encoding.UTF8.GetByteCount(value.GetRawText());
            Require(bytes <= MaxMetadata - metadataBytes && segments.Count < MaxRevisions &&
                value.GetProperty("methods").GetArrayLength() <= 256 &&
                value.GetProperty("scanned_utc").GetDateTimeOffset().Offset == TimeSpan.Zero &&
                value.GetProperty("errors").GetInt32() >= 0);
            _ = value.GetProperty("limited").GetBoolean();
            var keys = new HashSet<(Guid, int)>();
            foreach (var method in value.GetProperty("methods").EnumerateArray())
            {
                Require(keys.Add(Key(method)));
                string? basis = method.GetProperty("basis").GetString();
                string? owner = method.GetProperty("owner").GetString();
                var candidates = method.GetProperty("candidates");
                bool resolved = basis == "EntryType" || basis == "PatchGuid" || basis == "Assembly";
                Require(resolved ? !string.IsNullOrEmpty(owner) && candidates.GetArrayLength() == 0 :
                    owner == null && (basis == "Unknown" ? candidates.GetArrayLength() == 0 :
                    (basis == "Shared" || basis == "Candidate") && candidates.GetArrayLength() > 0));
                foreach (var candidate in candidates.EnumerateArray()) Require(!string.IsNullOrEmpty(candidate.GetString()));
                foreach (var patch in method.GetProperty("patches").EnumerateArray())
                {
                    Key(patch);
                    Require(!string.IsNullOrEmpty(patch.GetProperty("role").GetString()) &&
                        patch.GetProperty("claim").GetString() != null);
                }
            }
            var prior = segments.LastOrDefault();
            bool changed = prior == null || !keys.SetEquals(prior.Methods.EnumerateArray().Select(Key));
            var next = new Segment(value.Clone(), (prior?.Coverage ?? 0) + (changed ? 1 : 0));
            Require(next.Revision > (prior?.Revision ?? 0) && (prior == null || next.Start >= prior.Start) &&
                (spans.Count == 0 || spans.All(s => s.Start < next.Start)));
            segments.Add(next);
            metadataBytes += bytes;
            return next;
        }

        /// <summary>Accepts a completed span against its entry binding, even after a later rescan.</summary>
        /// <param name="segment">Publication retained at entry in this capture.</param>
        /// <param name="slot">Index in that publication's covered set.</param>
        /// <param name="start">Inclusive entry tick.</param>
        /// <param name="end">Exclusive exit tick.</param>
        internal void Append(Segment segment, int slot, long start, long end)
        {
            int index = segments.IndexOf(segment);
            Require(!sealedForWrites && spans.Count < MaxSpans && index >= 0 &&
                slot >= 0 && slot < segment.Methods.GetArrayLength() && start >= segment.Start && end >= start &&
                (index + 1 == segments.Count || start < segments[index + 1].Start));
            ulong duration = unchecked((ulong)(end - start));
            Require(duration <= (ulong)(long.MaxValue - totalDuration));
            totalDuration += (long)duration;
            spans.Add((index, slot, start, end));
        }

        /// <summary>Counts entries and sums elapsed ticks per publication and slot, without combining different owners.</summary>
        internal IEnumerable<(Segment Segment, JsonElement Body, int Calls, long Ticks)> Reduce()
        {
            foreach (var group in spans.GroupBy(s => (s.Segment, s.Slot)))
            {
                var segment = segments[group.Key.Segment];
                yield return (segment, segment.Methods[group.Key.Slot], group.Count(), group.Sum(s => s.End - s.Start));
            }
        }

        /// <summary>Closes the history before frozen review or export.</summary>
        internal void Seal() => sealedForWrites = true;

        /// <summary>Checks the shared capture clock on both sides of publication.</summary>
        private void CheckBounds(long start, long end) =>
            Require(segments.All(s => s.Start >= start && s.Start <= end) && spans.All(s => s.End <= end));

#if !SOUNDING_READER
        /// <summary>Writes only the optional final evidence, leaving baseline and checkpoint recordings unchanged.</summary>
        internal void Write(Utf8JsonWriter json, long start, long end)
        {
            Require(sealedForWrites);
            CheckBounds(start, end);
            json.WriteStartObject("method_history");
            json.WriteStartArray("segments");
            foreach (var segment in segments) segment.Evidence.WriteTo(json);
            json.WriteEndArray();
            json.WriteStartArray("spans");
            foreach (var span in spans)
            {
                json.WriteStartObject();
                json.WriteNumber("revision", segments[span.Segment].Revision);
                json.WriteNumber("slot", span.Slot);
                json.WriteNumber("start", span.Start);
                json.WriteNumber("end", span.End);
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
#endif

        /// <summary>Reconstructs the original bindings without consulting installed assemblies or a current catalog.</summary>
        /// <param name="value">Optional final manifest member when present.</param>
        /// <param name="start">Capture start tick.</param>
        /// <param name="end">Capture cutoff tick.</param>
        /// <returns>Sealed evidence with the same reduction rules as the live recording.</returns>
        internal static MethodHistory Read(JsonElement value, long start, long end)
        {
            var result = new MethodHistory();
            foreach (var segment in value.GetProperty("segments").EnumerateArray()) result.AddSegment(segment);
            var index = result.segments.ToDictionary(s => s.Revision);
            foreach (var span in value.GetProperty("spans").EnumerateArray())
                result.Append(index[span.GetProperty("revision").GetInt32()], span.GetProperty("slot").GetInt32(),
                    span.GetProperty("start").GetInt64(), span.GetProperty("end").GetInt64());
            result.CheckBounds(start, end);
            result.Seal();
            return result;
        }

        /// <summary>Rejects missing or contradictory evidence instead of substituting a newer registration.</summary>
        private static void Require(bool valid)
        {
            if (!valid) throw new InvalidDataException("Invalid or excessive method history.");
        }
    }
}
