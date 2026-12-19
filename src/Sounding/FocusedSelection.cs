// Sounding · Focused selection evidence
//
// Purpose
//   Keep the requested and installed method keys with a focused recording.
// Responsibilities
//   Share the bounded wire representation between the recorder and readers.

using System;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Sounding
{
    /// <summary>Identifies a one-based slice of an ordered whole-mod plan at preset creation.</summary>
    internal readonly struct WholeModBatch
    {
        internal int Number { get; }
        internal int Eligible { get; }
        internal bool Limited { get; }
        internal int Count => (Eligible - 1) / FocusedSelection.Limit + 1;
        internal int Offset => (Number - 1) * FocusedSelection.Limit;
        internal int Size => Math.Min(FocusedSelection.Limit, Eligible - Offset);

        /// <summary>Checks the batch number before calculating its offset and length.</summary>
        internal WholeModBatch(int number, int eligible, bool limited)
        {
            Number = number;
            Eligible = eligible;
            Limited = limited;
            if (eligible < 1 || number < 1 || number > Count)
                throw new InvalidDataException("The whole-mod batch does not exist.");
        }

        /// <summary>Reads the saved plan coordinates and its catalog completeness flag.</summary>
        internal static WholeModBatch Read(JsonElement parent) => new WholeModBatch(
            parent.GetProperty("number").GetInt32(), parent.GetProperty("eligible_methods").GetInt32(),
            parent.GetProperty("catalog_limited").GetBoolean());

        /// <summary>Writes the plan coordinates used when this batch was chosen.</summary>
        internal void Write(Utf8JsonWriter json)
        {
            json.WriteStartObject("whole_mod_batch");
            json.WriteNumber("number", Number);
            json.WriteNumber("eligible_methods", Eligible);
            json.WriteBoolean("catalog_limited", Limited);
            json.WriteEndObject();
        }
    }

    internal sealed class FocusedSelection
    {
        internal const int Limit = 256;
        private readonly string mod;
        private readonly Guid module;
        private readonly int revision;
        private readonly bool limited;
        private readonly (Guid Module, int Token)[] requested, installed, failed;
        private readonly WholeModBatch? batch;
        internal string Schema => batch.HasValue ? "2.2" : "2.1";

        /// <summary>Copies the installation results and checks that only requested definitions were attempted.</summary>
        internal FocusedSelection(string mod, int revision, bool limited, WholeModBatch? batch,
            (Guid Module, int Token)[] requested, (Guid Module, int Token)[] installed,
            (Guid Module, int Token)[] failed)
        {
            var attempted = installed.Concat(failed).ToArray();
            if (!ValidMod(mod) || revision < 1 ||
                requested.Length == 0 || requested.Length > Limit ||
                requested.Any(key => key.Module == Guid.Empty || !ValidToken(key.Token)) ||
                requested.Distinct().Count() != requested.Length ||
                attempted.Distinct().Count() != attempted.Length || attempted.Except(requested).Any())
                throw new InvalidDataException("Invalid focused probe selection.");
            if (batch is { } slice)
            {
                if (requested.Length != slice.Size ||
                    !requested.SequenceEqual(requested.OrderBy(key => key.Module).ThenBy(key => key.Token)) ||
                    !installed.SequenceEqual(requested.Intersect(installed)) ||
                    !failed.SequenceEqual(requested.Intersect(failed)))
                    throw new InvalidDataException("Invalid whole-mod batch size or order.");
            }
            else if (requested.Any(key => key.Module != requested[0].Module))
                throw new InvalidDataException("Expected an explicit selection from a single module.");

            this.mod = mod;
            module = requested[0].Module;
            this.revision = revision;
            this.limited = limited;
            this.batch = batch;
            this.requested = requested.ToArray();
            this.installed = installed.ToArray();
            this.failed = failed.ToArray();
        }

        /// <summary>Checks a portable BepInEx or Keel identifier before persisting it.</summary>
        internal static bool ValidMod(string? value) => value != null && value.Length > 0 && value.Length <= 256 &&
            value.All(c => char.IsLetterOrDigit(c) || c == '.' || c == '_' || c == '-');

        /// <summary>Checks that the token names a nonzero MethodDef row.</summary>
        internal static bool ValidToken(int token) => (token >> 24) == 6 && (token & 0xffffff) != 0;

        /// <summary>Reads one bounded token array from a preset or manifest.</summary>
        internal static int[] Tokens(JsonElement parent, string name)
        {
            var values = parent.GetProperty(name);
            if (values.GetArrayLength() > Limit) throw new InvalidDataException("Too many focused method keys.");
            return values.EnumerateArray().Select(value => value.GetInt32()).ToArray();
        }

        /// <summary>Reads an effective module and MethodDef pair from a batch record.</summary>
        internal static (Guid Module, int Token) Key(JsonElement method) =>
            (method.GetProperty("module_mvid").GetGuid(), method.GetProperty("token").GetInt32());

        /// <summary>Reads a bounded batch key array without guessing module identity.</summary>
        private static (Guid, int)[] Keys(JsonElement parent, string name)
        {
            var values = parent.GetProperty(name);
            if (values.GetArrayLength() > Limit) throw new InvalidDataException("Too many focused method keys.");
            return values.EnumerateArray().Select(Key).ToArray();
        }

        /// <summary>Checks the optional selection against the capture's preset and manifest version.</summary>
        internal static void Validate(JsonElement root)
        {
            string? preset = root.GetProperty("preset").GetString();
            bool hasSelection = root.TryGetProperty("focused_selection", out var value);
            if (preset == "baseline" && !hasSelection) return;
            if (preset != "focused" || !hasSelection ||
                !Version.TryParse(root.GetProperty("schema_version").GetString(), out var version) || version.Minor < 1)
                throw new InvalidDataException("Invalid recording preset.");
            var mod = value.GetProperty("mod_guid").GetString()!;
            int revision = value.GetProperty("catalog_revision").GetInt32();
            bool limited = value.GetProperty("catalog_limited").GetBoolean();
            if (value.TryGetProperty("whole_mod_batch", out var batch))
            {
                if (version.Minor < 2 || value.TryGetProperty("module_mvid", out _) ||
                    value.TryGetProperty("requested_tokens", out _) || value.TryGetProperty("installed_tokens", out _) ||
                    value.TryGetProperty("failed_tokens", out _))
                    throw new InvalidDataException("Invalid whole-mod batch schema.");
                _ = new FocusedSelection(mod, revision, limited, WholeModBatch.Read(batch),
                    Keys(value, "requested_methods"), Keys(value, "installed_methods"), Keys(value, "failed_methods"));
                return;
            }
            var module = value.GetProperty("module_mvid").GetGuid();
            _ = new FocusedSelection(mod, revision, limited, null, ReadTokens("requested_tokens"),
                ReadTokens("installed_tokens"), ReadTokens("failed_tokens"));

            (Guid, int)[] ReadTokens(string name) => Tokens(value, name).Select(token => (module, token)).ToArray();
        }

        /// <summary>Writes the immutable arm-time evidence for either a checkpoint or a final.</summary>
        internal void Write(Utf8JsonWriter json)
        {
            json.WriteStartObject("focused_selection");
            json.WriteString("mod_guid", mod);
            json.WriteNumber("catalog_revision", revision);
            json.WriteBoolean("catalog_limited", limited);
            if (batch is { } slice)
            {
                slice.Write(json);
                WriteKeys("requested_methods", requested);
                WriteKeys("installed_methods", installed);
                WriteKeys("failed_methods", failed);
            }
            else
            {
                json.WriteString("module_mvid", module);
                WriteKeys("requested_tokens", requested);
                WriteKeys("installed_tokens", installed);
                WriteKeys("failed_tokens", failed);
            }
            json.WriteEndObject();

            void WriteKeys(string name, (Guid Module, int Token)[] keys)
            {
                json.WriteStartArray(name);
                foreach (var key in keys)
                    if (batch.HasValue)
                    {
                        json.WriteStartObject();
                        json.WriteString("module_mvid", key.Module);
                        json.WriteNumber("token", key.Token);
                        json.WriteEndObject();
                    }
                    else json.WriteNumberValue(key.Token);
                json.WriteEndArray();
            }
        }
    }
}
