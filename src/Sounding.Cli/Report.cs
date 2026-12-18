// Sounding · CLI result and exit status
//
// Purpose
//   Keep one operation's outcome distinct from secondary problems and native status.
// Responsibilities
//   Apply exit precedence, retain structured diagnostics, and produce the common
//   envelope for both successful and unsuccessful invocations.
// Design references
//   §§48–51, 75–83, and 90–92 of the development specification.

using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Sounding.Cli;

internal enum Outcome { Succeeded, Failed, Rejected, Busy, Expired, InProgress, Unconfirmed }

/// <summary>Original platform evidence supplied by the observer, without inferring a termination cause.</summary>
internal sealed record NativeError(string? Platform, string? Domain, long? Code, string? Name, string? Process)
{
    /// <summary>Preserves the reported HRESULT without inferring a platform-specific errno or Win32 code.</summary>
    internal static NativeError FromHResult(int code) =>
        new(OperatingSystem.IsWindows() ? "windows" : "linux", "hresult", code, null, "sounding_cli");
}

/// <summary>Only explicitly selected diagnostic fields may leave the process.</summary>
internal sealed record Details(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] NativeError? Native = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? CaptureRef = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReasonCode = null);

/// <summary>Describes a finding without serializing the exception, its stack, or the caller's inputs.</summary>
internal sealed record Diagnostic(string Code, string? Source, string Message, string? Guidance, Details Details);

/// <summary>Stops using a stream after its first failure, even if only part of a line reached the destination.</summary>
internal sealed class ReportStream(TextWriter writer)
{
    internal Diagnostic? Failure { get; private set; }

    /// <summary>Checks buffered writes before reporting success or waiting for a prompt response.</summary>
    internal void Write(string text, bool newline = true)
    {
        if (Failure != null) return;
        try
        {
            if (newline) writer.WriteLine(text);
            else writer.Write(text);
            writer.Flush();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ObjectDisposedException)
        {
            Failure = new(e is UnauthorizedAccessException ? "permission_denied" : "io_error", "os",
                "Cannot write to the output stream.", "Check the destination and available space.",
                new(NativeError.FromHResult(e.HResult)));
        }
    }
}

/// <summary>Represents the overall command, including the original operation for a completed recovery.</summary>
internal sealed record Report(Outcome Outcome, string? ReasonCode, string Message, string? Guidance = null)
{
    internal bool Usage { get; init; }
    internal bool RecoveryRequired { get; init; }
    internal Diagnostic[] Warnings { get; init; } = [];
    internal Diagnostic[] Errors { get; init; } = [];
    internal object Result { get; init; } = new JsonObject();
    internal string? Text { get; init; }
    internal string? VerboseText { get; init; }

    // A secondary read error or interruption cannot settle an outstanding mutation.
    // Local syntax failures and rejections from the recorder can share a reason.
    internal int ExitCode => Outcome switch
    {
        Outcome.InProgress => 6,
        Outcome.Unconfirmed => 7,
        Outcome.Succeeded => 0,
        Outcome.Rejected when Usage || ReasonCode == "confirmation_required" => 2,
        Outcome.Rejected => 3,
        Outcome.Busy => 4,
        Outcome.Expired => 5,
        Outcome.Failed => ReasonCode switch
        {
            "wait_condition_timeout" => 8,
            "user_interrupted" => 9,
            "unknown_source_error" => 10,
            "plugin_error" => 11,
            "client_error" => 12,
            "dependency_error" => 13,
            "game_error" => 14,
            "runtime_error" => 15,
            "disk_full" or "permission_denied" or "path_not_found" or "path_too_long" or
                "file_in_use" or "io_error" or "os_error" => 16,
            "external_interruption" => 17,
            "unclassified_error" => 99,
            _ => 1
        },
        _ => 99
    };

    /// <summary>Reports a confirmed failure with the caller-safe explanation and any observed native code.</summary>
    internal static Report Failure(string reason, string message, string? source, NativeError? native = null,
        string? guidance = null) => new(Outcome.Failed, reason, message, guidance)
    {
        Errors = [new(reason, source, message, guidance, new(native))]
    };

    /// <summary>Keeps an outstanding mutation primary even if a secondary error stopped the wait.</summary>
    internal static Report Pending(bool confirmedActive, Diagnostic secondary) => new(
        confirmedActive ? Outcome.InProgress : Outcome.Unconfirmed,
        confirmedActive ? "operation_in_progress" : "response_timeout",
        confirmedActive ? "The operation is still underway." : "The outcome is unknown.",
        "Recover the original request before submitting another action.")
    {
        RecoveryRequired = true,
        Errors = [secondary]
    };

