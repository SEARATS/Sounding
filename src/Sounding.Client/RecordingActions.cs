// Sounding · Recording actions and publication
//
// Purpose
//   Give integrations the same recording controls and input checks as the CLI.
// Responsibilities
//   Validate local options, pin the intended phase, and submit one mutation through
//   the persistent controller. The recorder rechecks ownership and eligibility.
// Design references
//   Sections 15–18, 23–27, 47, 53, 59, 149, and 150.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Sounding.Client;

/// <summary>Start settings. Omitted names preserve the session and leave the new capture unnamed.</summary>
/// <param name="SessionName">Optional session description, up to 64 text elements.</param>
/// <param name="Name">Optional capture description, up to 64 text elements.</param>
/// <param name="Scenario">Optional scenario override, up to 128 UTF-16 code units.</param>
/// <param name="Mode">Continuous recording or freeze-on-hitch.</param>
/// <param name="Preset">Baseline in M2. The recorder rejects unavailable discovery and focused presets.</param>
/// <param name="CheckpointInterval">Whole seconds, at least 30, or null to disable.</param>
/// <param name="CheckpointLimit">One to 480 with an interval. Omit for 30 when enabled.</param>
/// <param name="DurationSeconds">Positive whole seconds for an independent continuous cutoff, or null for ordinary Start.
/// The game checks clock range before arming. The caller retains responsibility for publication, validation, and release.</param>
public sealed record StartOptions(string? SessionName = null, string? Name = null, string? Scenario = null,
    string Mode = "continuous", string Preset = "baseline", long? CheckpointInterval = null, int? CheckpointLimit = null,
    long? DurationSeconds = null)
{
    /// <summary>Rejects invalid settings before controller storage or publication.</summary>
    internal void Validate()
    {
        if (Mode is not ("continuous" or "freeze-on-hitch") || Preset is not ("baseline" or "discovery" or "focused") ||
            SessionName != null && !RecordingText.Valid(SessionName, 64, false) ||
            Name != null && !RecordingText.Valid(Name, 64, false) ||
            Scenario != null && (!RecordingText.Valid(Scenario, 128, false) || !ScenarioContext.SafeTitle(Scenario)) ||
            DurationSeconds is < 1 || DurationSeconds.HasValue && Mode != "continuous" ||
            CheckpointInterval is < 30 || CheckpointLimit is < 1 or > 480 ||
            CheckpointInterval == null && CheckpointLimit != null)
            throw new ClientException("invalid_parameters", "Check the Start text, mode, preset, and checkpoint settings.");
    }
}

/// <summary>A bookmark, a named phase opening, or a pinned phase closure.</summary>
/// <param name="Label">Up to 96 text elements. Required for Begin and optional for a bookmark or End.</param>
/// <param name="Category">Up to 32 text elements for a bookmark or Begin. Omit for General.</param>
/// <param name="Note">Up to 256 text elements. An End note is independent of the opening note.</param>
/// <param name="Begin">Open a phase inside the current one. Mutually exclusive with End.</param>
/// <param name="End">Close the selected innermost phase.</param>
/// <param name="PhaseId">Optional End selector such as P0003. Supply either this ID or a label.</param>
public sealed record MarkOptions(string? Label = null, string? Category = null, string? Note = null,
    bool Begin = false, bool End = false, string? PhaseId = null)
{
    /// <summary>Validates the three Mark forms without reading the installation.</summary>
    internal void Validate()
    {
        if (Begin && (Label == null || End) || End && Category != null ||
            PhaseId != null && (!End || Label != null || !ValidId(PhaseId)) ||
            Label != null && !RecordingText.Valid(Label, 96, false) ||
            Category != null && !RecordingText.Valid(Category, 32, false) ||
            Note != null && !RecordingText.Valid(Note, 256, true))
            throw new ClientException("invalid_parameters", "Check the Mark text, action, and phase selector.");
    }

    /// <summary>Checks the canonical wire spelling without accepting signs, whitespace, or P0000.</summary>
    private static bool ValidId(string id) =>
        id.Length == 5 && id[0] == 'P' && id != "P0000" && id.AsSpan(1).IndexOfAnyExceptInRange('0', '9') < 0;

    /// <summary>Pins even implicit and label-based End to the tip seen before slot contention.</summary>
    internal string? Pin(SessionSnapshot target)
    {
        if (!End) return null;
        if (!target.Data.TryGetProperty("active_phases", out var active) || active.ValueKind != JsonValueKind.Array)
            throw new ClientException("invalid_session_data", "Cannot establish the current phase hierarchy.");
        if (active.GetArrayLength() == 0)
            throw new ClientException("no_active_phase", "There is no active phase to end.");
        var tip = active[active.GetArrayLength() - 1];
        if (active.GetArrayLength() > 8 || tip.ValueKind != JsonValueKind.Object ||
            !tip.TryGetProperty("phase_id", out var id) || id.ValueKind != JsonValueKind.String || !ValidId(id.GetString()!) ||
            !tip.TryGetProperty("label", out var label) || label.ValueKind != JsonValueKind.String ||
            !tip.TryGetProperty("depth", out var depth) || depth.ValueKind != JsonValueKind.Number ||
            !depth.TryGetInt32(out int n) || n != active.GetArrayLength())
            throw new ClientException("invalid_session_data", "Cannot identify the innermost phase.");
        if (PhaseId != null && PhaseId != id.GetString() || Label != null && Label != label.GetString())
            throw new ClientException("phase_mismatch", "Select the innermost phase ID or label.");
        return id.GetString();
    }
}

