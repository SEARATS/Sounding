// Sounding · Loader ownership fixtures
//
// Purpose
//   Fail on false attribution, missing alternatives, or startup time inferred from report text.
// Responsibilities
//   Combine real loaded modules with synthetic public API results and patch registrations.

using System.Reflection;
using System.Reflection.Emit;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Sounding;

[BepInPlugin("fixture.inactive", "Library", "1.0")]
internal sealed class LibraryEntry : BaseUnityPlugin { }

internal static class OwnershipFixture
{
    private static int queries, reports;

    /// <summary>Models a running patch-only entry and a GUID shared by two loaded images.</summary>
    public static bool IsRunning(string guid) => guid is "fixture.only" or "fixture.prepared";

    /// <summary>Gives two loaded images the same published source without touching disk.</summary>
    public static string? SourceOf(Assembly assembly)
    {
        queries++;
        return assembly.IsDynamic ? @"private\original\Distributed.dll" : null;
    }

    /// <summary>Detects any attempt to derive numeric startup evidence from prose.</summary>
    public static string GetReport()
    {
        reports++;
        return "started in 45 ms";
    }

    /// <summary>Creates an independently loaded image containing an entry and a separate component.</summary>
    private static BaseUnityPlugin Image()
    {
        var name = new AssemblyName("Starter") { Version = new Version(1, 0, 0) };
        var assembly = AssemblyBuilder.DefineDynamicAssembly(name, AssemblyBuilderAccess.Run);
        var module = assembly.DefineDynamicModule("Starter");
        var helper = module.DefineType("Component", TypeAttributes.Public, typeof(UnityEngine.MonoBehaviour));
        helper.DefineMethod("Update", MethodAttributes.Public, typeof(void), Type.EmptyTypes)
            .GetILGenerator().Emit(OpCodes.Ret);
        helper.CreateType();
        var type = module.DefineType("Entry", TypeAttributes.Public, typeof(BaseUnityPlugin));
        type.DefineMethod("Hook", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes)
            .GetILGenerator().Emit(OpCodes.Ret);
        type.SetCustomAttribute(new CustomAttributeBuilder(typeof(BepInPlugin).GetConstructors().Single(),
            ["fixture.prepared", "Starter", "1.0"]));
        return (BaseUnityPlugin)Activator.CreateInstance(type.CreateType()!)!;
    }

    /// <summary>Provides one helper claimed by two distinct plugins.</summary>
    public static void Shared() { }

    /// <summary>Provides a helper corroborated by both aliases of one plugin.</summary>
    public static void Local() { }

