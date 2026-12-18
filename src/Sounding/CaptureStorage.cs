// Sounding · Capture storage readiness
//
// Purpose
//   Identify known storage failures before recording without creating a probe file.
// Responsibilities
//   Check the destination path. On Windows, check creation rights on the nearest
//   existing parent and report native access failures or zero available bytes (§113).
// Threading and performance
//   External Control checks on its intake worker. Manual Arm checks before attaching
//   the sampler. Checkpoints and exports still handle access changes independently.

using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace Sounding
{
    internal sealed class CaptureStorage
    {
        internal string Reason { get; }
        internal int? Native { get; }

        /// <summary>A volume with zero available bytes need not have returned a native error.</summary>
        private CaptureStorage(string reason, int? native = null)
        {
            Reason = reason;
            Native = native;
        }

        private const uint ListDirectory = 1, AddFile = 2, AddDirectory = 4;
        private const uint BackupSemantics = 0x02000000, OpenReparsePoint = 0x00200000;

        /// <summary>Opens an existing directory with the rights needed for the next creation.</summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern SafeFileHandle CreateFileW(string path, uint access, FileShare share,
            IntPtr security, FileMode mode, uint flags, IntPtr template);

        /// <summary>Queries the caller's available bytes on the volume containing the destination.</summary>
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true, SetLastError = true)]
        private static extern bool GetDiskFreeSpaceExW(string path, out ulong available, IntPtr total, IntPtr free);

        /// <summary>Returns a specific storage problem for a single arm attempt or null if none is known.</summary>
        internal static CaptureStorage? Check(string root, string? sessionDirectory, CaptureFormat format, bool checkpoints)
        {
            try { return Inspect(root, sessionDirectory, format, checkpoints); }
            catch (Exception error) when (error is IOException || error is UnauthorizedAccessException)
            {
                return new CaptureStorage(SessionAllocationException.StorageReason(error), error.HResult);
            }
        }

        /// <summary>Checks creation rights on the existing parent, allowing a missing library on first use.</summary>
        private static CaptureStorage? Inspect(string root, string? sessionDirectory, CaptureFormat format, bool checkpoints)
        {
            string parent = root;
            bool sessionExists = false;
            if (CheckpointDestination.Existing(parent, "Sounding"))
            {
                parent = Path.Combine(parent, "Sounding");
                if (CheckpointDestination.Existing(parent, "Captures"))
                {
                    parent = Path.Combine(parent, "Captures");
                    if (sessionDirectory != null && CheckpointDestination.Existing(parent, Path.GetFileName(sessionDirectory)))
                    {
                        parent = sessionDirectory;
                        sessionExists = true;
                    }
                }
            }

            // Both supported players use Windows file APIs, including under Proton.
            // Native .NET reader fixtures have no Windows handle or player volume.
            if (!RuntimeInformation.IsOSPlatform(OSPlatform.Windows)) return null;
            uint access = ListDirectory;
            if (!sessionExists || checkpoints || format == CaptureFormat.Uncompressed) access |= AddDirectory;
            if (sessionExists && format == CaptureFormat.Compressed) access |= AddFile;
            using var handle = CreateFileW(parent, access, FileShare.ReadWrite | FileShare.Delete, IntPtr.Zero,
                FileMode.Open, BackupSemantics | OpenReparsePoint, IntPtr.Zero);
            if (handle.IsInvalid)
            {
                int error = Marshal.GetLastWin32Error();
                throw new IOException("Cannot create recording output.", unchecked((int)0x80070000) | error);
            }
            // A positive count cannot guarantee that the eventual export will fit.
            if (GetDiskFreeSpaceExW(parent, out ulong available, IntPtr.Zero, IntPtr.Zero) && available == 0)
                return new CaptureStorage("disk_full");
            return null;
        }
    }
}
