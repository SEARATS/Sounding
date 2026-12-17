// Sounding · Command definitions and argument validation
//
// Purpose
//   Keep discovery and execution on the same set of registered commands.
// Responsibilities
//   Recognize common switches, validate parameters, and route help before
//   a command can inspect an installation, request confirmation, or change data.
// Design references
//   §§43, 51, 83, and 145 of the development specification.

namespace Sounding.Cli;

/// <summary>Describes a flag or a single value. A positional value has no option prefix.</summary>
internal sealed record Parameter(string Name, string Description, string? Value = null,
    bool Required = false, string? Default = null, string? Unit = null, string? Limits = null,
    string[]? Choices = null, string? ConflictsWith = null, Func<string, bool>? Accept = null)
{
    internal bool Positional => !Name.StartsWith('-');
}

/// <summary>Pairs the discoverable contract with the operation invoked after parsing.</summary>
internal sealed record Command(string Name, string Group, string Summary, Parameter[] Parameters,
    string[] States, string Ownership, string[] Examples, string[] Warnings, string[] Related,
    Func<Invocation, CancellationToken, Task<Report>> Execute, bool RequiresConfirmation = false)
{
    private static readonly Parameter Help = new("--help", "Show command help and exit. Also accepts -h.");
    private static readonly Parameter Json = new("--json", "Write one JSON document and disable prompts.");
    private static readonly Parameter Verbose = new("--verbose", "Include additional detail.");
    private static readonly Parameter Yes = new("--yes", "Confirm without prompting. All target checks still apply.");

    /// <summary>Includes explicit consent only on commands that can ask for it.</summary>
    internal IEnumerable<Parameter> Options()
    {
        foreach (var item in Parameters) yield return item;
        if (RequiresConfirmation) yield return Yes;
        yield return Json;
        yield return Verbose;
        yield return Help;
    }
}

/// <summary>A local usage problem whose explanation contains only registered names and trusted text.</summary>
internal sealed class UsageError(string reason, string message, string guidance) : Exception(message)
{
    internal string Reason { get; } = reason;
    internal string Guidance { get; } = guidance;
}

/// <summary>Parsed values for one command, or a request to describe a registered command.</summary>
internal sealed record Arguments(Command Command, Dictionary<string, string> Values, Command? Topic = null)
{
    /// <summary>Resolves a help flag before interpreting any action arguments.</summary>
    internal static Arguments Parse(IReadOnlyList<Command> commands, string[] args)
    {
        var help = commands.Single(c => c.Name == "help");
        var first = args.FirstOrDefault(a => a is not ("--json" or "--verbose" or "-h" or "--help"));
        if (args.Any(a => a is "-h" or "--help"))
        {
            if (first?.StartsWith('-') == true) throw UnknownOption(first, help);
            var flags = args.Where(a => a is "--json" or "--verbose").Distinct().ToDictionary(a => a, _ => "true");
            return new Arguments(help, flags, first == null ? null : Find(commands, first));
        }

        var command = first == null || first.StartsWith('-') ? help : Find(commands, first);
        var options = command.Options().ToArray();
        var positional = new Queue<Parameter>(options.Where(p => p.Positional));
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        bool named = false;
        for (int i = 0; i < args.Length; i++)
        {
            string token = args[i];
            if (!named && token == command.Name)
            {
                named = true;
                continue;
            }
            Parameter parameter;
            string value;
            if (token.StartsWith('-'))
            {
                parameter = options.FirstOrDefault(p => p.Name == token) ?? throw UnknownOption(token, command);
                value = "true";
                if (parameter.Value != null)
                {
                    if (++i == args.Length || args[i].StartsWith('-') || string.IsNullOrWhiteSpace(args[i]))
                        throw Invalid(command, $"Supply a value for {parameter.Name}.");
                    value = args[i];
                }
            }
            else
            {
                if (!positional.TryDequeue(out var next))
                    throw Invalid(command, "Too many positional arguments.");
                parameter = next;
                value = token;
            }
            if (string.IsNullOrWhiteSpace(value)) throw Invalid(command, $"Supply {parameter.Name}.");
            if (!values.TryAdd(parameter.Name, value))
                throw Invalid(command, $"Supply {parameter.Name} only once.");
            if (parameter.Choices != null && !parameter.Choices.Contains(value))
                throw new UsageError("invalid_parameters", $"Invalid value for {parameter.Name}.",
                    Suggest(value, parameter.Choices, $"Choose from {string.Join(", ", parameter.Choices)}."));
            if (parameter.Accept?.Invoke(value) == false)
                throw Invalid(command, $"Invalid value for {parameter.Name}. {parameter.Limits}".TrimEnd());
        }
        foreach (var p in options)
        {
            if (p.Required && !values.ContainsKey(p.Name))
                throw Invalid(command, $"Supply {p.Name}.");
            if (p.ConflictsWith != null && values.ContainsKey(p.Name) && values.ContainsKey(p.ConflictsWith))
                throw Invalid(command, $"Use either {p.Name} or {p.ConflictsWith}.");
        }
        // Explicit conflicts are checked before filling defaults.
        foreach (var p in options)
        {
            if (p.Default == null || values.ContainsKey(p.Name)) continue;
            if (options.Any(other => (p.ConflictsWith == other.Name || other.ConflictsWith == p.Name)
                && values.ContainsKey(other.Name))) continue;
            values.Add(p.Name, p.Default);
        }
        return new Arguments(command, values, command == help && values.TryGetValue("command", out var topic)
            ? Find(commands, topic) : null);
    }

