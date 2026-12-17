// Sounding · Standalone CLI help fixture
//
// Purpose
//   Verify installed-command discovery through the real executable entry point.
// Responsibilities
//   Compare help aliases, check the output and rejection contracts, and detect
//   prompts, leaked arguments, or files created during offline discovery.
// Design references
//   Sections 14, 29, 30, 37, 38, 43, 51, 90, 92, 93, 145, and 146 of the
//   development specification.

using static Sounding.Cli.Tests.ProcessFixture;
using System.Text;
using System.Text.Json;
using Sounding.Client;

namespace Sounding.Cli.Tests;

/// <summary>Exercises public help with an isolated profile and no installation argument.</summary>
internal static class HelpFixture
{
    private static readonly UTF8Encoding Utf8 = new(false, true);
    private static readonly string[] SharedParameters = ["--help", "--json", "--verbose"];
    private static readonly string[] WaitConditions =
        ["ready", "idle", "startable", "recording", "frozen", "exported", "checkpoint"];
    private static readonly (string Name, string Group, string[] Parameters, string[] ActionArguments)[] PublicCommands =
    [
        ("help", "Utilities", ["command"], ["--yes"]),
        ("doctor", "Utilities", ["--live"], ["--live"]),
        ("version", "Utilities", ["--live"], ["--live"]),
        ("sessions", "Inspection", ["--root", "--limit", "--all", "--search", "--since", "--until"], ["--all"]),
        ("captures", "Inspection", ["--root", "--limit", "--all", "--search", "--since", "--until", "--session",
            "--state", "--availability", "--mode", "--preset", "--annotated", "--has-phases"], ["--session", "current"]),
        ("inspect", "Inspection", ["--root", "--session", "--capture", "--checkpoint", "--path", "--phase", "--exclusive",
            "--annotated"], ["--capture", "latest"]),
        ("validate", "Utilities", ["--root", "--session", "--capture", "--checkpoint", "--path", "--strict"], ["--strict"]),
        ("start", "Recording", ["--controller", "--session", "--timeout", "--mode", "--session-name", "--name", "--scenario",
            "--preset", "--checkpoint-interval", "--checkpoint-limit"], ["--name", "Trial"]),
        ("run", "Convenience", ["--controller", "--session", "--timeout", "--duration", "--session-name", "--name",
            "--scenario", "--preset", "--checkpoint-interval", "--checkpoint-limit"], ["--duration", "300"]),
        ("mark", "Recording", ["--controller", "--session", "--capture", "--timeout", "--label", "--category",
            "--note", "--begin", "--end", "--phase"], ["--begin", "--label", "Trial"]),
        ("stop", "Recording", ["--controller", "--session", "--capture", "--timeout"], ["--timeout", "120"]),
        ("finish", "Recording", ["--controller", "--session", "--capture", "--timeout"], ["--capture", "S1-C1"]),
        ("freeze", "Recording", ["--controller", "--session", "--capture", "--timeout"], ["--capture", "S1-C1"]),
        ("cancel", "Recording", ["--controller", "--session", "--capture", "--timeout", "--yes"], ["--yes"]),
        ("discard", "Recording", ["--controller", "--session", "--capture", "--timeout", "--yes"], ["--yes"]),
        ("export", "Convenience", ["--controller", "--session", "--capture", "--timeout"], ["--timeout", "120"]),
        ("status", "Inspection", ["--live"], ["--live"]),
        ("capabilities", "Inspection", ["--live"], ["--live"]),
        ("wait", "Utilities", ["--for", "--session", "--capture", "--timeout"],
            ["--for", "frozen", "--session", "8b11524c-b004-4cd2-9a9d-d39c62573988",
                "--capture", "e4eade39-9fa9-4a72-9eeb-96623d259646", "--timeout", "0.25"]),
        ("recover", "Utilities", ["--controller", "--request", "--timeout"],
            ["--controller", "fixture-recovery", "--request", "4c28f1ed-260a-49bd-978c-5cbcf224e99d", "--timeout", "0.25"]),
    ];

