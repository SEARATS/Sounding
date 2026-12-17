// Sounding · CLI process interruption fixture
//
// Purpose
//   Verify the difference between a reported interruption and abrupt process exit.
// Responsibilities
//   Deliver real native events to disposable test children, check handled JSON,
//   and read forced termination status from the observing process.

using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32.SafeHandles;

namespace Sounding.Cli.Tests;

internal static class InterruptionFixture
{
    private const string WindowsConsoleRequest = "SOUNDING_TEST_PRIVATE_CONSOLE";
    private const string WindowsConsoleUnavailable = "SKIP Windows Ctrl+C: ";
    private const int Unavailable = 77;
    private const int ChildSetupFailure = 99;
    private const int SigHup = 1;
    private const int SigInt = 2;
    private const int SigQuit = 3;
    private const int SigKill = 9;
    private const uint CtrlCEvent = 0;
    private const uint ForcedWindowsStatus = 0xE0000106;
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(10);

    /// <summary>Exercises native handled and abrupt termination cases on each supported host.</summary>
    internal static async Task RunAsync()
    {
        if (OperatingSystem.IsLinux())
        {
            await RunChildAsync("SIGINT", 9, SigInt);
            await RunChildAsync("SIGQUIT", 9, SigQuit);
            await RunChildAsync("SIGHUP", 128 + SigHup);
            await RunChildAsync("SIGKILL", 128 + SigKill);
        }
        else if (OperatingSystem.IsWindows())
        {
            await RunChildAsync("CTRL_C_EVENT", 9, (int)CtrlCEvent);
            await RunChildAsync("TerminateProcess", unchecked((int)ForcedWindowsStatus));
        }
    }

    /// <summary>Prepares the disposable child before the CLI registers its interruption handler.</summary>
    internal static int PrepareChild()
    {
        if (OperatingSystem.IsWindows()
            && Environment.GetEnvironmentVariable(WindowsConsoleRequest) != "1")
        {
            return 0;
        }

        Require(Console.IsInputRedirected && Console.IsOutputRedirected && Console.IsErrorRedirected,
            "Signal child requires three redirected streams.");

        // Capture the redirected streams before starting the control thread.
        TextReader input = Console.In;
        TextWriter error = Console.Error;
        _ = Console.Out;

        if (OperatingSystem.IsWindows())
        {
            string? unavailable = StartPrivateConsole();
            if (unavailable is not null)
            {
                error.WriteLine(WindowsConsoleUnavailable + unavailable);
                return Unavailable;
            }

            new Thread(() => DispatchWindowsControl(input, error)) { IsBackground = true }.Start();
        }
        else if (OperatingSystem.IsLinux())
        {
            // Keep the runtime's signal handlers intact while the CLI subscribes.
            new Thread(() => DispatchLinuxSignals(input, error)) { IsBackground = true }.Start();
        }

        return 0;
    }

