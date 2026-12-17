// Sounding · Installation inventory
//
// Purpose
//   Distinguish local component files from the versions observed in a live player.
// Responsibilities
//   Inspect recognized locations, check dependencies, and exclude local paths and
//   unrelated metadata from shareable results. Never load installed assemblies.
// Design references
//   Sections 02, 41, 42, 89, and 147.

using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Sounding.Client;

namespace Sounding.Cli;

internal sealed record Finding(string Check, string Status, string Message, string? Guidance);

internal sealed partial class InstallationScan(Installation game, bool verbose)
{
    private string Root => game.GameDirectory;
    private string Loader => Path.Combine(Root, "BepInEx");
    private string? Apps => Directory.GetParent(Root)?.Parent?.FullName;
    internal readonly List<Finding> Checks = [];
    internal string? Failure { get; private set; }
    internal NativeError? Native { get; private set; }
    internal ComponentMetadata? Plugin, Keel, BepInEx, Harmony;
    internal int Copies;
    internal string? ScriptsHash, Proton;
    internal bool? Saved;
    internal long? Next, FreeBytes;
    private string? playerPath = game.ProtonGameDirectory;

    /// <summary>Records one safe finding and retains the first confirmed problem for the process result.</summary>
    internal void Add(string check, string status, string message, string? guidance = null, string? reason = null)
    {
        Checks.Add(new(check, status, message, guidance));
        if (status == "FAIL") Failure ??= reason ?? "dependency_error";
    }

    /// <summary>Limits a file access or metadata error to its check so the remaining checks still run.</summary>
    private void Check(string name, Action action)
    {
        try { action(); }
        catch (SessionAllocationException error)
        {
            Add(name, "FAIL", error.Message, "Preserve both counters and recording history before attempting recovery.", error.Reason);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException or InvalidDataException)
        {
            string code = error is InvalidDataException or InvalidOperationException ? "invalid_parameters" :
                SessionAllocationException.StorageReason(error);
            if (Failure == null && error is (IOException or UnauthorizedAccessException))
                Native = NativeError.FromHResult(error.HResult);
            Add(name, "FAIL", "The expected file or directory could not be verified.",
                "Check the spelling, casing, file type, links, locks, and access rights. Preserve the original files.", code);
        }
    }

    /// <summary>Checks every relative component, rejecting aliasing, links, and case collisions before descending.</summary>
    private static string? Find(string root, string relative, bool directory = false)
    {
        var parts = relative.Split('/');
        for (int i = 0; i < parts.Length; i++)
        {
            string? found = null;
            foreach (string entry in Directory.EnumerateFileSystemEntries(root))
            {
                string name = Path.GetFileName(entry);
                if (!parts[i].Equals(name, StringComparison.OrdinalIgnoreCase)) continue;
                var attributes = File.GetAttributes(entry);
                if (name != parts[i] || found != null || attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    attributes.HasFlag(FileAttributes.Directory) != (directory || i + 1 < parts.Length))
                    throw new InvalidDataException();
                found = entry;
            }
            if (found == null) return null;
            root = found;
        }
        return root;
    }

    /// <summary>Checks a required file's identity before reporting an installed dependency version.</summary>
    private ComponentMetadata? Dependency(string name, string path, string assembly)
    {
        ComponentMetadata? component = null;
        Check(name, () =>
        {
            var file = Find(Loader, path);
            if (file != null) component = ComponentMetadata.Read(file, assembly);
            if (component == null) Add(name, "FAIL", $"{assembly} is missing or invalid.",
                "Check the Windows x64 loader installation and restore the matching component.");
            else if (assembly == "BepInEx" && component.Version.Major != 5 ||
                     assembly == "0Harmony" && component.Version.Major != 2)
                Add(name, "FAIL", $"Incompatible {assembly} {component.Version}.",
                    "Check the BepInEx 5 and HarmonyX 2 installation.");
            else Add(name, "PASS", $"{assembly} {component.Version} identified.");
        });
        return component;
    }

    /// <summary>The Keel starter looks beside the selected game. Other libraries can retain unrelated copies.</summary>
    private string? Workshop() => Apps != null && Path.GetFileName(Apps) == "steamapps"
        ? Find(Apps, "workshop/content/1286220", true) : null;

    /// <summary>Checks the starter separately from the Workshop or local Keel assembly and its public API.</summary>
    private void InspectKeel()
    {
        var packages = new[]
        {
            Workshop() is { } workshop ? Find(workshop, "3835527459/SeaPowerKeel.dll") : null,
            Find(Root, "Sea Power_Data/StreamingAssets/Keel/SeaPowerKeel.dll"),
            Find(Loader, "plugins/SeaPowerKeel.dll")
        }.OfType<string>().ToArray();
        if (packages.Length == 1) Keel = ComponentMetadata.Read(packages[0], "SeaPowerKeel");
        if (Keel == null)
            Add("keel", "FAIL", packages.Length > 1 ? "Multiple Keel locations found." : "Keel is missing or unrecognized.",
                "Check the active library and enable one Keel installation at version 0.9.0 or newer.");
        else if (Keel.Version < new Version(0, 9, 0))
            Add("keel", "FAIL", $"Keel {Keel.Version} is below 0.9.0.", "Update and enable Keel before starting Sounding.");
        else if (Keel.KeelApi == false)
            Add("keel", "FAIL", "Keel lacks the required public UI API.", "Check Keel.Version and GetUiState compatibility.");
        else if (Keel.KeelApi == null)
            Add("keel", "WARN", "The Keel API or version could not be fully verified offline.",
                "Verify the active Keel version and UI API at game startup.");
        else Add("keel", "PASS", $"Keel {Keel.Version} and the required UI API are present.");
    }

