// Sounding · Standalone CLI help fixture
//
// Purpose
//   Verify installed-command discovery through the real executable entry point.
// Responsibilities
//   Compare help aliases, check the output and rejection contracts, and detect
//   prompts, leaked arguments, or files created during offline discovery.
// Design references
//   Sections 43, 51, 90, 92, 93, and 145 of the development specification.

using static Sounding.Cli.Tests.ProcessFixture;
using System.Text;
using System.Text.Json;
using Sounding.Client;

namespace Sounding.Cli.Tests;

/// <summary>Exercises public help with an isolated profile and no game installation.</summary>
internal static class HelpFixture
{
    private static readonly UTF8Encoding Utf8 = new(false, true);

    /// <summary>Runs the help and misuse cases in a disposable Unicode directory.</summary>
    internal static async Task RunAsync(string cli)
    {
        var scratch = Directory.CreateTempSubdirectory("sounding-help-");
        try
        {
            string home = scratch.CreateSubdirectory("Profil-é-航海").FullName;
            string[][] general = [[], ["help"], ["--help"], ["-h"]];
            string[][] command = [["help", "help"], ["help", "--help"], ["help", "-h"], ["help", "--yes", "--help"]];
            await CheckEquivalentFormsAsync(cli, home, general);
            await CheckEquivalentFormsAsync(cli, home, command);

            ProcessResult verbose = await InvokeAsync(cli, home, "--json", "help", "--verbose", "help");
            ProcessResult trailing = await InvokeAsync(cli, home, "help", "-h", "--verbose", "--json");
            CheckHelpJson(verbose);
            CheckHelpJson(trailing);
            using (var json = ParseJson(verbose, "succeeded"))
                Check(json.RootElement.GetProperty("result").GetProperty("usage_notation").GetString()!.Length > 0,
                    "Verbose help needs a syntax explanation.");
            Check(verbose.Output.SequenceEqual(trailing.Output), "Global options changed help when reordered.");

            await CheckErrorsAsync(cli, home);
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

    /// <summary>Compares text and JSON bytes across aliases that select the same help.</summary>
    private static async Task CheckEquivalentFormsAsync(string cli, string home, string[][] forms)
    {
        byte[]? text = null;
        byte[]? json = null;
        foreach (string[] form in forms)
        {
            ProcessResult plain = await InvokeAsync(cli, home, form);
            Check(plain.ExitCode == 0 && plain.Error.Length == 0, "Text help failed or wrote to stderr.");
            string help = Utf8.GetString(plain.Output);
            Check(help.Contains("sounding-cli", StringComparison.Ordinal) && help.Contains("help", StringComparison.Ordinal),
                "Text help needs the CLI usage and the registered command.");
            text ??= plain.Output;
            Check(text.SequenceEqual(plain.Output), "Equivalent text help forms produced different output.");

            ProcessResult structured = await InvokeAsync(cli, home, [.. form, "--json"]);
            CheckHelpJson(structured);
            json ??= structured.Output;
            Check(json.SequenceEqual(structured.Output), "Equivalent JSON help forms produced different output.");
        }
    }

    /// <summary>Checks discovery metadata for the one command shipped in the foundation build.</summary>
    private static void CheckHelpJson(ProcessResult invocation)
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
        foreach (string group in new[] { "target", "recorder", "requests", "recovery" })
            Check(!result.TryGetProperty(group, out _), "Offline help included operational evidence.");

        JsonElement commands = result.GetProperty("commands");
        Check(commands.GetArrayLength() == 1, "Public help must advertise only the command delivered by #106.");
        JsonElement command = commands[0];
        Check(command.GetProperty("name").GetString() == "help" && command.GetProperty("group").GetString() == "Utilities",
            "Help registered an unexpected command or group.");
        foreach (string field in new[] { "summary", "usage" })
            Check(!string.IsNullOrWhiteSpace(command.GetProperty(field).GetString()), $"Help omitted {field}.");
        foreach (string field in new[] { "parameters", "states", "examples", "warnings", "related_commands" })
            Check(command.GetProperty(field).ValueKind == JsonValueKind.Array, $"Help needs an array for {field}.");
        Check(IsOptionalText(command.GetProperty("ownership")), "Help needs text or null for ownership.");
    }

    /// <summary>Checks typo guidance, unknown actions, unsupported options, and argument privacy.</summary>
    private static async Task CheckErrorsAsync(string cli, string home)
    {
        ProcessResult optionTypo = await InvokeAsync(cli, home, "help", "--jsno");
        CheckTextError(optionTypo);
        Check(Utf8.GetString(optionTypo.Error).Contains("--json", StringComparison.Ordinal), "Option typo needs a --json suggestion.");

        ProcessResult commandTypo = await InvokeAsync(cli, home, "--json", "hepl");
        CheckJsonError(commandTypo, "unknown_command", "help");
        CheckJsonError(await InvokeAsync(cli, home, "discard", "--yes", "--help", "--json"), "unknown_command");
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
    private static void CheckJsonError(ProcessResult invocation, string reason, string? suggestion = null)
    {
        Check(invocation.ExitCode == 2, "JSON misuse must exit with code 2.");
        using JsonDocument document = ParseJson(invocation, "rejected");
        JsonElement root = document.RootElement;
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
                "JSON command typo needs actionable guidance.");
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
