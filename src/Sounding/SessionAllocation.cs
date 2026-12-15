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
            if (cause == null) Reason = reason;
            else if (cause is UnauthorizedAccessException) Reason = "permission_denied";
            else if (cause is PathTooLongException) Reason = "path_too_long";
            else if (cause is FileNotFoundException || cause is DirectoryNotFoundException) Reason = "path_not_found";
            else Reason = (cause.HResult & 0xffff) switch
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
