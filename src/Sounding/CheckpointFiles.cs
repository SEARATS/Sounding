// -----------------------------------------------------------------------------
// Sounding
// Checkpoint destinations
// -----------------------------------------------------------------------------
//
// Purpose
//   Give checkpoints and final exports a common session directory.
//
// Responsibilities
//   - Plan portable paths within component and total path limits.
//   - Recognize canonical capture references in final basenames.
//   - Stage checkpoint evidence and its checksums before publishing a sequence.
//
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Sounding
{
    internal sealed class CheckpointDestination
    {
        private const int Budget = 240;
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;
        private readonly string root;
        internal string SessionDirectory { get; }
        internal string DirectoryPath { get; }
        internal string FinalPath { get; }
        internal bool Shortened { get; private set; }

        /// <summary>Keeps the selected session directory and the two paths for this capture.</summary>
        private CheckpointDestination(string root, string session, string captureRef, string captureSuffix)
        {
            this.root = root;
            SessionDirectory = session;
            DirectoryPath = Path.Combine(session, captureRef + ".checkpoints");
            FinalPath = Path.Combine(session, captureRef + captureSuffix);
        }

        /// <summary>Plans paths without touching disk, shortening optional suffixes and honoring a locked session directory.</summary>
        internal static CheckpointDestination Create(string bepInExRoot, string sessionRef, DateTimeOffset sessionStart,
            string? sessionName, string captureRef, string? captureName, string? lockedSessionDirectory)
        {
            if (!Path.IsPathFullyQualified(bepInExRoot) || !ValidReference(sessionRef, captureRef))
                throw new ArgumentException("Expected an absolute installation root and matching recording references.");
            string library = Path.Combine(bepInExRoot, "Sounding", "Captures");
            string prefix = sessionRef + "_" + sessionStart.ToString("yyyyMMdd-HHmmss", Invariant);
            string sessionSuffix = Suffix(sessionName);
            string captureSuffix = Suffix(captureName);
            string fullSession = sessionSuffix, fullCapture = captureSuffix;
            if (lockedSessionDirectory != null)
            {
                string name = Path.GetFileName(lockedSessionDirectory);
                if (Path.GetDirectoryName(lockedSessionDirectory) != library ||
                    !name.StartsWith(prefix, StringComparison.Ordinal) || Suffix(name.Substring(prefix.Length)) != name.Substring(prefix.Length))
                    throw new ArgumentException("The locked session folder does not match this recording.");
                sessionSuffix = name.Substring(prefix.Length);
            }

            // The same component must fit the Windows player and a UTF-8 Steam library.
            // Resolve an oversized component locally before applying total-path priority.
            foreach (string part in library.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
                if (Utf8.GetByteCount(part) > 255) throw new CheckpointPathException();
            while (Utf8.GetByteCount(prefix + sessionSuffix) > 255)
            {
                if (lockedSessionDirectory != null) throw new CheckpointPathException();
                sessionSuffix = Shorter(sessionSuffix);
            }
            while (Utf8.GetByteCount(captureRef + captureSuffix + ".zip") > 255)
                captureSuffix = Shorter(captureSuffix);

            while (true)
            {
                string session = lockedSessionDirectory ?? Path.Combine(library, prefix + sessionSuffix);
                // 19 digits cover Int64 sequences and the equally long staging name.
                // Checkpoint paths also dominate the shorter annotation and outcome paths.
                int checkpoint = Path.Combine(session, captureRef + ".checkpoints", "9223372036854775807", "checksums.sha256").Length;
                int final = Path.Combine(session, captureRef + captureSuffix, "capabilities.json").Length;
                int stage = Path.Combine(session, "0123456789abcdef.partial", "capabilities.json").Length;
                if (Math.Max(checkpoint, Math.Max(final, stage)) <= Budget)
                    return new CheckpointDestination(bepInExRoot, session, captureRef, captureSuffix)
                    {
                        Shortened = sessionSuffix != fullSession || captureSuffix != fullCapture ||
                            (sessionName != null && StringInfo.ParseCombiningCharacters(sessionName).Length > 32) ||
                            (captureName != null && StringInfo.ParseCombiningCharacters(captureName).Length > 32)
                    };
                if (sessionSuffix.Length > 0 && lockedSessionDirectory == null) sessionSuffix = Shorter(sessionSuffix);
                else captureSuffix = Shorter(captureSuffix);
            }
        }

        /// <summary>Checks for a positive number in its canonical four-digit minimum form.</summary>
        private static bool Number(string text) => long.TryParse(text, NumberStyles.None, Invariant, out long n) &&
            n > 0 && n.ToString("D4", Invariant) == text;

        /// <summary>Checks that the capture reference belongs to a canonical numbered or temporary session reference.</summary>
        private static bool ValidReference(string session, string capture)
        {
            bool numbered = session.StartsWith("S", StringComparison.Ordinal) && Number(session.Substring(1));
            bool temporary = session.StartsWith("TMP-", StringComparison.Ordinal) && session.Length == 16 &&
                long.TryParse(session.Substring(4), NumberStyles.AllowHexSpecifier, Invariant, out long id) &&
                id.ToString("X12", Invariant) == session.Substring(4);
            return (numbered || temporary) && capture.StartsWith(session + "-C", StringComparison.Ordinal) &&
                Number(capture.Substring(session.Length + 2));
        }

        /// <summary>Extracts the capture reference from a bare reference or a final basename with a valid name suffix.</summary>
        internal static bool TryParseFinal(string name, out string captureRef)
        {
            int suffix = name.IndexOf('_');
            captureRef = suffix < 0 ? name : name.Substring(0, suffix);
            int boundary = captureRef.LastIndexOf("-C", StringComparison.Ordinal);
            if (boundary <= 0 || !ValidReference(captureRef.Substring(0, boundary), captureRef)) return false;
            if (suffix < 0) return true;
            try { return Suffix(name.Substring(suffix + 1)) == name.Substring(suffix); }
            catch (ArgumentException) { return false; }
        }

        /// <summary>Checks the input name and builds a portable suffix from up to 32 text elements.</summary>
        private static string Suffix(string? text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            Utf8.GetByteCount(text);
            foreach (char c in text)
                if (char.IsControl(c) || c == '\u2028' || c == '\u2029')
                    throw new ArgumentException("A recording name contains a control character or line break.");
            var elements = StringInfo.ParseCombiningCharacters(text);
            if (elements.Length > 64) throw new ArgumentException("Recording names allow 64 characters.");
            var result = new StringBuilder();
            int count = 0;
            char separator = '_';
            for (int i = 0; i < elements.Length && count < 32; i++)
            {
                int start = elements[i], end = i + 1 == elements.Length ? text.Length : elements[i + 1];
                if (!char.IsLetterOrDigit(text, start) &&
                    CharUnicodeInfo.GetUnicodeCategory(text, start) != UnicodeCategory.OtherSymbol)
                {
                    if (count > 0 && separator == '\0') separator = text[start] == '-' ? '-' : '_';
                    continue;
                }
                if (separator != '\0')
                {
                    if (count == 31) break;
                    if (count > 0) count++;
                    result.Append(separator);
                    separator = '\0';
                }
                result.Append(text, start, end - start);
                count++;
            }
            return result.ToString();
        }

        /// <summary>Drops the last whole text element and any exposed separator, or fails when no suffix remains.</summary>
        private static string Shorter(string suffix)
        {
            if (suffix.Length == 0) throw new CheckpointPathException();
            int[] starts = StringInfo.ParseCombiningCharacters(suffix);
            return suffix.Substring(0, starts[starts.Length - 1]).TrimEnd('_', '-');
        }

        /// <summary>Distinguishes first use from an inaccessible, linked, or incorrectly named directory.</summary>
        internal static bool Existing(string parent, string name)
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(parent, name))
            {
                if (Path.GetFileName(entry) != name ||
                    (File.GetAttributes(entry) & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != FileAttributes.Directory)
                    throw new IOException("Check recording directory names, types, and permissions.");
                return true;
            }
            return false;
        }

        /// <summary>Creates one child only when a writer needs the directory.</summary>
        private static void Ensure(string parent, string name)
        {
            if (Existing(parent, name)) return;
            var created = Directory.CreateDirectory(Path.Combine(parent, name));
            if ((created.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Check linked recording directories.");
        }

        /// <summary>Creates or validates the generated directories beneath the existing BepInEx root.</summary>
        internal void EnsureSessionDirectory()
        {
            Ensure(root, "Sounding");
            Ensure(Path.Combine(root, "Sounding"), "Captures");
            Ensure(Path.GetDirectoryName(SessionDirectory)!, Path.GetFileName(SessionDirectory));
        }

#if !SOUNDING_READER
        /// <summary>Writes the required evidence and checksums to a stage, then moves it to the numbered destination.</summary>
        internal string Publish(long sequence, Action<Action<string, Action<Stream>>> writeFiles, PublicationFiles files,
            WriteBudget.CheckpointPacing? pacing = null)
        {
            if (sequence < 1) throw new ArgumentOutOfRangeException(nameof(sequence));
            EnsureSessionDirectory();
            Ensure(SessionDirectory, Path.GetFileName(DirectoryPath));
            string destination = Path.Combine(DirectoryPath, sequence.ToString("D4", Invariant));
            if (Directory.Exists(destination) || File.Exists(destination))
                throw new IOException("This checkpoint is already published.");
            string staging = Path.Combine(DirectoryPath, ".c-" + Guid.NewGuid().ToString("N").Substring(0, 16));
            if (Directory.Exists(staging) || File.Exists(staging)) throw new IOException("Checkpoint staging collision.");
            var stage = Directory.CreateDirectory(staging);
            if ((stage.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Check linked staging directories.");
            using (var entries = stage.EnumerateFileSystemInfos().GetEnumerator())
                if (entries.MoveNext()) throw new IOException("Checkpoint staging directory is occupied.");
            try
            {
                var remaining = new HashSet<string>(StringComparer.Ordinal) { "manifest.json", "markers.csv", "phases.csv" };
                var checksums = new StringBuilder();
                writeFiles((name, write) =>
                {
                    if (!remaining.Remove(name)) throw new InvalidDataException("Unexpected or repeated checkpoint file.");
                    using var hash = SHA256.Create();
                    Save(name, write, hash);
                    hash.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                    checksums.Append(BitConverter.ToString(hash.Hash!).Replace("-", "").ToLowerInvariant())
                        .Append("  ").Append(name).Append('\n');
                });
                if (remaining.Count != 0) throw new InvalidDataException("A checkpoint file is missing.");
                var list = Utf8.GetBytes(checksums.ToString());
                Save("checksums.sha256", stream => stream.Write(list, 0, list.Length), null);
                // Readers discover the sequence only after the complete stage is moved into place.
                files.Publish(staging, destination);
                return destination;
            }
            catch (Exception error)
            {
                try { files.Cleanup(staging); }
                catch (Exception cleanup) { throw new AggregateException(error, cleanup); }
                throw;
            }

            // Route writes through the checkpoint budget and hash the same bytes the stream receives.
            void Save(string name, Action<Stream> write, SHA256? hash)
            {
                var stream = files.Create(Path.Combine(staging, name));
                try
                {
                    using var paced = WriteBudget.Checkpoint(stream, hash, pacing);
                    write(paced);
                    if (paced.Written == 0) throw new InvalidDataException("An empty checkpoint file cannot be published.");
                    paced.Flush();
                }
                catch (Exception error)
                {
                    try { stream.Dispose(); }
                    catch (Exception close) { throw new AggregateException(error, close); }
                    throw;
                }
                stream.Dispose();
            }
        }
#endif
    }
}
