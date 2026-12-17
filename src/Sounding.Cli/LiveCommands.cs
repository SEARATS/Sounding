// Sounding · External Control command registration
//
// Purpose
//   Expose observation, recording actions, and read-only recovery through the installed CLI.
// Responsibilities
//   Validate arguments before discovery, keep observers transient, and distinguish
//   last-known information from an answer to this invocation.
// Design references
//   Sections 29, 30, 37, 38, 61, 89, and 146.

using System.Globalization;
using Sounding.Client;

namespace Sounding.Cli;

internal sealed partial class LiveCommands
{
    private readonly Func<Installation> discover;
    private Func<Installation, System.Diagnostics.Process?> observePlayer = PlayerExit.Find;
    private static readonly Parameter Live = new("--live", "Require a fresh response from the selected session.");
    private static readonly Parameter Timeout = new("--timeout", "Limit elapsed real time.", "seconds",
        Default: "30", Unit: "seconds", Limits: "Positive finite seconds within the supported duration.",
        Accept: s => double.TryParse(s, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double n)
            && n >= 0.000001 && n < TimeSpan.MaxValue.TotalSeconds);
    private static readonly string[] Conditions = ["ready", "idle", "startable", "recording", "frozen", "exported", "checkpoint"];

    /// <summary>Delays installation discovery until parsing and offline help have finished.</summary>
    private LiveCommands(Func<Installation> discover) => this.discover = discover;

    /// <summary>Shares the production definitions with fixtures that supply a disposable installation.</summary>
    internal static Command[] Create(Func<Installation>? installation = null,
        Func<Installation, System.Diagnostics.Process?>? player = null)
    {
        var live = new LiveCommands(installation ?? (() => Installation.Discover()));
        if (player != null) live.observePlayer = player;
        const string observer = "No ownership required. A snapshot alone cannot verify responsiveness.";
        return [
            Help.Definition,
            .. live.RecordingActions(),
            .. DiagnosticCommands.Create(live.discover, Live),
            .. RecordingCommands.Create(live.discover),
            new("status", "Inspection", "Show recorder state and current ownership.", [Live], [], observer,
                ["sounding-cli status", "sounding-cli status --live --json"], [], ["capabilities", "wait"], live.InspectAsync),
            new("capabilities", "Inspection", "Report build features and measurement evidence.", [Live], [], observer,
                ["sounding-cli capabilities --live --verbose"], [], ["status"], live.InspectAsync),
            new("wait", "Utilities", "Wait for a condition and confirm it with the live recorder.",
                [new("--for", "Condition to verify.", "condition", Default: "ready", Choices: Conditions),
                 new("--session", "Session reference, GUID, or current.", "session"),
                 new("--capture", "Capture reference, GUID, or current. Local numbers need --session.", "capture"),
                 Timeout], [], observer, ["sounding-cli wait", "sounding-cli wait --for frozen --capture S42-C3 --timeout 900"],
                ["A timeout leaves the recording unchanged."], ["status"], live.WaitAsync),
            new("recover", "Utilities", "Check the original result of an unresolved request.",
                [new("--controller", "Stored workflow name.", "name", Default: "default"),
                 new("--request", "Select one pending mutation.", "GUID", Limits: "Use a nonempty request GUID.",
                    Accept: value => Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty), Timeout],
                [], "Uses the selected controller's pending records without repeating the action.",
                ["sounding-cli recover", "sounding-cli recover --controller benchmark --json"],
                ["Resolve uncertainty before issuing another action."], ["status", "wait"], live.RecoverAsync)
        ];
    }

    /// <summary>Converts a validated decimal duration with the same culture on both platforms.</summary>
    private static TimeSpan Limit(Invocation call) => TimeSpan.FromSeconds(
        double.Parse(call.Arguments.Values["--timeout"], CultureInfo.InvariantCulture));

