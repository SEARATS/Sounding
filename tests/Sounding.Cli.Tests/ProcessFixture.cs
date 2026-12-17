// Sounding · CLI process capture
//
// Purpose
//   Check bytes, streams, and actual exit codes across process boundaries.
// Responsibilities
//   Isolate the profile, leave input open to expose accidental prompts,
//   and bound the lifetime of each disposable command.

using System.Diagnostics;

namespace Sounding.Cli.Tests;

internal static class ProcessFixture
{
    /// <summary>Captures both streams as bytes while keeping stdin open to expose any unexpected wait for input.</summary>
    internal static async Task<ProcessResult> InvokeAsync(string cli, string home, params string[] args)
    {
        bool managed = cli.EndsWith(".dll", StringComparison.OrdinalIgnoreCase);
        var info = new ProcessStartInfo(managed ? Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot find the .NET host.") : cli)
        {
            WorkingDirectory = home,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (string key in new[] { "HOME", "USERPROFILE", "APPDATA", "LOCALAPPDATA", "XDG_CONFIG_HOME", "XDG_DATA_HOME", "DOTNET_CLI_HOME" })
            info.Environment[key] = home;
        info.Environment.Remove("STEAM_COMPAT_INSTALL_PATH");
        if (managed) info.ArgumentList.Add(cli);
        // Allow runtime extraction outside the empty profile without changing the parent's environment.
        else info.Environment["DOTNET_BUNDLE_EXTRACT_BASE_DIR"] = Path.Combine(Path.GetDirectoryName(home)!, "bundles");
        foreach (string arg in args) info.ArgumentList.Add(arg);

        using Process child = Process.Start(info) ?? throw new InvalidOperationException("Cannot launch the CLI fixture process.");
        using var output = new MemoryStream();
        using var error = new MemoryStream();
        using var deadline = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        try
        {
            await Task.WhenAll(child.StandardOutput.BaseStream.CopyToAsync(output, deadline.Token),
                child.StandardError.BaseStream.CopyToAsync(error, deadline.Token), child.WaitForExitAsync(deadline.Token))
                .WaitAsync(deadline.Token);
        }
        catch (OperationCanceledException)
        {
            if (!child.HasExited)
            {
                child.Kill(entireProcessTree: true);
                await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(5));
            }
            throw new TimeoutException("CLI fixture did not finish with stdin left open.");
        }
        return new ProcessResult(child.ExitCode, output.ToArray(), error.ToArray());
    }

    /// <summary>Reports the failed contract without copying process output into the test log.</summary>
    internal static void Check(bool success, string message)
    {
        if (!success) throw new InvalidOperationException(message);
    }

    internal sealed record ProcessResult(int ExitCode, byte[] Output, byte[] Error);
}
