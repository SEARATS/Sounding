// Sounding · Offline CLI discovery
//
// Purpose
//   Explain the installed commands without opening an installation or a controller.
// Responsibilities
//   Render the overview, usage, and structured discovery data from the same
//   definitions the parser accepts. Hide commands absent from this build.

using System.Text;
using System.Text.Json;
using Sounding.Client;

namespace Sounding.Cli;

internal static class Help
{
    /// <summary>Describes the installed registry without contacting a game or persistent controller.</summary>
    internal static readonly Command Definition = new("help", "Utilities",
        "List available commands or explain one command.",
        [new("command", "A command in this build. Omit it for the overview.")],
        [], "No controller or game installation required.",
        ["sounding-cli help", "sounding-cli help help", "sounding-cli help --json"], [], [],
        (call, _) => Task.FromResult(Describe(call)));

    /// <summary>Builds discovery results without invoking the selected handler.</summary>
    private static Report Describe(Invocation call)
    {
        Command? topic = call.Arguments.Topic;
        var commands = topic == null ? call.Commands : [topic];
        var result = JsonSerializer.SerializeToNode(new
        {
            Version = ControlClient.Version,
            Topic = topic?.Name,
            Commands = commands.Select(c => new
            {
                c.Name, c.Group, c.Summary, Usage = Usage(c),
                Parameters = c.Options().Select(p => new
                {
                    p.Name, p.Description, p.Positional, p.Required, p.Value, p.Default, p.Unit, p.Limits,
                    Choices = p.Choices ?? [], p.ConflictsWith,
                    Aliases = p.Name == "--help" ? new[] { "-h" } : []
                }),
                c.States, c.Ownership, c.Examples, c.Warnings,
                RelatedCommands = Related(c, call.Commands)
            })
        }, Report.Json)!.AsObject();
        const string notation = "Angle brackets mark values. Square brackets mark optional arguments.";
        if (call.Verbose) result.Add("usage_notation", notation);
        return new Report(Outcome.Succeeded, null, topic == null ? "Available commands." : topic.Summary)
        {
            Result = result,
            VerboseText = notation,
            Text = topic == null ? Overview(commands) : Details(topic, call.Commands)
        };
    }

    /// <summary>Excludes references to later commands until their definitions ship.</summary>
    private static IEnumerable<string> Related(Command command, IReadOnlyList<Command> commands) =>
        command.Related.Where(name => commands.Any(c => c.Name == name));

    /// <summary>Uses brackets for optional parameters and angle brackets for values.</summary>
    private static string Syntax(Parameter parameter) => parameter.Positional ? $"<{parameter.Name}>" :
        parameter.Value == null ? parameter.Name : $"{parameter.Name} <{parameter.Value}>";

    /// <summary>Preserves declaration order for positional arguments.</summary>
    private static string Usage(Command command) => $"sounding-cli {command.Name} " +
        string.Join(" ", command.Options().Select(p => p.Required ? Syntax(p) : $"[{Syntax(p)}]"));

    /// <summary>Lists only nonempty command groups and gives examples that work offline.</summary>
    private static string Overview(IReadOnlyList<Command> commands)
    {
        var text = new StringBuilder($"Sounding CLI {ControlClient.Version}").AppendLine()
            .AppendLine().AppendLine("Usage").AppendLine("  sounding-cli <command> [options]")
            .AppendLine("  sounding-cli help [<command>] [--json] [--verbose]")
            .AppendLine("  sounding-cli <command> --help  (or -h)");
        foreach (var group in commands.GroupBy(c => c.Group))
        {
            text.AppendLine().AppendLine(group.Key);
            foreach (var command in group)
                text.AppendLine($"  {command.Name,-16}{command.Summary}");
        }
        text.AppendLine().AppendLine("Examples");
        foreach (var example in Definition.Examples) text.AppendLine("  " + example);
        return text.AppendLine().Append("Help works offline. Use --json for machine-readable discovery.").ToString();
    }

    /// <summary>Explains limits, ownership, warnings, and alternatives alongside the accepted syntax.</summary>
    private static string Details(Command command, IReadOnlyList<Command> commands)
    {
        var text = new StringBuilder(command.Summary).AppendLine().AppendLine()
            .AppendLine("Usage").AppendLine("  " + Usage(command)).AppendLine().AppendLine("Parameters");
        foreach (var p in command.Options())
        {
            text.AppendLine($"  {Syntax(p),-18}  {p.Description}");
            if (p.Choices != null) text.AppendLine($"    Choices  {string.Join(", ", p.Choices)}");
            if (p.Default != null) text.AppendLine($"    Default  {p.Default}");
            if (p.Unit != null) text.AppendLine($"    Units  {p.Unit}");
            if (p.Limits != null) text.AppendLine($"    Limits  {p.Limits}");
            if (p.ConflictsWith != null) text.AppendLine($"    Cannot be combined with {p.ConflictsWith}.");
        }
        text.AppendLine().AppendLine(command.Ownership);
        if (command.States.Length != 0) text.AppendLine("Recorder states  " + string.Join(", ", command.States));
        foreach (var warning in command.Warnings) text.AppendLine("Warning  " + warning);
        text.AppendLine().AppendLine("Examples");
        foreach (var example in command.Examples) text.AppendLine("  " + example);
        string related = string.Join(", ", Related(command, commands));
        if (related.Length != 0) text.AppendLine().AppendLine("Related commands  " + related);
        return text.ToString().TrimEnd();
    }
}
