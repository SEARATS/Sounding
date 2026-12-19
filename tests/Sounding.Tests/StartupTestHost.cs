// Sounding · Plugin host substitutes
//
// Purpose
//   Exercise startup and controls without loading the game or rendering a window.
// Responsibilities
//   Expose host state and counted operations so tests can detect extra lookups and retained registrations.

using System.Reflection;

namespace Sounding
{
    internal sealed class NativeWindows(BepInEx.Configuration.ConfigFile config, Action<ViewCommand, Guid> queue) : IDisposable
    {
        internal static NativeWindows? Last;
        internal Action<ViewCommand, Guid> Click => queue;
        internal bool Editing { get; set; }
        internal string? PaintedPhase => null;
        /// <summary>Supplies no review selection in the startup host.</summary>
        internal string? ReviewTarget(ViewCommand action) => null;
        /// <summary>Leaves the model unchanged because this host has no text editors.</summary>
        internal void ReadEdits(CapturePanel model, CaptureSession session) { }
        /// <summary>Records the latest host to receive a paint request.</summary>
        internal void Paint(CapturePanel model, CaptureSession session, CaptureView due) { _ = config; Last = this; }
        /// <summary>Leaves placement unchanged in the windowless host.</summary>
        internal void Reset() { }
        /// <summary>Simulates shutdown without native view resources.</summary>
        internal void Abandon() { }
        /// <summary>Clears the last painted host only if this instance still owns it.</summary>
        public void Dispose() { if (Last == this) Last = null; }
    }

    internal sealed class AppDomain
    {
        public static AppDomain CurrentDomain { get; } = new();
        public int Searches { get; private set; }
        public Type? KeelType { get; set; }

        /// <summary>Counts assembly searches and exposes only the configured Keel substitute.</summary>
        public TestAssembly[] GetAssemblies()
        {
            Searches++;
            return KeelType == null ? [] : [new TestAssembly(KeelType)];
        }
    }

    internal sealed class TestAssembly(Type type)
    {
        /// <summary>Advertises the assembly identity expected by plugin discovery.</summary>
        public AssemblyName GetName() => new("SeaPowerKeel");
        /// <summary>Resolves only the Keel entry type to the configured substitute.</summary>
        public Type? GetType(string name) => name == "SeaPowerKeel.Keel" ? type : null;
    }
}

namespace UnityEngine
{
    internal static class Time { public static float unscaledTime; public static int frameCount; }
    internal static class Screen
    {
        internal static int width => 1920;
        internal static int height => 1080;
    }
    internal static class QualitySettings { internal static int vSyncCount => 1; }

    internal static class Application
    {
        public static string unityVersion => "fixture";
        internal static string version => "fixture";
        internal static int targetFrameRate => 60;
        public static bool Focused = true;
        public static int FocusReads;
        public static bool isFocused
        {
            get
            {
                FocusReads++;
                return Focused;
            }
        }
    }

}

namespace UnityEngine.InputSystem
{
    internal enum Key { F1 = 1, A = 20, B, D = 23, E, M = 32, S = 38 }
    internal sealed class Keyboard
    {
        public static Keyboard current { get; } = new();
        public bool ShortcutHeld;
        public Keyboard ctrlKey => this;
        public Keyboard shiftKey => this;
        public Key HeldKey = Key.F1 + 7;
        private readonly Keyboard? inactive;
        /// <summary>Creates a separate inactive keyboard for unpressed input.</summary>
        public Keyboard() => inactive = new Keyboard(false);
        /// <summary>Terminates construction of the inactive keyboard without creating another fallback.</summary>
        private Keyboard(bool _) { }
        public Keyboard this[Key key] => key == HeldKey ? this : inactive!;
        public bool isPressed => ShortcutHeld;
    }
}

namespace SeaPower
{
    internal enum SceneIndex { MainMenu, Mission, ScenarioEditor, DynamicCampaign, LinearCampaign }
    internal sealed class SceneCreator
    {
        /// <summary>Simulates an absent scene creator without touching game state.</summary>
        public static bool InstanceExists(bool log) => false;
        public static SceneCreator Instance => throw new InvalidOperationException("Missing game context.");
        public bool IsLoadingDone => false;
        public bool _isLinearCampaign => false;
        public string? CurrentMissionName => null;
    }
}

