// Sounding · Client diagnostics
//
// Purpose
//   Report local discovery and protocol failures separately from recorder outcomes.
// Responsibilities
//   Map operating system failures to portable codes and retain native evidence.

namespace Sounding.Client;

/// <summary>A local failure with a stable code. Inner exceptions may contain machine-specific paths.</summary>
public sealed class ClientException : Exception
{
    public string Code { get; }
    public int? NativeHResult { get; }

    /// <summary>Attaches native information only when the failure came from the filesystem.</summary>
    internal ClientException(string code, string message, Exception? cause = null) : base(message, cause)
    {
        Code = code;
        if (cause is IOException or UnauthorizedAccessException) NativeHResult = cause.HResult;
    }

    /// <summary>Maps known Windows and Unix errors without treating every I/O problem as a lock.</summary>
    internal static ClientException FromFile(Exception e)
    {
        int number = e.HResult & 0xffff;
        string code = e switch
        {
            UnauthorizedAccessException => "permission_denied",
            FileNotFoundException or DirectoryNotFoundException => "path_not_found",
            PathTooLongException => "path_too_long",
            _ when OperatingSystem.IsWindows() => number switch
            {
                32 or 33 => "file_in_use",
                112 or 39 => "disk_full",
                _ => "io_error"
            },
            _ => number switch
            {
                11 or 16 => "file_in_use",
                1 or 13 or 30 => "permission_denied",
                2 or 20 => "path_not_found",
                36 => "path_too_long",
                28 => "disk_full",
                _ => "io_error"
            }
        };
        return new ClientException(code, "Cannot access the required file or directory.", e);
    }
}
