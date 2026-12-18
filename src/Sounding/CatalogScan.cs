// Sounding · Loaded mod discovery
//
// Purpose
//   Inventory public registration evidence and concrete code after Keel startup.
// Responsibilities
//   Inspect metadata without invoking entry points or attribute constructors.
//   Preserve partial results when a provider, assembly, type, or method is unavailable.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using BepInEx;
using BepInEx.Bootstrap;
using HarmonyLib;
using UnityEngine;

namespace Sounding
{
    internal sealed class CatalogScan
    {
        private const BindingFlags Declared = BindingFlags.Public | BindingFlags.NonPublic |
            BindingFlags.DeclaredOnly | BindingFlags.Instance;
        private readonly Dictionary<Type, HashSet<(string, string, bool?)>> entries = new Dictionary<Type, HashSet<(string, string, bool?)>>();
        private readonly HashSet<string> registrations = new HashSet<string>();
        private readonly Dictionary<(Guid, int), Body> bodies = new Dictionary<(Guid, int), Body>();
        private readonly HashSet<Assembly> modAssemblies = new HashSet<Assembly>();
        private readonly HashSet<Type> callbacks = new HashSet<Type>();
        private readonly Dictionary<string, bool?> running = new Dictionary<string, bool?>();
        private Func<string, bool>? isRunning;
        private Func<Assembly, string?>? sourceOf;
        private readonly Dictionary<Assembly, string?> published = new Dictionary<Assembly, string?>();
        private int remaining = 65536, errors, excluded;
        private bool limited;

        private sealed class Body
        {
            internal readonly MethodIdentity Identity;
            internal Discovery Sources;
            internal readonly List<(Discovery, string, MethodIdentity)> Patches = new List<(Discovery, string, MethodIdentity)>();
            internal readonly HashSet<(Discovery, string, (Guid, int))> Seen = new HashSet<(Discovery, string, (Guid, int))>();

            /// <summary>Starts an evidence set for a distinct method definition.</summary>
            internal Body(MethodIdentity identity) => Identity = identity;
        }

        /// <summary>Reads a bounded snapshot on the main thread at startup or on explicit rescan.</summary>
        /// <param name="keel">The public Keel API type used by the startup gate.</param>
        /// <param name="assemblies">Currently loaded assemblies, without loading files from disk.</param>
        /// <param name="revision">Increasing publication number in this enable cycle.</param>
        /// <returns>A partial inventory on metadata failures or limit exhaustion. Counts are then lower bounds.</returns>
        internal MethodCatalog Read(Type keel, IEnumerable<Assembly> assemblies, int revision = 1)
        {
            Try(() =>
            {
                var method = keel.GetMethod("IsRunning", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(string) }, null);
                if (method != null) isRunning = (Func<string, bool>)method.CreateDelegate(typeof(Func<string, bool>));
            });
            Try(() =>
            {
                var method = keel.GetMethod("SourceOf", BindingFlags.Public | BindingFlags.Static,
                    null, new[] { typeof(Assembly) }, null);
                if (method != null) sourceOf = (Func<Assembly, string?>)method.CreateDelegate(typeof(Func<Assembly, string>));
            });
            Try(() => Visit(Chainloader.PluginInfos, pair =>
            {
                registrations.Add(pair.Key);
                var type = pair.Value.Instance?.GetType();
                if (type != null) Entry(type, pair.Key, "BepInEx instance");
            }, 1024));
            Try(() => Visit(Harmony.GetAllPatchedMethods(), Target, 4096));
            Try(() => Visit(assemblies, Inspect, 1024));
            var incomplete = limited || errors != 0;
            var inventory = entries.Select(e => new CatalogEntry(e.Key, e.Value, Published(e.Key.Assembly))).ToArray();
            var owners = new OwnershipIndex(inventory, incomplete);
            var definitions = bodies.Values.Select(b => new CatalogBody(b.Identity, b.Sources, b.Patches,
                owners.Resolve(b.Identity, b.Patches), Published(b.Identity.Method.Module.Assembly))).ToArray();
            return new MethodCatalog(inventory, registrations, definitions, limited, errors, excluded, revision);
        }

        /// <summary>Queries each loaded image once. Keep only the published leaf, never a path or a substitute key.</summary>
        private string? Published(Assembly assembly)
        {
            if (published.TryGetValue(assembly, out var file)) return file;
            Try(() =>
            {
                var path = sourceOf?.Invoke(assembly);
                if (string.IsNullOrEmpty(path)) return;
                var leaf = path!.Substring(Math.Max(path.LastIndexOf('/'), path.LastIndexOf('\\')) + 1);
                if (leaf.Length != 0) file = leaf;
            });
            published.Add(assembly, file);
            return file;
        }

        /// <summary>Isolates an unreadable provider or element so independent evidence survives.</summary>
        private void Try(Action read)
        {
            try { read(); }
            catch (Exception) { errors++; }
        }

        /// <summary>Charges even duplicate and rejected inputs against a shared traversal allowance.</summary>
        private void Visit<T>(IEnumerable<T> items, Action<T> read, int count = int.MaxValue)
        {
            foreach (var item in items)
            {
                if (remaining == 0 || count-- == 0) { limited = true; break; }
                remaining--;
                Try(() => read(item));
            }
        }

