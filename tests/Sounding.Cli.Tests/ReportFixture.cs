// Sounding · CLI result contract checks
//
// Purpose
//   Compare observed process codes, messages, and structured evidence.
// Responsibilities
//   Cover outcome precedence, native diagnostics, interruption, replay, and
//   identity lifetimes independently of a game, controller, or live transport.

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using static Sounding.Cli.Tests.ProcessFixture;

namespace Sounding.Cli.Tests;

internal static class ReportFixture
{
    /// <summary>Separates a failed outcome replacement from disk exhaustion in JSON and ordinary text.</summary>
    private static void CheckOutcomeDetails()
    {
        var payload = JsonNode.Parse("""
            {"code":"outcome_write_failed","message":"History may be incomplete.","source":"recorder","guidance":null,
             "details":{"capture_ref":"S10000-C0002","reason_code":"file_in_use","extension":"PRIVATE",
             "native":{"platform":"windows","domain":"hresult","code":-2147024864,"name":null,"process":"sea_power"}}}
            """)!;
        Diagnostic Read() => WireReport.ReadDiagnostic(JsonSerializer.Deserialize<JsonElement>(payload.ToJsonString()));
        var report = Report.Failure("disk_full", "No space.", "recorder") with { Warnings = [Read()] };
        foreach (bool json in new[] { true, false })
        {
            using var output = new StringWriter();
            using var error = new StringWriter();
            int code = report.Write("export", json, false, new(output), new(error));
            string text = json ? output.ToString() : error.ToString();
            Check(code == 16 && text.Contains("disk_full") && text.Contains("outcome_write_failed") &&
                text.Contains("S10000-C0002") && text.Contains("file_in_use") && !text.Contains("PRIVATE"),
                "Supplementary evidence displaced the primary error or exposed a private field.");
        }
        payload["details"]!["capture_ref"] = "S10000-C0002_PRIVATE";
        payload["details"]!["reason_code"] = "/home/PRIVATE";
        Check(Read().Details is { CaptureRef: null, ReasonCode: null, Native.Code: -2147024864 },
            "Unrecognized reference or failure escaped into the CLI.");
    }

    private static readonly NativeError Disk = new("linux", "errno", 28, "ENOSPC", "sea_power");
    private static readonly NativeError Interrupt = new("linux", "posix_signal", 2, "SIGINT", "sounding_cli");
    private static readonly Diagnostic ReadError = new("io_error", "os", "Cannot read reply.",
        "Check access.", new(new("windows", "hresult", -2147024891, null, "sounding_cli")));

    /// <summary>Returns controlled handler results only inside the fixture process.</summary>
    internal static Command Probe => new("probe", "Utilities", "Test reporting.", [new("case", "Test case.", Required: true)],
        [], "", [], [], [], (call, _) =>
        {
            call.Progress("Checking…");
            string scenario = call.Arguments.Values["case"];
            var result = Example(scenario);
            return Task.FromResult(result with
            {
                Text = result.Outcome == Outcome.Succeeded ? "Prêt 航海" : null,
                VerboseText = "Elapsed  25 ms",
                Result = new JsonObject { ["name"] = "Prêt 航海", ["elapsed_ms"] = 25, ["partial"] = scenario.StartsWith("partial") }
            });
        });

    /// <summary>Models command outcomes separately from lower-level errors and native termination.</summary>
    private static Report Example(string scenario)
    {
        var success = new Report(Outcome.Succeeded, null, "Done.");
        var diskFull = Report.Failure("disk_full", "No space.", "os", Disk, "Free space.");
        return scenario switch
        {
            "workaround" => success with { Warnings = [ReadError] },
            "nothing_pending" => success,
            "strict_validation_warnings" => new(Outcome.Failed, scenario, "Validation found warnings.") { Warnings = [ReadError] },
            "rejected" => new(Outcome.Rejected, "invalid_parameters", "Rejected by the recorder."),
            "busy" => new(Outcome.Busy, "request_slot_busy", "Slot occupied."),
            "expired" => new(Outcome.Expired, "request_expired", "Expired."),
            "active" => Report.Pending(true, ReadError),
            "lost" => Report.Pending(false, ReadError),
            "partial" => success.AfterInterruption(Interrupt),
            "partial_failed" => diskFull.AfterInterruption(Interrupt),
            "partial_lost" => Report.Pending(false, ReadError).AfterInterruption(Interrupt),
            "external" => Report.Failure("external_interruption", "Game terminated.", "os",
                new("linux", "posix_signal", 15, "SIGTERM", "sea_power")),
            "file" => throw new FileNotFoundException("private-account", "/home/private-account/secret"),
            "bug" => throw new InvalidOperationException("private-account"),
            _ => Report.Failure(scenario, "Controlled failure.", null)
        };
    }

