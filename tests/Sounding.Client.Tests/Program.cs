// Sounding · Independent client test runner
//
// Purpose
//   Run a game-free suite by default and separate it from explicit retail verification.
// Responsibilities
//   Give each fixture a scratch directory and report completion only after its assertions pass.

namespace Sounding.Client.Tests;

internal static class Program
{
    /// <summary>Runs each suite in isolation and removes only this invocation's temporary files.</summary>
    private static async Task<int> Main(string[] args)
    {
        try { await RunAsync(args); return 0; }
        catch (Exception error)
        {
            Console.Error.WriteLine(error);
            return 1;
        }
    }

    /// <summary>Dispatches opt-in process and retail checks separately from the default offline suite.</summary>
    private static async Task RunAsync(string[] args)
    {
        if (args is ["--verify-inspection", var rootPath, var playerPath, var cli])
        {
            await RetailInspectionFixture.RunAsync(rootPath, playerPath, cli);
            return;
        }
        if (args is ["--verify-recovery" or "--verify-restart", var steamRoot, var activeGame])
        {
            await RetailRecoveryFixture.RunAsync(steamRoot, activeGame, args[0] == "--verify-restart");
            return;
        }
        if (args is ["--lock-child", ..])
        {
            await ControllerRaceFixture.ChildAsync(args[1..]);
            return;
        }
        if (args is ["--verify-retail", var steam, var game])
        {
            await RetailFixture.RunAsync(steam, game);
            return;
        }
        if (args.Length != 0) throw new ArgumentException("Unexpected test arguments.");
        var root = Directory.CreateTempSubdirectory("sdc-");
        try
        {
            LegacyContractFixture.Run();
            Console.WriteLine("PASS complete historical data contract preservation");
            DiscoveryFixture.Run(root.CreateSubdirectory("discovery").FullName);
            Console.WriteLine("PASS installation discovery and path protections");
            await new ProtocolFixture(root.CreateSubdirectory("wire").FullName).RunAsync();
            await SlotRaceFixture.RunAsync(root.CreateSubdirectory("races").FullName);
            Console.WriteLine("PASS competing publishers and out-of-order Export, Status, and Capabilities");
            await ControllerStorageFixture.RunAsync(root.CreateSubdirectory("controllers").FullName);
            Console.WriteLine("PASS controller identity, relocation, storage failure, and independent observers");
            await new RecoveryFixture(root.CreateSubdirectory("evidence").FullName).RunAsync();
            Console.WriteLine("PASS five recovery sources, interruption, lost replies, exact retries, and pending refresh");
            await ControllerRaceFixture.RunAsync(root.CreateSubdirectory("locks").FullName);
            Console.WriteLine("PASS process contention, termination, independent requests, and lock release");
        }
        finally { root.Delete(recursive: true); }
    }
}
