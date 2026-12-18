// Sounding · Broad probe selection and coverage
//
// Purpose
//   Give each discovered mod one turn per round within the probe budget.
// Responsibilities
//   Freeze the arm-time candidates and report each group's actual coverage at cutoff.
// Threading and performance
//   Selection runs on manual Arm. Coverage reads the sealed counters once at Freeze.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;

namespace Sounding
{
    internal sealed class BroadPlan
    {
        internal const int Budget = FocusedSelection.Limit;
        private readonly int revision;
        private readonly bool limited;
        internal IReadOnlyList<MethodInfo> Selected { get; }
        private readonly (string? Guid, bool Shared, MethodInfo[] Methods)[] groups;

        /// <summary>Pins a catalog and selects at most one body per group in each round.</summary>
        /// <param name="catalog">The immutable discovery result available at manual arm.</param>
        /// <param name="budget">Maximum definitions to attempt, from zero through the supported cap.</param>
        /// <exception cref="ArgumentOutOfRangeException">The budget is outside the supported range.</exception>
        internal BroadPlan(MethodCatalog catalog, int budget = Budget)
        {
            if (budget < 0 || budget > Budget) throw new ArgumentOutOfRangeException(nameof(budget));
            revision = catalog.Revision;
            limited = catalog.Limited || catalog.Errors != 0;
            var byMod = catalog.Registrations.Concat(catalog.Entries.SelectMany(entry => entry.Aliases.Select(alias => alias.Guid)))
                .Distinct(StringComparer.Ordinal).ToDictionary(guid => (Guid: (string?)guid, Shared: false),
                    _ => new List<MethodIdentity>());
            var owners = catalog.Entries.ToDictionary(entry => entry, ModGuid);
            foreach (var body in catalog.Bodies)
            {
                string? guid = body.Ownership.Owner is CatalogEntry owner ? owners[owner] : null;
                var group = (guid, body.Ownership.Basis == OwnershipBasis.Shared);
                if (!byMod.TryGetValue(group, out var methods))
                    byMod.Add(group, methods = new List<MethodIdentity>());
                methods.Add(body.Identity);
            }

            groups = byMod.OrderBy(group => group.Key.Guid == null)
                .ThenBy(group => group.Key.Guid, StringComparer.Ordinal).ThenByDescending(group => group.Key.Shared)
                .Select(group => (group.Key.Guid, group.Key.Shared, group.Value
                    .OrderBy(method => method.ModuleId).ThenBy(method => method.Token)
                    .Select(method => (MethodInfo)method.Method).ToArray())).ToArray();

            var active = new Queue<MethodInfo[]>(groups.Select(group => group.Methods).Where(methods => methods.Length != 0));
            var selected = new List<MethodInfo>(budget);
            for (int round = 0; active.Count != 0 && selected.Count < budget; round++)
            {
                int count = active.Count;
                for (int turn = 0; turn < count && selected.Count < budget; turn++)
                {
                    var methods = active.Dequeue();
                    selected.Add(methods[round]);
                    if (round + 1 < methods.Length) active.Enqueue(methods);
                }
            }
            Selected = selected.AsReadOnly();
        }

        /// <summary>Uses a running registry identity when present, then ordinal order within equally supported aliases.</summary>
        private static string ModGuid(CatalogEntry entry) => entry.Aliases
            .OrderByDescending(alias => alias.Source == "BepInEx instance")
            .ThenByDescending(alias => alias.Running == true)
            .ThenBy(alias => alias.Guid, StringComparer.Ordinal).First().Guid;

        /// <summary>Returns an immutable report after probe admission has closed and all writes are sealed.</summary>
        /// <param name="run">The installation results, or null for an empty selection.</param>
        /// <returns>One row per group, retaining the status of every attempted definition.</returns>
        internal BroadCoverage Coverage(ProbeRun? run)
        {
            var attempted = new HashSet<MethodInfo>(Selected);
            var rows = Array.AsReadOnly(groups.Select(group => new BroadCoverageRow(group.Guid, group.Shared,
                group.Methods.Length, Array.AsReadOnly(group.Methods.Where(attempted.Contains).Select(method =>
                {
                    return run!.Installed.TryGetValue(method, out var counts)
                        ? (method, Failure: (string?)null, counts.Observed)
                        : (method, Failure: (string?)run.Failed[method], false);
                }).ToArray()))).ToArray());
            return new BroadCoverage(revision, limited, rows);
        }
    }

    /// <summary>Frozen coverage and the arm-time inventory it applies to.</summary>
    internal sealed class BroadCoverage
    {
        internal int Revision { get; }
        internal bool Limited { get; }
        internal IReadOnlyList<BroadCoverageRow> Rows { get; }

        /// <summary>Pairs the frozen rows with the catalog's revision and discovery completeness.</summary>
        internal BroadCoverage(int revision, bool limited, IReadOnlyList<BroadCoverageRow> rows)
        {
            Revision = revision;
            Limited = limited;
            Rows = rows;
        }
    }

    /// <summary>Separates the selection limit from installation and observed wrapper entries.</summary>
    internal sealed class BroadCoverageRow
    {
        internal string? Guid { get; }
        internal bool Shared { get; }
        internal int Eligible { get; }
        internal IReadOnlyList<(MethodInfo Method, string? Failure, bool Observed)> Selected { get; }
        internal int BudgetExcluded => Eligible - Selected.Count;
        internal int Failed => Selected.Count(method => method.Failure != null);
        internal int Instrumented => Selected.Count - Failed;
        internal int Observed => Selected.Count(method => method.Observed);
        internal int NoCalls => Instrumented - Observed;

        /// <summary>Retains the attempt results and the count of all eligible bodies in one group.</summary>
        internal BroadCoverageRow(string? guid, bool shared, int eligible,
            IReadOnlyList<(MethodInfo Method, string? Failure, bool Observed)> selected)
        {
            Guid = guid;
            Shared = shared;
            Eligible = eligible;
            Selected = selected;
        }
    }
}
