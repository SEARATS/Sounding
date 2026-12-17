// Sounding · Doctor and Version
//
// Purpose
//   Explain installation and communication problems without changing player data.
// Responsibilities
//   Separate on-disk versions from last-known and responsive observations, preserve
//   client-only reporting, and limit live contact to a requested observer exchange.
// Design references
//   Sections 41, 42, 89, 118–120, and 147.

using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using Sounding.Client;
using static Sounding.Cli.WireReport;

namespace Sounding.Cli;

internal sealed class DiagnosticCommands(Func<Installation> discover)
{
    private static readonly Assembly Cli = typeof(Program).Assembly;
    internal static string CliVersion => Cli.GetName().Version!.ToString();

    /// <summary>Registers both commands with the same opt-in live switch as Status.</summary>
    internal static Command[] Create(Func<Installation> discover, Parameter live)
    {
        var diagnostics = new DiagnosticCommands(discover);
        const string observer = "No ownership required. Only --live sends a query.";
        return [
            new("doctor", "Utilities", "Check Sounding installation, settings, storage, and communication.",
                [live], [], observer, ["sounding-cli doctor", "sounding-cli doctor --live --verbose --json"],
                ["No repairs or write tests are performed."], ["version", "status", "recover"], diagnostics.RunAsync),
            new("version", "Utilities", "Report component versions. Use --version for the CLI alone.",
                [live], [], observer, ["sounding-cli version", "sounding-cli version --live --json"],
                [], ["doctor", "capabilities"], diagnostics.RunAsync)
        ];
    }

    /// <summary>Retains the client inventory after discovery fails and requires a real response for --live.</summary>
    private async Task<Report> RunAsync(Invocation call, CancellationToken token)
    {
        bool doctor = call.Arguments.Command.Name == "doctor";
        bool live = call.Arguments.Values.ContainsKey("--live");
        InstallationScan? scan = null;
        SessionSnapshot? snapshot = null;
        Exchange? query = null;
        Report? failure = null;
        var missing = new List<Finding>();
        try
        {
            var game = discover();
            scan = new InstallationScan(game, call.Verbose);
            scan.Run(doctor);
            token.ThrowIfCancellationRequested();
            if (doctor) scan.Add("write_access", "SKIP", "Write access is unverified. No write test was performed.");
            var client = new ControlClient(game, Guid.NewGuid());
            snapshot = client.ReadSnapshotOnce();
            if (snapshot == null)
            {
                scan.Add("session", live ? "FAIL" : "INFO", "No session snapshot is available.",
                    live ? "Check the selected installation and External Control at startup." : null);
                if (live) failure = LiveCommands.Unavailable("session_unavailable");
            }
            else if (live)
            {
                if (!snapshot.Enabled || !snapshot.Ready)
                    failure = LiveCommands.Unavailable(snapshot.Enabled ? "startup_in_progress" : "external_control_disabled");
                else
                {
                    query = await client.ObserveAsync(snapshot, includeCapabilities: true, cancellationToken: token);
                    token.ThrowIfCancellationRequested();
                    if (query.Observation is { } current) snapshot = current;
                    else failure = FromExchange(query);
                }
                if (failure != null) scan.Add("live", "FAIL", "No fresh response was verified.",
                    "Keep pending work intact. Check External Control, the request slot, and the game log.");
            }
            if (!live) scan.Add("live", "SKIP", "Runtime verification was not requested. Use --live for a fresh response.");
            if (snapshot != null) Compare(scan, snapshot, query?.Observation != null);
        }
        catch (ClientException e)
        {
            bool unavailable = scan == null && e.Code == "path_not_found";
            bool protectedFile = e.Code is "invalid_session_data" or "protocol_incompatible";
            string guidance = protectedFile
                ? "Preserve session.json. Check the protocol version and the player log before recovery."
                : scan == null ? "Check Steam registration, the game executable, game scripts, BepInEx, and exact path casing."
                : "Check file types, links, casing, and permissions in the control directory.";
            var findings = scan?.Checks ?? missing;
            findings.Add(new(scan == null ? "installation" : "session", doctor || live ? "FAIL" : "WARN",
                protectedFile ? "The session file is protected or incompatible." :
                scan == null ? "A complete installation could not be identified." : "Session access failed.", guidance));
            findings.Add(new("live", "SKIP", "No suitable session was available for a query.", null));
            if (live && unavailable) failure = LiveCommands.Unavailable("session_unavailable");
            else if (doctor || live)
                failure = Report.Failure(e.Code, scan == null
                    ? "Installation discovery failed." : "Cannot verify the session.", "client",
                    e.NativeHResult is int native ? NativeError.FromHResult(native) : null, guidance);
        }
        if (doctor && failure == null && scan?.Failure is { } code)
            failure = Report.Failure(code, "Doctor found a problem.", "cli", scan.Native,
                "Review the failed checks before using Sounding.");
        return Describe(doctor, call.Verbose, scan, scan?.Checks ?? missing, snapshot, query, failure);
    }

