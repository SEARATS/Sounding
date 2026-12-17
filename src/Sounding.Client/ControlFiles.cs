// Sounding · External Control file operations
//
// Purpose
//   Exchange whole documents with the plugin without taking another client's slot.
// Responsibilities
//   Read replaceable documents, publish client state and requests atomically, and
//   recheck response bytes before cleanup.
// Threading and performance
//   No background polling. Each request owns its stage and waits independently.

using System.Runtime.InteropServices;

namespace Sounding.Client;

/// <summary>Uses one installation for both its control paths and client I/O accounting.</summary>
internal sealed class ControlFiles(Installation installation)
{
    private string DirectoryPath => installation.ControlDirectory;
    private string Slot => Path.Combine(DirectoryPath, "request.json");
    internal string SessionPath => Path.Combine(DirectoryPath, "session.json");

    /// <summary>Returns the reply name chosen by the originating request, never a path from a response.</summary>
    internal string Response(Guid request) => Path.Combine(DirectoryPath, "Responses", $"{request:D}.json");

    /// <summary>Checks generated paths even if the recorder will create the actual reply.</summary>
    internal void CheckOutput(Guid request)
    {
        Paths.Generated(installation, Slot);
        Paths.Generated(installation, Response(request));
        Paths.Generated(installation, Path.Combine(DirectoryPath, $"{request:N}.tmp"));
    }

    /// <summary>Reads one bounded generation while allowing the recorder to atomically replace it.</summary>
    internal byte[]? Read(string path)
    {
        installation.CheckDirectories();
        return ReadDocument(installation, path, Wire.MaxBytes);
    }

    /// <summary>Reads a complete, bounded document while permitting replacement by another process.</summary>
    internal static byte[]? ReadDocument(Installation installation, string path, int maximum)
    {
        if (!Paths.Check(path)) return null;
        installation.BeforeDocumentOpen?.Invoke(path);
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (file.Length > maximum) throw new FormatException();
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        installation.RecordRead(bytes.Length);
        return bytes;
    }

    /// <summary>Skips deletion if the reply changed since validation. Comparison and deletion are separate operations.</summary>
    internal void Consume(string path, byte[] verified)
    {
        var current = Read(path);
        if (current != null && current.AsSpan().SequenceEqual(verified)) File.Delete(path);
    }

    /// <summary>Distinguishes failure before rename from an ambiguous error during the rename itself.</summary>
    internal bool TryPublish(RequestInfo request, Func<bool> expired, ref Publication publication, Action? beforePublish = null)
    {
        installation.CheckDirectories();
        if (Paths.Check(Slot)) return false;
        beforePublish?.Invoke();
        return Publish(installation, Slot, request.Bytes, expired, ref publication);
    }

    /// <summary>Flushes persistent client state before exposing the record to other invocations.</summary>
    internal static bool Save(Installation installation, string path, byte[] bytes, bool replace)
    {
        var publication = Publication.Unpublished;
        return Publish(installation, path, bytes, null, ref publication, replace);
    }

    /// <summary>Reserves replacement for an existing pending record protected by its request lock.</summary>
    private static bool Publish(Installation installation, string path, byte[] bytes, Func<bool>? expired,
        ref Publication publication, bool replace = false)
    {
        string stage = Path.Combine(Path.GetDirectoryName(path)!, $"{Guid.NewGuid():N}.tmp");
        Paths.Generated(installation, stage);
        bool ownsStage = false;
        try
        {
            using (var file = new FileStream(stage, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                ownsStage = true;
                installation.RecordWrite(bytes.Length);
                file.Write(bytes);
                if (expired == null) file.Flush(flushToDisk: true);
            }
            if (expired?.Invoke() == true) return false;
            publication = Publication.Uncertain;
            if (replace) File.Move(stage, path, overwrite: true);
            else if (OperatingSystem.IsLinux())
            {
                // renameat2 makes no-replace atomic on the native filesystem. A link/unlink
                // fallback would briefly expose two hard links to the Proton reader.
                if (RenameNoReplace(-100, stage, -100, path, 1) != 0)
                {
                    int number = Marshal.GetLastPInvokeError();
                    if (number != 17) throw new IOException("Request rename failed.", number);
                    publication = Publication.Unpublished;
                    return false;
                }
            }
            else
            {
                try { File.Move(stage, path, overwrite: false); }
                catch (IOException e) when ((e.HResult & 0xffff) is 80 or 183)
                {
                    publication = Publication.Unpublished;
                    return false;
                }
            }
            ownsStage = false;
            publication = Publication.Published;
            return true;
        }
        finally
        {
            if (ownsStage) File.Delete(stage);
        }
    }

    /// <summary>Performs a Linux rename with RENAME_NOREPLACE and preserves errno for diagnostics.</summary>
    [DllImport("libc", EntryPoint = "renameat2", SetLastError = true)]
    private static extern int RenameNoReplace(int sourceDirectory, string source, int targetDirectory, string target, uint flags);
}
