using System;
using System.Reflection;
using System.Runtime.InteropServices;
using SeapowerUI;

namespace Sounding
{
    internal static class Desktop
    {
        // The Windows player under Proton also exposes its desktop via user32.
        [DllImport("user32.dll")]
        private static extern int GetSystemMetrics(int metric);
        internal static int MonitorCount()
        {
            const int monitorCount = 80; // SM_CMONITORS
            try { return GetSystemMetrics(monitorCount); }
            catch (DllNotFoundException) { return 0; }
            catch (EntryPointNotFoundException) { return 0; }
        }
    }

    // Ask the loaded mods whether they remember this specific window. No hard
    // references, config edits, or per-frame pattern matching. Missing optional
    // APIs leave native placement available.
    internal sealed class PlacementOwners
    {
        private const BindingFlags Static = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;
        private readonly PropertyInfo? agi, memory;
        private readonly MethodInfo? match, pattern;
        internal bool PopOut { get; }

        internal PlacementOwners()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                var name = assembly.GetName().Name;
                if (name == "SeaPowerPopOut")
                {
                    PopOut = true;
                    var type = assembly.GetType("SeaPowerPopOut.SmartWindows.WindowMemory");
                    memory = type?.GetProperty("Active", Static);
                    pattern = type?.GetMethod("PatternOf", Static, null, new[] { typeof(Window) }, null);
                }
                if (name == "AlternativeGameInterface" || name == "SeaPower.AlternativeGameInterface")
                {
                    var type = assembly.GetType("AlternativeGameInterface.AlternativeGameInterfacePlugin");
                    agi = type?.GetProperty("Active", Static);
                    match = type?.GetMethod("MatchPattern", BindingFlags.NonPublic | BindingFlags.Instance, null,
                        new[] { typeof(object), typeof(string).MakeByRefType() }, null);
                }
            }
        }

        internal bool Manages(Window window)
        {
            try
            {
                if (agi?.GetValue(null) is object instance &&
                    match?.Invoke(instance, new object?[] { window, null }) is string) return true;
            }
            catch (TargetInvocationException) { }
            try
            {
                return memory?.GetValue(null) is true && pattern?.Invoke(null, new object[] { window }) is string;
            }
            catch (TargetInvocationException) { return false; }
        }
    }
}
