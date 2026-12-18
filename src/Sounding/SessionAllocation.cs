// Sounding · Session and capture references
//
// Purpose
//   Give people short recording labels while GUIDs remain the authoritative identities.
// Responsibilities
//   Format numbered and temporary references, retain allocation warnings, and
//   preserve the reason automated recording cannot use a temporary session.

using System;
using System.Globalization;
using System.IO;

namespace Sounding
{
    internal sealed class CheckpointPathException : IOException
    {
        /// <summary>Identifies a path budget failure independently of host-specific filesystem codes.</summary>
        internal CheckpointPathException() : base(
            "The required recording paths cannot fit. Choose a shorter installation path for Sounding.") { }
    }

    internal sealed class SessionAllocationException : Exception
    {
        internal string Reason { get; }
        // A storage failure has a separate exit code from an unsafe reservation.
        internal int ExitCode => InnerException == null ? 3 : 16;

        /// <summary>Keeps the allocation diagnosis unless an underlying storage failure explains it.</summary>
        internal SessionAllocationException(string message, Exception? cause = null, string reason = "session_allocation_unavailable")
            : base(message, cause)
        {
            Reason = cause == null ? reason : StorageReason(cause);
        }

        /// <summary>Maps path, permission, and native I/O failures to recorder reason codes.</summary>
        internal static string StorageReason(Exception cause)
        {
            if (cause is CheckpointPathException) return "path_budget_exceeded";
            if (cause is UnauthorizedAccessException) return "permission_denied";
            if (cause is PathTooLongException) return "path_too_long";
            if (cause is FileNotFoundException || cause is DirectoryNotFoundException) return "path_not_found";
            return (cause.HResult & 0xffff) switch
            {
                2 => "path_not_found",
                3 => "path_not_found",
                5 => "permission_denied",
                19 => "permission_denied",
                206 => "path_too_long",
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

        /// <summary>Formats a reserved number and retains any warning from reconciliation.</summary>
        internal SessionAllocation(long number, string? warning)
        {
            Reference = "S" + number.ToString("D4", CultureInfo.InvariantCulture);
            Warning = warning;
        }

        /// <summary>Derives the temporary manual reference from the session GUID and keeps the failure.</summary>
        internal SessionAllocation(Guid id, SessionAllocationException failure)
        {
            Reference = "TMP-" + id.ToString("N").Substring(0, 12).ToUpperInvariant();
            Warning = "Temporary numbering. " + failure.Message;
            Failure = failure;
        }

        /// <summary>Appends the capture number without truncating counters beyond four digits.</summary>
        internal string CaptureReference(long number) =>
            Reference + "-C" + number.ToString("D4", CultureInfo.InvariantCulture);
    }
}
