// Sounding · Read-only Doctor checks
//
// Purpose
//   Explain configuration, path, storage, allocation, and request-slot problems.
// Responsibilities
//   Distinguish missing data from unsafe evidence without publishing, locking for
//   writes, creating directories, moving files, or suggesting automatic cleanup.
// Design references
//   Sections 41, 56, 63, 108–113, and 147.

using System.Globalization;

namespace Sounding.Cli;

internal sealed partial class InstallationScan
{
    // Only the logical result enters the report. Fixtures can simulate a full volume safely.
    internal Func<string, long?> Space { get; init; } = AvailableSpace;

    /// <summary>Uses the closest mounted volume, including non-root Steam libraries on Linux.</summary>
    private static long? AvailableSpace(string path) => DriveInfo.GetDrives()
        .Where(d => path.StartsWith(d.RootDirectory.FullName, OperatingSystem.IsWindows()
            ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal))
        .MaxBy(d => d.RootDirectory.FullName.Length)?.AvailableFreeSpace;

    /// <summary>Parses only settings that affect recording, shortcuts, output, or External Control.</summary>
    private void InspectConfiguration()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        string section = "";
        var file = Find(Loader, "config/dev.sewerlabs.sounding.cfg");
        if (file != null)
        {
            foreach (var raw in ReadSmall(file).Split('\n'))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] is '#' or ';') continue;
                if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1]; continue; }
                if (section is not ("ExternalControl" or "Controls" or "Recording" or "Storage")) continue;
                int index = line.IndexOf('=');
                if (index <= 0 || !values.TryAdd(section + "." + line[..index].Trim(), line[(index + 1)..].Trim()))
                    throw new InvalidDataException();
            }
        }
        string Value(string key, string fallback) => values.GetValueOrDefault(key, fallback);
        bool Number(string key, string fallback, long min, long max, out long value) =>
            long.TryParse(Value(key, fallback), NumberStyles.None, CultureInfo.InvariantCulture, out value) &&
            value >= min && value <= max;
        static bool Key(string key) => key == "NONE" || key is [>= 'A' and <= 'Z' and not ('M' or 'S' or 'D')];

        bool enabledValid = bool.TryParse(Value("ExternalControl.Enabled", "false"), out bool enabled);
        Saved = enabledValid ? enabled : null;
        var begin = Value("Controls.BeginPhaseKey", "B").ToUpperInvariant();
        var end = Value("Controls.EndPhaseKey", "E").ToUpperInvariant();
        bool armValid = Number("Controls.ArmFunctionKey", "8", 1, 12, out var arm);
        bool panelValid = Number("Controls.PanelFunctionKey", arm == 9 ? "10" : "9", 1, 12, out var panel);
        var limit = Value("Recording.CheckpointLimit", "");
        bool checkpoints = Value("Recording.CheckpointInterval", "") == "" ? limit == "" :
            Number("Recording.CheckpointInterval", "", 30, long.MaxValue / TimeSpan.TicksPerSecond, out _) &&
            (limit == "" || Number("Recording.CheckpointLimit", "", 1, 480, out _));
        if (!enabledValid || Value("ExternalControl.PollIntervalMs", "100") is not ("100" or "200") ||
            !bool.TryParse(Value("Recording.DetectScenario", "true"), out _) ||
            Value("Storage.CaptureFormat", "Compressed") is not ("Compressed" or "Uncompressed") ||
            !armValid || !panelValid || !Key(begin) || !Key(end) || !checkpoints)
            Add("configuration", "FAIL", "One or more saved settings are invalid.",
                "Check shortcut keys, Boolean settings, capture format, polling (100 or 200 ms), and checkpoints (30+ seconds, 1–480).",
                "invalid_parameters");
        else if (arm == panel || begin != "NONE" && begin == end)
            Add("configuration", "WARN", "Two shortcuts have the same binding.",
                "Choose distinct Arm and Panel function keys and distinct Begin and End letters.");
        else Add("configuration", file == null ? "INFO" : "PASS", file == null
            ? "No saved settings found. Defaults apply unless overridden." : "Recognized recording and control settings are valid.");
        if (Saved.HasValue) Add("saved_control", "INFO", Saved.Value
            ? "External Control is enabled in saved settings." : "External Control is disabled by preference or default.");
    }

    /// <summary>Checks known access and portable path limits without attempting to create a file.</summary>
    private void InspectStorage()
    {
        string? data = Find(Loader, "Sounding", true);
        string? captures = data == null ? null : Find(data, "Captures", true);
        string parent = captures ?? data ?? Loader;
        using (var entries = Directory.EnumerateFileSystemEntries(parent).GetEnumerator()) entries.MoveNext();
        if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(parent) &
            (UnixFileMode.UserWrite | UnixFileMode.GroupWrite | UnixFileMode.OtherWrite)) == 0)
            Add("storage", "FAIL", "The destination has no write permission bits.",
                "Check permissions on the active Steam library and Sounding data directory.", "permission_denied");
        else Add("storage", "PASS", captures == null
            ? "Capture storage has not been created. Its existing parent is readable." : "The capture directory is readable.");
        FreeBytes = Space(parent);
        if (FreeBytes == null) Add("space", "SKIP", "Available space could not be established for the active volume.");
        else if (FreeBytes == 0) Add("space", "FAIL", "No available space on the recording volume.",
            "Free space on the active volume before recording.", "disk_full");
        else Add("space", "INFO", $"{FreeBytes} bytes available. Future recording size is unknown.");
        int required = Math.Max(Root.Length, playerPath?.Length ?? 0) +
            "/BepInEx/Sounding/Control/Responses/".Length + 36 + ".json".Length;
        if (required > 240) Add("paths", "FAIL", "A required reply path exceeds 240 UTF-16 units.",
            "Choose a shorter Steam library path. Preserve the existing installation data.", "path_budget_exceeded");
        else Add("paths", "PASS", "Known control reply paths fit the portable length limit.");
    }

    /// <summary>Uses the recorder's allocation evidence without reserving the suggested number.</summary>
    private void InspectNumbering()
    {
        Next = SessionAllocator.Preview(Loader, out string? warning);
        if (warning == null) Add("numbering", "PASS", $"Next credible session number is {Next}. No number reserved.");
        else Add("numbering", "WARN", $"Next credible session number is {Next}. {warning}",
            "Compare both counters and recording identities before restoring a backup. Keep all existing evidence.");
    }

    /// <summary>Reports an occupied slot or recoverable controller work without consuming either.</summary>
    private void InspectSlot()
    {
        if (Find(Loader, "Sounding/Control/request.json") != null)
            Add("slot", "WARN", "The request slot is occupied. This can be temporary.",
                "Wait for the active client. If blocked, preserve the request and inspect the player log before retrying.");
        else Add("slot", "PASS", "No request occupied the shared slot at inspection.");
        if (Find(Loader, "Sounding/Client/Controllers", true) is not { } workflows) return;
        foreach (var folder in Directory.EnumerateDirectories(workflows))
        {
            if (File.GetAttributes(folder).HasFlag(FileAttributes.ReparsePoint)) continue;
            var pending = Find(folder, "Pending", true);
            if (pending == null || !Directory.EnumerateFiles(pending, "*.json").Any()) continue;
            Add("pending", "WARN", "At least one controller has a pending request.",
                "Check the original controller with recover before repeating the action.");
            break;
        }
    }
}
