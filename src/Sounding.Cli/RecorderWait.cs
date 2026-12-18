// Sounding · Bounded recorder waits
//
// Purpose
//   Wait for a specific session or capture without following a replacement.
// Responsibilities
//   Check immediately, poll snapshots on the client clock, and require a fresh
//   matching reply before success. Never issue a recording command.
// Design references
//   Sections 23, 33, 38, 61, 78, 146, and 150.

using System.Diagnostics;
using System.Globalization;
using System.Text.Json;
using Sounding.Client;
using static Sounding.Cli.WireReport;

namespace Sounding.Cli;

internal sealed class RecorderWait(Invocation call, Func<Installation> discover,
    SessionSnapshot? original = null, Exchange? freeze = null)
{
    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(250);
    private readonly string condition = original == null ? call.Arguments.Values["--for"] : "frozen";
    private readonly Stopwatch elapsed = new();
    private Target? pinned = original == null ? null : TargetOf(original.Data);
    private SessionSnapshot? last;
    private bool lastLive;
    private Exchange? confirmation;
    private int reads, queries;
    private string? session, capture;

    /// <summary>Normalizes local and combined numbers before the first installation lookup.</summary>
    internal static (string? Session, string? Capture) Select(Invocation call)
    {
        string? session = null;
        const string hint = "Use a full GUID, current, S42-C3, or --session S42 --capture C3.";
        string Reference(string value, char prefix)
        {
            value = value.ToUpperInvariant();
            if (value.StartsWith(prefix)) value = value[1..];
            if (!long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long n) || n < 1)
                throw new UsageError("invalid_parameters", "Invalid recording reference.", hint);
            return prefix + n.ToString("D4", CultureInfo.InvariantCulture);
        }
        string? Selector(string option)
        {
            if (!call.Arguments.Values.TryGetValue(option, out var value)) return null;
            if (value.Equals("current", StringComparison.OrdinalIgnoreCase)) return "current";
            if (Guid.TryParseExact(value, "D", out var id) && id != Guid.Empty) return id.ToString("D");
            if (option == "--session") return Reference(value, 'S');
            int sep = value.IndexOf("-C", StringComparison.OrdinalIgnoreCase);
            if (sep > 0 && value.StartsWith("S", StringComparison.OrdinalIgnoreCase))
                return Reference(value[..sep], 'S') + "-" + Reference(value[(sep + 1)..], 'C');
            if (session == null) throw new UsageError("invalid_parameters", "A local capture needs a session.", hint);
            return Reference(value, 'C');
        }
        session = Selector("--session");
        return (session, Selector("--capture"));
    }

    /// <summary>Locks GUIDs on attachment even when the caller originally supplied short references.</summary>
    private Report? Attach(SessionSnapshot snapshot)
    {
        var target = TargetOf(snapshot.Data);
        if (pinned != null && pinned.SessionGuid != snapshot.SessionId)
            return Report.Failure("session_changed", "The session changed while waiting.", "client",
                guidance: "Check Status before selecting the new session.");
        if (session is not (null or "current") && session != target.SessionRef && session != snapshot.SessionId.ToString("D"))
            return new Report(Outcome.Rejected, "session_mismatch", "The running session does not match the selection.");
        bool needsCapture = capture != null || condition is "frozen" or "checkpoint" or "exported" or "recording";
        pinned ??= new Target(target.SessionGuid, target.SessionRef, target.SessionName, null, null, null);
        if (!needsCapture) return null;
        if (pinned.CaptureGuid is Guid held && held != snapshot.CaptureId)
        {
            var completion = snapshot.Data.GetProperty("last_completion");
            bool cancelled = Text(completion, "command") == "cancel" && Text(completion, "outcome") == "succeeded" &&
                Text(completion, "capture_guid") == held.ToString("D");
            return new Report(Outcome.Rejected, "capture_mismatch",
                cancelled ? "The targeted recording was cancelled." : "The targeted capture ended or was replaced.",
                "Check Status before selecting a different capture.");
        }
        if (original != null && snapshot.ControllerId != original.ControllerId)
            return new Report(Outcome.Rejected, snapshot.Owner == "manual" ? "manual_control_active" : "controller_mismatch",
                "Ownership changed while waiting for Frozen.", "Check the current owner before continuing.");
        if (snapshot.CaptureId == null) return null;
        if (capture is not (null or "current") && capture != target.CaptureRef &&
            capture != target.CaptureRef?.Split('-').Last() && capture != snapshot.CaptureId.Value.ToString("D"))
            return new Report(Outcome.Rejected, "capture_mismatch", "The current capture does not match the selection.");
        pinned = target;
        return null;
    }

    /// <summary>Tests publication evidence, not staging activity or a transition to Frozen alone.</summary>
    private bool Matches(SessionSnapshot snapshot)
    {
        if (!snapshot.Enabled || !snapshot.Ready || capture != null && snapshot.CaptureId == null) return false;
        bool idle = snapshot.State == "idle" && snapshot.Owner == null;
        var data = snapshot.Data;
        return condition switch
        {
            "ready" => true,
            "idle" => idle,
            "startable" => idle && data.GetProperty("can_arm").GetBoolean() &&
                data.GetProperty("pending_operation").ValueKind == JsonValueKind.Null &&
                data.GetProperty("capabilities").GetProperty("commands").EnumerateArray().Any(c => c.GetString() == "start"),
            "recording" => snapshot.State is "armed" or "tail" && data.GetProperty("recording").GetBoolean(),
            "frozen" => snapshot.State == "frozen",
            "exported" => snapshot.CaptureId != null && !string.IsNullOrWhiteSpace(Text(data, "destination")),
            "checkpoint" => snapshot.CaptureId != null && data.TryGetProperty("completed_checkpoints", out var count) &&
                count.ValueKind == JsonValueKind.Number && count.TryGetInt64(out long completed) && completed > 0,
            _ => false
        };
    }

    /// <summary>Charges slot admission and reply waiting to the same finite budget as polling.</summary>
    internal async Task<Report> RunAsync(TimeSpan limit, CancellationToken token)
    {
        (session, capture) = Select(call);
        elapsed.Start();
        ControlClient? client = null;
        (long, DateTimeOffset)? rejected = null;
        string? progress = null;
        do
        {
            token.ThrowIfCancellationRequested();
            SessionSnapshot? snapshot = null;
            try
            {
                client ??= new ControlClient(discover(), Guid.NewGuid());
                reads++;
                snapshot = client.ReadSnapshotOnce();
            }
            catch (ClientException e) when (e.Code is "path_not_found" or "session_unavailable" or "file_in_use") { }
            catch (ClientException e) when (e.Code is "invalid_session_data" or "protocol_incompatible")
            {
                return Finish(LiveCommands.Unavailable(e.Code));
            }

            if (snapshot != null)
            {
                last = snapshot;
                lastLive = false;
                if (Attach(snapshot) is { } changed) return Finish(changed);
                if (!snapshot.Enabled) return Finish(LiveCommands.Unavailable("external_control_disabled"));
                if (!Matches(snapshot)) rejected = null;
                else if (rejected != (snapshot.Revision, snapshot.ObservedAt))
                {
                    var remaining = limit - elapsed.Elapsed;
                    if (remaining <= TimeSpan.Zero) break;
                    using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
                    if (remaining.TotalMilliseconds < uint.MaxValue - 1) deadline.CancelAfter(remaining);
                    queries++;
                    confirmation = await client!.ObserveAsync(snapshot, responseTimeout: remaining, cancellationToken: deadline.Token);
                    token.ThrowIfCancellationRequested();
                    if (deadline.IsCancellationRequested || elapsed.Elapsed >= limit) break;
                    if (confirmation.Observation is not { } live)
                    {
                        if (confirmation.ReasonCode is not ("startup_in_progress" or "session_unavailable" or "response_timeout"))
                            return Finish(FromExchange(confirmation));
                    }
                    else
                    {
                        last = live;
                        lastLive = true;
                        if (Attach(live) is { } mismatch) return Finish(mismatch);
                        if (Matches(live))
                            return Finish(FromExchange(confirmation) with { Message = $"Verified {condition}." });
                        // Avoid querying repeatedly against a stale positive snapshot.
                        rejected = (snapshot.Revision, snapshot.ObservedAt);
                    }
                }
            }
            string status = snapshot?.State ?? "no session";
            if (call.Verbose && status != progress) call.Progress($"Waiting for {condition} • {status}");
            progress = status;
            var left = limit - elapsed.Elapsed;
            if (left <= TimeSpan.Zero) break;
            // A fractional millisecond truncated by Task.Delay must never cause a burst of final reads.
            if (left <= Interval)
            {
                await Task.Delay((int)Math.Ceiling(left.TotalMilliseconds), token);
                break;
            }
            await Task.Delay(Interval, token);
        } while (elapsed.Elapsed < limit);
        token.ThrowIfCancellationRequested();
        if (freeze != null)
            return Finish(new Report(Outcome.Unconfirmed, "response_timeout",
                "Freeze was acknowledged, but the targeted Frozen state is unconfirmed.",
                $"Check ownership and run sounding-cli wait --for frozen --capture {original!.CaptureId:D}."));
        return Finish(Report.Failure("wait_condition_timeout", $"Could not verify {condition} before the deadline.",
            "client", guidance: "Check the current recorder state. The wait did not change the recording."));
    }

    /// <summary>Reports one target and the relevant confirmation without recording polling history.</summary>
    private Report Finish(Report report)
    {
        var observation = last == null ? null : Inspection.ObservationOf(last, lastLive);
        var evidence = new Evidence(pinned, observation, Requests(freeze).Concat(Requests(confirmation)));
        if (freeze != null)
        {
            // The acknowledgement is final for recovery. Only a matching live observation supplies cutoff data.
            var fields = report.Outcome == Outcome.Succeeded ? Inspection.Recording(last!.Data) : new System.Text.Json.Nodes.JsonObject();
            fields["freeze_acknowledged"] = true;
            fields["snapshot_reads"] = reads;
            fields["live_queries"] = queries;
            var result = evidence.Compose(fields);
            var warnings = FromExchange(freeze).Warnings.Concat(report.Warnings).ToList();
            if (report.Outcome == Outcome.Succeeded && OutcomeWarning(last!.Data) is { } history &&
                history.Details.CaptureRef != null && history.Details.CaptureRef == pinned!.CaptureRef &&
                !warnings.Contains(history)) warnings.Add(history);
            return report with
            {
                Result = result,
                Text = report.Outcome == Outcome.Succeeded
                    ? $"{pinned!.CaptureRef} • frozen • {LiveCommands.FrozenSummary(fields)}"
                    : $"{pinned!.CaptureRef} • Freeze acknowledged",
                VerboseText = call.Verbose ? Inspection.Verbose(result) : null,
                Warnings = [.. warnings]
            };
        }
        return report with
        {
            Result = evidence.Compose(new WaitResult(Condition: condition, ElapsedMs: elapsed.ElapsedMilliseconds,
                SnapshotReads: reads, LiveQueries: queries)),
            VerboseText = $"{reads} snapshot reads • {queries} live queries • {elapsed.ElapsedMilliseconds} ms" +
                (last == null ? "" : $" • {last.State} at {last.ObservedAt:O}")
        };
    }
}
