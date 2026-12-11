using System;
using System.Reflection;

namespace Sounding
{
    internal static class KeelUiProbe
    {
        internal static Func<StartupGate>? Bind(Type? keel)
        {
            MethodInfo? read = keel?.GetMethod("GetUiState", BindingFlags.Public | BindingFlags.Static,
                binder: null, types: Type.EmptyTypes, modifiers: null);
            if (read == null)
                return null;

            PropertyInfo? startup = read.ReturnType.GetProperty("StartupComplete");
            PropertyInfo? report = read.ReturnType.GetProperty("ReportOpen");
            if (startup?.PropertyType != typeof(bool) || report?.PropertyType != typeof(bool) ||
                startup.GetMethod?.IsStatic != false || report.GetMethod?.IsStatic != false)
            {
                return () => StartupGate.Unreadable;
            }

            return () =>
            {
                try
                {
                    object? state = read.Invoke(null, null);
                    if (state == null)
                        return StartupGate.Unreadable;
                    if (report.GetValue(state) is true)
                        return StartupGate.ReportOwnsInput;
                    return startup.GetValue(state) is true ? StartupGate.Ready : StartupGate.WaitingForStartup;
                }
                catch (TargetInvocationException)
                {
                    return StartupGate.Unreadable;
                }
            };
        }
    }
}