    /// <summary>Looks up a command without performing a suggested correction.</summary>
    private static Command Find(IReadOnlyList<Command> commands, string name) =>
        commands.FirstOrDefault(c => c.Name == name) ??
        throw new UsageError("unknown_command", "Unknown command.",
            Suggest(name, commands.Select(c => c.Name), "Run sounding-cli help to list available commands."));

    /// <summary>Suggests only options that belong to this command.</summary>
    private static UsageError UnknownOption(string token, Command command) =>
        new("invalid_parameters", "Unknown option.",
            Suggest(token, command.Options().Where(p => !p.Positional).Select(p => p.Name), Guide(command)));

    /// <summary>Directs the caller to the appropriate syntax after a validation failure.</summary>
    private static UsageError Invalid(Command command, string message) =>
        new("invalid_parameters", message, Guide(command));

    /// <summary>Uses the registered name so pasted arguments cannot leak into a diagnostic.</summary>
    private static string Guide(Command command) => $"Run sounding-cli help {command.Name} for usage.";

    /// <summary>Limits spelling suggestions to short tokens within two edits of a registered name.</summary>
    private static string Suggest(string token, IEnumerable<string> choices, string fallback)
    {
        if (token.Length is 0 or > 64) return fallback;
        string? best = null;
        int distance = 3;
        foreach (string choice in choices)
        {
            if (Math.Abs(choice.Length - token.Length) >= distance) continue;
            int edits = Distance(token, choice);
            if (edits >= distance) continue;
            best = choice;
            distance = edits;
        }
        return best == null ? fallback : $"Did you mean {best}?";
    }

    /// <summary>Computes edit distance with a single row of costs for the current prefix.</summary>
    private static int Distance(string token, string choice)
    {
        var costs = Enumerable.Range(0, choice.Length + 1).ToArray();
        foreach (char c in token)
        {
            int diagonal = costs[0]++;
            for (int j = 1; j <= choice.Length; j++)
            {
                int previous = costs[j];
                costs[j] = Math.Min(1 + Math.Min(previous, costs[j - 1]),
                    diagonal + (char.ToLowerInvariant(c) == char.ToLowerInvariant(choice[j - 1]) ? 0 : 1));
                diagonal = previous;
            }
        }
        return costs[^1];
    }
}
