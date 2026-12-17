// Sounding · Annotation drafts
//
// Purpose
//   Keep user edits separate from immutable recorded evidence.
// Responsibilities
//   Resolve overrides, additions, and original display values.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace Sounding
{
    /// <summary>
    /// Mutable review data for one frozen or reopened recording. Keys name recorded objects,
    /// never positions in the currently visible tree. A null override restores the original.
    /// </summary>
    internal sealed partial class AnnotationBook
    {
        internal const int Capacity = 512;
        private readonly Guid session, capture;
        private readonly string reference;
        private readonly Dictionary<(string Id, string Field), string> edits = new Dictionary<(string, string), string>();
        private readonly List<Bookmark> additions = new List<Bookmark>();
        // Overrides can change in place, so compare their values with the saved copy.
        // Retrospective bookmarks are append-only and need only a saved count.
        private Dictionary<(string, string), string>? saved;
        private int savedCount;
        private volatile bool dirty;
        internal bool Dirty => dirty;
        internal long Version { get; private set; }
        internal IReadOnlyList<Bookmark> Additions => additions;
        internal bool Available => reference.Length != 0;
        internal bool ReadOnly { get; private set; }
        internal volatile string? Error;
        internal string? Correction { get; private set; }
        internal int? NativeError { get; private set; }

        /// <summary>Binds a separate draft to the recording GUIDs and short reference.</summary>
        internal AnnotationBook(Guid session, Guid capture, string reference)
        {
            this.session = session;
            this.capture = capture;
            this.reference = reference;
        }

        /// <summary>Returns the override, including an explicit empty string, or null to use the original.</summary>
        internal string? Get(string id, string field) => edits.TryGetValue((id, field), out var value) ? value : null;

        /// <summary>Checks for text overrides on this object, including a phase's closing note.</summary>
        internal bool Edited(string id) => Get(id, "label") != null || Get(id, "category") != null ||
            Get(id, "note") != null || Get(id, "closing") != null;

        /// <summary>Requires a positive ordinal in the canonical prefixed form with at least four digits.</summary>
        private static bool ValidId(string id, char prefix) =>
            id.Length >= 5 && id[0] == prefix && long.TryParse(id.Substring(1), NumberStyles.None,
                CultureInfo.InvariantCulture, out long n) && n > 0 && n.ToString("D4", CultureInfo.InvariantCulture) == id.Substring(1);

        /// <summary>Limits recording-wide and phase-only fields to their respective targets.</summary>
        private static bool ValidField(string id, string field)
        {
            if (id == "") return field == "note";
            if (field == "closing") return ValidId(id, 'P');
            return (field == "label" || field == "category" || field == "note") &&
                (ValidId(id, 'P') || ValidId(id, 'M') || ValidId(id, 'A'));
        }

        /// <summary>Applies the field's length, privacy, and blank-value rules to proposed text.</summary>
        internal static bool ValidText(string id, string field, string value) =>
            RecordingText.Valid(value, id == "" ? 1024 : field == "label" ? 96 : field == "category" ? 32 : 256,
                field != "label");

        // Text edits can temporarily be invalid while typing. Keep them as drafts and
        // validate again on publication, so a failed save never loses the user's input.
        /// <summary>Changes one draft field or restores its original value on null, then compares against the saved revision.</summary>
        internal void Set(string id, string field, string? value)
        {
            if (!ValidField(id, field)) throw new ArgumentException("Unknown annotation field.");
            if (Get(id, field) == value) return;
            if (value == null) edits.Remove((id, field));
            else edits[(id, field)] = value;
            Version++;
            dirty = additions.Count != savedCount || edits.Count != (saved?.Count ?? 0);
            if (!dirty && saved != null)
                foreach (var pair in edits)
                    if (!saved.TryGetValue(pair.Key, out var prior) || prior != pair.Value) { dirty = true; break; }
            if (!dirty) Error = null;
        }

        /// <summary>Associate an independent A reference with the original monotonic tick and optional frame.</summary>
        internal string Add(long? frame, long ticks, string label, string category, string note)
        {
            if (additions.Count == Capacity || frame <= 0 || !RecordingText.Valid(label, 96, false) ||
                !RecordingText.Valid(category, 32, true) || !RecordingText.Valid(note, 256, true))
                throw new InvalidDataException("Invalid retrospective bookmark or bookmark limit reached.");
            string id = "A" + (additions.Count + 1).ToString("D4", CultureInfo.InvariantCulture);
            additions.Add(new Bookmark { Reference = id, Origin = "annotation", Frame = frame, Ticks = ticks,
                Label = label, Category = category, Note = note });
            dirty = true;
            Version++;
            return id;
        }

        /// <summary>Applies display overrides to a copy of the bookmark.</summary>
        internal Bookmark Display(Bookmark marker, string id)
        {
            marker.Label = Get(id, "label") ?? marker.Label;
            marker.Category = Get(id, "category") ?? marker.Category;
            marker.Note = Get(id, "note") ?? marker.Note;
            return marker;
        }

        /// <summary>Records the current draft as clean after a successful load or publication.</summary>
        private void Accept()
        {
            saved = new Dictionary<(string, string), string>(edits);
            savedCount = additions.Count;
            Error = null;
            Correction = null;
            NativeError = null;
            dirty = false;
        }

#if !SOUNDING_READER
        // Called only while the writer owns the frozen capture. Publication of the
        // measured data has already succeeded and cannot be reversed by this write.
        /// <summary>Attempts a dirty save and retains the draft and diagnostic details on failure.</summary>
        internal void TrySave(string path)
        {
            if (!Dirty) return;
            try { Save(path); }
            catch (Exception error)
            {
                NativeError = error.HResult;
                Correction = error is InvalidDataException ? "Check the text and recording identity." :
                    "Check permissions and conflicting revisions before retrying.";
                Error = SessionAllocationException.StorageReason(error);
            }
        }
#endif

    }
}