    /// <summary>Checks every assigned process status, including both sides of the reserved ranges.</summary>
    internal static async Task RunAsync()
    {
        CheckOutcomeDetails();
        (string Name, int Code)[] cases =
        [
            ("workaround", 0), ("nothing_pending", 0), ("command_failed", 1), ("recording_invalid", 1),
            ("strict_validation_warnings", 1), ("rejected", 3), ("busy", 4), ("expired", 5), ("active", 6),
            ("lost", 7), ("wait_condition_timeout", 8), ("partial", 9), ("unknown_source_error", 10),
            ("plugin_error", 11), ("client_error", 12), ("dependency_error", 13), ("game_error", 14),
            ("runtime_error", 15), ("partial_failed", 16), ("external", 17), ("unclassified_error", 99),
            ("partial_lost", 7), ("file", 16), ("bug", 12)
        ];
        string fixture = typeof(ReportFixture).Assembly.Location;
        var scratch = Directory.CreateTempSubdirectory("cli-results-");
        try
        {
            foreach (var (name, code) in cases)
            {
                var process = await InvokeAsync(fixture, scratch.FullName, "--probe", "probe", name, "--json", "--verbose");
                Check(process.ExitCode == code && Encoding.UTF8.GetString(process.Error).Trim() == "Checking…",
                    $"Wrong status or progress for {name}.");
                Check(!process.Output.AsSpan().StartsWith("\uFEFF"u8), "Unexpected BOM.");
                string json = new UTF8Encoding(false, true).GetString(process.Output);
                Check(!json.Contains("private-account") && !json.Contains("Exception") && !json.Contains("Checking"),
                    "Private, exception, or progress text leaked.");
                using var report = JsonDocument.Parse(json);
                Verify(report.RootElement, name, code);
            }
            var text = await InvokeAsync(fixture, scratch.FullName, "--probe", "probe", "workaround", "--verbose");
            string stdout = Encoding.UTF8.GetString(text.Output), stderr = Encoding.UTF8.GetString(text.Error);
            Check(stdout.Trim() == "Prêt 航海" + Environment.NewLine + "Elapsed  25 ms" && stderr.Contains("Checking…")
                && stderr.Contains("Warning [io_error]") && stderr.Contains("Check access.") && stderr.Contains("-2147024891"),
                "Wrong text streams or missing native evidence.");
        }
        finally { scratch.Delete(recursive: true); }
        await CheckStreamFailuresAsync();
        CheckEvidence();
    }