    /// <summary>Waits for the running command before triggering interruption and verifies both streams.</summary>
    private static async Task RunChildAsync(string operation, int exitCode, int? handledCode = null)
    {
        bool windowsControl = operation == "CTRL_C_EVENT";
        var timer = Stopwatch.StartNew();
        Console.WriteLine($"{DateTime.UtcNow:O} Waiting for {operation} fixture child.");
        var start = new ProcessStartInfo(Environment.ProcessPath
            ?? throw new InvalidOperationException("Cannot locate the .NET test host."))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        start.ArgumentList.Add(typeof(InterruptionFixture).Assembly.Location);
        start.ArgumentList.Add("--signal-child");
        start.Environment[WindowsConsoleRequest] = windowsControl ? "1" : "0";

        using Process child = Process.Start(start)
            ?? throw new InvalidOperationException("Could not launch the interruption fixture child.");
        // Use the Windows process object returned by creation even if the PID is later recycled.
        SafeProcessHandle? windowsHandle = OperatingSystem.IsWindows() ? child.SafeHandle : null;
        using StreamWriter control = child.StandardInput;
        using var deadline = new CancellationTokenSource(Deadline);
        try
        {
            Task<string> stdout = child.StandardOutput.ReadToEndAsync(deadline.Token);
            string? readiness = await child.StandardError.ReadLineAsync(deadline.Token);
            Task<string> stderr = child.StandardError.ReadToEndAsync(deadline.Token);
            if (windowsControl && readiness?.StartsWith(WindowsConsoleUnavailable, StringComparison.Ordinal) == true)
            {
                await child.WaitForExitAsync(deadline.Token);
                Require(child.ExitCode == Unavailable, "Unexpected exit after the Windows Ctrl+C skip.");
                Console.WriteLine($"{DateTime.UtcNow:O} {readiness} ({timer.Elapsed.TotalSeconds:F2}s)");
                return;
            }

            Require(readiness?.StartsWith("Waiting for ready", StringComparison.Ordinal) == true,
                $"{operation} child did not reach Wait. First stderr line: {readiness}");
            if (windowsHandle is not null && !windowsControl)
            {
                if (!TerminateProcess(windowsHandle, ForcedWindowsStatus))
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not terminate the Windows fixture child.");
                }
            }
            else
            {
                await control.WriteLineAsync(operation.AsMemory(), deadline.Token);
            }

            await child.WaitForExitAsync(deadline.Token);
            string output = await stdout;
            string diagnostics = await stderr;
            Require(child.ExitCode == exitCode,
                $"{operation} exited with {child.ExitCode} (0x{child.ExitCode:X8}), expected {exitCode}. {diagnostics}");
            if (handledCode is int nativeCode)
            {
                VerifyHandledJson(output, operation, nativeCode);
            }
            else
            {
                Require(output.Length == 0, $"{operation} unexpectedly emitted a command result before termination.");
            }

            string status = OperatingSystem.IsWindows() && handledCode == null ? $"0x{child.ExitCode:X8}" : $"{child.ExitCode}";
            Console.WriteLine($"{DateTime.UtcNow:O} PASS {operation}, observed exit {status} ({timer.Elapsed.TotalSeconds:F2}s)");
        }
        finally
        {
            // EOF is the Linux child's self-cleanup signal. Windows cleanup uses its original handle.
            control.Close();
            if (!child.HasExited)
            {
                if (windowsHandle is not null && !TerminateProcess(windowsHandle, ForcedWindowsStatus) && !child.HasExited)
                {
                    throw new Win32Exception(Marshal.GetLastPInvokeError(), "Could not clean up the Windows fixture child.");
                }

                using var cleanupDeadline = new CancellationTokenSource(Deadline);
                await child.WaitForExitAsync(cleanupDeadline.Token);
            }
        }
    }

    /// <summary>Checks the completed reporting envelope and the original interruption details.</summary>
    private static void VerifyHandledJson(string output, string operation, int nativeCode)
    {
        bool windows = OperatingSystem.IsWindows();
        using JsonDocument document = JsonDocument.Parse(output);
        JsonElement result = document.RootElement;
        Require(result.EnumerateObject().Count() == 11
            && result.GetProperty("schema_version").GetString() == "1.0"
            && result.GetProperty("command").GetString() == "wait"
            && result.GetProperty("outcome").GetString() == "failed"
            && result.GetProperty("exit_code").GetInt32() == 9
            && result.GetProperty("reason_code").GetString() == "user_interrupted",
            "Handled interruption produced an unexpected JSON result.");

        JsonElement native = result.GetProperty("errors")[0].GetProperty("details").GetProperty("native");
        Require(native.EnumerateObject().Count() == 5
            && native.GetProperty("platform").GetString() == (windows ? "windows" : "linux")
            && native.GetProperty("domain").GetString() == (windows ? "windows_console_event" : "posix_signal")
            && native.GetProperty("code").GetInt32() == nativeCode
            && native.GetProperty("name").GetString() == operation
            && native.GetProperty("process").GetString() == "sounding_cli",
            $"Handled interruption did not retain {operation} ({nativeCode}).");
    }

    /// <summary>Uses only the headless console created for this child by CreateNoWindow.</summary>
    private static string? StartPrivateConsole()
    {
        if (!HasOnlySelfAttached()) return "no isolated startup console.";
        return SetConsoleCtrlHandler(IntPtr.Zero, false) ? null : "could not enable Ctrl+C in the child console.";
    }

    /// <summary>Confirms that this test child is the sole process attached to its console.</summary>
    private static bool HasOnlySelfAttached() =>
        GetConsoleProcessList(out uint processId, 1) == 1 && processId == (uint)Environment.ProcessId;

    /// <summary>Issues Ctrl+C only inside the child's private console, after parent authorization.</summary>
    private static void DispatchWindowsControl(TextReader input, TextWriter error)
    {
        if (input.ReadLine() == "CTRL_C_EVENT"
            && (!HasOnlySelfAttached() || !GenerateConsoleCtrlEvent(CtrlCEvent, 0)))
        {
            error.WriteLine("The child could not safely generate its private Ctrl+C event.");
            Environment.Exit(ChildSetupFailure);
        }
    }

    /// <summary>Sends native Linux signals to the child itself and terminates it when the pipe closes.</summary>
    private static void DispatchLinuxSignals(TextReader input, TextWriter error)
    {
        while (true)
        {
            int number = input.ReadLine() switch
            {
                "SIGINT" => SigInt,
                "SIGQUIT" => SigQuit,
                "SIGHUP" => SigHup,
                "SIGKILL" or null => SigKill,
                _ => 0
            };
            if (number != 0 && SendSignal(Environment.ProcessId, number) == 0)
            {
                continue;
            }

            error.WriteLine("The child could not send the requested signal to itself.");
            Environment.Exit(ChildSetupFailure);
        }
    }

    /// <summary>Fails the fixture with a description of the missing observation.</summary>
    private static void Require(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    /// <summary>Queries the current console for its only process or the required buffer size.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint GetConsoleProcessList(out uint processId, uint capacity);

    /// <summary>Changes the calling process's native Ctrl+C ignore attribute.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetConsoleCtrlHandler(IntPtr handler, [MarshalAs(UnmanagedType.Bool)] bool add);

    /// <summary>Delivers a native control event to the child's isolated console.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GenerateConsoleCtrlEvent(uint controlEvent, uint processGroup);

    /// <summary>Terminates the process identified by the original Windows child handle.</summary>
    [DllImport("kernel32.dll", ExactSpelling = true, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TerminateProcess(SafeProcessHandle process, uint exitCode);

    /// <summary>Sends a Linux signal with the calling process as the sole target.</summary>
    [DllImport("libc", EntryPoint = "kill", SetLastError = true)]
    private static extern int SendSignal(int processId, int number);
}