    /// <summary>Highlights stale or changed installations without using product equality as a protocol gate.</summary>
    private static void Compare(InstallationScan scan, SessionSnapshot snapshot, bool live)
    {
        scan.Add("session", "PASS", live ? "The selected recorder responded to this query." :
            "The session file is readable. It does not establish liveness.");
        var data = snapshot.Data;
        var caps = data.GetProperty("capabilities");
        if (Text(data, "schema_version") != "1.0")
            scan.Add("protocol", "WARN", "The client can read this protocol minor version, but this recorder build protects it at startup.",
                "Preserve the session file and check which recorder created it.");
        else scan.Add("protocol", "PASS", "The observed External Control protocol is supported.");
        if (Text(caps, "capture_schema") is not ("1.0" or "1.1" or "2.0"))
            scan.Add("capture_schema", "WARN", "The reported capture schema is unverified for this build.",
                "Check schema support before opening the recording. Preserve the original files.");
        if (data.GetProperty("pending_operation").ValueKind != JsonValueKind.Null)
            scan.Add("operation", "WARN", "The recorder reported a pending operation.",
                "Check status and recover the original request before repeating the action.");
        var launch = Text(data, "launch_override");
        if (launch == "conflict") scan.Add("override", "WARN", "Conflicting launch switches disable External Control.",
            "Remove the conflicting launch switches before restarting.");
        else if (launch != null || scan.Saved != null && scan.Saved != snapshot.Enabled)
            scan.Add("override", "INFO", "The observed setting can differ from the saved preference. Check launch overrides.");
        if (!live) return;
        if (scan.Plugin != null && scan.Plugin.Version.ToString() != Text(data, "sounding_version"))
            scan.Add("plugin_version", "WARN", "Installed and running Sounding versions differ.",
                "Finish pending work, confirm the selected package, and restart Sea Power to load the installed version.");
        if (Version.TryParse(Text(caps, "keel_version"), out var keel))
        {
            if (keel < new Version(0, 9, 0)) scan.Add("running_keel", "FAIL", "The running Keel version is below 0.9.0.",
                "Check the enabled Keel package and restart Sea Power.");
            else if (scan.Keel != null && Normalize(keel) != Normalize(scan.Keel.Version))
                scan.Add("keel_version", "WARN", "Installed and running Keel versions differ.",
                    "Confirm the active Keel package and restart Sea Power when safe.");
        }
        if (snapshot.Data.GetProperty("temporary_numbering").GetBoolean())
            scan.Add("session_number", "WARN", "The running session is using temporary numbering.",
                "Keep this session's GUID. Check storage and numbering state before starting a new session.");
    }

    /// <summary>Treats omitted trailing zero revisions as equivalent for Keel assembly and public versions.</summary>
    private static Version Normalize(Version value) =>
        new(value.Major, value.Minor, Math.Max(0, value.Build), Math.Max(0, value.Revision));