    /// <summary>Checks partial writes, deferred failure, and the precedence of established command outcomes.</summary>
    private static async Task CheckStreamFailuresAsync()
    {
        Task<int> Run(string[] args, TextWriter output, TextWriter error) =>
            Sounding.Cli.Program.RunAsync(args, [Help.Definition, Probe], TextReader.Null,
                output, error, false, CancellationToken.None);

        foreach (var (scenario, expected) in new[] { ("nothing_pending", 16), ("active", 6), ("lost", 7), ("bug", 12) })
        {
            using var partial = new FailedWriter();
            using var error = new StringWriter();
            int code = await Run(["probe", scenario, "--json", "--verbose"], partial, error);
            string diagnostic = error.ToString();
            Check(code == expected && partial.Attempts == 1 && partial.ToString() == "{" &&
                diagnostic.Contains("[io_error]") && diagnostic.Contains("hresult") &&
                !diagnostic.Contains("private-account") && !diagnostic.Contains("Exception"),
                $"Partial JSON for {scenario} was retried, exposed private details, or lost precedence.");
        }
        using var buffered = new FailedWriter(onFlush: true);
        using var broken = new FailedWriter();
        Check(await Run(["help", "--verbose"], buffered, broken) == 16 &&
            buffered.Attempts == 1 && broken.Attempts == 1, "Retried a failed flush or a failed diagnostic.");
        using var typo = new FailedWriter();
        using var empty = new StringWriter();
        Check(await Run(["hepl"], empty, typo) == 2 && typo.Attempts == 1 && empty.ToString() == "",
            "Failed diagnostic leaked to stdout, repeated, or masked the usage error.");
        using var progress = new FailedWriter();
        using var json = new StringWriter();
        Check(await Run(["probe", "lost", "--json"], json, progress) == 7 && progress.Attempts == 1,
            "Lost progress masked an unresolved operation.");
        using var report = JsonDocument.Parse(json.ToString());
        var warning = report.RootElement.GetProperty("warnings")[0];
        Check(report.RootElement.GetProperty("recovery_required").GetBoolean() &&
            warning.GetProperty("code").GetString() == "io_error" &&
            warning.GetProperty("details").GetProperty("native").GetProperty("domain").GetString() == "hresult" &&
            !json.ToString().Contains("private-account"), "Lost progress needs a safe warning in the surviving JSON.");
    }

    /// <summary>Rejects a line after one character or when the caller flushes a buffered write.</summary>
    private sealed class FailedWriter(bool onFlush = false) : StringWriter
    {
        internal int Attempts { get; private set; }

        /// <summary>Leaves a detectable prefix so the test can reject a second document.</summary>
        public override void WriteLine(string? value)
        {
            Attempts++;
            if (onFlush) base.WriteLine(value);
            else
            {
                Write(value![0]);
                throw new IOException("private-account");
            }
        }

        /// <summary>Simulates a destination that rejects buffered output only on flush.</summary>
        public override void Flush()
        {
            if (onFlush) throw new UnauthorizedAccessException("private-account");
        }
    }

    /// <summary>Requires native types and separates the primary status from contributing errors.</summary>
    private static void Verify(JsonElement root, string name, int code)
    {
        Check(root.EnumerateObject().Count() == 11 && root.GetProperty("exit_code").GetInt32() == code &&
            root.GetProperty("schema_version").GetString() == "1.0" && root.GetProperty("command").GetString() == "probe" &&
            root.GetProperty("recovery_required").GetBoolean() == (code is 6 or 7), "Wrong common fields.");
        var errors = root.GetProperty("errors");
        var result = root.GetProperty("result");
        if (name is not ("bug" or "file"))
            Check(result.GetProperty("elapsed_ms").GetInt32() == 25 && result.GetProperty("name").GetString() == "Prêt 航海" &&
                result.GetProperty("partial").GetBoolean() == name.StartsWith("partial"), "Lost types, units, or Unicode.");
        if (name == "workaround")
            Check(root.GetProperty("reason_code").ValueKind == JsonValueKind.Null &&
                root.GetProperty("warnings")[0].GetProperty("details").GetProperty("native").GetProperty("name").ValueKind
                == JsonValueKind.Null, "Successful workaround lost warning or invented native data.");
        if (code is 6 or 7)
            Check(root.GetProperty("outcome").GetString() == (code == 6 ? "in_progress" : "unconfirmed") &&
                errors[0].GetProperty("code").GetString() == "io_error" && !errors[0].ToString().Contains("signal"),
                "Reply read error overrode recovery or implied a signal.");
        if (name.StartsWith("partial"))
            Check(errors.EnumerateArray().Last().GetProperty("code").GetString() == "user_interrupted",
                "Partial result lost interruption.");
        if (name == "partial_failed")
            Check(errors[0].GetProperty("details").GetProperty("native").GetProperty("code").GetInt32() == 28 &&
                root.GetProperty("reason_code").GetString() == "disk_full", "Disk failure lost precedence.");
        if (code == 17)
            Check(errors[0].GetProperty("details").GetProperty("native").GetProperty("process").GetString()
                == "sea_power", "Wrong terminated process.");
    }

