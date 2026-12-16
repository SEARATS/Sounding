using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Sounding
{
    internal enum ControlResult { Published, Busy, Inaccessible, Protected, Retry }

    // Used serially by the publication worker, then by teardown once the last operation has finished.
    internal sealed class ControlDirectory : IDisposable
    {
        private readonly string root;
        private FileStream? lease;
        private byte[]? published;
        private string path = "";
        internal bool Owned => lease != null;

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

        private byte[]? Read()
        {
            if (!Entry(path)) return null;
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (stream.Length > 1024 * 1024) throw new InvalidDataException("Oversized handshake.");
            using var buffer = new MemoryStream();
            stream.CopyTo(buffer);
            return buffer.ToArray();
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
                        file.Write(bytes, 0, bytes.Length);
                        file.Flush(true);
                    }
                    // Recheck protection after flushing. Never claim a file solely because its name matches.
                    var existing = Read();
                    if (existing == null) File.Move(temp, path);
                    else
                    {
                        if (published != null ? !published.SequenceEqual(existing) : !ControlSnapshot.CanReplace(existing))
                            return ControlResult.Protected;
                        File.Replace(temp, path, null);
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
