// Sounding · Offline CLI fixture runner
//
// Purpose
//   Exercise the real executable and isolated commands that must never ship.
// Responsibilities
//   Keep child processes on a separate entry path and fail on any unexpected
//   invocation, output, interruption, or exit status.

using Host = Sounding.Cli.Program;

namespace Sounding.Cli.Tests;

internal static class Program
{
    /// <summary>Runs the offline suite, or an isolated child that can receive a native control event.</summary>
    private static async Task<int> Main(string[] args)
    {
        try
        {
            if (args is ["--signal-child"])
            {
                int status = InterruptionFixture.PrepareChild();
                if (status != 0) return status;
                var wait = new Command("wait", "Inspection", "Hold a test operation.", [], [], "", [], [], [], HoldAsync);
                return await Host.RunConsoleAsync(["wait", "--json"], [Help.Definition, wait]);
            }
            if (args is ["--probe", .. var probe])
                return await Host.RunConsoleAsync(probe, [Help.Definition, ReportFixture.Probe]);
            // The optional argument points to the published executable being tested.
            if (args.Length > 1) return 2;
            await new CommandFixture().RunAsync();
            Console.WriteLine("PASS argument validation, defaults, confirmation, interruption, and eligibility");
            await ReportFixture.RunAsync();
            Console.WriteLine("PASS process statuses, precedence, Unicode, diagnostics, and operational evidence");
            await InterruptionFixture.RunAsync();
            string cli = args.Length == 1 ? Path.GetFullPath(args[0]) : Path.Combine(AppContext.BaseDirectory, "sounding-cli.dll");
            await HelpFixture.RunAsync(cli);
            Console.WriteLine("PASS offline help, suggestions, privacy, streams, and JSON discovery");
            return 0;
        }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    /// <summary>Signals readiness only after the real CLI handler is installed and bounds an orphan's lifetime.</summary>
    private static async Task<Report> HoldAsync(Invocation call, CancellationToken token)
    {
        call.Progress("READY");
        await Task.Delay(TimeSpan.FromSeconds(30), token);
        throw new TimeoutException("No interruption received.");
    }
}
