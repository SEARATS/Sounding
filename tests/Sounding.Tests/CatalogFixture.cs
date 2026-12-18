// Sounding · Catalog fixtures
//
// Purpose
//   Catch mistaken entry merges, discarded patch targets, and token-only method keys.
// Responsibilities
//   Drive the retail scanner with inert loader records and real CLR method definitions.

using System.Collections;
using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using Sounding;

namespace UnityEngine
{
    public class MonoBehaviour { }
}

namespace AnchorChain
{
    public interface IAnchorChainMod
    {
        /// <summary>Represents the mod startup contract. Discovery must never call it.</summary>
        void TriggerEntryPoint();
    }

    public sealed class ACPlugin(string id) : Attribute
    {
        public string Id { get; } = id;
    }
}

namespace HarmonyLib
{
    internal sealed record Patch(string owner, MethodInfo PatchMethod);
    internal sealed class Patches
    {
        internal IEnumerable<string> Owners => Prefixes.Concat(Postfixes).Concat(Transpilers)
            .Concat(Finalizers).Concat(ILManipulators).Select(p => p.owner).Distinct();
        internal Patch[] Prefixes = [], Postfixes = [], Transpilers = [], Finalizers = [], ILManipulators = [];
    }

    internal sealed partial class Harmony
    {
        internal static readonly Dictionary<MethodBase, Patches> Targets = new();
        internal static int Reads;

        /// <summary>Counts registry scans independently of the Keel startup lookup.</summary>
        internal static IEnumerable<MethodBase> GetAllPatchedMethods()
        {
            Reads++;
            return Targets.Keys;
        }

        /// <summary>Supplies the exact registrations for one original.</summary>
        internal static Patches? GetPatchInfo(MethodBase target) => Targets.GetValueOrDefault(target);
    }
}

[BepInPlugin("fixture.bep", "Dual", "1.0")]
[AnchorChain.ACPlugin("fixture.anchor")]
public sealed class DualEntry : BaseUnityPlugin, AnchorChain.IAnchorChainMod
{
    /// <summary>Throws if the scanner accidentally starts this mod.</summary>
    void AnchorChain.IAnchorChainMod.TriggerEntryPoint() => throw new InvalidOperationException();
    /// <summary>Also appears in the synthetic patch registry.</summary>
    public void Update() { }
    /// <summary>Exercises the fixed tick.</summary>
    private void FixedUpdate() { }
    /// <summary>Exercises late dispatch.</summary>
    private void LateUpdate() { }
    /// <summary>Exercises GUI dispatch.</summary>
    private void OnGUI() { }
    /// <summary>Must be excluded as a parameterized overload.</summary>
    private void Update(int arg) { }
    /// <summary>Must be excluded as static.</summary>
    private static void OnGUI<T>() { }
    /// <summary>Provides a real iterator state machine.</summary>
    public IEnumerator Yield() { yield return null; }
    /// <summary>Provides a real async state machine.</summary>
    public async Task Wait() => await Task.Yield();
}

[AnchorChain.ACPlugin("fixture.only")]
public sealed class PatchOnly : AnchorChain.IAnchorChainMod
{
    /// <summary>Models a mod with no component.</summary>
    public void TriggerEntryPoint() { }
    /// <summary>Serves as a single patch body for both targets.</summary>
    public static bool Filter(ref int input) => input != 0;
    /// <summary>Must not become eligible through a callback name alone.</summary>
    public void Update() { }
    /// <summary>Open definitions have no concrete invocation.</summary>
    public static void Generic<T>() { }
}

internal static class CatalogFixture
{
    /// <summary>Reports GUID evidence independently of instance or attribute discovery.</summary>
    public static bool IsRunning(string id) => id == "fixture.only";

