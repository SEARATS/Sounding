// Sounding · CLI process boundary
//
// Purpose
//   Run a single command without initializing Steam or the player during discovery.
// Responsibilities
//   Register shipped commands, handle console interruptions locally, and keep input, progress,
//   requested output, and the process exit status separate.

using System.Text;
using Sounding.Client;

namespace Sounding.Cli;

/// <summary>One parsed invocation. Command handlers own target selection and final eligibility checks.</summary>
internal sealed record Invocation(Arguments Arguments, IReadOnlyList<Command> Commands, TextReader Input,
    ReportStream Error, bool Interactive, Func<NativeError?>? Interruption = null)
{
    internal bool Verbose => Arguments.Values.ContainsKey("--verbose");

    /// <summary>Sends transient progress only to the diagnostic stream.</summary>
    internal void Progress(string message) => Error.Write(message);

    /// <summary>Prompts for a pinned target and runs the same revalidation for interactive and explicit consent.</summary>
    internal async Task<Report> ConfirmAsync(string description, Func<CancellationToken, Task<Report>> revalidateAndApply,
        CancellationToken token)
    {
        if (!Arguments.Command.RequiresConfirmation) throw new InvalidOperationException();
        if (!Arguments.Values.ContainsKey("--yes"))
        {
            if (!Interactive) return ConfirmationRequired();
            Error.Write(description + " Continue? [y/N] ", newline: false);
            if (Error.Failure is { } failure)
                return new Report(Outcome.Failed, failure.Code, failure.Message) { Errors = [failure] };
            // Console.In can block synchronously even through ReadLineAsync. Let the
            // one-shot process finish reporting Ctrl+C without waiting for a newline.
            string? answer = (await Task.Run(Input.ReadLine, token).WaitAsync(token))?.Trim();
            token.ThrowIfCancellationRequested();
            if (!string.Equals(answer, "y", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(answer, "yes", StringComparison.OrdinalIgnoreCase))
                return new Report(Outcome.Rejected, "confirmation_declined", "Action skipped. No changes made.");
        }
        token.ThrowIfCancellationRequested();
        return await revalidateAndApply(token);
    }

    /// <summary>Rejects unattended destructive actions before opening a controller or submitting a request.</summary>
    internal static Report ConfirmationRequired() =>
        new(Outcome.Rejected, "confirmation_required", "Confirmation is required.", "Use --yes to confirm this action.")
        {
            Errors = [new("confirmation_required", "cli", "Confirmation is required.", "Use --yes to confirm this action.", new())]
        };
}

internal static class Program
{
    /// <summary>Skips the command registry for the version shortcut, which only reads assembly metadata.</summary>
    private static Task<int> Main(string[] args) =>
        RunConsoleAsync(args, args is ["--version"] ? [] : LiveCommands.Create());

    /// <summary>Registers a process-local handler only while this invocation can report an interruption.</summary>
    internal static async Task<int> RunConsoleAsync(string[] args, IReadOnlyList<Command> commands)
    {
        Console.OutputEncoding = new UTF8Encoding(false);
        using var cancellation = new CancellationTokenSource();
        NativeError? observed = null;
        void Interrupt(object? sender, ConsoleCancelEventArgs e)
        {
            e.Cancel = true;
            // On Linux the runtime delivers SIGQUIT as ControlBreak. Keep the event that started cancellation.
            bool ctrlC = e.SpecialKey == ConsoleSpecialKey.ControlC;
            NativeError signal = OperatingSystem.IsWindows()
                ? new("windows", "windows_console_event", ctrlC ? 0 : 1,
                    ctrlC ? "CTRL_C_EVENT" : "CTRL_BREAK_EVENT", "sounding_cli")
                : new("linux", "posix_signal", ctrlC ? 2 : 3, ctrlC ? "SIGINT" : "SIGQUIT", "sounding_cli");
            Interlocked.CompareExchange(ref observed, signal, null);
            cancellation.Cancel();
        }
        Console.CancelKeyPress += Interrupt;
        try
        {
            return await RunAsync(args, commands, Console.In, Console.Out, Console.Error,
                !Console.IsInputRedirected, cancellation.Token, () => observed);
        }
        finally { Console.CancelKeyPress -= Interrupt; }
    }

    /// <summary>Validates locally and formats one result. A handler with unresolved work returns its own evidence.</summary>
    internal static async Task<int> RunAsync(string[] args, IReadOnlyList<Command> commands, TextReader input,
        TextWriter output, TextWriter error, bool terminal, CancellationToken token, Func<NativeError?>? observed = null)
    {
        bool json = args.Contains("--json");
        bool verbose = args.Contains("--verbose");
        bool interactive = terminal && !json;
        var diagnostics = new ReportStream(error);
        string? name = null;
        Report report;
        try
        {
            if (args is ["--version"])
            {
                var version = new Report(Outcome.Succeeded, null, DiagnosticCommands.CliVersion);
                return version.Write("version", false, false, new ReportStream(output), diagnostics);
            }
            var parsed = Arguments.Parse(commands, args);
            name = parsed.Command.Name;
            token.ThrowIfCancellationRequested();
            if (parsed.Command.RequiresConfirmation && !interactive && !parsed.Values.ContainsKey("--yes"))
                report = Invocation.ConfirmationRequired();
            else
                report = await parsed.Command.Execute(new Invocation(parsed, commands, input, diagnostics, interactive, observed), token);
        }
        catch (UsageError e)
        {
            // Never echo unknown command names. They can be absolute paths or pasted private text.
            var first = args.FirstOrDefault(a => a is not ("--json" or "--verbose" or "--help" or "-h"));
            name = commands.FirstOrDefault(c => c.Name == first)?.Name;
            report = Report.Invalid(e);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            report = Report.Failure("user_interrupted", "Interrupted by the user.", "cli", observed?.Invoke());
        }
        catch (ClientException e)
        {
            NativeError? native = e.NativeHResult is int code ? NativeError.FromHResult(code) : null;
            report = Report.Failure(e.Code, "The client could not complete the command.", "client", native);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            string reason = e switch
            {
                UnauthorizedAccessException => "permission_denied",
                FileNotFoundException or DirectoryNotFoundException => "path_not_found",
                PathTooLongException => "path_too_long",
                _ => "io_error"
            };
            report = Report.Failure(reason,
                "Cannot access the required file or stream.", "os", NativeError.FromHResult(e.HResult));
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            report = Report.Failure("client_error", "The command could not complete.", "cli");
        }
        return report.Write(name, json, verbose, new ReportStream(output), diagnostics);
    }
}