    /// <summary>Runs the help and misuse cases in a disposable Unicode directory.</summary>
    internal static async Task RunAsync(string cli)
    {
        var scratch = Directory.CreateTempSubdirectory("sounding-help-");
        try
        {
            string home = scratch.CreateSubdirectory("Profil-é-航海").FullName;
            var version = await InvokeAsync(cli, home, "--version");
            Check(version.ExitCode == 0 && Utf8.GetString(version.Output).Trim() == ControlClient.Version,
                "The version shortcut must print only the CLI version.");
            string[][] general = [[], ["help"], ["--help"], ["-h"]];
            await CheckEquivalentTextFormsAsync(cli, home, general);
            await CheckEquivalentJsonFormsAsync(cli, home, general);
            foreach (var (name, _, parameters, actionArguments) in PublicCommands)
            {
                string[] canonical = ["help", name];
                string[] longFlag = [name, "--help"];
                string[] shortFlag = [name, "-h"];
                string[] withActionArguments = [name, .. actionArguments, "--help"];
                string[][] forms = name == "help"
                    ? [canonical, longFlag, shortFlag, withActionArguments]
                    : [canonical, longFlag, shortFlag];
                await CheckEquivalentTextFormsAsync(cli, home, forms, name, parameters);
                await CheckEquivalentJsonFormsAsync(cli, home,
                    name == "help" ? forms : [canonical, withActionArguments], name);
            }

            ProcessResult verbose = await InvokeAsync(cli, home, "--json", "help", "--verbose", "help");
            ProcessResult trailing = await InvokeAsync(cli, home, "help", "-h", "--verbose", "--json");
            CheckHelpJson(verbose, "help");
            CheckHelpJson(trailing, "help");
            using (var json = ParseJson(verbose, "succeeded"))
                Check(json.RootElement.GetProperty("result").GetProperty("usage_notation").GetString()!.Length > 0,
                    "Verbose help needs a syntax explanation.");
            Check(verbose.Output.SequenceEqual(trailing.Output), "Global options changed help when reordered.");

            await CheckErrorsAsync(cli, home);
            await CheckLiveCommandErrorsAsync(cli, home);
            if (OperatingSystem.IsLinux()) await CheckFullDeviceAsync(cli, home);
            Check(!Directory.EnumerateFileSystemEntries(home).Any(), "Offline help or argument rejection created files or directories.");
        }
        finally { scratch.Delete(recursive: true); }
    }

    /// <summary>Checks the public process status and surviving stream when the OS rejects a write.</summary>
    private static async Task CheckFullDeviceAsync(string cli, string home)
    {
        foreach (string[] args in new string[][] { ["help"], ["help", "--json"] })
        {
            var process = await CaptureAsync(cli, home, args, fullOutput: true);
            var message = Utf8.GetString(process.Error);
            Check(process.ExitCode == 16 && process.Output.Length == 0 && message.Contains("[io_error]") &&
                !message.Contains("Exception") && !message.Contains('/'), "Failed stdout leaked details or lost exit 16.");
        }
        var typo = await CaptureAsync(cli, home, ["hepl"], fullError: true);
        Check(typo.ExitCode == 2 && typo.Output.Length == 0, "Failed stderr masked the usage error.");
        var both = await CaptureAsync(cli, home, ["help", "--json"], fullOutput: true, fullError: true);
        Check(both.ExitCode == 16, "Losing both streams masked the output failure.");
        Console.WriteLine("PASS /dev/full for text, JSON, diagnostics, and both streams");
    }

    /// <summary>Checks usage, option spacing, and identical text across aliases for the same help.</summary>
    private static async Task CheckEquivalentTextFormsAsync(string cli, string home, string[][] forms,
        string? topic = null, string[]? parameters = null)
    {
        string[] names = parameters ?? PublicCommands.Select(command => command.Name).ToArray();
        byte[]? text = null;
        foreach (string[] form in forms)
        {
            ProcessResult plain = await InvokeAsync(cli, home, form);
            Check(plain.ExitCode == 0 && plain.Error.Length == 0, "Text help failed or wrote to stderr.");
            string help = Utf8.GetString(plain.Output);
            Check(help.Contains("sounding-cli " + (topic ?? "<command>"), StringComparison.Ordinal),
                $"Text help omitted usage for {topic ?? "the overview"}.");
            foreach (string name in names)
                Check(help.Contains(name, StringComparison.Ordinal), $"Text help omitted {name}.");
            if (topic is "start" or "run")
                Check(help.Contains("  --checkpoint-interval <seconds> ", StringComparison.Ordinal),
                    "Long option syntax ran into the description.");
            text ??= plain.Output;
            Check(text.SequenceEqual(plain.Output), "Equivalent text help forms produced different output.");
        }
    }

    /// <summary>Compares structured help across aliases, including help supplied with operational arguments.</summary>
    private static async Task CheckEquivalentJsonFormsAsync(string cli, string home, string[][] forms, string? topic = null)
    {
        byte[]? json = null;
        foreach (string[] form in forms)
        {
            ProcessResult structured = await InvokeAsync(cli, home, [.. form, "--json"]);
            CheckHelpJson(structured, topic);
            json ??= structured.Output;
            Check(json.SequenceEqual(structured.Output), "Equivalent JSON help forms produced different output.");
        }
    }