namespace UnityEngine.SceneManagement
{
    internal static class SceneManager
    {
        internal static bool InMission;
        public static event Action<Scene, LoadSceneMode>? sceneLoaded;
        public static event Action<Scene>? sceneUnloaded;
        public static event Action<Scene, Scene>? activeSceneChanged;
        /// <summary>Uses the shared simulated mission flag for any scene name.</summary>
        public static Scene GetSceneByName(string name) => default;
        /// <summary>Uses the same simulated mission flag for any scene index.</summary>
        public static Scene GetSceneByBuildIndex(int index) => default;
        internal static bool Subscribed => sceneLoaded != null || sceneUnloaded != null || activeSceneChanged != null;
        /// <summary>Delivers the simulated scene transition to subscribed handlers.</summary>
        internal static void Switch(bool active)
        {
            InMission = active;
            if (active) sceneLoaded?.Invoke(default, default);
            else sceneUnloaded?.Invoke(default);
            activeSceneChanged?.Invoke(default, default);
        }
    }
    internal enum LoadSceneMode { Single, Additive }
    internal readonly struct Scene { public bool isLoaded => SceneManager.InMission; }
}

namespace SeapowerUI
{
    internal sealed class MissionEditorView
    {
        internal bool IsLoaded { get; set; }
    }

    internal sealed class WindowHostManager
    {
        /// <summary>Reports whether a window host has been assigned.</summary>
        internal static bool InstanceExists(bool create) => Instance.CurrentHost != null;
        internal static WindowHostManager Instance { get; } = new();
        internal WindowHostManager? CurrentHost { get; set; }
        internal object? AssociatedObject { get; set; }
    }
}

namespace SeapowerUI.ViewModels
{
    internal sealed class MenuSystemViewModel { }
}

namespace BepInEx
{
    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class BepInDependency : Attribute
    {
        /// <summary>Accepts a hard plugin dependency without participating in assembly loading.</summary>
        public BepInDependency(string guid, string minimumVersion) { }
    }

    [AttributeUsage(AttributeTargets.Class)]
    internal sealed class BepInPlugin : Attribute
    {
        /// <summary>Accepts plugin metadata without registering a loader component.</summary>
        public BepInPlugin(string guid, string name, string version) { }
    }

    internal static class Paths { internal static string BepInExRootPath { get; set; } = ""; }

    public class BaseUnityPlugin : UnityEngine.MonoBehaviour
    {
        internal Configuration.ConfigFile Config { get; } = new();
        internal TestLogger Logger { get; } = new();
    }

    internal sealed class TestLogger
    {
        internal readonly List<string> Warnings = new();
        /// <summary>Ignores routine startup messages in the test host.</summary>
        public void LogInfo(string message) { }
        /// <summary>Retains diagnostics so the fixture can detect repeated warnings.</summary>
        public void LogWarning(string message) => Warnings.Add(message);
    }
}

namespace BepInEx.Bootstrap
{
    internal static class Chainloader
    {
        public static readonly Dictionary<string, Registration> PluginInfos = new() { ["test.example"] = new() };
        internal sealed record Registration(BaseUnityPlugin? Instance = null);
    }
}

namespace BepInEx.Configuration
{
    internal sealed record ConfigDescription(string Description, object Range);
    internal sealed record AcceptableValueRange<T>(T Minimum, T Maximum);
    internal sealed class ConfigEntry<T>(T value)
    {
        public T Value { get; set; } = value;
    }
    internal sealed class ConfigFile
    {
        private readonly Dictionary<(string, string), object> entries = new();
        /// <summary>Returns a fresh entry with the declared default for a constrained setting.</summary>
        public ConfigEntry<T> Bind<T>(string section, string key, T value, ConfigDescription description) => new(value);
        /// <summary>Reuses entries by section and key to preserve test settings across binding calls.</summary>
        public ConfigEntry<T> Bind<T>(string section, string key, T value, string description)
        {
            if (!entries.TryGetValue((section, key), out var entry))
                entries[(section, key)] = entry = new ConfigEntry<T>(value);
            return (ConfigEntry<T>)entry;
        }
    }
}
