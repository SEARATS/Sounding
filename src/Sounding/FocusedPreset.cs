// Sounding · Focused next-run preset
//
// Purpose
//   Save a bounded subset of one mod's effective method definitions for a fresh process.
// Responsibilities
//   Resolve only exact keys, show selection differences, and pin the installed subset.
// Threading and performance
//   Disk access occurs at startup. Catalog matching occurs on publication, outside sampling.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;

namespace Sounding
{
    internal sealed class FocusedPreset
    {
        private const int MaximumBytes = 256 * 1024;
        private readonly string mod;
        private readonly WholeModBatch? batch;
        private readonly ((Guid Module, int Token) Key, string Type, string Signature)[] keys;

        /// <summary>Checks bounded identifiers before keeping a copy of the requested definitions.</summary>
        private FocusedPreset(string mod, WholeModBatch? batch,
            ((Guid Module, int Token) Key, string Type, string Signature)[] keys)
        {
            _ = new FocusedSelection(mod, 1, false, batch, keys.Select(key => key.Key).ToArray(),
                Array.Empty<(Guid, int)>(), Array.Empty<(Guid, int)>());
            if (keys.Any(key => string.IsNullOrEmpty(key.Type) || string.IsNullOrEmpty(key.Signature)))
                throw new InvalidDataException("Missing focused method description.");
            this.mod = mod;
            this.batch = batch;
            this.keys = keys;
        }

        /// <summary>Lists only eligible bodies with a resolved owner that advertises the requested GUID.</summary>
        private static IEnumerable<MethodIdentity> Eligible(MethodCatalog catalog, string mod) => catalog.Bodies
            .Where(body => body.Ownership.Owner?.Aliases.Any(alias => alias.Guid == mod) == true)
            .Select(body => body.Identity).OrderBy(method => method.ModuleId).ThenBy(method => method.Token);

        /// <summary>Lists effective module IDs, tokens, and descriptions for choosing the next-run subset.</summary>
        internal static void List(MethodCatalog catalog, string mod, Action<string> log)
        {
            if (!FocusedSelection.ValidMod(mod)) throw new InvalidDataException("Enter a valid mod GUID.");
            var methods = Eligible(catalog, mod).ToArray();
            log($"Focused candidates for {mod}: {methods.Length} eligible bodies.");
            foreach (var method in methods)
                log($"Focused candidate {method.ModuleId:D} {method.Token:x8} {method.DeclaringType}::{method.Signature}");
        }

        /// <summary>Validates every configured token against the current catalog before saving a new selection.</summary>
        /// <param name="catalog">The loaded catalog, including effective module and ownership evidence.</param>
        /// <param name="mod">The exact owner GUID.</param>
        /// <param name="module">The effective module ID chosen from the list of candidates.</param>
        /// <param name="tokens">A comma-separated list of eight-digit hexadecimal MethodDef tokens.</param>
        /// <returns>The validated next-run preset.</returns>
        internal static FocusedPreset Create(MethodCatalog catalog, string mod, Guid module, string tokens)
        {
            if (tokens.Length > FocusedSelection.Limit * 10)
                throw new InvalidDataException("Too many focused method keys.");
            var eligible = Eligible(catalog, mod).Where(method => method.ModuleId == module)
                .ToDictionary(method => method.Token);
            var selected = tokens.Split(',').Select(value =>
            {
                string token = value.Trim();
                if (token.Length != 8 || !int.TryParse(token, NumberStyles.HexNumber, CultureInfo.InvariantCulture,
                    out int row) || !eligible.TryGetValue(row, out var method))
                    throw new InvalidDataException("A focused method key is missing from the chosen mod and module.");
                return (method.Key, method.DeclaringType, method.Signature);
            }).ToArray();
            return new FocusedPreset(mod, null, selected);
        }

        /// <summary>Chooses one contiguous slice of the stable effective-key order for the exact owner GUID.</summary>
        internal static FocusedPreset CreateBatch(MethodCatalog catalog, string mod, int number)
        {
            if (!FocusedSelection.ValidMod(mod)) throw new InvalidDataException("Enter a valid mod GUID.");
            var eligible = Eligible(catalog, mod).ToArray();
            var batch = new WholeModBatch(number, eligible.Length, catalog.Limited || catalog.Errors != 0);
            var keys = eligible.Skip(batch.Offset).Take(batch.Size)
                .Select(method => (method.Key, method.DeclaringType, method.Signature)).ToArray();
            return new FocusedPreset(mod, batch, keys);
        }