    /// <summary>Checks that help exposes exactly the shipped commands or the requested topic.</summary>
    private static void CheckHelpJson(ProcessResult invocation, string? topic)
    {
        Check(invocation.ExitCode == 0 && invocation.Error.Length == 0, "JSON help failed or wrote to stderr.");
        using JsonDocument document = ParseJson(invocation, "succeeded");
        JsonElement root = document.RootElement;
        Check(root.GetProperty("command").GetString() == "help"
            && root.GetProperty("reason_code").ValueKind == JsonValueKind.Null
            && root.GetProperty("guidance").ValueKind == JsonValueKind.Null
            && root.GetProperty("errors").GetArrayLength() == 0, "Help reported an unrelated command or failure.");

        JsonElement result = root.GetProperty("result");
        Check(result.GetProperty("version").GetString() == ControlClient.Version, "Help must use the shared product version.");
        Check(result.GetProperty("topic").GetString() == topic, "Help reported the wrong topic.");
        foreach (string group in new[] { "target", "recorder", "requests", "recovery" })
            Check(!result.TryGetProperty(group, out _), "Offline help included operational evidence.");

        var expected = PublicCommands.Where(command => topic == null || command.Name == topic).ToArray();
        var commands = result.GetProperty("commands").EnumerateArray()
            .ToDictionary(command => command.GetProperty("name").GetString()!, StringComparer.Ordinal);
        Check(commands.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expected.Select(command => command.Name)),
            "Help advertised a missing, unrelated, or unshipped command.");
        foreach (var (name, group, parameters, _) in expected)
            CheckCommandJson(commands[name], name, group, parameters);
    }

    /// <summary>Checks command metadata and discovers its options, Wait choices, defaults, and timeout units.</summary>
    private static void CheckCommandJson(JsonElement command, string name, string group, string[] expectedParameters)
    {
        Check(command.GetProperty("group").GetString() == group, $"Help registered {name} in the wrong group.");
        foreach (string field in new[] { "summary", "usage" })
            Check(!string.IsNullOrWhiteSpace(command.GetProperty(field).GetString()), $"Help omitted {name} {field}.");
        foreach (string field in new[] { "states", "examples", "warnings", "related_commands" })
            Check(command.GetProperty(field).ValueKind == JsonValueKind.Array, $"Help needs an array for {name} {field}.");
        Check(IsOptionalText(command.GetProperty("ownership")), $"Help needs text or null for {name} ownership.");

        var parameters = command.GetProperty("parameters").EnumerateArray()
            .ToDictionary(parameter => parameter.GetProperty("name").GetString()!, StringComparer.Ordinal);
        Check(parameters.Keys.ToHashSet(StringComparer.Ordinal).SetEquals(expectedParameters.Concat(SharedParameters)),
            $"Help registered the wrong parameters for {name}.");
        foreach (var (option, definition) in parameters)
        {
            bool takesValue = option is "--for" or "--session" or "--capture" or "--timeout" or "--controller" or "--request"
                or "--root" or "--limit" or "--search" or "--since" or "--until" or "--state" or "--availability"
                or "--mode" or "--preset" or "--has-phases" or "--checkpoint" or "--path" or "--phase"
                or "--session-name" or "--name" or "--scenario" or "--checkpoint-interval" or "--checkpoint-limit"
                or "--label" or "--category" or "--note" or "--duration"
                || name == "captures" && option == "--annotated";
            Check(definition.GetProperty("required").GetBoolean() == (name == "run" && option == "--duration") &&
                definition.GetProperty("positional").GetBoolean() == (option == "command") &&
                !string.IsNullOrWhiteSpace(definition.GetProperty("description").GetString()) &&
                (takesValue ? !string.IsNullOrWhiteSpace(definition.GetProperty("value").GetString())
                    : definition.GetProperty("value").ValueKind == JsonValueKind.Null),
                $"Help omitted the parameter contract for {name} {option}.");
        }
        if (name == "wait")
        {
            JsonElement condition = parameters["--for"];
            var choices = condition.GetProperty("choices").EnumerateArray().Select(choice => choice.GetString()).ToArray();
            Check(choices.Length == WaitConditions.Length && choices.ToHashSet(StringComparer.Ordinal).SetEquals(WaitConditions) &&
                condition.GetProperty("default").GetString() == "ready" &&
                parameters["--timeout"].GetProperty("default").GetString() == "30", "Help omitted Wait choices or defaults.");
        }
        if (name == "recover")
            Check(parameters["--controller"].GetProperty("default").GetString() == "default", "Help omitted the default controller.");
        if (parameters.TryGetValue("--timeout", out JsonElement timeout))
            Check(timeout.GetProperty("unit").GetString() == "seconds" &&
                !string.IsNullOrWhiteSpace(timeout.GetProperty("limits").GetString()), $"Help omitted timeout units or limits for {name}.");
    }

    /// <summary>Requires malformed calls to fail locally even when installation discovery could fail.</summary>
    private static async Task CheckLiveCommandErrorsAsync(string cli, string home)
    {
        (string[] Arguments, string? Suggestion)[] invalid =
        [
            (["start", "--name", "Log `/var/log/game`"], null),
            (["start", "--session-name", "Log (/var/log/game)"], null),
            (["start", "--checkpoint-limit", "30"], null),
            (["start", "--checkpoint-interval", "29"], null),
            (["start", "--checkpoint-interval", "30.5"], null),
            (["start", "--checkpoint-interval", "30", "--checkpoint-limit", "481"], null),
            (["mark", "--begin"], null),
            (["mark", "--end", "--begin", "--label", "Phase"], null),
            (["mark", "--phase", "P0001"], null),
            (["mark", "--end", "--phase", "P0000"], null),
            (["mark", "--end", "--category", "Test"], null),
            (["mark", "--label", new string('a', 97)], null),
            (["mark", "--note", "Log `/var/log/game`"], null),
            (["stop", "--finish"], null),
            (["export", "--format", "zip"], null),
            (["run"], null),
            (["run", "--duration", "0"], null),
            (["run", "--duration", "-1"], null),
            (["run", "--duration", "0.5"], null),
            (["run", "--duration", "2m"], null),
            (["run", "--duration", "9223372036854775808"], null),
            (["run", "--duration", "1", "--mode", "continuous"], null),
            (["run", "--duration", "1", "--mode", "freeze-on-hitch"], null),
            (["export", "--path", "saved"], null),
            (["export", "--capture", "previous"], null),
            (["freeze", "--yes"], null),
            (["discard", "--yes", "--capture", "latest"], null),
            (["cancel", "--yes", "--session", "last"], null),
            (["stop", "--capture", "latest"], null),
            (["finish", "--capture", "C1"], null),
            (["finish", "--session", "previous"], null),
            (["finish", "--path", "saved"], null),
            (["status", "--live", "--watch"], null),
            (["capabilities", "--live", "--controller", "fixture-recovery"], null),
            (["wait", "--for"], null),
            (["wait", "--for", "frezon"], "frozen"),
            (["wait", "--for", "idle", "--for", "ready"], null),
            (["wait", "--timeout", "0"], null),
            (["wait", "--timeout", "NaN"], null),
            (["recover", "--request", "not-a-guid"], null),
            (["recover", "--timeout", "-1"], null),
            (["recover", "--timeout", "1e999"], null),
            (["recover", "--for", "ready"], null),
        ];
        foreach (var (arguments, suggestion) in invalid)
        {
            var invocation = await InvokeAsync(cli, home, ["--json", .. arguments]);
            CheckJsonError(invocation, "invalid_parameters", suggestion, arguments[0]);
        }
    }

    /// <summary>Checks typo guidance, unknown actions, unsupported options, and argument privacy.</summary>
    private static async Task CheckErrorsAsync(string cli, string home)
    {
        ProcessResult optionTypo = await InvokeAsync(cli, home, "help", "--jsno");
        CheckTextError(optionTypo);
        Check(Utf8.GetString(optionTypo.Error).Contains("--json", StringComparison.Ordinal), "Option typo needs a --json suggestion.");

        ProcessResult commandTypo = await InvokeAsync(cli, home, "--json", "hepl");
        CheckJsonError(commandTypo, "unknown_command", "help");
        foreach (string action in new[] { "discard", "cancel" })
        {
            var refused = await InvokeAsync(cli, home, action, "--json");
            using var report = ParseJson(refused, "rejected");
            Check(refused.ExitCode == 2 && report.RootElement.GetProperty("reason_code").GetString() == "confirmation_required",
                "Non-interactive release attempted discovery.");
        }
        CheckJsonError(await InvokeAsync(cli, home, "help", "--json", "--unsupported"), "invalid_parameters");

        const string privateToken = "FixturePrivateAccount42";
        string privateArgument = "--unsupported=" + Path.Combine(home, privateToken, "航海-é.json");
        string[][] formats = [[], ["--verbose"], ["--json"], ["--json", "--verbose"]];
        foreach (string[] format in formats)
        {
            ProcessResult result = await InvokeAsync(cli, home, ["help", .. format, privateArgument]);
            if (format.Contains("--json")) CheckJsonError(result, "invalid_parameters");
            else CheckTextError(result);

            foreach (byte[] stream in new[] { result.Output, result.Error })
            {
                string output = Utf8.GetString(stream);
                Check(!output.Contains(privateToken, StringComparison.OrdinalIgnoreCase)
                    && !output.Contains(home, StringComparison.OrdinalIgnoreCase), "Argument validation exposed a private value or path.");
            }
        }
    }

    /// <summary>Requires invalid text invocations to report only on stderr.</summary>
    private static void CheckTextError(ProcessResult invocation) => Check(
        invocation.ExitCode == 2 && invocation.Output.Length == 0 && !string.IsNullOrWhiteSpace(Utf8.GetString(invocation.Error)),
        "Text misuse must report diagnostics on stderr and exit with code 2.");

    /// <summary>Requires a local JSON rejection with no operational result and a structured diagnostic.</summary>
    private static void CheckJsonError(ProcessResult invocation, string reason, string? suggestion = null,
        string? command = null)
    {
        Check(invocation.ExitCode == 2 && invocation.Error.Length == 0,
            $"JSON misuse of {command ?? "the CLI"} must exit with code 2 and leave stderr empty.");
        using JsonDocument document = ParseJson(invocation, "rejected");
        JsonElement root = document.RootElement;
        if (command != null)
            Check(root.GetProperty("command").GetString() == command, $"Local rejection did not identify {command}.");
        Check(root.GetProperty("reason_code").GetString() == reason && !root.GetProperty("result").EnumerateObject().Any(),
            "Local rejection needs its specific reason and an empty result.");
        JsonElement errors = root.GetProperty("errors");
        Check(errors.GetArrayLength() > 0, "JSON misuse needs a structured error.");
        foreach (JsonElement error in errors.EnumerateArray())
        {
            Check(error.EnumerateObject().Count() == 5 && !string.IsNullOrWhiteSpace(error.GetProperty("code").GetString())
                && IsOptionalText(error.GetProperty("source")) && error.GetProperty("message").ValueKind == JsonValueKind.String
                && IsOptionalText(error.GetProperty("guidance")) && error.GetProperty("details").ValueKind == JsonValueKind.Object
                && !error.GetProperty("details").TryGetProperty("native", out _), "Argument diagnostic does not match the five-field contract.");
        }
        if (suggestion != null)
            Check(root.GetProperty("guidance").GetString()?.Contains(suggestion, StringComparison.Ordinal) == true,
                "JSON misuse needs actionable spelling guidance.");
    }

    /// <summary>Reads exactly one BOM-free JSON document and checks its common envelope.</summary>
    private static JsonDocument ParseJson(ProcessResult invocation, string outcome)
    {
        Check(!invocation.Output.AsSpan().StartsWith("\uFEFF"u8), "CLI JSON must omit the UTF-8 BOM.");
        _ = Utf8.GetCharCount(invocation.Output);
        JsonDocument document = JsonDocument.Parse(invocation.Output);
        try
        {
            JsonElement root = document.RootElement;
            Check(root.EnumerateObject().Count() == 11 && root.GetProperty("schema_version").GetString() == "1.0"
                && IsOptionalText(root.GetProperty("command")) && root.GetProperty("outcome").GetString() == outcome
                && root.GetProperty("exit_code").GetInt32() == invocation.ExitCode && IsOptionalText(root.GetProperty("reason_code"))
                && IsOptionalText(root.GetProperty("message")) && IsOptionalText(root.GetProperty("guidance"))
                && root.GetProperty("recovery_required").ValueKind == JsonValueKind.False
                && root.GetProperty("warnings").GetArrayLength() == 0 && root.GetProperty("errors").ValueKind == JsonValueKind.Array
                && root.GetProperty("result").ValueKind == JsonValueKind.Object, "CLI schema 1.0 envelope did not match offline help or misuse.");
            return document;
        }
        catch { document.Dispose(); throw; }
    }

    /// <summary>Accepts the schema's text and explicit null representations.</summary>
    private static bool IsOptionalText(JsonElement value) => value.ValueKind is JsonValueKind.String or JsonValueKind.Null;

}
