using System;
using System.Reflection;

namespace Sounding
{
    internal static class KeelUiProbe
    {
        internal static readonly Version Minimum = new Version(0, 9, 0);

        internal static Func<StartupGate>? Bind(Type? keel, out string reason) => Bind(keel, out reason, out _);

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

        private static PropertyInfo? Flag(Type type, string name)
        {
            var flag = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
            return flag?.PropertyType == typeof(bool) && flag.GetGetMethod() != null &&
                flag.GetIndexParameters().Length == 0 ? flag : null;
        }
    }
}
