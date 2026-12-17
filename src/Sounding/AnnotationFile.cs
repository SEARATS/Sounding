// Sounding · Annotation storage
//
// Purpose
//   Share validated annotation files across saved representations.
// Responsibilities
//   Check identity and override targets, and publish drafts from the recorder.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Sounding
{
    internal sealed partial class AnnotationBook
    {
        private const string Extension = ".annotations.json";
        private const int MaximumBytes = 8 * 1024 * 1024;
        private const int MaximumFields = 4 * PhaseHistory.Capacity + 3 * (MarkerHistory.Capacity + Capacity) + 1;
        private DateTimeOffset created;
        private byte[]? baseline;

        // An explicit read of an original must not depend on other copies in
        // its directory when there is no supplementary evidence to apply.
        internal static bool Present(string finalPath, string reference)
        {
            string? folder = Path.GetDirectoryName(Path.GetFullPath(finalPath).TrimEnd(
                Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            if (folder == null) return false;
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
                if (IsSource(entry.Name, reference)) return true;
            return false;
        }

        private static bool IsSource(string name, string id) =>
            name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) &&
            (name.Equals(id + Extension, StringComparison.OrdinalIgnoreCase) ||
             name.StartsWith(id + "_", StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// Open the single sibling shared by all matching representations. A missing file
        /// is a clean draft. Callers report malformed supplementary evidence independently.
        /// </summary>
        internal static AnnotationBook Load(string finalPath, Guid session, Guid capture, string reference)
        {
            var book = new AnnotationBook(session, capture, reference);
            string path = book.Resolve(finalPath);
            var bytes = Read(path);
            if (bytes != null)
            {
                try { book.Decode(bytes); }
                catch (Exception error) when (error is JsonException || error is ArgumentException ||
                    error is InvalidOperationException || error is FormatException || error is KeyNotFoundException ||
                    error is OverflowException)
                {
                    throw new InvalidDataException("Invalid recording annotations.", error);
                }
                book.baseline = bytes;
                book.Accept();
            }
            return book;
        }

        // A suffix is a description, not an identity. A second source with the same
        // reference must be resolved by the user, even if one copy would parse cleanly.
        private string Resolve(string finalPath)
        {
            finalPath = Path.GetFullPath(finalPath).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string folder = Path.GetDirectoryName(finalPath) ?? throw new InvalidDataException();
            if (!CheckpointDestination.TryParseFinal(reference, out string id) || id != reference ||
                (File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
            var entries = RecordingLibrary.List(folder, reference);
            if (entries.Length != 1 || entries[0].Problem != null || entries[0].SessionId != session ||
                entries[0].CaptureId != capture || !entries[0].Paths.Contains(finalPath))
                throw new InvalidDataException("Check the recording identity and resolve conflicting copies.");

            string name = reference + Extension;
            foreach (var entry in new DirectoryInfo(folder).EnumerateFileSystemInfos())
            {
                if (!IsSource(entry.Name, reference)) continue;
                if (entry.Name != name || (entry.Attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0)
                    throw new InvalidDataException("Resolve duplicate or linked annotation files first.");
            }
            return Path.Combine(folder, name);
        }

        private static byte[]? Read(string path)
        {
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) throw new InvalidDataException();
                using var stream = File.OpenRead(path);
                if (stream.Length > MaximumBytes) throw new InvalidDataException("Annotation file exceeds 8 MiB.");
                using var reader = new BinaryReader(stream);
                byte[] bytes = reader.ReadBytes((int)stream.Length);
                if (bytes.Length != stream.Length || stream.ReadByte() != -1) throw new IOException("Annotations changed during read.");
                return bytes;
            }
            catch (FileNotFoundException) { return null; }
        }

#if !SOUNDING_READER
        /// <summary>
        /// Publish on a worker with exclusive ownership of the draft. The stage also
        /// serializes cooperating writers. Compare the exact bytes read earlier, since
        /// timestamps alone can miss two edits in the same filesystem clock interval.
        /// </summary>
        internal void Save(string finalPath)
        {
            if (ReadOnly) throw new NotSupportedException("Use a newer editor to preserve unknown annotation fields.");
            if (!Dirty) return;
            string path = Resolve(finalPath);
            string stage = Path.Combine(Path.GetDirectoryName(path)!, reference + ".notes.tmp");
            if (path.Length > 240 || stage.Length > 240) throw new CheckpointPathException();
            var now = DateTimeOffset.UtcNow;
            if (now < created) now = created;
            var bytes = Encode(now);
            var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            try
            {
                using (file)
                {
                    using var paced = WriteBudget.Wrap(file);
                    paced.Write(bytes, 0, bytes.Length);
                    file.Flush(true);
                }
                Resolve(finalPath);
                if (baseline == null) File.Move(stage, path);
                else
                {
                    var current = Read(path);
                    if (current == null || !baseline.AsSpan().SequenceEqual(current))
                        throw new IOException("The annotations changed. Preserve both revisions and reopen the recording.");
                    if ((File.GetAttributes(path) & FileAttributes.ReadOnly) != 0)
                        throw new UnauthorizedAccessException("The annotations are read-only.");
                    File.Replace(stage, path, null);
                }
            }
            catch
            {
                try { File.Delete(stage); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
                throw;
            }
            baseline = bytes;
            if (created == default) created = now;
            Accept();
        }

        private byte[] Encode(DateTimeOffset now)
        {
            using var data = new MemoryStream();
            using var json = new Utf8JsonWriter(data);
            json.WriteStartObject();
            json.WriteString("schema_version", "1.0");
            json.WriteString("session_guid", session);
            json.WriteString("capture_guid", capture);
            json.WriteString("capture_ref", reference);
            json.WriteString("created_utc", created == default ? now : created);
            json.WriteString("modified_utc", now);
            json.WriteStartArray("overrides");
            if (edits.Count > MaximumFields) throw new InvalidDataException();
            foreach (var edit in edits.OrderBy(p => p.Key.Id, StringComparer.Ordinal).ThenBy(p => p.Key.Field, StringComparer.Ordinal))
            {
                var (id, field) = edit.Key;
                if (!ValidText(id, field, edit.Value)) throw new InvalidDataException("Invalid annotation text.");
                if (id == "") continue;
                json.WriteStartObject();
                json.WriteString("id", id);
                json.WriteString("field", field);
                json.WriteString("value", edit.Value);
                json.WriteEndObject();
                Limit();
            }
            json.WriteEndArray();
            json.WriteString("note", Get("", "note") ?? "");
            json.WriteStartArray("bookmarks");
            foreach (var mark in additions)
            {
                json.WriteStartObject();
                json.WriteString("id", mark.Reference);
                json.WriteNumber("ticks", mark.Ticks);
                if (mark.Frame.HasValue) json.WriteNumber("frame", mark.Frame.Value);
                else json.WriteNull("frame");
                json.WriteString("label", mark.Label);
                json.WriteString("category", mark.Category);
                json.WriteString("note", mark.Note);
                json.WriteEndObject();
                Limit();
            }
            json.WriteEndArray();
            json.WriteEndObject();
            json.Flush();
            Limit();
            return data.ToArray();

            void Limit()
            {
                if (json.BytesCommitted + json.BytesPending > MaximumBytes)
                    throw new InvalidDataException("Annotation file exceeds 8 MiB.");
            }
        }
#endif

        private void Decode(byte[] bytes)
        {
            using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 16 });
            var root = doc.RootElement;
            CheckpointReader.Unique(root);
            string Text(JsonElement row, string key) => row.GetProperty(key).GetString() ?? throw new InvalidDataException();
            string version = Text(root, "schema_version");
            if (!System.Version.TryParse(version, out var schema) || schema.Build >= 0 || schema.ToString() != version)
                throw new InvalidDataException();
            if (schema.Major != 1) throw new NotSupportedException("Unsupported annotation schema.");
            // Additive minors can be displayed. Rewriting them as 1.0 could discard data.
            ReadOnly = schema.Minor > 0;
            if (root.GetProperty("session_guid").GetGuid() != session || root.GetProperty("capture_guid").GetGuid() != capture ||
                Text(root, "capture_ref") != reference) throw new InvalidDataException("Annotations belong to another recording.");
            created = root.GetProperty("created_utc").GetDateTimeOffset();
            var modified = root.GetProperty("modified_utc").GetDateTimeOffset();
            if (created == default || created.Offset != TimeSpan.Zero || modified.Offset != TimeSpan.Zero || created > modified)
                throw new InvalidDataException();
            var note = Text(root, "note");
            if (!ValidText("", "note", note)) throw new InvalidDataException();
            if (note.Length != 0) edits.Add(("", "note"), note);
            foreach (var item in root.GetProperty("bookmarks").EnumerateArray())
            {
                var frame = item.GetProperty("frame");
                string id = Add(frame.ValueKind == JsonValueKind.Null ? (long?)null : frame.GetInt64(),
                    item.GetProperty("ticks").GetInt64(), Text(item, "label"), Text(item, "category"), Text(item, "note"));
                if (id != Text(item, "id") || !ReadOnly && item.EnumerateObject().Count() != 6) throw new InvalidDataException();
            }
            foreach (var item in root.GetProperty("overrides").EnumerateArray())
            {
                string id = Text(item, "id"), field = Text(item, "field"), value = Text(item, "value");
                if (edits.Count >= MaximumFields || id.Length == 0 || !ValidField(id, field) || !ValidText(id, field, value) ||
                    !ReadOnly && item.EnumerateObject().Count() != 3) throw new InvalidDataException();
                edits.Add((id, field), value);
            }
            if (!ReadOnly && root.EnumerateObject().Count() != 9) throw new InvalidDataException();
        }

        internal void CheckTargets(CaptureReader final)
        {
            var ids = new HashSet<string>(StringComparer.Ordinal);
            foreach (var phase in final.Phases) ids.Add(phase.Start.Id);
            foreach (var mark in final.Manifest.Bookmarks ?? Array.Empty<Bookmark>()) ids.Add(mark.Reference);
            foreach (var mark in additions)
            {
                ids.Add(mark.Reference);
                if (mark.Ticks < final.Manifest.Start || mark.Ticks > final.Manifest.End ||
                    mark.Frame is long n && FrameLookup.Find(final.Frames, n) is FrameRecord frame && frame.EndTicks != mark.Ticks)
                    throw new InvalidDataException("Retrospective bookmark time does not match this recording.");
            }
            foreach (var edit in edits)
                if (edit.Key.Id != "" && !ids.Contains(edit.Key.Id)) throw new InvalidDataException("Unknown annotation target.");
        }
    }
}
