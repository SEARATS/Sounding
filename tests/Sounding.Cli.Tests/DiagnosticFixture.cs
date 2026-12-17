// Sounding · Installation diagnostics fixtures
//
// Purpose
//   Check installation and runtime evidence with no retail files or player process.
// Responsibilities
//   Exercise component metadata, configuration, storage, session protection,
//   observer traffic, privacy, and version comparisons across a simulated restart.
// Design references
//   Sections 41, 42, and 147.

using System.Reflection;
using System.Reflection.Emit;
using System.Text.Json.Nodes;
using Sounding.Client;
using static Sounding.Client.Tests.Fixture;
using Host = Sounding.Cli.Program;

namespace Sounding.Cli.Tests;

internal sealed partial class LiveFixture
{
    /// <summary>Builds isolated assemblies that can be read as metadata without loading any game code.</summary>
    private static void Component(string directory, string name, string version, bool api = false)
    {
        Directory.CreateDirectory(directory);
        var assembly = new PersistedAssemblyBuilder(new AssemblyName(name) { Version = Version.Parse(version) }, typeof(object).Assembly);
        var module = assembly.DefineDynamicModule(name);
        if (api)
        {
            var state = module.DefineType("SeaPowerKeel.State", TypeAttributes.Public);
            foreach (var key in new[] { "StartupComplete", "ReportOpen" })
            {
                var property = state.DefineProperty(key, PropertyAttributes.None, typeof(bool), null);
                var getter = state.DefineMethod("get_" + key, MethodAttributes.Public | MethodAttributes.SpecialName, typeof(bool), null);
                getter.GetILGenerator().Emit(OpCodes.Ldc_I4_0);
                getter.GetILGenerator().Emit(OpCodes.Ret);
                property.SetGetMethod(getter);
            }
            state.CreateType();
            var keel = module.DefineType("SeaPowerKeel.Keel", TypeAttributes.Public);
            var field = keel.DefineField("Version", typeof(string), FieldAttributes.Public | FieldAttributes.Static | FieldAttributes.Literal);
            field.SetConstant(version);
            var method = keel.DefineMethod("GetUiState", MethodAttributes.Public | MethodAttributes.Static, state, null);
            method.GetILGenerator().Emit(OpCodes.Ldnull);
            method.GetILGenerator().Emit(OpCodes.Ret);
            keel.CreateType();
        }
        string file = Path.Combine(directory, name + ".dll");
        using var stream = File.Create(file);
        assembly.Save(stream);
    }

    /// <summary>Inventories names, last-write times, and exact bytes to detect even transient observer changes to directories.</summary>
    private string[] Inventory() => Directory.EnumerateFileSystemEntries(game.GameDirectory, "*", SearchOption.AllDirectories)
        .Order().Select(file => file + File.GetLastWriteTimeUtc(file).Ticks +
            (File.Exists(file) ? Convert.ToHexString(File.ReadAllBytes(file)) : "")).ToArray();

    /// <summary>Requires explicit findings with actionable failures and explained skips.</summary>
    private static void Finding(JsonObject report, string check, string status)
    {
        var findings = report["checks"]!.AsArray();
        Check(findings.Any(x => x!["check"]!.ToString() == check && x["status"]!.ToString() == status) &&
            findings.All(x => x!["message"] != null && (x["status"]!.ToString() != "FAIL" || x["guidance"] != null)),
            $"Expected {status} {check}. {findings}");
    }

    /// <summary>Checks client-only use, the shortcut, and one progressively populated installation.</summary>
    internal static async Task DiagnosticsAsync()
    {
        var root = Directory.CreateTempSubdirectory("PRIVATE ");
        try
        {
            using var output = new StringWriter();
            int calls = 0;
            var commands = LiveCommands.Create(() => { calls++; return Installation.Open(Path.Combine(root.FullName, "missing")); });
            Check(await Host.RunAsync(["--version"], commands, TextReader.Null, output, TextWriter.Null, false, default) == 0 &&
                output.ToString().Trim() == ControlClient.Version && calls == 0, "Shortcut inspected the game.");
            output.GetStringBuilder().Clear();
            Check(await Host.RunAsync(["version", "--verbose", "--json"], commands, TextReader.Null, output, TextWriter.Null,
                false, default) == 0 && output.ToString().Contains("client_only") && !output.ToString().Contains("PRIVATE"),
                "Offline client information missing or unsafe.");
            var fixture = new LiveFixture(Game(root.FullName));
            await fixture.DiagnoseAsync();
            CustomLibrary(root.FullName);
            Console.WriteLine("PASS component metadata, configuration, storage, numbering, protection, live versions, and restart");
        }
        finally { root.Delete(true); }
    }

