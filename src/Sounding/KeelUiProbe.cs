// Sounding · Keel UI compatibility
//
// Purpose
//   Read startup and input ownership without a compile-time Keel reference.
// Responsibilities
//   Check the minimum version and public snapshot shape before exposing a deferred state reader.

using System;
using System.Reflection;

namespace Sounding
{
    internal static class KeelUiProbe
    {
        internal static readonly Version Minimum = new Version(0, 9, 0);

        /// <summary>Binds the public state reader when the caller needs only a compatibility diagnostic.</summary>
        /// <param name="keel">Loaded Keel entry type, or null if absent.</param>
        /// <param name="reason">Empty on success, otherwise the failed compatibility check.</param>
        /// <returns>A deferred reader, or null for a missing or incompatible API.</returns>
        /// <remarks>Reflection and invocation errors propagate. Treat a failed read as unavailable input.</remarks>
        internal static Func<StartupGate>? Bind(Type? keel, out string reason) => Bind(keel, out reason, out _);

        /// <summary>Validates Keel metadata and prepares a reader for the current enable cycle.</summary>
        /// <param name="keel">Loaded Keel entry type, or null if absent.</param>
        /// <param name="reason">Empty on success, otherwise the failed compatibility check.</param>
        /// <param name="versionText">Loaded version on success, otherwise an empty string.</param>
        /// <returns>A delegate that checks report ownership before readiness, or null on incompatibility.</returns>
        /// <remarks>
        /// Read on the main thread after Keel updates. A null snapshot yields Unreadable.
        /// Reflection and invocation errors propagate to the plugin, which deactivates the session.
        /// </remarks>
        internal static Func<StartupGate>? Bind(Type? keel, out string reason, out string versionText)
        {
            versionText = "";
            reason = "Keel was not found";
            if (keel == null) return null;

            const BindingFlags api = BindingFlags.Public | BindingFlags.Static;
            var version = keel.GetField("Version", api);
            reason = "Keel.Version is missing or malformed";
            if (version?.FieldType != typeof(string) || !(version.GetValue(null) is string text) ||
                !Version.TryParse(text, out var loaded) || loaded.Build < 0 || loaded.ToString() != text)
                return null;
            reason = $"Keel {loaded} is too old";
            if (loaded < Minimum) return null;

            reason = $"Keel {loaded} lacks a compatible public GetUiState() API";
            MethodInfo? read = keel.GetMethod("GetUiState", api, binder: null, types: Type.EmptyTypes, modifiers: null);
            if (read == null || read.ContainsGenericParameters) return null;
            PropertyInfo? startup = Flag(read.ReturnType, "StartupComplete");
            PropertyInfo? report = Flag(read.ReturnType, "ReportOpen");
            if (startup == null || report == null) return null;

            reason = "";
            versionText = text;
            return () =>
            {
                object? state = read.Invoke(null, null);
                if (state == null) return StartupGate.Unreadable;
                if (report.GetValue(state) is true) return StartupGate.ReportOwnsInput;
                return startup.GetValue(state) is true ? StartupGate.Ready : StartupGate.WaitingForStartup;
            };
        }

        /// <summary>Requires a public, readable, non-indexed Boolean property on the snapshot.</summary>
        private static PropertyInfo? Flag(Type type, string name)
        {
            var flag = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return flag?.PropertyType == typeof(bool) && flag.GetGetMethod() != null &&
                flag.GetIndexParameters().Length == 0 ? flag : null;
        }
    }
}
