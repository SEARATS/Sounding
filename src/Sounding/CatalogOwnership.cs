// Sounding · Method ownership
//
// Purpose
//   Resolve code identity separately from evidence that a loader started an entry.
// Responsibilities
//   Corroborate Harmony identifiers within the loaded module and preserve competing claims.
// Threading and performance
//   Build once per scan. All unresolved bodies in a module can share its candidate list.

using System;
using System.Collections.Generic;
using System.Linq;

namespace Sounding
{
    internal enum OwnershipBasis { Unknown, Candidate, Shared, EntryType, PatchGuid, Assembly }

    /// <summary>Only resolved definitions have an owner. The basis distinguishes direct and inferred evidence.</summary>
    internal sealed class CatalogOwnership
    {
        internal OwnershipBasis Basis { get; }
        internal CatalogEntry? Owner { get; }
        internal IReadOnlyList<CatalogEntry> Candidates { get; }

        /// <summary>Retains either one conclusion or the available alternatives for inspection.</summary>
        internal CatalogOwnership(OwnershipBasis basis, CatalogEntry? owner = null,
            IReadOnlyList<CatalogEntry>? candidates = null)
        {
            Basis = basis;
            Owner = owner;
            Candidates = candidates ?? Array.Empty<CatalogEntry>();
        }
    }

    internal sealed class OwnershipIndex
    {
        private readonly Dictionary<Guid, IReadOnlyList<CatalogEntry>> modules = new Dictionary<Guid, IReadOnlyList<CatalogEntry>>();
        private readonly Dictionary<Type, CatalogEntry> types = new Dictionary<Type, CatalogEntry>();
        private readonly Dictionary<(Guid, string), CatalogEntry?> aliases = new Dictionary<(Guid, string), CatalogEntry?>();
        private readonly bool incomplete;

        /// <summary>Indexes distinct entry types and marks aliases claimed by multiple types as ambiguous.</summary>
        internal OwnershipIndex(IEnumerable<CatalogEntry> entries, bool incomplete)
        {
            this.incomplete = incomplete;
            foreach (var group in entries.GroupBy(e => e.ModuleId))
            {
                modules.Add(group.Key, Array.AsReadOnly(group.ToArray()));
                foreach (var entry in group)
                {
                    types.Add(entry.Type, entry);
                    foreach (var alias in entry.Aliases)
                    {
                        var key = (group.Key, alias.Guid);
                        aliases[key] = aliases.TryGetValue(key, out var prior) && prior != entry ? null : entry;
                    }
                }
            }
        }

        /// <summary>Checks all registrations of a single loaded definition before assigning its code owner.</summary>
        /// <param name="identity">The body itself, independent of any target or caller.</param>
        /// <param name="patches">All distinct roles, Harmony owner strings, and possible targets for this body.</param>
        /// <returns>Direct evidence, a single registered plugin inference, or unresolved module candidates.</returns>
        internal CatalogOwnership Resolve(MethodIdentity identity,
            IReadOnlyList<(Discovery Role, string Owner, MethodIdentity Target)> patches)
        {
            if (!modules.TryGetValue(identity.ModuleId, out var candidates))
                return new CatalogOwnership(OwnershipBasis.Unknown);

            var type = identity.Method.DeclaringType;
            CatalogEntry? exact = null;
            if (type != null) types.TryGetValue(type, out exact);
            var claim = exact;
            bool unmatched = false;
            foreach (var patch in patches)
            {
                if (!aliases.TryGetValue((identity.ModuleId, patch.Owner), out var entry))
                {
                    unmatched = true;
                    continue;
                }
                if (entry == null || (claim != null && claim != entry))
                    return new CatalogOwnership(OwnershipBasis.Shared, candidates: candidates);
                claim = entry;
            }

            // A custom Harmony ID alone cannot disprove the declaring type. A conflicting entry can.
            if (exact != null && (!incomplete || patches.Count == 0))
                return new CatalogOwnership(OwnershipBasis.EntryType, exact);
            if (!incomplete && !unmatched && claim != null)
                return new CatalogOwnership(OwnershipBasis.PatchGuid, claim);
            if (!incomplete && patches.Count == 0 && candidates.Count == 1 && candidates[0].Registered)
                return new CatalogOwnership(OwnershipBasis.Assembly, candidates[0]);
            return new CatalogOwnership(OwnershipBasis.Candidate, candidates: candidates);
        }
    }
}