    /// <summary>Excludes profile paths and arbitrary game-provided strings from shareable version fields.</summary>
    private static string? Build(JsonElement data, string key)
    {
        string? value = Text(data, key);
        return value is { Length: > 0 and <= 64 } && char.IsAsciiDigit(value[0]) &&
            value.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '_' or '-' or '+') ? value : null;
    }

    /// <summary>Builds text and JSON from the same observations. Only the live response identifies a running build.</summary>
    private static Report Describe(bool doctor, bool verbose, InstallationScan? scan, List<Finding> checks,
        SessionSnapshot? snapshot, Exchange? query, Report? failure)
    {
        bool verified = query?.Observation != null;
        var data = snapshot?.Data ?? default;
        var caps = snapshot == null ? default : data.GetProperty("capabilities");
        string source = verified ? "live_response" : snapshot != null ? "session_snapshot" :
            scan?.Plugin != null ? "installed_package" : "client_only";
        var observed = snapshot == null ? null : new
        {
            Sounding = Build(data, "sounding_version"), Keel = Build(caps, "keel_version"),
            Protocol = Build(data, "schema_version"), CaptureSchema = Build(caps, "capture_schema"),
            CheckpointSchema = Build(caps, "checkpoint_schema"), AnnotationSchema = Build(caps, "annotation_schema"),
            Game = Build(caps, "game_version"), Unity = Build(caps, "unity_version"),
            ExternalControlEnabled = snapshot.Enabled, LaunchOverride = Text(data, "launch_override") switch
            {
                "enable" => "enable", "disable" => "disable", "conflict" => "conflict", _ => (string?)null
            }
        };
        var installed = new
        {
            Sounding = scan?.Plugin?.Version.ToString(), Keel = scan?.Keel?.Version.ToString(),
            BepInEx = scan?.BepInEx?.Version.ToString(), HarmonyX = scan?.Harmony?.Version.ToString(),
            SoundingCopies = scan?.Copies
        };
        bool known = installed.Sounding == ControlClient.Version;
        string? Revision(Assembly assembly) => ComponentMetadata.Commit(
            assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion);
        var details = !verbose ? null : new
        {
            OperatingSystem = OperatingSystem.IsWindows() ? "Windows" : OperatingSystem.IsLinux() ? "Linux" : "Other",
            OsVersion = Environment.OSVersion.Version.ToString(), Architecture = RuntimeInformation.ProcessArchitecture.ToString(),
            scan?.Proton, scan?.ScriptsHash, CliRevision = Revision(Cli),
            ClientRevision = Revision(typeof(ControlClient).Assembly), PluginRevision = scan?.Plugin?.Revision,
            KeelRevision = scan?.Keel?.Revision, scan?.FreeBytes, NextSessionNumber = scan?.Next
        };
        var recorder = snapshot == null ? null : new Observation(new Target(snapshot.SessionId, Text(data, "session_ref"),
            null, snapshot.CaptureId, Text(data, "capture_ref"), null), snapshot.State, snapshot.Revision, snapshot.ObservedAt,
            verified ? ObservationSource.LiveResponse : ObservationSource.SessionSnapshot);
        var visible = checks.Where(x => doctor || x.Status == "WARN" || x.Status == "FAIL" && x.Check is "live" or "session" or "installation");
        var result = new Evidence(Recorder: recorder, Requests: Requests(query)).Compose(new
        {
            Source = source, CliVersion, ClientVersion = ControlClient.Version, Installed = installed,
            Running = verified ? observed : null, LastKnown = verified ? null : observed,
            SavedEnabled = scan?.Saved, SupportedProtocol = "1.0",
            InstalledSchemas = !known ? null : new { Read = new[] { "1.0", "1.1", "2.0" },
                Capture = "2.0", Checkpoint = "2.0", Annotation = "1.0" },
            Checks = visible, Details = details
        });
        var text = new StringBuilder($"CLI {CliVersion} • Sounding.Client {ControlClient.Version} • protocol 1.0")
            .AppendLine().Append($"Installed Sounding {installed.Sounding ?? "unverified"} • Keel {installed.Keel ?? "unverified"}")
            .AppendLine().Append(known ? "Installed capture 2.0 • checkpoint 2.0 • annotations 1.0" : "Installed schemas unverified");
        if (observed != null)
            text.AppendLine().Append($"{(verified ? "Running" : "Last known")} at {snapshot!.ObservedAt:O} • " +
                $"Sounding {observed.Sounding ?? "unverified"} • Keel {observed.Keel ?? "unverified"} • protocol {observed.Protocol} • capture {observed.CaptureSchema ?? "unverified"}")
                .AppendLine().Append($"Checkpoint {observed.CheckpointSchema ?? "unverified"} • annotations {observed.AnnotationSchema ?? "unverified"}")
                .AppendLine().Append($"External Control {(snapshot.Enabled ? "enabled" : "disabled")} • launch override {observed.LaunchOverride ?? "none"}");
        if (!verified) text.AppendLine().Append("Running versions unverified.");
        foreach (var item in visible)
            text.AppendLine().Append($"{item.Status}  {item.Check}  {item.Message} {item.Guidance}".TrimEnd());
        if (details != null)
        {
            text.AppendLine().Append($"{details.OperatingSystem} {details.OsVersion} {details.Architecture} • Proton {details.Proton ?? "unverified"}")
                .AppendLine().Append($"BepInEx {installed.BepInEx ?? "unverified"} • HarmonyX {installed.HarmonyX ?? "unverified"}")
                .AppendLine().Append($"Game {observed?.Game ?? "unverified"} • Unity {observed?.Unity ?? "unverified"}")
                .AppendLine().Append($"Scripts SHA-256 {details.ScriptsHash ?? "unverified"}")
                .AppendLine().Append($"Revisions • CLI {details.CliRevision ?? "unverified"} • client {details.ClientRevision ?? "unverified"}" +
                    $" • plugin {details.PluginRevision ?? "unverified"} • Keel {details.KeelRevision ?? "unverified"}");
            if (known) text.AppendLine().Append("Readable capture schemas 1.0, 1.1, and 2.0");
        }
        var report = failure ?? (query == null ? new Report(Outcome.Succeeded, null,
            doctor ? "Doctor completed." : "Version report.") : FromExchange(query));
        return report with { Text = text.ToString(), Result = result };
    }
}
