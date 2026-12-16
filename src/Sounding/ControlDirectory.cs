using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Sounding
{
    internal enum ControlResult { Published, Busy, Inaccessible, Protected, Retry }

    // Used serially by the publication worker, then by teardown once the last operation has finished.
    internal sealed partial class ControlDirectory : IDisposable
    {
        private readonly string root;
        private FileStream? lease;
        private byte[]? published;
        private string path = "";
        private ControlRequest? polled;
        private ControlFile.Stamp inspected;
        internal bool Owned => lease != null;
        internal string? SlotNotice { get; private set; }

        internal ControlDirectory(string bepInExRoot) => root = bepInExRoot;

        internal static string Resolve(string root, string relative)
        {
            if (!Path.IsPathFullyQualified(root) || relative.Length == 0 || relative.Contains('\\') ||
                relative.Contains(':') || Path.IsPathRooted(relative))
                throw new InvalidDataException("Use a relative path under the active BepInEx root.");
            string path = root;
            foreach (string part in relative.Split('/'))
            {
                if (part.Length == 0 || part == "." || part == ".." || part.EndsWith(".", StringComparison.Ordinal) ||
                    part.EndsWith(" ", StringComparison.Ordinal) || part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
                    throw new InvalidDataException("Invalid control path component.");
                path = Path.Combine(path, part);
            }
            if (path.Length > 240) throw new InvalidDataException("Control path exceeds the portability budget.");
            return path;
        }

        private static bool Entry(string path, bool directory = false)
        {
            string name = Path.GetFileName(path);
            bool found = false;
            foreach (string entry in Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(path)!))
            {
                string actual = Path.GetFileName(entry);
                if (!string.Equals(actual, name, StringComparison.OrdinalIgnoreCase)) continue;
                var attributes = File.GetAttributes(entry);
                if (actual != name || (attributes & FileAttributes.ReparsePoint) != 0 ||
                    ((attributes & FileAttributes.Directory) != 0) != directory)
                    throw new InvalidDataException("Check casing, links, and types in Sounding/Control.");
                found = true;
            }
            return found;
        }

        private void CheckFolders(bool create)
        {
            foreach (string relative in new[] { "Sounding", "Sounding/Control" })
            {
                string folder = Resolve(root, relative);
                if (Entry(folder, true)) continue;
                if (!create) throw new DirectoryNotFoundException();
                Directory.CreateDirectory(folder);
                if (!Entry(folder, true)) throw new DirectoryNotFoundException();
            }
        }

        private bool Acquire()
        {
            path = Resolve(root, "Sounding/Control/session.json");
            Resolve(root, "Sounding/Control/" + new string('0', 32) + ".tmp");
            Resolve(root, "Sounding/Control/Responses/" + Guid.Empty.ToString("D") + ".json");
            CheckFolders(true);
            string file = Resolve(root, "Sounding/Control/session.lock");
            Entry(file);
            try
            {
                var handle = new FileStream(file, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
                try
                {
                    // Unity can emulate file sharing in-process. Also take a cross-process byte range lock.
                    if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) handle.Lock(0, 1);
                    lease = handle;
                }
                catch { handle.Dispose(); throw; }
            }
            catch (IOException error) when ((error.HResult & 0xffff) == 32 || (error.HResult & 0xffff) == 33)
            {
                return false;
            }
            return true;
        }

        private byte[]? Read() => Read(path);

        private static byte[]? Read(string path)
        {
            if (!Entry(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 1024 * 1024) throw new InvalidDataException("Oversized handshake.");
            byte[] bytes = new byte[stream.Length];
            for (int i = 0; i < bytes.Length;)
            {
                int read = stream.Read(bytes, i, bytes.Length - i);
                if (read == 0) throw new EndOfStreamException();
                i += read;
            }
            if (stream.ReadByte() >= 0) throw new IOException();
            return bytes;
        }

        private string Slot => Resolve(root, "Sounding/Control/request.json");
        private string Responses => Resolve(root, "Sounding/Control/Responses");
        private string Response(Guid id) => Resolve(root, "Sounding/Control/Responses/" + id.ToString("D") + ".json");

        internal ControlRequest? Poll()
        {
            SlotNotice = null;
            polled = null;
            if (!Owned) return null;
            try
            {
                if (!ControlFile.Exists(Slot)) return null;
                CheckFolders(false);
                if (!Entry(Slot)) return null;
                using var file = new ControlFile(Slot);
                byte[] bytes = file.Read();
                var received = DateTimeOffset.Now;
                var request = ControlRequest.Parse(bytes, received);
                if (request != null)
                {
                    // This runs on the intake worker once per Start. Missing output
                    // directories are normal. Never create them just to test availability.
                    if (request.Command == "start" && request.Invalid == null)
                    {
                        try { Entry(Path.Combine(root, "Sounding", "Captures"), directory: true); }
                        catch (Exception error) when (FileProblem(error)) { request.StorageError = error; }
                    }
                    inspected = file.Identity;
                    polled = request;
                    return request;
                }
                if (RecognizableRequest(bytes)) Quarantine(file, received);
                else SlotNotice = "External Control blocked. Back up Sounding/Control/request.json and check its format and version.";
            }
            catch (Exception error) when (FileProblem(error))
            {
                SlotNotice = "External Control blocked. Close writers, back up Sounding/Control/request.json, and check casing and permissions.";
            }
            return null;
        }

        internal void Release(ControlRequest request)
        {
            if (!Owned || polled != request) throw new InvalidDataException();
            CheckFolders(false);
            if (!Entry(Slot)) throw new InvalidDataException();
            using var file = new ControlFile(Slot);
            if (!file.Identity.Matches(inspected) || !file.Read().SequenceEqual(request.Bytes))
                throw new InvalidDataException();
            file.Delete();
            polled = null;
        }

        internal byte[]? ReadReply(Guid id)
        {
            if (!Owned) throw new InvalidOperationException();
            CheckFolders(false);
            if (!Entry(Responses, true)) return null;
            string response = Response(id);
            if (!Entry(response)) return null;
            try
            {
                using var file = new ControlFile(response, readOnly: true);
                return file.Read();
            }
            catch (FileNotFoundException) { return null; } // The client can consume a reply between discovery and open.
        }

        internal void Reply(Guid id, byte[] bytes)
        {
            bool AlreadyPublished()
            {
                var existing = ReadReply(id);
                if (existing == null) return false;
                if (!bytes.SequenceEqual(existing)) throw new InvalidDataException("The existing reply differs.");
                return true;
            }

            if (AlreadyPublished()) return;
            if (!Entry(Responses, true)) Directory.CreateDirectory(Responses);
            if (!Entry(Responses, true)) throw new DirectoryNotFoundException();
            string destination = Response(id);
            string temp = Resolve(root, "Sounding/Control/Responses/" + Guid.NewGuid().ToString("N") + ".tmp");
            try { ControlFile.Publish(temp, destination, bytes); }
            catch (IOException) { if (!AlreadyPublished()) throw; }
        }

        internal ControlResult Publish(byte[] bytes)
        {
            try
            {
                if (lease == null)
                {
                    if (!Acquire()) return ControlResult.Busy;
                }
                else CheckFolders(false);

                string temp = Resolve(root, "Sounding/Control/" + Guid.NewGuid().ToString("N") + ".tmp");
                var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                bool moved = false;
                try
                {
                    using (file)
                    {
                        WriteBudget.Charge(bytes.Length);
                        file.Write(bytes, 0, bytes.Length);
                        file.Flush(true);
                    }
                    // Recheck protection after flushing. Never claim a file solely because its name matches.
                    for (int retry = 0; ; retry++)
                    {
                        var existing = Read();
                        if (existing == null)
                        {
                            File.Move(temp, path);
                            break;
                        }
                        if (published != null ? !published.SequenceEqual(existing) : !ControlSnapshot.CanReplace(existing))
                            return ControlResult.Protected;
                        try
                        {
                            File.Replace(temp, path, null);
                            break;
                        }
                        catch (IOException error) when ((error.HResult & 0xffff) == 1175 && retry < 2)
                        {
                            // Windows ERROR_UNABLE_TO_REMOVE_REPLACED can clear within milliseconds.
                            // Revalidate the destination each time. Longer outages use the five-second retry.
                            System.Threading.Thread.Sleep(500 << retry);
                        }
                    }
                    moved = true;
                    published = bytes;
                    return ControlResult.Published;
                }
                finally
                {
                    if (!moved) File.Delete(temp);
                }
            }
            catch (InvalidDataException) { return ControlResult.Protected; }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException ||
                error is NotSupportedException || error is ArgumentException)
            {
                return Owned ? ControlResult.Retry : ControlResult.Inaccessible;
            }
        }

        public void Dispose()
        {
            if (lease == null) return;
            try
            {
                temporaries.Dispose();
                replies.Dispose();
                evidence.Dispose();
                if (published == null) return;
                CheckFolders(false);
                var bytes = Read();
                if (bytes != null && published.SequenceEqual(bytes)) File.Delete(path);
            }
            finally
            {
                lease.Dispose();
                lease = null;
            }
        }
    }
}
