// Sounding · External Control housekeeping and native file operations
//
// Purpose
//   Clear abandoned protocol files while preserving active work and diagnostic evidence.
// Responsibilities
//   This part of ControlDirectory quarantines recognizable malformed requests and applies
//   separate retention limits to responses, abandoned stages, and quarantine evidence.
//   ControlFile provides the native handles used to inspect, move, and delete the same file.
// Threading and performance
//   The installation owner's file worker runs cleanup and can resume large directory scans.
// Design references
//   Sections 13, 56, 62, 71, and 72 of the development specification.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Sounding
{
    internal sealed partial class ControlDirectory
    {
        private string Evidence => Resolve(root, "Sounding/Control/Quarantine");

        /// <summary>Identifies file and platform failures that should leave an unverified entry untouched.</summary>
        private static bool FileProblem(Exception error) => error is IOException || error is InvalidDataException ||
            error is UnauthorizedAccessException || error is ArgumentException || error is NotSupportedException ||
            error is DllNotFoundException || error is EntryPointNotFoundException;

        /// <summary>Identifies complete JSON as a protocol 1.0 request after the ordinary parser declined it.</summary>
        private static bool RecognizableRequest(byte[] bytes)
        {
            try
            {
                // JsonDocument can defer decoding string values that we don't inspect.
                new UTF8Encoding(false, true).GetCharCount(bytes);
                using var document = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 8 });
                bool type = false, version = false, fields = false;
                foreach (var property in document.RootElement.EnumerateObject())
                {
                    switch (property.Name)
                    {
                        case "file_type":
                            if (type || property.Value.GetString() != "sounding.external_control.request") return false;
                            type = true;
                            break;
                        case "schema_version":
                            if (version || property.Value.GetString() != "1.0") return false;
                            version = true;
                            break;
                        case "command": case "request_guid": case "session_guid": case "controller_guid":
                            fields = true;
                            break;
                    }
                }
                return type && version && fields;
            }
            catch (Exception error) when (error is JsonException || error is InvalidOperationException ||
                error is ArgumentException) { return false; }
        }

        /// <summary>Moves the exclusively held request into quarantine without replacing existing evidence.</summary>
        private void Quarantine(ControlFile file, DateTimeOffset received)
        {
            // The original write time can predate quarantine by years. Store the move
            // time in the bounded name and leave the original bytes and timestamp alone.
            string name = "q-" + received.UtcDateTime.Ticks.ToString("x16", CultureInfo.InvariantCulture) +
                "-" + Guid.NewGuid().ToString("N").Substring(0, 16) + ".json";
            string destination = Resolve(root, "Sounding/Control/Quarantine/" + name);
            if (!Entry(Evidence, true)) Directory.CreateDirectory(Evidence);
            if (!Entry(Evidence, true)) throw new DirectoryNotFoundException();
            file.Move(destination);
        }

        /// <summary>Reads the quarantine time from the exact generated filename format.</summary>
        private static bool EvidenceTime(string name, out DateTime moved)
        {
            moved = default;
            if (name.Length != 40 || !name.StartsWith("q-", StringComparison.Ordinal) || name[18] != '-' ||
                !name.EndsWith(".json", StringComparison.Ordinal)) return false;
            bool Hex(int start, out long n)
            {
                string text = name.Substring(start, 16);
                return long.TryParse(text, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out n)
                    && n.ToString("x16", CultureInfo.InvariantCulture) == text;
            }
            if (!Hex(2, out var ticks) || !Hex(19, out _) || ticks <= 0 || ticks > DateTime.MaxValue.Ticks) return false;
            moved = new DateTime(ticks, DateTimeKind.Utc);
            return true;
        }

        /// <summary>Recognizes a canonical lowercase GUID filename with the required extension.</summary>
        private static bool Named(string name, string suffix, string format, out Guid id)
        {
            id = Guid.Empty;
            return name.EndsWith(suffix, StringComparison.Ordinal) &&
                Guid.TryParseExact(Path.GetFileNameWithoutExtension(name), format, out id) &&
                id != Guid.Empty && id.ToString(format) + suffix == name;
        }

        // Resume a large folder on the next pass, even when every entry so far was
        // protected. Remember at most the newest 256 replies or 32 quarantine files.
        private sealed class Scan : IDisposable
        {
            private IEnumerator<string>? cursor;
            internal readonly Dictionary<string, ControlFile.Stamp> Retained = new Dictionary<string, ControlFile.Stamp>();

            /// <summary>Revisits retained candidates, then resumes the directory cursor for up to 1,024 new entries.</summary>
            internal IEnumerable<string> Entries(string folder, Func<bool> more)
            {
                foreach (string entry in Retained.Keys) yield return entry;
                cursor ??= Directory.EnumerateFileSystemEntries(folder).GetEnumerator();
                for (int i = 0; i < 1024 && more(); i++)
                {
                    if (!cursor.MoveNext()) { Dispose(); yield break; }
                    if (!Retained.ContainsKey(cursor.Current)) yield return cursor.Current;
                }
            }

            /// <summary>Carries the newest verified candidates forward while the scan is in progress.</summary>
            internal void Keep(IEnumerable<(string Path, ControlFile.Stamp Identity, DateTime Date)> newest)
            {
                Retained.Clear();
                if (cursor != null)
                    foreach (var file in newest) Retained[file.Path] = file.Identity;
            }

            /// <summary>Clears retained candidates and closes the directory cursor.</summary>
            public void Dispose()
            {
                cursor?.Dispose();
                cursor = null;
                Retained.Clear();
            }
        }

        private readonly Scan temporaries = new Scan(), replies = new Scan(), evidence = new Scan();

        /// <summary>Applies separate retention limits after the first handshake, excluding the pending reply.</summary>
        internal void Maintain(DateTimeOffset now, Guid? pending)
        {
            if (!Owned || published == null) return;
            try { CheckFolders(false); }
            catch (Exception error) when (FileProblem(error)) { return; }
            Sweep(temporaries, Path.GetDirectoryName(path)!, 0, TimeSpan.Zero);
            Sweep(replies, Responses, 256, TimeSpan.FromHours(24));
            Sweep(evidence, Evidence, 32, TimeSpan.FromDays(7));

            // Each directory has its own inspection budget. Retry inaccessible entries on a later scan.
            void Sweep(Scan scan, string folder, int capacity, TimeSpan retention)
            {
                var retained = new List<(string Path, ControlFile.Stamp Identity, DateTime Date)>();
                int remaining = 16 * 1024 * 1024;
                bool quarantine = scan == evidence;
                try
                {
                    if (capacity > 0 && !Entry(folder, true)) { scan.Dispose(); return; }
                    foreach (string entry in scan.Entries(folder, () => remaining >= ControlFile.MaxSize))
                    {
                        if (entry.Length > 240) continue;
                        string name = Path.GetFileName(entry);
                        Guid id = default;
                        DateTime date = default;
                        bool temporary = !quarantine && Named(name, ".tmp", "N", out _);
                        if (quarantine)
                        {
                            if (!EvidenceTime(name, out date)) continue;
                        }
                        else if (!temporary && (capacity == 0 || !Named(name, ".json", "D", out id) || id == pending))
                            continue;
                        try
                        {
                            using var file = new ControlFile(entry);
                            if (!quarantine) date = file.Identity.Written;
                            var age = now.UtcDateTime - date;
                            if (age < TimeSpan.Zero || temporary && age < TimeSpan.FromHours(1)) continue;
                            if (scan.Retained.TryGetValue(entry, out var previous))
                            {
                                if (!file.Identity.Matches(previous)) continue;
                                // Reuse the prior validation for this tally while the file stamp still matches.
                                if (age < retention)
                                {
                                    retained.Add((entry, file.Identity, date));
                                    continue;
                                }
                            }
                            remaining -= file.Length;
                            byte[] bytes = file.Read();
                            if (temporary)
                            {
                                if (capacity == 0 ? ControlSnapshot.CanReplace(bytes) : ControlReply.Valid(bytes, null))
                                    file.Delete();
                                continue;
                            }
                            if (quarantine ? ControlRequest.Parse(bytes, now) != null || !RecognizableRequest(bytes)
                                : !ControlReply.Valid(bytes, id)) continue;
                            if (age >= retention) file.Delete();
                            else retained.Add((entry, file.Identity, date));
                        }
                        catch (Exception error) when (FileProblem(error)) { }
                    }
                }
                catch (Exception error) when (FileProblem(error)) { scan.Dispose(); return; }

                // Reopen only excess files and revalidate under exclusive access. A client
                // may already have consumed a reply since the directory scan.
                var ordered = retained.OrderBy(c => c.Date).ThenBy(c => c.Path, StringComparer.Ordinal).ToArray();
                int excess = Math.Max(0, ordered.Length - capacity);
                scan.Keep(ordered.Skip(excess));
                foreach (var candidate in ordered.Take(excess))
                {
                    try
                    {
                        using var file = new ControlFile(candidate.Path);
                        if (!file.Identity.Matches(candidate.Identity)) continue;
                        byte[] bytes = file.Read();
                        if (quarantine ? ControlRequest.Parse(bytes, now) == null && RecognizableRequest(bytes) :
                            ControlReply.Valid(bytes, Guid.ParseExact(Path.GetFileNameWithoutExtension(candidate.Path), "D")))
                            file.Delete();
                    }
                    catch (Exception error) when (FileProblem(error)) { }
                }
            }
        }
    }

    // The player uses the Windows API on both Windows and Proton. Unity's managed sharing
    // emulation and a read followed by a path-based move or delete cannot protect the slot.
    internal sealed class ControlFile : IDisposable
    {
        internal const int MaxSize = 1024 * 1024;
        private const uint ReadAccess = 0x80000000, WriteAccess = 0x40000000, DeleteAccess = 0x10000;
        private const uint OpenReparsePoint = 0x00200000;
        private readonly SafeFileHandle handle;
        internal readonly Stamp Identity;
        internal int Length => (int)Identity.Size;

        [StructLayout(LayoutKind.Sequential)]
        internal struct Stamp // BY_HANDLE_FILE_INFORMATION
        {
            internal FileAttributes Attributes;
            internal FILETIME Created, Accessed, Modified;
            internal uint Volume, SizeHigh, Size, Links, IndexHigh, Index;
            internal DateTime Written => DateTime.FromFileTimeUtc(((long)Modified.dwHighDateTime << 32) |
                (uint)Modified.dwLowDateTime);
            /// <summary>Checks file identity, size, and timestamps used to detect replacement or modification.</summary>
            internal bool Matches(Stamp other) => Volume == other.Volume && Index == other.Index &&
                IndexHigh == other.IndexHigh && Size == other.Size && SizeHigh == other.SizeHigh &&
                Created.Equals(other.Created) && Modified.Equals(other.Modified);
        }

        /// <summary>Queries native attributes without opening a managed stream.</summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern uint GetFileAttributesW(string path);
        /// <summary>Opens a native file handle with explicit sharing and reparse behavior.</summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
            IntPtr security, FileMode mode, uint flags, IntPtr template);
        /// <summary>Reads file identity and metadata from the open handle.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetFileInformationByHandle(SafeFileHandle file, out Stamp info);
        /// <summary>Reads bytes at the native handle's current position.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool ReadFile(SafeFileHandle file, [Out] byte[] bytes, int size, out int read, IntPtr overlapped);
        /// <summary>Writes bytes through the native stage handle.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool WriteFile(SafeFileHandle file, byte[] bytes, int size, out int written, IntPtr overlapped);
        /// <summary>Flushes pending stage data before the file is exposed.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool FlushFileBuffers(SafeFileHandle file);
        /// <summary>Applies rename or delete disposition to the open file itself.</summary>
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool SetFileInformationByHandle(SafeFileHandle file, int operation, byte[] bytes, int size);

        /// <summary>Distinguishes a missing file from other native I/O failures and preserves the native error code.</summary>
        private static IOException Failure(int code) => code == 2 ? new FileNotFoundException() :
            new IOException("External Control file access failed.", unchecked((int)0x80070000) | code);

        /// <summary>Checks for the slot without listing its directory or treating an access failure as absence.</summary>
        internal static bool Exists(string path)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) throw new PlatformNotSupportedException();
            if (GetFileAttributesW(path) != uint.MaxValue) return true;
            int error = Marshal.GetLastWin32Error();
            if (error == 2) return false;
            throw Failure(error);
        }

        /// <summary>Opens the named entry itself without following a final reparse point.</summary>
        private static SafeFileHandle Open(string path, uint access, FileMode mode, FileShare share = FileShare.None)
        {
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) throw new PlatformNotSupportedException();
            var file = CreateFileW(path, access, share, IntPtr.Zero, mode, OpenReparsePoint, IntPtr.Zero);
            if (!file.IsInvalid) return file;
            int error = Marshal.GetLastWin32Error();
            file.Dispose();
            throw Failure(error);
        }

        /// <summary>Requires a bounded file with one link. Only a read-only open permits sharing.</summary>
        internal ControlFile(string path, bool readOnly = false)
        {
            handle = readOnly ? Open(path, ReadAccess, FileMode.Open, FileShare.Read | FileShare.Delete)
                : Open(path, ReadAccess | DeleteAccess, FileMode.Open);
            try
            {
                if (!GetFileInformationByHandle(handle, out Identity)) throw Failure(Marshal.GetLastWin32Error());
                if ((Identity.Attributes & (FileAttributes.ReparsePoint | FileAttributes.Directory)) != 0 ||
                    Identity.Links != 1 || (Identity.Index | Identity.IndexHigh) == 0 ||
                    Identity.SizeHigh != 0 || Identity.Size > MaxSize) throw new InvalidDataException();
            }
            catch { handle.Dispose(); throw; }
        }

        /// <summary>Reads one complete document from the freshly opened handle and rejects a short read.</summary>
        internal byte[] Read()
        {
            byte[] bytes = new byte[Length];
            if (Length != 0)
            {
                if (!ReadFile(handle, bytes, Length, out var read, IntPtr.Zero))
                    throw Failure(Marshal.GetLastWin32Error());
                if (read != Length) throw new EndOfStreamException();
            }
            return bytes;
        }

        /// <summary>Writes and flushes a new stage, then renames that same file to a vacant destination.</summary>
        internal static void Publish(string temp, string destination, byte[] bytes)
        {
            using var file = Open(temp, WriteAccess | DeleteAccess, FileMode.CreateNew);
            try
            {
                WriteBudget.Charge(bytes.Length);
                if (!WriteFile(file, bytes, bytes.Length, out var written, IntPtr.Zero) || !FlushFileBuffers(file))
                    throw Failure(Marshal.GetLastWin32Error());
                if (written != bytes.Length) throw new IOException();
                Rename(file, destination);
            }
            catch
            {
                SetFileInformationByHandle(file, 4, new byte[] { 1, 0, 0, 0 }, 4);
                throw;
            }
        }

        /// <summary>Moves the inspected file without overwriting the destination.</summary>
        internal void Move(string destination) => Rename(handle, destination);

        /// <summary>Renames by handle to keep the operation tied to the open file.</summary>
        private static void Rename(SafeFileHandle file, string destination)
        {
            // FILE_RENAME_INFO. Zero-initialized ReplaceIfExists and RootDirectory,
            // followed by the byte count and the absolute UTF-16 destination.
            int offset = 2 * IntPtr.Size;
            byte[] name = Encoding.Unicode.GetBytes(destination);
            byte[] info = new byte[offset + 4 + name.Length + 2];
            BitConverter.GetBytes(name.Length).CopyTo(info, offset);
            name.CopyTo(info, offset + 4);
            if (!SetFileInformationByHandle(file, 3, info, info.Length)) throw Failure(Marshal.GetLastWin32Error());
        }

        /// <summary>Marks the open file for deletion at close.</summary>
        internal void Delete()
        {
            if (!SetFileInformationByHandle(handle, 4, new byte[] { 1, 0, 0, 0 }, 4))
                throw Failure(Marshal.GetLastWin32Error());
        }

        /// <summary>Closes the native handle and completes any pending deletion.</summary>
        public void Dispose() => handle.Dispose();
    }
}
