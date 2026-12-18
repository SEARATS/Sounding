// Sounding · Offline Harmony dispatch
//
// Purpose
//   Exercise the actual hook methods without loading Unity or detouring the test runner.
// Responsibilities
//   Simulate registry changes, partial installs, failed detachment, and repeated finalizers.
//   The retail fixture checks the generated wrapper and peer ordering independently.

using System.Reflection;
using Sounding;

namespace HarmonyLib;

internal enum HarmonyPatchType { All }
internal static class Priority { internal const int First = 800, Last = 0; }
internal sealed class HarmonyMethod(MethodInfo method)
{
    internal readonly MethodInfo Method = method;
    internal int priority;
}

internal sealed partial class Harmony(string owner)
{
    internal delegate void Before(out ProbeCall state);
    internal delegate void After(ref ProbeCall state, Exception? error);
    internal static readonly Dictionary<MethodBase, (Before Enter, After Exit)> Wrappers = new();
    internal static MethodBase? FailPatch, FailDetach;
    internal static int Installs, Detaches;

    /// <summary>Registers the prefix before a possible failure and binds strongly typed callbacks on success.</summary>
    internal void Patch(MethodBase method, HarmonyMethod prefix, HarmonyMethod finalizer)
    {
        if (prefix.priority != Priority.First || finalizer.priority != Priority.Last)
            throw new InvalidOperationException("Unexpected hook priorities.");
        Installs++;
        if (!Targets.TryGetValue(method, out var info)) Targets[method] = info = new Patches();
        info.Prefixes = [.. info.Prefixes, new Patch(owner, prefix.Method)];
        if (method == FailPatch) throw new InvalidOperationException("Partial installation.");
        info.Finalizers = [.. info.Finalizers, new Patch(owner, finalizer.Method)];
        Wrappers.Add(method, (prefix.Method.CreateDelegate<Before>(), finalizer.Method.CreateDelegate<After>()));
    }

    /// <summary>Keeps an incomplete wrapper reachable until the next cleanup attempt.</summary>
    internal void Unpatch(MethodBase method, HarmonyPatchType type, string id)
    {
        if (type != HarmonyPatchType.All || id != owner) throw new InvalidOperationException("Wrong owner.");
        Detaches++;
        if (method == FailDetach)
        {
            FailDetach = null;
            throw new IOException("Detach failed.");
        }
        var info = Targets[method];
        info.Prefixes = info.Prefixes.Where(p => p.owner != id).ToArray();
        info.Finalizers = info.Finalizers.Where(p => p.owner != id).ToArray();
        Wrappers.Remove(method);
        if (!info.Owners.Any()) Targets.Remove(method);
    }
}
