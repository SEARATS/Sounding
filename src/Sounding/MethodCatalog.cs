// Sounding · Startup method catalog
//
// Purpose
//   Retain loaded identities and registration evidence for later attribution.
// Responsibilities
//   Separate patch targets from eligible bodies and merge independent discoveries by key.
// Threading and performance
//   Each main-thread scan publishes read-only collections. No per-frame reflection.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Sounding
{
    [Flags]
    internal enum Discovery
    {
        Unity = 1, Iterator = 2, Async = 4, Prefix = 8, Postfix = 16,
        Transpiler = 32, Finalizer = 64, ILManipulator = 128
    }

    /// <summary>Identifies one definition in the loaded image, including a prepared image.</summary>
    internal sealed class MethodIdentity
    {
        /// <summary>Reads the actual module and method definition, rejecting tokenless wrappers.</summary>
        internal MethodIdentity(MethodBase method)
        {
            Method = method;
            ModuleId = method.Module.ModuleVersionId;
            Token = method.MetadataToken;
            if (ModuleId == Guid.Empty || (Token >> 24) != 6 || (Token & 0xffffff) == 0)
                throw new ArgumentException("Missing method definition.");
            DeclaringType = method.DeclaringType?.FullName ?? "<module>";
            Signature = method.ToString()!;
        }

        internal MethodBase Method { get; }
        internal Guid ModuleId { get; }
        internal int Token { get; }
        internal string DeclaringType { get; }
        internal string Signature { get; }
        internal (Guid, int) Key => (ModuleId, Token);
    }

    /// <summary>One eligible definition with all observed roles and distinct Harmony registrations.</summary>
    internal sealed class CatalogBody
    {
        internal MethodIdentity Identity { get; }
        internal Discovery Sources { get; }
        internal CatalogOwnership Ownership { get; }
        internal string? PublishedFile { get; }
        internal IReadOnlyList<(Discovery Role, string Owner, MethodIdentity Target)> Patches { get; }

        /// <summary>Freezes the builder's evidence before exposing this body.</summary>
        internal CatalogBody(MethodIdentity identity, Discovery sources,
            IEnumerable<(Discovery, string, MethodIdentity)> patches, CatalogOwnership ownership, string? publishedFile)
        {
            Identity = identity;
            Sources = sources;
            Ownership = ownership;
            PublishedFile = publishedFile;
            Patches = Array.AsReadOnly(patches.ToArray());
        }
    }

    /// <summary>One entry type can advertise several GUIDs. Running status applies to a GUID only.</summary>
    internal sealed class CatalogEntry
    {
        internal Type Type { get; }
        internal string? PublishedFile { get; }
        internal bool Registered => Aliases.Any(a => a.Source == "BepInEx instance");

        // Keel exposes its combined preparation and start duration only in a report for people.
        internal double? StartupMilliseconds => null;
        internal Guid ModuleId { get; }
        internal IReadOnlyList<(string Guid, string Source, bool? Running)> Aliases { get; }

        /// <summary>Retains declarations and instance evidence even when Keel cannot confirm startup.</summary>
        internal CatalogEntry(Type type, IEnumerable<(string, string, bool?)> aliases, string? publishedFile)
        {
            Type = type;
            PublishedFile = publishedFile;
            ModuleId = type.Module.ModuleVersionId;
            Aliases = Array.AsReadOnly(aliases.ToArray());
        }
    }

    internal sealed class MethodCatalog
    {
        internal int Revision { get; }
        internal DateTimeOffset ScannedUtc { get; }
        internal IReadOnlyList<CatalogEntry> Entries { get; }
        internal IReadOnlyList<string> Registrations { get; }
        internal IReadOnlyList<CatalogBody> Bodies { get; }
        internal bool Limited { get; }
        internal int Errors { get; }
        internal int Excluded { get; }

        /// <summary>Copies the scan results without publishing mutable builder state.</summary>
        internal MethodCatalog(IEnumerable<CatalogEntry> entries, IEnumerable<string> registrations,
            IEnumerable<CatalogBody> bodies, bool limited, int errors, int excluded, int revision)
        {
            Revision = revision;
            ScannedUtc = DateTimeOffset.UtcNow;
            Entries = Array.AsReadOnly(entries.ToArray());
            Registrations = Array.AsReadOnly(registrations.ToArray());
            Bodies = Array.AsReadOnly(bodies.ToArray());
            Limited = limited;
            Errors = errors;
            Excluded = excluded;
        }
    }
}