    /// <summary>Describes actionable pre-submission failures without guessing why a handshake is missing.</summary>
    internal static Report Unavailable(string code) => code switch
    {
        "external_control_disabled" => Report.Failure(code, "External Control is disabled.", "recorder",
            guidance: "Enable External Control for this game session."),
        "startup_in_progress" => Report.Failure(code, "External Control is initializing.", "recorder",
            guidance: "Use wait --for ready to allow startup to finish."),
        "protocol_incompatible" => Report.Failure(code, "This protocol version is incompatible.", "client",
            guidance: "Use a CLI compatible with the installed Sounding build."),
        "invalid_session_data" => Report.Failure(code, "The recorder data is invalid.", "client",
            guidance: "Check the Sounding version and the session file."),
        _ => Report.Failure("session_unavailable", "No usable session was found.", "client",
            guidance: "Check the installation, game startup, and External Control setting.")
    };

    /// <summary>Reads one snapshot and uses at most one query for either inspection command.</summary>
    private async Task<Report> InspectAsync(Invocation call, CancellationToken token)
    {
        bool capabilities = call.Arguments.Command.Name == "capabilities";
        bool live = call.Arguments.Values.ContainsKey("--live");
        Installation? game = null;
        try
        {
            game = discover();
            var client = new ControlClient(game, Guid.NewGuid());
            var snapshot = await client.ReadSnapshotAsync(token);
            if (!live) return Inspection.Describe(call, snapshot);
            if (!snapshot.Enabled || !snapshot.Ready)
                return Inspection.LastKnown(snapshot, Unavailable(!snapshot.Enabled
                    ? "external_control_disabled" : "startup_in_progress"));
            var exchange = await client.ObserveAsync(snapshot, capabilities, cancellationToken: token);
            token.ThrowIfCancellationRequested();
            return exchange.Observation is { } current ? Inspection.Describe(call, current, exchange) :
                Inspection.LastKnown(snapshot, WireReport.FromExchange(exchange), exchange);
        }
        catch (ClientException e) when (e.Code is "session_unavailable" or "protocol_incompatible" or
            "invalid_session_data" || game == null && e.Code == "path_not_found")
        {
            if (capabilities && !live && e.Code is "session_unavailable" or "path_not_found")
                return Inspection.Offline(call, game);
            return Unavailable(e.Code);
        }
    }

    /// <summary>Keeps each Wait invocation's target and monotonic deadline independent.</summary>
    private Task<Report> WaitAsync(Invocation call, CancellationToken token) =>
        new RecorderWait(call, discover).RunAsync(Limit(call), token);

    /// <summary>Requires unambiguous controller-local selection before acquiring the request lock.</summary>
    private async Task<Report> RecoverAsync(Invocation call, CancellationToken token)
    {
        var options = call.Arguments.Values;
        var game = discover();
        ControlClient? client;
        try { client = ControlClient.OpenExisting(game, options["--controller"]); }
        catch (ClientException e) when (e.Code == "invalid_parameters")
        {
            throw new UsageError(e.Code, "Invalid controller name.", "Use one portable directory name.");
        }
        var ids = client?.PendingRequests() ?? [];
        Guid id;
        if (options.TryGetValue("--request", out string? selected))
        {
            id = Guid.Parse(selected);
            if (!ids.Contains(id)) return Selection("No matching pending request for this controller.", ids);
        }
        else if (ids.Count == 0) return new Report(Outcome.Succeeded, null, "Nothing pending.");
        else if (ids.Count > 1) return Selection("Several requests are pending.", ids);
        else id = ids[0];

        var result = await client!.RecoverAsync(id, Limit(call), token);
        return result.NothingPending ? new Report(Outcome.Succeeded, null, "Nothing pending.") :
            WireReport.Recovered(result);
    }

    /// <summary>Lists selectable GUIDs without exposing the original parameters or another controller's history.</summary>
    private static Report Selection(string message, IReadOnlyList<Guid> ids)
    {
        var report = Report.Invalid(new UsageError("invalid_parameters", message,
            "Select a pending request with --request <GUID> for the intended controller."));
        return report with
        {
            Text = ids.Count > 0 ? string.Join(Environment.NewLine, ids) : null,
            Result = new PendingResult(PendingRequests: ids)
        };
    }
}