public sealed partial class ControlClient
{
    private static readonly JsonSerializerOptions ActionJson = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    /// <summary>Requests a new recording, awaiting completed initialization and assigned identities.</summary>
    /// <param name="target">Snapshot selecting the session and expected state revision.</param>
    /// <param name="options">Settings for this recording, or null for continuous baseline recording without checkpoints.</param>
    /// <param name="responseTimeout">Positive wait after submission, or null for 30 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting. A submitted request can still take effect.</param>
    /// <returns>Check the exchange outcome before starting the workload. Recover an uncertain request by ID.</returns>
    /// <exception cref="ClientException">Invalid settings, unavailable recorder, or transient controller.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> StartAsync(SessionSnapshot target, StartOptions? options = null,
        TimeSpan? responseTimeout = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        options.Validate();
        CheckTarget(target, start: true);
        var name = Persistent.Name;
        var parameters = JsonSerializer.SerializeToElement(new
        {
            options.SessionName, options.Name, options.Scenario, options.Mode, options.Preset,
            options.CheckpointInterval, options.CheckpointLimit, options.DurationSeconds,
            // A portable directory name is not necessarily safe to share with the recorder.
            ControllerName = RecordingText.Valid(name, 64, false) ? name : null
        }, ActionJson);
        return SendAsync(target, "start", parameters, responseTimeout, cancellationToken);
    }

    /// <summary>Inserts a bookmark or changes the phase hierarchy of the selected recording once.</summary>
    /// <param name="target">Snapshot pinning the capture, revision, and active phase hierarchy.</param>
    /// <param name="options">Mark settings, or null for a numbered bookmark.</param>
    /// <param name="responseTimeout">Positive wait after submission, or null for 30 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting without withdrawing a published request.</param>
    /// <returns>The exchange, including the marker and its times on success. Recover uncertain work before another Mark.</returns>
    /// <exception cref="ClientException">Invalid options, unavailable target, conflicting phase, or missing ownership.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> MarkAsync(SessionSnapshot target, MarkOptions? options = null,
        TimeSpan? responseTimeout = null, CancellationToken cancellationToken = default)
    {
        options ??= new();
        options.Validate();
        CheckTarget(target);
        if (target.State is not ("armed" or "tail"))
            throw new ClientException("invalid_recorder_state", "Mark requires an Armed or Tail recording.");
        var parameters = JsonSerializer.SerializeToElement(new
        {
            options.Label, options.Category, options.Note,
            Begin = options.Begin ? true : (bool?)null, End = options.End ? true : (bool?)null,
            PhaseId = options.Pin(target)
        }, ActionJson);
        return SendAsync(target, "mark", parameters, responseTimeout, cancellationToken);
    }

    /// <summary>Stops sampling and publishes, retries a failed publication, or verifies existing output.</summary>
    /// <param name="target">Snapshot identifying the owned capture and expected revision.</param>
    /// <param name="responseTimeout">Positive wait after submission, or null for 120 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting only. Publication can continue.</param>
    /// <returns>The publication outcome. Ownership stays Frozen. Recover an uncertain request before retrying.</returns>
    /// <exception cref="ClientException">Missing capture, persistent controller, or ownership.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> StopAsync(SessionSnapshot target, TimeSpan? responseTimeout = null,
        CancellationToken cancellationToken = default)
    {
        CheckTarget(target);
        return SendAsync(target, "stop", responseTimeout: responseTimeout, cancellationToken: cancellationToken);
    }

    /// <summary>Uses the ordinary Stop path with a durable explanation for a handled early cutoff.</summary>
    internal Task<Exchange> InterruptAsync(SessionSnapshot target, TimeSpan? timeout)
    {
        CheckTarget(target);
        return SendAsync(target, "stop", JsonSerializer.SerializeToElement(new { reason = "user_interrupted" }), timeout);
    }

    /// <summary>Releases the selected published recording after annotation edits have been resolved.</summary>
    /// <param name="target">Snapshot identifying the owned capture and expected revision.</param>
    /// <param name="responseTimeout">Positive wait after submission, or null for 30 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting only. Release can still complete.</param>
    /// <returns>On success, the released identity and Idle observation. Recover an uncertain Finish before rearming.</returns>
    /// <exception cref="ClientException">Missing capture, persistent controller, or ownership.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> FinishAsync(SessionSnapshot target, TimeSpan? responseTimeout = null,
        CancellationToken cancellationToken = default)
    {
        CheckTarget(target);
        return SendAsync(target, "finish", responseTimeout: responseTimeout, cancellationToken: cancellationToken);
    }

    /// <summary>Requests the original two-second tail without exporting or releasing the recording.</summary>
    /// <param name="target">Owned Armed, Tail, or Frozen capture and its expected revision.</param>
    /// <param name="responseTimeout">Positive acknowledgement wait, or null for 30 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting. The tail can still complete.</param>
    /// <returns>The initiation exchange. If acknowledged in Tail, verify Frozen on the same session, capture,
    /// and controller before consuming the result. Recover an uncertain initiation by request ID.</returns>
    /// <exception cref="ClientException">The controller or target is unavailable, busy, or ineligible.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> FreezeAsync(SessionSnapshot target, TimeSpan? responseTimeout = null,
        CancellationToken cancellationToken = default)
    {
        CheckAction(target, "freeze");
        return SendAsync(target, "freeze", responseTimeout: responseTimeout, cancellationToken: cancellationToken);
    }

    /// <summary>Publishes the owned Frozen capture, retries a confirmed failure, or verifies its existing output.</summary>
    /// <param name="target">Frozen capture and revision. The destination and format belong to the recorder.</param>
    /// <param name="responseTimeout">Positive publication wait, or null for 120 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting. Publication may continue.</param>
    /// <returns>The exchange, including any separate annotation save error. Recover uncertainty before retrying.
    /// Publication retains ownership. Validate and release separately.</returns>
    /// <exception cref="ClientException">The controller or target is unavailable, busy, or ineligible.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> ExportAsync(SessionSnapshot target, TimeSpan? responseTimeout = null,
        CancellationToken cancellationToken = default)
    {
        CheckAction(target, "export");
        return SendAsync(target, "export", responseTimeout: responseTimeout, cancellationToken: cancellationToken);
    }

    /// <summary>Abandons live sampling before cutoff and drains any sealed checkpoint without final export.</summary>
    /// <param name="target">Owned Armed or Tail snapshot selected before confirmation.</param>
    /// <param name="confirmed">True only for explicit consent to lose this recording's unsaved data.</param>
    /// <param name="responseTimeout">Positive cleanup wait, or null for 30 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting. An accepted cancellation continues.</param>
    /// <returns>The exchange with release and checkpoint evidence on success. Recover uncertainty before rearming.</returns>
    /// <exception cref="ClientException">Missing confirmation, unavailable controller, or changed or ineligible target.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> CancelAsync(SessionSnapshot target, bool confirmed, TimeSpan? responseTimeout = null,
        CancellationToken cancellationToken = default) =>
        ReleaseAsync(target, "cancel", confirmed, responseTimeout, cancellationToken);

    /// <summary>Releases a Frozen capture and its unsaved edits, preserving all published files.</summary>
    /// <param name="target">Owned Frozen snapshot selected before confirmation, including its edit revision.</param>
    /// <param name="confirmed">True only for explicit consent to abandon the selected recording and unsaved edits.</param>
    /// <param name="responseTimeout">Positive release wait, or null for 30 seconds.</param>
    /// <param name="cancellationToken">Stops local waiting. An accepted discard continues.</param>
    /// <returns>The exchange with the original identity and Idle observation on success. Recover uncertain release by ID.</returns>
    /// <exception cref="ClientException">Missing confirmation, unavailable controller, or changed or ineligible target.</exception>
    /// <exception cref="ArgumentNullException">The target is null.</exception>
    /// <exception cref="ArgumentOutOfRangeException">The wait is not positive.</exception>
    public Task<Exchange> DiscardAsync(SessionSnapshot target, bool confirmed, TimeSpan? responseTimeout = null,
        CancellationToken cancellationToken = default) =>
        ReleaseAsync(target, "discard", confirmed, responseTimeout, cancellationToken);

    /// <summary>Rejects a busy or ineligible action before prompting or waiting for the slot.</summary>
    internal void CheckAction(SessionSnapshot target, string command)
    {
        CheckTarget(target);
        if (target.State == "closing")
            throw new ClientException("finalization_in_progress", "Wait for recording cleanup to finish.");
        if (target.State == "writing" && command is "freeze" or "export")
            throw new ClientException("export_in_progress", "Wait for the current export to finish.");
        if (target.State == "writing")
            throw new ClientException("invalid_recorder_state", "Cannot release a recording while it is writing.");
        if (command == "cancel" && target.State == "frozen")
            throw new ClientException("invalid_recorder_state", "Already Frozen. Use Export to save it or Discard to release it.");
        if (target.State != "frozen" && command is "discard" or "export")
            throw new ClientException("invalid_recorder_state", command == "discard"
                ? "Use Cancel to abandon an active recording." : "Use Stop to end sampling and publish.");
    }

    /// <summary>Rechecks consent against the original snapshot before creating a pending record.</summary>
    private async Task<Exchange> ReleaseAsync(SessionSnapshot target, string command, bool confirmed,
        TimeSpan? timeout, CancellationToken token)
    {
        CheckAction(target, command);
        if (!confirmed) throw new ClientException("confirmation_required", "Confirm the selected recording first.");
        var current = await ReadSnapshotAsync(token).ConfigureAwait(false);
        if (current.SessionId != target.SessionId)
            throw new ClientException("session_mismatch", "The selected session changed.");
        if (current.CaptureId != target.CaptureId)
            throw new ClientException("capture_mismatch", "The selected recording ended or changed.");
        CheckAction(current, command);
        // The revision changes even when one dirty draft replaces another dirty draft.
        if (current.Revision != target.Revision || current.State != target.State ||
            command == "discard" && HasEdits(current) != HasEdits(target))
            throw new ClientException("state_revision_mismatch", "The recording or its edits changed. Confirm again.");
        return await SendAsync(target, command, JsonSerializer.SerializeToElement(new { confirmed }), timeout, token)
            .ConfigureAwait(false);
    }

    /// <summary>Requires an explicit draft status before authorizing loss of annotations.</summary>
    internal static bool HasEdits(SessionSnapshot target) =>
        target.Data.TryGetProperty("unsaved_annotations", out var edits) &&
        edits.ValueKind is JsonValueKind.True or JsonValueKind.False ? edits.GetBoolean() :
            throw new ClientException("invalid_session_data", "Cannot verify annotation changes.");

    /// <summary>Rejects unsafe local targets before creating pending work. The game repeats the checks at application.</summary>
    private void CheckTarget(SessionSnapshot target, bool start = false)
    {
        ArgumentNullException.ThrowIfNull(target);
        _ = Persistent;
        if (!target.Enabled) throw new ClientException("external_control_disabled", "Enable External Control first.");
        if (!target.Ready) throw new ClientException("startup_in_progress", "Wait for External Control to initialize.");
        if (start != (target.State == "idle"))
            throw new ClientException("invalid_recorder_state", start ? "Start requires Idle." : "No current capture.");
        if (start)
        {
            if (!target.Data.GetProperty("can_arm").GetBoolean())
                throw new ClientException("recorder_not_ready", "Wait for recording initialization to become available.");
            return;
        }
        if (target.Owner == "manual")
            throw new ClientException("manual_control_active", "Use the in-game controls for this recording.");
        if (target.ControllerId != controller)
            throw new ClientException("controller_mismatch", "Select the controller that owns this recording.");
    }
}