    /// <summary>Counts recognizable copies at local mod, Workshop item, and BepInEx plugin locations.</summary>
    private void InspectPlugin()
    {
        var locations = new List<string>();
        void Search(string? root)
        {
            if (root == null) return;
            if (Find(root, "Sounding.dll") is { } direct) locations.Add(direct);
            foreach (var folder in Directory.EnumerateDirectories(root))
            {
                if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) continue;
                if (Find(folder, "Sounding.dll") is { } file) locations.Add(file);
            }
        }
        Search(Find(Root, "Sea Power_Data/StreamingAssets", true));
        Search(Find(Loader, "plugins", true));
        Search(Workshop());
        Copies = locations.Count;
        if (Copies == 1) Plugin = ComponentMetadata.Read(locations[0], "Sounding");
        if (Copies > 1) Add("sounding", "FAIL", $"{Copies} Sounding copies found.",
            "Check local, Workshop, and BepInEx plugin locations. Keep one active copy.");
        else if (Plugin == null) Add("sounding", "FAIL", "Sounding is missing or invalid.",
            "Check that the selected installation contains the complete Sounding package.");
        else Add("sounding", "PASS", $"Sounding {Plugin.Version} identified on disk.");
    }

    /// <summary>Checks Proton metadata without treating a native Steam path as the player's Windows path.</summary>
    private void InspectMapping()
    {
        if (!OperatingSystem.IsLinux() || Apps == null || Path.GetFileName(Apps) != "steamapps")
        {
            Add("proton", "SKIP", "This installation has no applicable native Linux Steam mapping.");
            return;
        }
        var prefix = Find(Apps, "compatdata/1286220", true);
        if (prefix != null && Find(prefix, "config_info") is { } file)
        {
            var match = Regex.Match(ReadSmall(file), @"(?:^|/)((?:GE-)?Proton[ -]?\d[\d._-]*(?:x86_64)?)(?:/|\r?$)",
                RegexOptions.Multiline | RegexOptions.CultureInvariant);
            if (match.Success) Proton = match.Groups[1].Value;
        }
        if (prefix != null && Find(prefix, "pfx/dosdevices", true) is { } devices)
        {
            // Inspect the drive target for comparison only. All reads continue through the native library.
            var link = new DirectoryInfo(Path.Combine(devices, "s:"));
            if (link.LinkTarget != null && link.ResolveLinkTarget(true)?.FullName == Directory.GetParent(Apps)?.FullName)
                playerPath = @"S:\steamapps\common\" + Path.GetFileName(Root);
        }
        if (playerPath == null) Add("proton", "SKIP", "The player drive mapping could not be verified offline.",
            "Check the active Steam library, Proton prefix, and shared files with a live query.");
        else Add("proton", "PASS", "The player path is available for the shared path budget.");
    }

    /// <summary>Bounds local text reads and refuses unreasonably large settings and prefix files.</summary>
    private static string ReadSmall(string path)
    {
        using var file = File.OpenRead(path);
        if (file.Length > 1024 * 1024) throw new InvalidDataException();
        using var text = new StreamReader(file);
        return text.ReadToEnd();
    }

    /// <summary>Collects installed versions independently of game startup or live command support.</summary>
    internal void Run(bool doctor)
    {
        Add("installation", "PASS", "Sea Power executable and game scripts found.");
        BepInEx = Dependency("bepinex", "core/BepInEx.dll", "BepInEx");
        Harmony = Dependency("harmony", "core/0Harmony.dll", "0Harmony");
        if (doctor) Dependency("starter", "plugins/SeaPowerKeel.Stub.dll", "SeaPowerKeel.Stub");
        Check("keel", InspectKeel);
        Check("sounding", InspectPlugin);
        if (doctor || verbose) Check("proton", InspectMapping);
        if (verbose) Check("scripts", () =>
        {
            using var file = File.OpenRead(Path.Combine(Root, "Sea Power_Data", "Managed", "Seapower-Scripts.dll"));
            ScriptsHash = Convert.ToHexStringLower(SHA256.HashData(file));
        });
        if (!doctor) return;
        Check("configuration", InspectConfiguration);
        Check("storage", InspectStorage);
        Check("numbering", InspectNumbering);
        Check("slot", InspectSlot);
    }
}
