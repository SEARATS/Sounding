// Sounding · Saved recording commands
//
// Purpose
//   Browse and verify evidence on disk without acquiring a controller or starting the player.
// Responsibilities
//   Reject conflicting arguments before discovery and query the recorder only for explicit current selectors.
// Design references
//   Sections 32–36, 39, 87–88, and 148.

using System.Globalization;
using Sounding.Client;

namespace Sounding.Cli;

internal sealed class RecordingCommands(Func<Installation> discover)
{
    private const string Observer = "Read-only. No ownership required. Only current needs a live response.";

    /// <summary>Registers shared filters, selection rules, help examples, and the four read-only handlers.</summary>
    internal static Command[] Create(Func<Installation> discover)
    {
        var host = new RecordingCommands(discover);
        Parameter root = new("--root", "Use one capture library for this invocation.", "directory");
        Parameter session = new("--session", "Select a session by number, GUID, prefix, or relative keyword.", "session");
        Parameter annotated = new("--annotated", "Show the saved edits when usable. Original is the default.");
        Parameter[] filters = [
            root,
            new("--limit", "Maximum rows after filtering.", "count", Default: "20", ConflictsWith: "--all",
                Limits: "Use a positive whole number.", Accept: s => int.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out int n) && n > 0),
            new("--all", "List every matching result."),
            new("--search", "Match original references, names, or scenarios.", "text"),
            new("--since", "Include this recorded local day and later.", "YYYY-MM-DD", Accept: ValidDate),
            new("--until", "Include this recorded local day and earlier.", "YYYY-MM-DD", Accept: ValidDate)
        ];
        Parameter[] selection = [
            root, session,
            new("--capture", "Select a recording by reference, GUID, prefix, current, latest, previous, or first.", "capture", Default: null),
            new("--checkpoint", "Choose an actual sequence, latest, previous, or first.", "sequence"),
            new("--path", "Open one ZIP, directory, or checkpoint directly. Use alone without other location or identity options.", "path")
        ];
        return [
            new("sessions", "Inspection", "List saved sessions, newest first.", filters, [], Observer,
                ["sounding-cli sessions", "sounding-cli sessions --all --json"], [], ["captures", "inspect"], host.RunAsync),
            new("captures", "Inspection", "List distinct recordings and their saved data.",
                [.. filters, session,
                 new("--state", "Match a recording outcome.", "outcome", Choices: ["completed", "recording", "interrupted", "cancelled", "discarded", "unknown"]),
                 new("--availability", "Match available evidence.", "availability", Choices: ["final", "checkpoint-only", "damaged", "incompatible"]),
                 new("--mode", "Match the recording mode.", "mode"), new("--preset", "Match the measurement preset.", "preset"),
                 new("--annotated", "Filter by annotation presence.", "boolean", Choices: ["true", "false"]),
                 new("--has-phases", "Filter by recorded phase presence.", "boolean", Choices: ["true", "false"])],
                [], Observer, ["sounding-cli captures --session S42", "sounding-cli captures --has-phases true --json"],
                ["A listing does not validate measurements."], ["sessions", "inspect", "validate"], host.RunAsync),
            new("inspect", "Inspection", "Review a recording or phase. Defaults to the latest saved recording.",
                [.. selection, new("--phase", "Select an investigation phase, inclusive by default.", "phase"),
                 new("--exclusive", "Report only innermost intervals of the selected phase."), annotated], [], Observer,
                ["sounding-cli inspect", "sounding-cli inspect --capture S42-C3 --phase P2 --exclusive"],
                ["Use validate to verify integrity."], ["captures", "validate"], host.RunAsync),
            new("validate", "Utilities", "Check one recording. Defaults to the latest saved recording.",
                [.. selection, new("--strict", "Fail on warnings while retaining the validation classification.")], [], Observer,
                ["sounding-cli validate --strict", "sounding-cli validate --path recording.zip --json"],
                ["No repairs are performed."], ["captures", "inspect"], host.RunAsync)
        ];
    }

    /// <summary>Requires a real calendar date with both month and day padded.</summary>
    private static bool ValidDate(string value) => DateOnly.TryParseExact(value, "yyyy-MM-dd",
        CultureInfo.InvariantCulture, DateTimeStyles.None, out _);

    /// <summary>Validates shared syntax and pins the selected identity before invoking a report.</summary>
    private async Task<Report> RunAsync(Invocation call, CancellationToken token)
    {
        var args = call.Arguments.Values;
        string command = call.Arguments.Command.Name;
        string? Get(string key) => args.GetValueOrDefault("--" + key);
        UsageError Usage(string message) => new("invalid_parameters", message, $"Run sounding-cli help {command}.");
        if (Get("path") != null && new[] { "root", "session", "capture", "checkpoint" }.Any(k => Get(k) != null))
            throw Usage("Use --path alone without --session, --capture, --checkpoint, or --root.");
        if (Get("exclusive") != null && Get("phase") == null) throw Usage("--exclusive requires --phase.");
        if (Get("since") != null && Get("until") != null && string.CompareOrdinal(Get("since"), Get("until")) > 0)
            throw Usage("--since must be on or before --until.");
        RecordingSelection selector;
        try { selector = new(Get("session"), Get("capture"), Get("checkpoint"), Get("phase")); }
        catch (ArgumentException error) { throw Usage(error.Message); }

        Installation? game = null;
        SessionSnapshot? live = null;
        if (selector.Live)
        {
            try
            {
                game = discover();
                var client = new ControlClient(game, Guid.NewGuid());
                var snapshot = client.ReadSnapshotOnce();
                if (snapshot == null) return LiveCommands.Unavailable("session_unavailable");
                if (!snapshot.Enabled || !snapshot.Ready)
                    return LiveCommands.Unavailable(snapshot.Enabled ? "startup_in_progress" : "external_control_disabled");
                var exchange = await client.ObserveAsync(snapshot, cancellationToken: token);
                token.ThrowIfCancellationRequested();
                if (exchange.Observation == null) return WireReport.FromExchange(exchange);
                live = exchange.Observation;
            }
            catch (ClientException error) when (error.Code == "path_not_found")
            {
                return LiveCommands.Unavailable("session_unavailable");
            }
        }
        if (Get("path") == null && Get("root") == null) game ??= discover();
        try
        {
            var index = RecordingIndex.Read(game, Get("root"), Get("path"), token);
            Report result;
            if (command is "sessions" or "captures")
                result = RecordingList.Describe(call, index, selector.Scope(index, live, true), live);
            else
            {
                var (capture, source) = selector.Pin(index, live);
                token.ThrowIfCancellationRequested();
                result = RecordingReport.Describe(call, selector, capture, source);
            }
            // Discovery warnings describe the library. Only findings about the selected
            // recording enter its validation classification and strict exit decision.
            return result with { Warnings = [.. result.Warnings, .. index.Warnings.Distinct().Select(Warning)] };
        }
        catch (SelectionFailure failure)
        {
            var choices = failure.Candidates.Select(c => new SelectionCandidate(SessionRef: c.Session, SessionGuid: c.Identity.SessionId,
                SessionName: c.Identity.Text("session_name"), CaptureRef: c.Reference, CaptureGuid: c.Identity.CaptureId,
                Name: c.Identity.Text("capture_name"), c.Start)).ToArray();
            string message = failure.Reason switch
            {
                "ambiguous_target" => "Multiple recorded identities match this selector.",
                "no_published_data" => "This target has no published recording or completed checkpoint.",
                _ => "No saved recording, checkpoint, or phase matched the selection."
            };
            return Report.Failure(failure.Reason, message, "client", guidance:
                "List sessions and captures, then select a full GUID or a published --path.") with
            {
                Result = new SelectionResult(Candidates: choices),
                Text = choices.Length == 0 ? null : string.Join(Environment.NewLine, choices.Select(c =>
                    $"{c.SessionRef} {c.SessionName} {c.SessionGuid} • {c.CaptureRef} {c.Name} {c.CaptureGuid} • {c.Start:O}"))
            };
        }
        catch (ClientException e) when (e.Code == "no_published_data")
        {
            return Report.Failure(e.Code, e.Message, "client", guidance: "Choose a published recording or completed checkpoint.");
        }
        catch (Exception error) when (command == "validate" && error is IOException or UnauthorizedAccessException)
        {
            var cause = ClientException.FromFile(error);
            const string guidance = "Check the native path, its permissions, and storage availability.";
            return Report.Failure(cause.Code, "Unable to validate", "os", NativeError.FromHResult(error.HResult), guidance) with
            {
                Result = new AccessResult(Classification: "Unable to validate", Strict: Get("strict") != null,
                    Checks: new[] { new Finding(Check: "access", Status: "FAIL", Message: cause.Message, Guidance: guidance) })
            };
        }
        catch (Exception e) when (e is ArgumentException or NotSupportedException)
        {
            throw Usage("Supply a valid native path.");
        }
    }

    /// <summary>Returns a path-free warning without changing the command outcome.</summary>
    internal static Diagnostic Warning(string message) => new("recording_warning", "client", message, null, new());
}
