// Sounding · Player exit evidence
//
// Purpose
//   Distinguish an observed player exit from a missing file or a slow recorder.
// Responsibilities
//   Hold a unique process for this installation while Run waits for cutoff.
//   Leave the cause unknown when process identity or termination is unavailable.

using System.ComponentModel;
using System.Diagnostics;
using Sounding.Client;

namespace Sounding.Cli;

internal static class PlayerExit
{
    /// <summary>Pins a unique local executable, including a Windows image mapped by Proton.</summary>
    internal static Process? Find(Installation game)
    {
        string image = Path.Combine(game.GameDirectory, "Sea Power.exe");
        Process? match = null;
        bool ambiguous = false;
        Process[] candidates;
        try { candidates = Process.GetProcessesByName(OperatingSystem.IsWindows() ? "Sea Power" : "Sea Power.exe"); }
        catch (Exception error) when (Unavailable(error)) { return null; }
        foreach (var process in candidates)
        {
            try
            {
                bool selected = OperatingSystem.IsWindows()
                    ? string.Equals(process.MainModule?.FileName, image, StringComparison.OrdinalIgnoreCase)
                    : File.ReadLines($"/proc/{process.Id}/maps").Any(line => line.EndsWith(" " + image, StringComparison.Ordinal));
                if (!selected || process.HasExited) continue;
                if (match == null) match = process;
                else ambiguous = true;
            }
            catch (Exception error) when (Unavailable(error)) { }
            finally { if (process != match) process.Dispose(); }
        }
        if (!ambiguous) return match;
        match?.Dispose();
        return null;
    }

    /// <summary>Preserves a Windows exit code when readable. A non-parent Linux observer cannot infer the signal.</summary>
    internal static Report? Observed(Process? player)
    {
        try
        {
            if (player?.HasExited != true) return null;
        }
        catch (Exception error) when (Unavailable(error)) { return null; }
        long? code = null;
        try { if (OperatingSystem.IsWindows()) code = unchecked((uint)player.ExitCode); }
        catch (Exception error) when (Unavailable(error)) { }
        return Report.Failure("external_interruption", "Sea Power exited during recording.", "game",
            new(OperatingSystem.IsWindows() ? "windows" : "linux", "process_exit", code, "process_exit", "sea_power"),
            "Inspect completed checkpoints for this capture.");
    }

    /// <summary>Process inspection is optional when permissions or process lifetime prevent observation.</summary>
    private static bool Unavailable(Exception error) => error is Win32Exception or IOException or UnauthorizedAccessException
        or InvalidOperationException or NotSupportedException or ArgumentException;
}