    /// <summary>Checks target retention, recorder lifetimes, distinct requests, and both recovery sources.</summary>
    private static void CheckEvidence()
    {
        Guid session = Guid.NewGuid(), capture = Guid.NewGuid(), owner = Guid.NewGuid();
        var time = new DateTimeOffset(2026, 1, 2, 3, 4, 5, TimeSpan.FromMinutes(330));
        var target = new Target(session, "S1", "航海", capture, "C1", null);
        var start = new RequestIdentity("start", Guid.NewGuid(), session, owner, 1, null);
        var status = new RequestIdentity("status", Guid.NewGuid(), session, owner, 2, capture);
        var finish = new RequestIdentity("finish", Guid.NewGuid(), session, owner, 3, capture);
        var idle = new Observation(new(session, "S1", "航海", null, null, null), "Idle", 9, time, ObservationSource.LiveResponse);
        var run = new Evidence(target, idle, [start, start, status, finish]).Compose(new JsonObject { ["duration_ms"] = 800 });
        Check(run["duration_ms"]!.GetValue<int>() == 800 && run["target"]!.AsObject().Count == 6 &&
            run["target"]!["capture_guid"]!.GetValue<Guid>() == capture && run["recorder"]!["capture_guid"] == null &&
            run["recorder"]!["source"]!.GetValue<string>() == "live_response", "Lost target after release.");
        var requests = run["requests"]!.AsArray();
        Check(requests.Count == 3 && requests.All(r => r!.AsObject().Count == 6) && requests[0]!["capture_guid"] == null &&
            requests[1]!["command"]!.GetValue<string>() == "status" && requests[2]!["command"]!.GetValue<string>() == "finish",
            "Incorrect identities, payload leakage, or duplicate retries.");
        var snapshot = new Evidence(Recorder: new(target, "Frozen", 8, time, ObservationSource.SessionSnapshot)).Compose();
        Check(snapshot.Count == 1 && snapshot["recorder"]!["source"]!.GetValue<string>() == "session_snapshot",
            "A snapshot cannot imply a live request.");
        var original = new OriginalRequest(Guid.NewGuid(), 4, "export", capture, time.AddSeconds(10));
        var query = new RequestIdentity("recover", Guid.NewGuid(), session, owner, 5, capture);
        foreach (bool liveQuery in new[] { true, false })
        {
            var result = liveQuery ? Report.Failure("disk_full", "No space.", "os", Disk)
                : new Report(Outcome.Succeeded, null, "Saved.");
            var recovery = new Recovery(original, new(result.Outcome, result.ReasonCode, result.Message, result.Guidance,
                result.Result), liveQuery ? "retained_result" : "response_file");
            var data = new Evidence(target, new(target, "Frozen", 8, time, ObservationSource.RetainedResponse),
                liveQuery ? [query] : null, recovery).Compose();
            var observation = data["recorder"]!;
            Check(observation.AsObject().Count == 10 && observation["source"]!.GetValue<string>() == "retained_response" &&
                observation["observed_at"]!.GetValue<DateTimeOffset>().EqualsExact(time) &&
                observation["state_revision"]!.GetValue<long>() == 8, "Mixed revisions, time offsets, or freshness.");
            Check(data.ContainsKey("requests") == liveQuery && data["recovery"]!["original_request"]!.AsObject().Count == 5 &&
                data["recovery"]!["original_request"]!["request_guid"]!.GetValue<Guid>() == original.RequestGuid &&
                (!liveQuery || data["requests"]![0]!["request_guid"]!.GetValue<Guid>() == query.RequestGuid) &&
                result.ExitCode == (liveQuery ? 16 : 0), "Wrong recovered identity or status.");
        }
    }
}
