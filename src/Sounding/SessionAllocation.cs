using System;
using System.Globalization;
using System.IO;

namespace Sounding
{
    // The recorder exposes the diagnosis to future command handlers without depending on a client.
    internal sealed class SessionAllocationException : Exception
    {
        internal string Reason { get; }
        internal int ExitCode => InnerException == null ? 3 : 16;

        internal SessionAllocationException(string message, Exception? cause = null, string reason = "session_allocation_unavailable")
            : base(message, cause)
        {
            Reason = cause == null ? reason : StorageReason(cause);
        }

        internal static string StorageReason(Exception cause)
        {
            if (cause is CheckpointPathException) return "path_budget_exceeded";
            if (cause is UnauthorizedAccessException) return "permission_denied";
            if (cause is PathTooLongException) return "path_too_long";
            if (cause is FileNotFoundException || cause is DirectoryNotFoundException) return "path_not_found";
            return (cause.HResult & 0xffff) switch
            {
                32 => "file_in_use",
                33 => "file_in_use",
                39 => "disk_full",
                112 => "disk_full",
                _ => "io_error"
            };
        }
    }

    internal sealed class SessionAllocation
    {
        internal string Reference { get; }
        internal string? Warning { get; }
        internal SessionAllocationException? Failure { get; }

        internal SessionAllocation(long number, string? warning)
        {
            Reference = "S" + number.ToString("D4", CultureInfo.InvariantCulture);
            Warning = warning;
        }

        internal SessionAllocation(Guid id, SessionAllocationException failure)
        {
            Reference = "TMP-" + id.ToString("N").Substring(0, 12).ToUpperInvariant();
            Warning = "Temporary numbering. " + failure.Message;
            Failure = failure;
        }

        internal string CaptureReference(long number) =>
            Reference + "-C" + number.ToString("D4", CultureInfo.InvariantCulture);
    }
}