    /// <summary>Reproduces the custom-library startup failure when only the primary library contains Keel.</summary>
    private static void CustomLibrary(string steam)
    {
        string library = Path.Combine(steam, "Custom Library");
        string apps = Path.Combine(library, "steamapps");
        const string item = "workshop/content/1286220/3835527459";
        Game(Path.Combine(apps, "common", "Sea Power"));
        var primary = Directory.CreateDirectory(Path.Combine(steam, "steamapps")).FullName;
        File.WriteAllText(Path.Combine(primary, "libraryfolders.vdf"),
            $$""" "libraryfolders" { "1" { "path" "{{library.Replace("\\", "\\\\")}}" "apps" { "1286220" "1" } } } """);
        File.WriteAllText(Path.Combine(apps, "appmanifest_1286220.acf"),
            """ "AppState" { "appid" "1286220" "installdir" "Sea Power" } """);
        Component(Path.Combine(primary, item), "SeaPowerKeel", "0.9.0", true);
        Component(Path.Combine(primary, item), "Sounding", ControlClient.Version);
        var scan = new InstallationScan(Installation.Discover(steam), true);
        scan.Run(true);
        Check(scan.Keel == null && scan.Copies == 0, "Attributed an unrelated library to this game.");
        Component(Path.Combine(apps, item), "SeaPowerKeel", "0.9.0", true);
        var local = new InstallationScan(Installation.Discover(steam), true);
        local.Run(true);
        Check(local.Keel?.KeelApi == true && local.Copies == 0, "Missed Keel in the selected library.");
    }