    /// <summary>Checks type, GUID, and module confidence, including negative controls for untrusted hints.</summary>
    internal static void Run()
    {
        var left = Image();
        var right = Image();
        var dual = typeof(DualEntry);
        var filter = typeof(PatchOnly).GetMethod("Filter")!;
        var local = typeof(OwnershipFixture).GetMethod(nameof(Local))!;
        var shared = typeof(OwnershipFixture).GetMethod(nameof(Shared))!;
        var target = dual.GetMethod("Yield")!;
        var foreign = typeof(string).GetMethod(nameof(string.IsNullOrEmpty))!;
        Assembly[] images = [dual.Assembly, left.GetType().Assembly, right.GetType().Assembly];
        Chainloader.PluginInfos.Add("fixture.bep", new(new DualEntry()));
        Chainloader.PluginInfos.Add("fixture.prepared", new(left));
        var patches = new Patches
        {
            Prefixes = [new("fixture.only", filter), new("fixture.anchor", local),
                new("fixture.only", shared), new("fixture.only", foreign)],
            Postfixes = [new("fixture.bep", local), new("fixture.bep", shared)],
            // The inert BepInEx stubs live in the test assembly. A patch makes the second image discoverable.
            Transpilers = [new("fixture.prepared", right.GetType().GetMethod("Hook")!)]
        };
        Harmony.Targets[target] = patches;
        try
        {
            queries = reports = 0;
            var catalog = new CatalogScan().Read(typeof(OwnershipFixture), images);
            CatalogEntry Entry(Type t) => catalog.Entries.Single(e => e.Type == t);
            CatalogOwnership Owner(MethodInfo m) => catalog.Bodies.Single(b => b.Identity.Method == m).Ownership;
            Check(!catalog.Limited && catalog.Errors == 0 && queries == 4 && reports == 0 &&
                catalog.Entries.All(e => e.StartupMilliseconds == null), $"Source or timing ({queries} reads, {catalog.Errors} errors)");
            Check(Entry(dual).Registered && Entry(dual).Aliases.Count == 3 &&
                Entry(dual).Aliases.All(a => a.Running == false) &&
                !Entry(typeof(LibraryEntry)).Registered && Entry(typeof(LibraryEntry)).Aliases.Single().Running == false &&
                !Entry(typeof(PatchOnly)).Registered && Entry(typeof(PatchOnly)).Aliases.Single().Running == true,
                "Registration, declaration, and GUID status");
            Check(Owner(dual.GetMethod("FixedUpdate", BindingFlags.Instance | BindingFlags.NonPublic)!).Owner == Entry(dual) &&
                Owner(filter).Basis == OwnershipBasis.EntryType && Owner(filter).Owner == Entry(typeof(PatchOnly)) &&
                Owner(local).Basis == OwnershipBasis.PatchGuid && Owner(local).Owner == Entry(dual), "Direct evidence");
            Check(Owner(shared).Basis == OwnershipBasis.Shared && Owner(shared).Owner == null &&
                Owner(shared).Candidates.Contains(Entry(dual)) && Owner(shared).Candidates.Contains(Entry(typeof(PatchOnly))) &&
                Owner(foreign).Basis == OwnershipBasis.Unknown && Owner(foreign).Owner == null, "Shared or foreign body");
            var step = target.GetCustomAttribute<System.Runtime.CompilerServices.IteratorStateMachineAttribute>()!.StateMachineType;
            Check(catalog.Bodies.Single(b => b.Identity.Method.DeclaringType == step).Ownership.Basis ==
                OwnershipBasis.Candidate, "Generated body in a multi-plugin module");
            var pair = catalog.Bodies.Where(b => b.PublishedFile == "Distributed.dll" && b.Sources == Discovery.Unity).ToArray();
            Check(pair.Length == 2 && pair[0].Identity.Token == pair[1].Identity.Token &&
                pair[0].Identity.ModuleId != pair[1].Identity.ModuleId &&
                pair.Single(b => b.Ownership.Basis == OwnershipBasis.Assembly).Ownership.Owner == Entry(left.GetType()) &&
                pair.Single(b => b.Ownership.Basis == OwnershipBasis.Candidate).Ownership.Candidates.Single() == Entry(right.GetType()) &&
                Entry(right.GetType()).PublishedFile == "Distributed.dll", "Prepared image identity");

            Array.Reverse(patches.Prefixes);
            (patches.Prefixes, patches.Postfixes) = (patches.Postfixes, patches.Prefixes);
            var reversed = new CatalogScan().Read(typeof(object), images.Reverse());
            Check(reversed.Bodies.Single(b => b.Identity.Method == shared).Ownership.Basis == OwnershipBasis.Shared &&
                reversed.Bodies.Single(b => b.Identity.Method == local).Ownership.Owner?.Type == dual &&
                reversed.Entries.All(e => e.PublishedFile == null), "Order or missing optional APIs");
            patches.Finalizers = [new("fixture.bep", filter), new("custom", local)];
            var conflict = new CatalogScan().Read(typeof(object), images);
            Check(conflict.Bodies.Single(b => b.Identity.Method == filter).Ownership.Basis == OwnershipBasis.Shared &&
                conflict.Bodies.Single(b => b.Identity.Method == local).Ownership.Owner == null,
                "Contradictory entry type or unverifiable co-owner");
            Chainloader.PluginInfos.Add("fixture.anchor", new(new LibraryEntry()));
            patches.Finalizers = [];
            var collision = new CatalogScan().Read(typeof(object), images);
            Check(collision.Bodies.Single(b => b.Identity.Method == local).Ownership.Basis == OwnershipBasis.Shared,
                "Duplicate alias within one image");
            Chainloader.PluginInfos.Remove("fixture.anchor");
            patches.Finalizers = [new("unavailable", null!)];
            var partial = new CatalogScan().Read(typeof(object), images);
            Check(partial.Errors == 1 && partial.Bodies.Single(b => b.Identity.Method == local).Ownership.Owner == null &&
                partial.Bodies.All(b => b.Ownership.Basis != OwnershipBasis.Assembly), "Incomplete inventory");
            Console.WriteLine("PASS ownership, dual aliases, shared and foreign helpers, two prepared images, " +
                "4 source reads, zero report reads, and unavailable startup milliseconds");
        }
        finally
        {
            Harmony.Targets.Remove(target);
            Chainloader.PluginInfos.Remove("fixture.anchor");
            Chainloader.PluginInfos.Remove("fixture.bep");
            Chainloader.PluginInfos.Remove("fixture.prepared");
        }
    }

    /// <summary>Names the evidence rule violated by the scanner.</summary>
    private static void Check(bool condition, string rule)
    {
        if (!condition) throw new InvalidOperationException(rule);
    }
}