        /// <summary>Records a GUID as evidence without equating a declaration with a running instance.</summary>
        private void Entry(Type type, string id, string source)
        {
            if (string.IsNullOrEmpty(id)) { errors++; return; }
            if (!entries.TryGetValue(type, out var aliases))
            {
                if (entries.Count == 1024) { limited = true; return; }
                entries.Add(type, aliases = new HashSet<(string, string, bool?)>());
                modAssemblies.Add(type.Assembly);
            }
            if (aliases.Count >= 32) { limited = true; return; }
            if (!running.TryGetValue(id, out bool? state))
            {
                Try(() => state = isRunning?.Invoke(id));
                running.Add(id, state);
            }
            aliases.Add((id, source, state));
        }

        /// <summary>Includes patch-only modules and finds declarations missing from the instance registry.</summary>
        private void Inspect(Assembly assembly)
        {
            if (!modAssemblies.Contains(assembly) && assembly != typeof(Plugin).Assembly &&
                !assembly.GetReferencedAssemblies().Any(a =>
                a.Name == "BepInEx" || a.Name == "AnchorChain")) return;
            Type?[] types;
            try { types = assembly.GetTypes(); }
            catch (ReflectionTypeLoadException ex) { types = ex.Types; errors++; }

            Visit(types, type =>
            {
                if (type == null || !type.IsClass || type.IsAbstract || type.ContainsGenericParameters) return;
                bool bep = typeof(BaseUnityPlugin).IsAssignableFrom(type);
                if (!bep && !type.IsVisible) return;
                if (!bep && type.GetInterface("AnchorChain.IAnchorChainMod") == null) return;
                Visit(type.CustomAttributes, attribute =>
                {
                    string? name = attribute.AttributeType.FullName;
                    if (name == "BepInEx.BepInPlugin" && bep)
                        Entry(type, (string)attribute.ConstructorArguments[0].Value!, "BepInEx declaration");
                    if (name == "AnchorChain.ACPlugin" && type.IsVisible &&
                        type.GetInterface("AnchorChain.IAnchorChainMod") != null)
                        Entry(type, (string)attribute.ConstructorArguments[0].Value!, "Anchor Chain declaration");
                });
            });
            if (modAssemblies.Contains(assembly))
                Visit(types, type => { if (type != null && !type.IsAbstract && !type.ContainsGenericParameters) InspectType(type); });
        }

        /// <summary>Walks concrete component hierarchies once and maps generated interface steps, including explicit implementations.</summary>
        private void InspectType(Type type)
        {
            if (typeof(MonoBehaviour).IsAssignableFrom(type))
            {
                for (var current = type; current != null && current != typeof(MonoBehaviour) &&
                    remaining != 0 && callbacks.Add(current); current = current.BaseType)
                {
                    Visit(current.GetMethods(Declared), method =>
                    {
                        if ((method.Name == "Update" || method.Name == "FixedUpdate" ||
                            method.Name == "LateUpdate" || method.Name == "OnGUI") &&
                            method.ReturnType == typeof(void) && method.GetParameters().Length == 0)
                            Add(method, Discovery.Unity);
                    });
                }
            }

            if (!type.IsDefined(typeof(CompilerGeneratedAttribute), false)) return;
            if (typeof(IEnumerator).IsAssignableFrom(type)) Step(type, typeof(IEnumerator), Discovery.Iterator);
            if (typeof(IAsyncStateMachine).IsAssignableFrom(type)) Step(type, typeof(IAsyncStateMachine), Discovery.Async);
        }

        /// <summary>Resolves the body that implements the state machine's MoveNext contract.</summary>
        private void Step(Type type, Type contract, Discovery source)
        {
            var map = type.GetInterfaceMap(contract);
            int index = Array.FindIndex(map.InterfaceMethods, m => m.Name == "MoveNext");
            Add(map.TargetMethods[index], source);
        }

        /// <summary>Reads registrations without executing patch factories or treating targets as mod callbacks.</summary>
        private void Target(MethodBase target)
        {
            var info = Harmony.GetPatchInfo(target);
            if (info == null) { errors++; return; }
            MethodIdentity? identity = null;
            Try(() => identity = new MethodIdentity(target));
            ReadPatches(info.Prefixes, Discovery.Prefix);
            ReadPatches(info.Postfixes, Discovery.Postfix);
            ReadPatches(info.Transpilers, Discovery.Transpiler);
            ReadPatches(info.Finalizers, Discovery.Finalizer);
            ReadPatches(info.ILManipulators, Discovery.ILManipulator);

            void ReadPatches(IEnumerable<Patch> patches, Discovery role)
            {
                Visit(patches, patch =>
                {
                    var method = patch.PatchMethod;
                    if (method == null) { errors++; return; }
                    modAssemblies.Add(method.Module.Assembly);
                    var body = Add(method, role);
                    if (body != null && identity != null && body.Seen.Add((role, patch.owner, identity.Key)))
                        body.Patches.Add((role, patch.owner, identity));
                });
            }
        }

        /// <summary>Unifies repeated discoveries while excluding definitions without a concrete managed body.</summary>
        private Body? Add(MethodInfo method, Discovery source)
        {
            if (method.ContainsGenericParameters || method.IsAbstract || method.GetMethodBody() == null)
            {
                excluded++;
                return null;
            }
            var identity = new MethodIdentity(method);
            if (!bodies.TryGetValue(identity.Key, out var body))
            {
                if (bodies.Count == 8192) { limited = true; return null; }
                bodies.Add(identity.Key, body = new Body(identity));
            }
            body.Sources |= source;
            return body;
        }
    }
}
