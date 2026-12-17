// Sounding · Controlled CLI actions
//
// Purpose
//   Prove that discovery and refusal cannot submit a mutation.
// Responsibilities
//   Count handler entry, eligibility checks, pending records, and submissions
//   without registering the test commands in the standalone executable.

using System.Text.Json;
using static Sounding.Cli.Tests.ProcessFixture;
using Host = Sounding.Cli.Program;

namespace Sounding.Cli.Tests;

internal sealed class CommandFixture
{
    private int opened, checkedTarget, pending, submitted;
    private string? invalidated;
    private string? seconds;

    /// <summary>Describes a test-only operation with visible defaults, limits, choices, and a destructive action.</summary>
    private Command Action(string name) => new(name, "Recording", "Remove the selected capture.",
        [new("capture", "Pinned capture.", Required: true),
            new("--mode", "Selection mode.", "mode", Required: true, Choices: ["exact", "current"]),
            new("--timeout", "Wait limit.", "n", Default: "5", Unit: "seconds", Limits: "1 to 60",
                Accept: s => int.TryParse(s, out int n) && n is >= 1 and <= 60),
            new("--immediate", "Do not wait.", ConflictsWith: "--timeout")],
        ["Frozen"], "Controller ownership required.", [$"sounding-cli {name} C1 --mode exact"],
        ["This deletes unsaved data."], ["help", "absent"], ExecuteAsync, RequiresConfirmation: true);

    /// <summary>Simulates a target or eligibility change between selection and consent.</summary>
    private Task<Report> ExecuteAsync(Invocation call, CancellationToken token)
    {
        opened++;
        seconds = call.Arguments.Values.GetValueOrDefault("--timeout");
        return call.ConfirmAsync("Remove capture C1?", _ =>
        {
            checkedTarget++;
            if (invalidated != null)
                return Task.FromResult(new Report(Outcome.Rejected, invalidated, "Selection changed."));
            pending++;
            submitted++;
            return Task.FromResult(new Report(Outcome.Succeeded, null, "Removed."));
        }, token);
    }

    /// <summary>Runs both confirmation paths with a simulated terminal, redirected input, and JSON.</summary>
    internal async Task RunAsync()
    {
        Command[] definitions = [Help.Definition, Action("discard"), Action("cancel")];
        foreach (var name in new[] { "discard", "cancel" })
        {
            string[] action = [name, "C1", "--mode", "exact"];
            int before = opened;
            var help = await Run([.. action, "--yes", "--help", "--json"]);
            using var description = JsonDocument.Parse(help.Output);
            var topic = description.RootElement.GetProperty("result").GetProperty("commands")[0];
            Check(help.Code == 0 && help.Error == "" && topic.GetProperty("name").GetString() == name &&
                topic.GetProperty("related_commands").GetArrayLength() == 1, "Unsafe or unrelated help.");
            var text = await Run(["help", name]);
            foreach (string expected in new[] { "1 to 60", "seconds", "Default  5", "Controller ownership",
                         "Frozen", "deletes unsaved data", "--yes", "exact, current" })
                Check(text.Output.Contains(expected), $"Missing {expected} from action help.");

            string[][] invalid = [[name], [name, "C1"], [name, "--mode", "exact"], [name, "C1", "--mode"],
                [.. action, "--timeout", "61"], [.. action, "--timeout", "3", "--immediate"],
                [.. action, "--mode", "exact"], [.. action, "--unknown"], [.. action, "--timeout", "--yes"]];
            foreach (var args in invalid) Check((await Run(args)).Code == 2, "Invalid parameters accepted.");
            var typo = await Run([name, "C1", "--mode", "exaxt"]);
            Check(typo.Code == 2 && typo.Error.Contains("Did you mean exact?"), "Missing choice correction.");

            foreach (bool terminal in new[] { false, true })
            {
                var refused = await Run([.. action, "--json"], "yes", terminal);
                using var report = JsonDocument.Parse(refused.Output);
                var root = report.RootElement;
                Check(refused.Code == 2 && refused.Error == "" && root.GetProperty("reason_code").GetString()
                    == "confirmation_required" && !root.GetProperty("result").EnumerateObject().Any(),
                    "JSON must refuse immediately, even at a terminal.");
            }
            var pipe = await Run(action, "yes", false);
            Check(pipe.Code == 2 && pipe.Error.Contains("confirmation_required") && !pipe.Error.Contains("[y/N]") &&
                opened == before, "Help, misuse, or unattended refusal contacted the handler.");

            int accepted = submitted, beforeChecks = checkedTarget;
            using var closed = new StringWriter();
            closed.Close();
            using var unread = new StringReader("yes");
            int status = await Host.RunAsync(action, definitions, unread, TextWriter.Null, closed, true, default);
            Check(status == 16 && unread.Peek() == 'y' && checkedTarget == beforeChecks,
                "An unwritable prompt consumed consent or reached eligibility checks.");
            foreach (string answer in new[] { "", "\n", "N", "no", "maybe" })
            {
                var decline = await Run(action, answer);
                Check(decline.Code == 3 && decline.Error.EndsWith("[y/N] ") && decline.Output.Contains("No changes"),
                    "Expected neutral feedback after declining.");
            }
            using var source = new CancellationTokenSource();
            var interrupted = await Run(action, cancel: source);
            Check(interrupted.Code == 9 && interrupted.Error.Contains("user_interrupted") && checkedTarget == beforeChecks,
                "Interrupted prompt reached eligibility checks.");

            foreach (string reason in new[] { "capture_mismatch", "controller_mismatch", "invalid_recorder_state" })
            {
                invalidated = reason;
                var interactive = await Run(action, "Yes");
                var explicitYes = await Run([.. action, "--yes", "--json"], terminal: false);
                Check(interactive.Code == 3 && interactive.Error.Contains(reason) && explicitYes.Code == 3 &&
                    explicitYes.Output.Contains(reason), "Consent bypassed a target check.");
            }
            invalidated = null;
            Check(pending == accepted && submitted == accepted, "Refusal or ineligibility caused a mutation.");
            Check((await Run(action, " Y ")).Code == 0 && seconds == "5", "Interactive consent or default failed.");
            var confirmed = await Run([.. action, "--immediate", "--yes", "--json"], terminal: false);
            Check(confirmed.Code == 0 && confirmed.Error == "" && seconds == null && submitted == accepted + 2 &&
                pending == submitted, "Explicit consent, conflicting defaults, or mutation count failed.");
        }

        async Task<(int Code, string Output, string Error)> Run(string[] args, string answer = "",
            bool terminal = true, CancellationTokenSource? cancel = null)
        {
            using TextReader input = cancel == null ? new StringReader(answer) : new InterruptedReader(cancel);
            using var output = new StringWriter();
            using var error = new StringWriter();
            int code = await Host.RunAsync(args, definitions, input, output, error, terminal, cancel?.Token ?? default);
            return (code, output.ToString(), error.ToString());
        }
    }

    /// <summary>Races a positive answer with cancellation to check the last guard before submission.</summary>
    private sealed class InterruptedReader(CancellationTokenSource cancellation) : TextReader
    {
        /// <summary>Cancels while the input read is still running.</summary>
        public override string ReadLine()
        {
            cancellation.Cancel();
            return "yes";
        }
    }
}