    /// <summary>Checks failed, ambiguous, and compatible installations before exercising observer-only diagnostics.</summary>
    private async Task DiagnoseAsync()
    {
        string loader = Path.Combine(game.GameDirectory, "BepInEx");
        string core = Path.Combine(loader, "core");
        string plugins = Path.Combine(loader, "plugins");
        string config = Path.Combine(Directory.CreateDirectory(Path.Combine(loader, "config")).FullName, "dev.sewerlabs.sounding.cfg");
        string data = Path.Combine(loader, "Sounding");
        string counter = Path.Combine(data, "state.json");
        string installed = ControlClient.Version;
        Finding(await Run("doctor", 13, "dependency_error"), "sounding", "FAIL");
        Component(core, "BepInEx", "6.0.0");
        Component(core, "0Harmony", "2.9.0");
        Component(plugins, "SeaPowerKeel.Stub", "1.0.0");
        Component(plugins, "SeaPowerKeel", "0.8.9", true);
        Component(plugins, "Sounding", installed);
        var old = await Run("doctor", 13, "dependency_error");
        Finding(old, "bepinex", "FAIL");
        Finding(old, "keel", "FAIL");
        Component(core, "BepInEx", "5.4.23");
        Component(plugins, "SeaPowerKeel", "0.9.0");
        Finding(await Run("doctor", 13, "dependency_error"), "keel", "FAIL");
        Component(plugins, "SeaPowerKeel", "0.9.0", true);
        string duplicate = Path.Combine(plugins, "copy");
        Component(duplicate, "Sounding", installed);
        Finding(await Run("doctor", 13, "dependency_error"), "sounding", "FAIL");
        Directory.Delete(duplicate, true);
        File.WriteAllText(config, "[ExternalControl]\nEnabled = false\n[Controls]\nArmFunctionKey=8\nPanelFunctionKey=8");
        var closed = await Run("doctor --verbose");
        Finding(closed, "configuration", "WARN");
        Finding(closed, "saved_control", "INFO");
        Finding(closed, "write_access", "SKIP");
        Check(closed["source"]!.ToString() == "installed_package" && closed["running"] == null, "Closed game marked live.");
        await Run("doctor --live", 1, "session_unavailable");
        File.WriteAllText(config, "[ExternalControl]\nPollIntervalMs=1");
        Finding(await Run("doctor", 1, "invalid_parameters"), "configuration", "FAIL");
        File.WriteAllText(config, "[ExternalControl]\nEnabled=false");
        var full = new InstallationScan(game, false) { Space = _ => 0 };
        full.Run(true);
        Check(full.Failure == "disk_full", "Full recording volume.");
        var longPath = new InstallationScan(Installation.Open(game.GameDirectory, @"S:\" + new string('a', 180)), false);
        longPath.Run(true);
        Check(longPath.Failure == "path_budget_exceeded", "Skipped player path budget.");
        File.WriteAllText(counter, "broken");
        Finding(await Run("doctor", 1, "session_allocation_unavailable"), "numbering", "FAIL");
        File.WriteAllText(counter + ".bak", """{"schema_version":"1.0","last_session_number":147}""");
        File.WriteAllText(counter, """{"schema_version":"1.0","last_session_number":142}""");
        var reconciled = await Run("doctor --verbose");
        Finding(reconciled, "numbering", "WARN");
        Check(reconciled["details"]!["next_session_number"]!.GetValue<int>() == 148, "Ignored higher backup.");
        string wrong = Directory.CreateDirectory(Path.Combine(data, "captures")).FullName;
        var casing = new InstallationScan(game, false);
        casing.Run(true);
        Check(casing.Checks.Any(c => c.Check == "storage" && c.Status == "FAIL"), "Ignored case mismatch.");
        Directory.Delete(wrong);
        var captures = Directory.CreateDirectory(Path.Combine(data, "Captures"));
        if (!OperatingSystem.IsWindows())
        {
            var mode = File.GetUnixFileMode(captures.FullName);
            File.SetUnixFileMode(captures.FullName, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            try { Finding(await Run("doctor", 16, "permission_denied"), "storage", "FAIL"); }
            finally { File.SetUnixFileMode(captures.FullName, mode); }
        }
        var state = Snapshot(session, 1, capture: capture, controller: controller, state: "armed");
        state["session_name"] = "PRIVATE";
        state["capabilities"]!["game_version"] = "/home/PRIVATE";
        state["launch_override"] = "enable";
        Set(state);
        File.WriteAllText(slot, "preserve");
        var pending = Directory.CreateDirectory(Path.Combine(game.ClientDirectory, "Controllers", controller.ToString(), "Pending"));
        File.WriteAllText(Path.Combine(pending.FullName, "pending.json"), "preserve");
        File.WriteAllText(Path.Combine(captures.FullName, "recording"), "preserve");
        var before = Inventory();
        var stale = await Run("doctor --verbose");
        Finding(stale, "override", "INFO");
        Finding(stale, "slot", "WARN");
        Finding(stale, "pending", "WARN");
        Check(stale["last_known"] != null && stale["running"] == null, "Stale running evidence.");
        await Run("version --verbose", json: false);
        await Run("doctor", json: false);
        Check(game.BytesWritten == 0 && Inventory().SequenceEqual(before), "Default diagnostics modified evidence.");
        using var output = new StringWriter();
        Check(await Host.RunAsync(["doctor", "--live", "--json"], LiveCommands.Create(() => game), TextReader.Null,
            output, TextWriter.Null, false, default) == 4 && output.ToString().Contains("request_slot_busy") &&
            Inventory().SequenceEqual(before), "Live query replaced a blocked request.");
        File.Delete(slot);
        await CompareVersionsAsync(state, plugins);
    }

    /// <summary>Distinguishes damaged snapshots, startup, a compatible update, and a new responsive session.</summary>
    private async Task CompareVersionsAsync(JsonObject state, string plugins)
    {
        foreach (var field in new[] { "controller_guid", "pending_operation" })
        {
            var broken = state.DeepClone().AsObject();
            broken[field] = field == "controller_guid" ? null : new JsonObject();
            Set(broken);
            var before = Inventory();
            await Run("doctor", 1, "invalid_session_data");
            Check(Inventory().SequenceEqual(before), "Damaged handshake changed.");
        }
        state["ready"] = false;
        Set(state);
        await Run("version --live", 1, "startup_in_progress");
        state["external_control_enabled"] = false;
        state["launch_override"] = "conflict";
        Set(state);
        Finding(await Run("doctor --live", 1, "external_control_disabled"), "override", "WARN");
        state = Snapshot(session, 1);
        state["schema_version"] = "2.0";
        Set(state);
        await Run("version --live", 1, "protocol_incompatible");
        state["schema_version"] = "1.1";
        Set(state);
        var current = await Run("version --live");
        Finding(current, "protocol", "WARN");
        Check(current["running"]!["sounding"]!.ToString() == ControlClient.Version && current["last_known"] == null,
            "Missing fresh version.");
        const string update = "0.2.99.1";
        Component(plugins, "Sounding", update);
        Finding(await Run("version --live"), "plugin_version", "WARN");
        var restarted = Snapshot(Guid.NewGuid(), 1);
        restarted["sounding_version"] = update;
        Set(restarted);
        var latest = await Run("doctor --live --verbose");
        Check(latest["running"]!["sounding"]!.ToString() == update &&
            latest["checks"]!.AsArray().All(x => x!["check"]!.ToString() != "plugin_version"), "Reported an obsolete update.");
        await Run("version --live --verbose", json: false);
        Check(queries == 4, "Unexpected observer count.");
    }
}