    /// <summary>Creates an isolated loaded module whose first method has a predictable definition token.</summary>
    private static MethodInfo Emit(string name)
    {
        var assembly = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName(name), AssemblyBuilderAccess.Run);
        var type = assembly.DefineDynamicModule(name).DefineType("Same");
        var method = type.DefineMethod("Patch", MethodAttributes.Public | MethodAttributes.Static, typeof(void), Type.EmptyTypes);
        method.GetILGenerator().Emit(OpCodes.Ret);
        return type.CreateType()!.GetMethod("Patch")!;
    }

    /// <summary>Checks every role, alias, key, target, exclusion, and bounded traversal with independent reflection oracles.</summary>
    internal static void Run()
    {
        OwnershipFixture.Run();
        RevisionFixture.Run();
        var dual = typeof(DualEntry);
        var first = dual.GetMethod("Yield")!;
        var second = dual.GetMethod("Wait")!;
        var patch = typeof(PatchOnly).GetMethod("Filter")!;
        var a = Emit("Left");
        var b = Emit("Right");
        var shared = new Patch("fixture.only", patch);
        Chainloader.PluginInfos.Add("fixture.bep", new(new DualEntry()));
        Harmony.Targets[first] = new Patches
        {
            Prefixes = [shared, shared, new("a", a), new("b", b)],
            Postfixes = [new("dual", dual.GetMethod("Update")!)],
            Transpilers = [new("open", typeof(PatchOnly).GetMethod("Generic")!)],
            Finalizers = [new("a", a)], ILManipulators = [new("b", b)]
        };
        Harmony.Targets[second] = new Patches { Transpilers = [shared] };
        try
        {
            var catalog = new CatalogScan().Read(typeof(CatalogFixture), [dual.Assembly]);
            var entries = catalog.Entries;
            var aliases = entries.Single(e => e.Type == dual).Aliases;
            Check(aliases.Count == 3 && aliases.Contains(("fixture.bep", "BepInEx instance", false)) &&
                aliases.Contains(("fixture.anchor", "Anchor Chain declaration", false)) &&
                entries.Single(e => e.Type == typeof(PatchOnly)).Aliases.Single() == ("fixture.only", "Anchor Chain declaration", true) &&
                catalog.Registrations.Contains("test.example"), "Entry evidence");
            CatalogBody Find(MethodInfo m) => catalog.Bodies.Single(body =>
                body.Identity.Key == (m.Module.ModuleVersionId, m.MetadataToken));
            var body = Find(patch);
            Check(body.Identity.DeclaringType == typeof(PatchOnly).FullName &&
                body.Identity.Signature == "Boolean Filter(Int32 ByRef)" && body.Patches.Count == 2 &&
                body.Patches.Any(p => p.Owner == "fixture.only" && p.Role == Discovery.Prefix && p.Target.Method == first) &&
                body.Patches.Any(p => p.Role == Discovery.Transpiler && p.Target.Method == second), "Patch identity or edges");
            Check(a.MetadataToken == b.MetadataToken && a.Module.ModuleVersionId != b.Module.ModuleVersionId &&
                Find(a).Sources == (Discovery.Prefix | Discovery.Finalizer) &&
                Find(b).Sources == (Discovery.Prefix | Discovery.ILManipulator), "Token collision");
            Check(catalog.Bodies.Count(m => m.Identity.Method.DeclaringType == dual) == 4 &&
                Find(dual.GetMethod("Update")!).Sources == (Discovery.Unity | Discovery.Postfix) &&
                catalog.Bodies.Count(m => m.Identity.Method.DeclaringType == typeof(PatchOnly)) == 1, "Callback eligibility");
            foreach (var method in new[] { first, second })
            {
                var step = method.GetCustomAttribute<StateMachineAttribute>()!.StateMachineType;
                Check(catalog.Bodies.Single(m => m.Identity.Method.DeclaringType == step).Sources ==
                    (method == first ? Discovery.Iterator : Discovery.Async), "Generated step");
            }
            Check(!catalog.Limited && catalog.Errors == 0 && catalog.Excluded == 1, "Unexpected gaps");
            Harmony.Targets[first].Prefixes = [new("missing", null!), shared];
            var partial = new CatalogScan().Read(typeof(object), [dual.Assembly]);
            Check(partial.Errors == 1 && partial.Bodies.Single(m => m.Identity.Method == patch).Patches.Count == 2 &&
                partial.Entries.All(e => e.Aliases.All(alias => alias.Running == null)), "Partial provider");
            int visits = 0;
            IEnumerable<Assembly> Endless()
            {
                while (++visits <= 1026) yield return typeof(object).Assembly;
            }
            var capped = new CatalogScan().Read(typeof(object), Endless());
            Check(capped.Limited && visits == 1025, "Unbounded input");
            Console.WriteLine($"PASS catalog {entries.Count} entries, 4 callbacks, 2 steps, 2 targets, " +
                $"same token {a.MetadataToken:x8} in two modules, {visits} reads including limit sentinel");
        }
        finally
        {
            Chainloader.PluginInfos.Remove("fixture.bep");
            Harmony.Targets.Clear();
        }
    }

    /// <summary>Reports the failed catalog invariant.</summary>
    private static void Check(bool ok, string message)
    {
        if (!ok) throw new InvalidOperationException(message);
    }
}
