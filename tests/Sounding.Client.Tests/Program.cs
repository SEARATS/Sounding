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
    private static async Task Main(string[] args)
    {
        if (args is ["--verify-retail", var steam, var game])
        {
            await RetailFixture.RunAsync(steam, game);
            return;
        }
        if (args.Length != 0) throw new ArgumentException("Unexpected test arguments.");
        var root = Directory.CreateTempSubdirectory("sdc-");
        try
        {
            DiscoveryFixture.Run(root.CreateSubdirectory("discovery").FullName);
            Console.WriteLine("PASS installation discovery and path protections");
            await new ProtocolFixture(root.CreateSubdirectory("wire").FullName).RunAsync();
            await SlotRaceFixture.RunAsync(root.CreateSubdirectory("races").FullName);
            Console.WriteLine("PASS competing publishers and out-of-order Export, Status, and Capabilities");
        }
        finally { root.Delete(recursive: true); }
    }
}