        /// <summary>Reads the known schema without opening a method or module from disk.</summary>
        internal static FocusedPreset Load(string path)
        {
            using var file = File.OpenRead(path);
            if (file.Length > MaximumBytes) throw new InvalidDataException("Focused preset is too large.");
            using var document = JsonDocument.Parse(file);
            var root = document.RootElement;
            string? schema = root.GetProperty("schema_version").GetString();
            if (schema != "1.0" && schema != "1.1")
                throw new InvalidDataException("Unsupported focused preset schema.");
            var methods = root.GetProperty("methods");
            if (methods.GetArrayLength() > FocusedSelection.Limit)
                throw new InvalidDataException("Too many focused method keys.");
            WholeModBatch? batch = schema == "1.1" ? WholeModBatch.Read(root.GetProperty("whole_mod_batch")) : (WholeModBatch?)null;
            Guid module = batch.HasValue ? Guid.Empty : root.GetProperty("module_mvid").GetGuid();
            return new FocusedPreset(root.GetProperty("mod_guid").GetString()!, batch,
                methods.EnumerateArray().Select(method =>
                    (batch.HasValue ? FocusedSelection.Key(method) : (module, method.GetProperty("token").GetInt32()),
                        method.GetProperty("type").GetString()!, method.GetProperty("signature").GetString()!)).ToArray());
        }

        /// <summary>Publishes the complete preset, preserving unsupported files and failed writes.</summary>
        internal void Save(string path)
        {
            if (File.Exists(path)) _ = Load(path);
            string staged = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                using (var file = new FileStream(staged, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    using var json = new Utf8JsonWriter(file, new JsonWriterOptions { Indented = true });
                    json.WriteStartObject();
                    json.WriteString("schema_version", batch.HasValue ? "1.1" : "1.0");
                    json.WriteString("mod_guid", mod);
                    if (batch is { } slice) slice.Write(json);
                    else json.WriteString("module_mvid", keys[0].Key.Module);
                    json.WriteStartArray("methods");
                    foreach (var key in keys)
                    {
                        json.WriteStartObject();
                        if (batch.HasValue) json.WriteString("module_mvid", key.Key.Module);
                        json.WriteNumber("token", key.Key.Token);
                        json.WriteString("type", key.Type);
                        json.WriteString("signature", key.Signature);
                        json.WriteEndObject();
                    }
                    json.WriteEndArray();
                    json.WriteEndObject();
                    json.Flush();
                    if (file.Length > MaximumBytes) throw new InvalidDataException("Focused preset is too large.");
                    file.Flush(true);
                }
                if (File.Exists(path)) File.Replace(staged, path, null);
                else File.Move(staged, path);
            }
            finally { File.Delete(staged); }
        }

        /// <summary>Previews exact matches and stale selections in the new catalog without remapping tokens.</summary>
        internal MethodInfo[] Match(MethodCatalog catalog, Action<string>? log)
        {
            var eligible = Eligible(catalog, mod).ToArray();
            var byKey = eligible.ToDictionary(method => method.Key);
            var matched = new List<MethodInfo>(keys.Length);
            foreach (var key in keys)
            {
                var (module, token) = key.Key;
                if (byKey.TryGetValue(key.Key, out var method) && method.DeclaringType == key.Type &&
                    method.Signature == key.Signature)
                {
                    matched.Add((MethodInfo)method.Method);
                    log?.Invoke($"Focused matched {module:D} {token:x8} {key.Type}::{key.Signature}");
                    continue;
                }
                log?.Invoke($"Focused stale {module:D} {token:x8} {key.Type}::{key.Signature}");
                foreach (var candidate in eligible.Where(c => c.DeclaringType == key.Type && c.Signature == key.Signature))
                    log?.Invoke($"Focused current candidate {candidate.ModuleId:D} {candidate.Token:x8} {candidate.DeclaringType}::{candidate.Signature}");
            }
            string modules = string.Join(", ", eligible.Select(method => method.ModuleId.ToString("D")).Distinct());
            string saved = batch is { } slice ? DescribeBatch(slice) : $"saved module {keys[0].Key.Module:D}";
            log?.Invoke($"Focused preview {mod}: {saved}, current modules [{modules}], " +
                $"{matched.Count} matched, {keys.Length - matched.Count} stale, catalog {catalog.Revision}.");
            return matched.ToArray();
        }

        /// <summary>Records the installed and failed subsets from the pinned plan after Arm completes.</summary>
        internal FocusedSelection Evidence(MethodCatalog catalog, MethodInfo[] targets, ProbeRun? run) =>
            new FocusedSelection(mod, catalog.Revision, catalog.Limited || catalog.Errors != 0, batch,
                keys.Select(key => key.Key).ToArray(),
                targets.Where(method => run!.Installed.ContainsKey(method)).Select(KeyOf).ToArray(),
                targets.Where(method => run!.Failed.ContainsKey(method)).Select(KeyOf).ToArray());

        /// <summary>Reports the saved plan size separately from the number of current matches.</summary>
        private static string DescribeBatch(WholeModBatch batch) =>
            $"whole-mod batch {batch.Number}/{batch.Count} ({batch.Size} of {(batch.Limited ? "at least " : "")}{batch.Eligible} eligible)";

        /// <summary>Reads the effective key of an attempted method.</summary>
        private static (Guid, int) KeyOf(MethodInfo method) => (method.Module.ModuleVersionId, method.MetadataToken);
    }
}