    /// <summary>Reports the interruption unless a later failure or unresolved operation takes precedence.</summary>
    internal Report AfterInterruption(NativeError? native)
    {
        var interrupted = Failure("user_interrupted", "Interrupted by the user.", "cli", native);
        return this with
        {
            Outcome = Outcome == Outcome.Succeeded ? interrupted.Outcome : Outcome,
            ReasonCode = Outcome == Outcome.Succeeded ? interrupted.ReasonCode : ReasonCode,
            Message = Outcome == Outcome.Succeeded ? interrupted.Message : Message,
            Errors = [.. Errors, .. interrupted.Errors]
        };
    }

    /// <summary>Reports rejected syntax without copying an unknown option, command, or value.</summary>
    internal static Report Invalid(UsageError error) =>
        new(Outcome.Rejected, error.Reason, error.Message, error.Guidance)
        {
            Usage = true,
            Errors = [new(error.Reason, "cli", error.Message, error.Guidance, new())]
        };

    internal static readonly ReportJson Json = new(new JsonSerializerOptions
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        Converters =
        {
            new JsonStringEnumConverter<Outcome>(JsonNamingPolicy.SnakeCaseLower),
            new JsonStringEnumConverter<ObservationSource>(JsonNamingPolicy.SnakeCaseLower)
        }
    });

    /// <summary>Formats the complete document before touching stdout so serialization cannot leave a partial prefix.</summary>
    private string Document(string? command) => JsonSerializer.Serialize(new ReportDocument(
        SchemaVersion: "1.0", Command: command, Outcome, ExitCode, ReasonCode, Message,
        Guidance, RecoveryRequired, Warnings, Errors, Result), Json.ReportDocument);

    /// <summary>Writes requested data to stdout and keeps warnings and human-readable errors on stderr.</summary>
    internal int Write(string? command, bool json, bool verbose, ReportStream output, ReportStream error)
    {
        if (json)
        {
            // Lost progress does not invalidate a completed command. Preserve it in the surviving document.
            var report = error.Failure is { } progress ? this with { Warnings = [.. Warnings, progress] } : this;
            output.Write(report.Document(command));
        }
        else WriteText(command, verbose, output, error);

        if (output.Failure is { } failure)
        {
            // Never retry a possibly partial document or put a replacement on stderr.
            string native = verbose ? $" (hresult {failure.Details.Native?.Code})" : "";
            error.Write($"sounding-cli [{failure.Code}]  {failure.Message}{native} {failure.Guidance}");
        }
        // Reporting cannot resolve pending work or replace an established command failure.
        bool lostReport = output.Failure != null || (!json && error.Failure != null);
        return lostReport && ExitCode == 0 ? 16 : ExitCode;
    }

    /// <summary>Keeps human-readable results separate from warnings, guidance, and native details.</summary>
    private void WriteText(string? command, bool verbose, ReportStream output, ReportStream error)
    {
        if (Text != null) output.Write(Text);
        if (Outcome == Outcome.Succeeded || ReasonCode == "confirmation_declined")
        {
            if (Text == null) output.Write(Message);
        }
        else
        {
            string prefix = command == null ? "sounding-cli" : $"sounding-cli {command}";
            error.Write($"{prefix} [{ReasonCode}]  {Message}");
        }
        if (verbose && VerboseText != null) output.Write(VerboseText);
        if (Guidance != null) error.Write(Guidance);
        foreach (var warning in Warnings) WriteDiagnostic(warning, "Warning");
        foreach (var problem in Errors) WriteDiagnostic(problem, "Error");

        void WriteDiagnostic(Diagnostic item, string label)
        {
            if (item.Message != Message || item.Code != ReasonCode)
                error.Write($"{label} [{item.Code}]  {item.Message}");
            if (item.Details.CaptureRef != null || item.Details.ReasonCode != null)
                error.Write($"  {item.Details.CaptureRef} {item.Details.ReasonCode}".TrimEnd());
            if (item.Guidance != null && item.Guidance != Guidance) error.Write(item.Guidance);
            if (verbose && item.Details.Native is { } native)
                error.Write($"  {native.Platform} {native.Process} {native.Domain} {native.Code} {native.Name}".TrimEnd());
        }
    }
}
