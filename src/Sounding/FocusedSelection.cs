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
    internal sealed class FocusedSelection
    {
        internal const int Limit = 256;
        private readonly string mod;
        private readonly Guid module;
        private readonly int revision;
        private readonly bool limited;
        private readonly int[] requested, installed, failed;

        /// <summary>Copies the installation results and checks that only requested definitions were attempted.</summary>
        internal FocusedSelection(string mod, Guid module, int revision, bool limited,
            int[] requested, int[] installed, int[] failed)
        {
            var attempted = installed.Concat(failed).ToArray();
            if (!ValidMod(mod) || module == Guid.Empty || revision < 1 ||
                requested.Length == 0 || requested.Length > Limit ||
                requested.Any(token => !ValidToken(token)) || requested.Distinct().Count() != requested.Length ||
                attempted.Distinct().Count() != attempted.Length || attempted.Except(requested).Any())
                throw new InvalidDataException("Invalid focused probe selection.");
            this.mod = mod;
            this.module = module;
            this.revision = revision;
            this.limited = limited;
            this.requested = (int[])requested.Clone();
            this.installed = (int[])installed.Clone();
            this.failed = (int[])failed.Clone();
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

        /// <summary>Checks the optional selection against the capture's preset and manifest version.</summary>
        internal static void Validate(JsonElement root)
        {
            string? preset = root.GetProperty("preset").GetString();
            bool hasSelection = root.TryGetProperty("focused_selection", out var value);
            if (preset == "baseline" && !hasSelection) return;
            if (preset != "focused" || !hasSelection ||
                !Version.TryParse(root.GetProperty("schema_version").GetString(), out var version) || version.Minor < 1)
                throw new InvalidDataException("Invalid recording preset.");
            _ = new FocusedSelection(value.GetProperty("mod_guid").GetString()!,
                value.GetProperty("module_mvid").GetGuid(), value.GetProperty("catalog_revision").GetInt32(),
                value.GetProperty("catalog_limited").GetBoolean(), Tokens(value, "requested_tokens"),
                Tokens(value, "installed_tokens"), Tokens(value, "failed_tokens"));
        }

        /// <summary>Writes the immutable arm-time evidence for either a checkpoint or a final.</summary>
        internal void Write(Utf8JsonWriter json)
        {
            json.WriteStartObject("focused_selection");
            json.WriteString("mod_guid", mod);
            json.WriteString("module_mvid", module);
            json.WriteNumber("catalog_revision", revision);
            json.WriteBoolean("catalog_limited", limited);
            WriteTokens("requested_tokens", requested);
            WriteTokens("installed_tokens", installed);
            WriteTokens("failed_tokens", failed);
            json.WriteEndObject();

            void WriteTokens(string name, int[] tokens)
            {
                json.WriteStartArray(name);
                foreach (int token in tokens) json.WriteNumberValue(token);
                json.WriteEndArray();
            }
        }
    }
}
