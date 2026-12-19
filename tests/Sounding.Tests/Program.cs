// Sounding · Recorder verification entry point
//
// Purpose
//   Exercise the recorder without loading the game.
// Responsibilities
//   Run focused checks or the full offline suite, generate sample recordings, and
//   verify the staged files, native hosts, and plugin metadata without loading the plugin.

using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Security.Cryptography;

// Child processes must enter their fixture directly. Starting the suite here
// would spawn more children instead of reaching the intended contention or exit point.
if (args is ["--test-control-contender", var installRoot])
    return ControlFixture.Contend(installRoot);
if (args is ["--test-control-owner", var controlRoot])
    return ControlFixture.Child(controlRoot);
if (args is ["--reserve-test-session", var installation, "compete" or "interrupt"])
    return IdentityFixture.Child(installation, args[2]);
if (args is ["--interrupt-checkpoint", var location, var moment])
{
    RecoveryFixture.Interrupt(location, moment);
    return 1;
}
if (args is ["--interrupt-zip", var zipRoot, var zipMoment])
{
    ZipReaderFixture.InterruptChild(zipRoot, zipMoment);
    return 1;
}
if (args is ["--interrupt-test-writer", var stage, "before" or "after"])
{
    ReopenFixture.InterruptChild(stage, args[2]);
    return 1;
}
if (args is ["--capacity", var scratch, var retry])
{
    ReopenFixture.Capacity(scratch, retry);
    return 0;
}

// Keep the standalone phase checks and the package run on the same set of fixtures.
static void PhaseFiles()
{
    PhaseTableFixture.Run();
    PhaseRecoveryFixture.Run();
    PhaseExportFixture.Run();
}

if (args is ["--sample-inspection", var sample])
{
    AnnotationViewFixture.Run(Path.GetFullPath(sample));
    return 0;
}
if (args.Length != 1 && args is not ["--review", _, ..] && args is not ["--validate", _] && args is not ["--validate", _, "--strict"] && args is not ["--open", _] && args is not ["--sample-zip", _] && args is not ["--list", _] && args is not ["--sample", _] && args is not ["--recover", _])
{
    Console.Error.WriteLine("Usage: Sounding.Tests <Workshop package directory> | --zip | --sample-inspection <root> | --sample-zip <root> | --list <session> | --final | --validate <final> [--strict] | --recovery | --recover <checkpoint or numbered final> | --checkpoints | --annotations | --phase-review | --review <recording> [actions] | --investigation | --phase-files | --phase-statistics | --percentiles | --phases | --continuous | --commands | --replay | --housekeeping | --control | --identity | --timeline | --history | --probes | --broad-discovery | --capture-lifecycle | --heartbeat | --mission | --counters | --statistics | --writer | --reopen | --open <capture> | --sample <root> | --capacity <tiny-volume> <retry-root> | --views | --panel | --gpu-clock");
    return 2;
}

try
{
    if (args is ["--review", var source, .. var actions]) return OfflineReview.Show(source, actions);
    if (args is ["--list", var sessionDirectory])
    {
        foreach (var item in Sounding.RecordingLibrary.List(sessionDirectory))
            Console.WriteLine($"{item.SessionId} {item.CaptureId} {item.CaptureRef} " +
                $"{(item.Ambiguous ? "ambiguous " : "")}{item.Problem ?? Path.GetFileName(item.PreferredPath)} ({item.Paths.Length} copies)");
        return 0;
    }
    if (args is ["--validate", var target, ..])
    {
        var status = Sounding.CaptureReader.Validate(target);
        Console.WriteLine(status switch
        {
            Sounding.RecordingValidity.ValidWithWarnings => "Valid with warnings. Check the capability report and any sibling annotations.",
            Sounding.RecordingValidity.UnableToValidate => "Unable to validate",
            _ => status.ToString()
        });
        return status == Sounding.RecordingValidity.Valid ||
            (args.Length == 2 && status == Sounding.RecordingValidity.ValidWithWarnings) ? 0 : 1;
    }
    if (args is ["--recover", var path])
    {
        var result = Sounding.RecordingRecovery.Open(path);
        Console.WriteLine($"Outcome {result.Outcome}, availability {result.Availability}, publication {result.Publication}, " +
            $"failure {result.Failure ?? "none"}, outcome issue {result.OutcomeProblem ?? "none"}");
        if (result.FinalProblem != null) Console.WriteLine($"Final problem {result.FinalProblem}");
        if (result.AlternativePath != null) Console.WriteLine($"Available for explicit recovery {result.AlternativePath}");
        if (result.Final?.CapabilityWarning == true)
            Console.WriteLine("Supplementary capabilities are missing or damaged.");
        if (result.Checkpoint is { } saved)
            Console.WriteLine($"{saved.CaptureRef}/{saved.Sequence:D4}, {saved.Scenario}, {saved.Transitions} transitions, " +
                $"{saved.Manifest.GetProperty("total_frames")} frames, {saved.MarkerRows.Length} markers");
        else if (result.Final == null) Console.WriteLine("No recoverable checkpoint data.");
        var phases = result.Checkpoint?.Phases ?? result.Final?.Phases;
        if (phases != null)
            foreach (var group in Enumerable.Range(0, phases.Count).GroupBy(result.PhaseStatus))
                Console.WriteLine($"{group.Count()} {(group.Count() == 1 ? "phase" : "phases")} {group.Key}");
        else if (result.CheckpointProblem != null || result.FinalProblem != null)
            Console.WriteLine("Phase evidence Incomplete");
        Console.WriteLine($"Measurement cutoff {result.RecoverableTicks?.ToString() ?? "unknown"}, " +
            $"end {result.EndTicks?.ToString() ?? "unknown"}, missing seconds {result.MissingSeconds?.ToString("F6") ?? "unknown"}");
        // A readable cutoff can coexist with damage elsewhere in the recording.
        // Report the surviving measurements above, but fail the check in that case.
        return result.RecoverableTicks.HasValue && result.OutcomeProblem == null &&
            result.FinalProblem == null && result.CheckpointProblem == null ? 0 : 1;
    }
    if (args is ["--open", var directory])
    {
        var capture = Sounding.CaptureReader.Open(directory);
        if (capture.CapabilityWarning) Console.WriteLine("Supplementary capabilities are missing or damaged.");
        var stats = capture.Statistics;
        if (capture.Manifest.GpuTimingIssue is string issue)
            Console.WriteLine($"GPU timing unavailable ({issue}). Raw observations are diagnostic only.");
        Console.WriteLine($"Capture {capture.Manifest.CaptureId}, {capture.Phases.Count} phases");
        if (capture.Manifest.Recording is { } recording)
            Console.WriteLine($"{recording.Mode}, {recording.Frames} total frames, {recording.Hitches} hitches, " +
                $"{recording.Transitions} scenario transitions, and {recording.EventsLost} automatic events overwritten.");
        Console.WriteLine($"Valid frames {stats.Count}, hitches {stats.Hitches}, markers {capture.Markers.Count}, " +
            $"memory samples {capture.Memory.Count}, and GPU observations {capture.Gpu.Count}");
        Console.WriteLine(stats.Count == 0 ? "No frame percentiles available." :
            $"At {capture.Timebase.Frequency} Hz, median {stats.Median}, p95 {stats.P95}, p99 {stats.P99}, and max {stats.Maximum} ticks");
        if (capture.Selected is { } frame)
            Console.WriteLine($"Selected frame {frame.Number}, segment {frame.Segment.Number}, {frame.Segment.BoundaryLabel}, " +
                $"[{capture.Timebase.ToMicroseconds(frame.StartTicks)}, {capture.Timebase.ToMicroseconds(frame.EndTicks)}) us");
        return 0;
    }
    if (args is ["--sample" or "--sample-zip", var sampleRoot])
    {
        using var session = WriterFixture.Recording();
        if (args[0] == "--sample-zip") session.Format = Sounding.CaptureFormat.Compressed;
        Console.WriteLine(WriterFixture.Save(session, Path.GetFullPath(sampleRoot)));
        return 0;
    }

    if (args[0] == "--zip")
    {
        ZipWriterFixture.Run();
        ZipReaderFixture.Run();
        RecordingLibraryFixture.Run();
        return 0;
    }

    if (args[0] == "--final")
    {
        FinalIntegrityFixture.Run();
        FinalCapabilitiesFixture.Run();
        FinalFormatFixture.Run();
        return 0;
    }
    if (args[0] == "--recovery")
    {
        CheckpointReaderFixture.Run();
        RecordingOutcomeFixture.Run();
        RecoveryFixture.Run();
        return 0;
    }
    if (args[0] == "--checkpoints")
    {
        CheckpointFixture.Run();
        CheckpointFilesFixture.Run();
        CheckpointSnapshotFixture.Run();
        return 0;
    }

    if (args[0] == "--annotations")
    {
        AnnotationViewFixture.Run();
        AnnotationStorageFixture.Run();
        AnnotationLifecycleFixture.Run();
        return 0;
    }
    if (args[0] == "--phase-review")
    {
        PhaseNavigationFixture.Run();
        PhaseReviewFixture.Run();
        return 0;
    }
    if (args[0] == "--investigation")
    {
        Investigation();
        return 0;
    }

    static void Investigation()
    {
        RecordingTextFixture.Run();
        RecordingDescriptionsFixture.Run();
        InvestigationControlsFixture.Run();
    }

    if (args[0] == "--phase-files")
    {
        PhaseFiles();
        return 0;
    }
    if (args[0] == "--percentiles")
    {
        PercentileStudy.Run(Console.WriteLine);
        return 0;
    }
    if (args[0] == "--phase-statistics")
    {
        PhaseStatisticsFixture.Run();
        PhaseCostFixture.Run();
        return 0;
    }
    if (args[0] == "--phases")
    {
        PhaseControlFixture.Run();
        PhaseLifecycleFixture.Run();
        return 0;
    }
    if (args[0] == "--continuous")
    {
        ContinuousFixture.Run();
        return 0;
    }

    if (args[0] == "--replay")
    {
        ReplayFixture.Run();
        return 0;
    }

    if (args[0] == "--housekeeping")
    {
        HousekeepingFixture.Run();
        return 0;
    }

    if (args[0] == "--commands")
    {
        CommandFixture.Run();
        return 0;
    }

    if (args[0] == "--control")
    {
        ControlFixture.Run();
        return 0;
    }

    if (args[0] == "--identity")
    {
        IdentityFixture.Run();
        return 0;
    }

    if (args[0] == "--timeline")
    {
        CaptureTimelineFixture.Run();
        return 0;
    }
    if (args[0] == "--history")
    {
        CaptureHistoryFixture.Run();
        return 0;
    }
    if (args[0] == "--capture-lifecycle")
    {
        CaptureLifecycleFixture.Run();
        return 0;
    }

    if (args[0] == "--heartbeat")
    {
        FrameBoundaryFixture.Run();
        return 0;
    }

    if (args[0] == "--mission")
    {
        MissionFixture.Run();
        return 0;
    }

    if (args[0] == "--counters")
    {
        CounterFixture.Run();
        return 0;
    }

    if (args[0] == "--statistics")
    {
        StatisticsFixture.Run();
        return 0;
    }

    if (args[0] == "--writer")
    {
        WriterFixture.Run();
        return 0;
    }

    if (args[0] == "--reopen")
    {
        ReopenFixture.Run();
        return 0;
    }

    if (args[0] == "--views")
    {
        CaptureViewsFixture.Run();
        return 0;
    }

    if (args[0] == "--panel")
    {
        PanelFixture.Run();
        return 0;
    }

    if (args[0] == "--gpu-clock")
    {
        GpuClockFixture.Run();
        return 0;
    }

    // A package path selects the full suite. Focused modes return before this point.
    if (args[0] == "--catalog")
    {
        CatalogFixture.Run();
        StartupPerformanceFixture.Run();
        return 0;
    }

    if (args[0] == "--probes")
    {
        ProbeFixture.Run();
        return 0;
    }

    if (args[0] == "--broad-discovery")
    {
        BroadDiscoveryFixture.Run();
        return 0;
    }

    if (args[0] == "--focused-preset")
    {
        BroadDiscoveryFixture.RunFocused();
        return 0;
    }

    if (args[0] == "--whole-mod-batches")
    {
        BroadDiscoveryFixture.RunBatches();
        return 0;
    }

    CatalogFixture.Run();
    ProbeFixture.Run();
    BroadDiscoveryFixture.Run();
    BroadDiscoveryFixture.RunFocused();
    BroadDiscoveryFixture.RunBatches();
    LifecycleFixtures.Run();
    StartupPerformanceFixture.Run();
    ControlFixture.Run();
    CommandFixture.Run();
    ContinuousFixture.Run();
    PhaseControlFixture.Run();
    PhaseLifecycleFixture.Run();
    PhaseFiles();
    PhaseStatisticsFixture.Run();
    PercentileStudy.Run(Console.WriteLine);
    PhaseNavigationFixture.Run();
    PhaseReviewFixture.Run();
    AnnotationViewFixture.Run();
    AnnotationStorageFixture.Run();
    AnnotationLifecycleFixture.Run();
    PhaseCostFixture.Run();
    CheckpointReaderFixture.Run();
    RecordingOutcomeFixture.Run();
    RecoveryFixture.Run();
    FinalIntegrityFixture.Run();
    FinalCapabilitiesFixture.Run();
    FinalFormatFixture.Run();
    ZipWriterFixture.Run();
    ZipReaderFixture.Run();
    RecordingLibraryFixture.Run();
    CheckpointFixture.Run();
    CheckpointFilesFixture.Run();
    CheckpointSnapshotFixture.Run();
    ReplayFixture.Run();
    HousekeepingFixture.Run();
    IdentityFixture.Run();
    CaptureTimelineFixture.Run();
    CaptureHistoryFixture.Run();
    CaptureLifecycleFixture.Run();
    FrameBoundaryFixture.Run();
    MissionFixture.Run();
    CounterFixture.Run();
    StatisticsFixture.Run();
    WriterFixture.Run();
    ReopenFixture.Run();
    CaptureViewsFixture.Run();
    PanelFixture.Run();
    Investigation();
    GpuClockFixture.Run();

    // Compare relative paths so a misplaced or extra file fails even if the
    // expected six names are present elsewhere under the staging directory.
    string package = args[0];
    string[] files = Directory.EnumerateFiles(package, "*", SearchOption.AllDirectories)
        .Select(path => Path.GetRelativePath(package, path).Replace(Path.DirectorySeparatorChar, '/'))
        .Order(StringComparer.Ordinal)
        .ToArray();
    const string linuxTool = "CLI/Linux/sounding-cli";
    const string windowsTool = "CLI/Windows/sounding-cli.exe";
    Require(files.SequenceEqual(new[] { linuxTool, windowsTool, "Controls.dll", "LICENSE.txt", "Sounding.dll", "_info.ini" }),
        $"Unexpected Workshop payload: {string.Join(", ", files)}.");

    // Inspect both native hosts without executing a foreign binary or loading game references.
    using (var windows = new PEReader(File.OpenRead(Path.Combine(package, windowsTool))))
        Require(windows.PEHeaders.CoffHeader.Machine == Machine.Amd64 && !windows.HasMetadata,
            "Expected a native Windows x64 CLI.");
    using (var linux = new BinaryReader(File.OpenRead(Path.Combine(package, linuxTool))))
    {
        // ELF64, little-endian, with e_machine = EM_X86_64 at offset 18.
        Require(linux.ReadUInt32() == 0x464c457f && linux.ReadByte() == 2 && linux.ReadByte() == 1,
            "Expected a 64-bit Linux CLI.");
        linux.BaseStream.Position = 18;
        Require(linux.ReadUInt16() == 62, "Expected a Linux x64 CLI.");
    }

    string[] descriptor = File.ReadAllLines(Path.Combine(package, "_info.ini"));
    Require(ContainsEntry(descriptor, "[Language_en]", "Name=Sounding"),
        "Missing the English Sounding mod name.");
    Require(ContainsEntry(descriptor, "[Keel]", "Requires=3835527459, dev.sewerlabs.seapowerkeel, Keel") &&
        descriptor.Count(line => line.TrimStart().StartsWith("Requires=", StringComparison.OrdinalIgnoreCase)) == 1,
        "Missing the Keel Workshop requirement.");
    Require(File.ReadAllText(Path.Combine(package, "LICENSE.txt")).Contains("Controls & Settings v0.4.0"),
        "The packaged license is missing the bundled Controls notice.");
    Console.WriteLine("PASS Workshop payload, mod metadata, and license");

    // Read the metadata directly so this check needs neither Unity nor BepInEx.
    using FileStream dll = File.OpenRead(Path.Combine(package, "Sounding.dll"));
    using var pe = new PEReader(dll, PEStreamOptions.LeaveOpen);
    MetadataReader metadata = pe.GetMetadataReader();
    AssemblyDefinition assembly = metadata.GetAssemblyDefinition();
    Require(metadata.StringComparer.Equals(assembly.Name, "Sounding"), "Unexpected assembly name.");

    Version expected = typeof(Program).Assembly.GetName().Version!;
    Require(expected.Major == 0 && expected.Minor > 0 && expected.Build > 0 && expected.Revision > 0 &&
        assembly.Version == expected, $"Expected development version {expected}, found {assembly.Version}.");
    foreach (var name in new[] { "AssemblyFileVersionAttribute", "AssemblyInformationalVersionAttribute" })
    {
        var attributes = Attributes(assembly.GetCustomAttributes(), "System.Reflection", name);
        Require(attributes.Length == 1 && AttributeArguments(attributes[0]).ReadSerializedString() == expected.ToString(),
            $"{name} differs from {expected}.");
    }

    CustomAttribute[] targets = Attributes(assembly.GetCustomAttributes(), "System.Runtime.Versioning", "TargetFrameworkAttribute");
    Require(targets.Length == 1, "Expected one target framework attribute.");
    BlobReader framework = AttributeArguments(targets[0]);
    Require(framework.ReadSerializedString() == ".NETStandard,Version=v2.1", "Sounding must target .NET Standard 2.1.");
    Console.WriteLine("PASS Sounding .NET Standard 2.1 assembly");

    var entries = metadata.TypeDefinitions
        .SelectMany(handle => Attributes(metadata.GetTypeDefinition(handle).GetCustomAttributes(), "BepInEx", "BepInPlugin")
            .Select(attribute => (Type: metadata.GetTypeDefinition(handle), Attribute: attribute)))
        .ToArray();
    Require(entries.Length == 1 && IsType(entries[0].Type.BaseType, "BepInEx", "BaseUnityPlugin"),
        "Expected one BepInPlugin entry deriving from BaseUnityPlugin.");
    BlobReader entry = AttributeArguments(entries[0].Attribute);
    Require(entry.ReadSerializedString() == "dev.sewerlabs.sounding" &&
        entry.ReadSerializedString() == "Sounding" && entry.ReadSerializedString() == expected.ToString(),
        "Sounding's BepInEx identity or version differs from the expected metadata.");
    Console.WriteLine($"PASS one BepInEx entry for Sounding {expected.ToString()}");

    CustomAttribute[] dependencies = Attributes(entries[0].Type.GetCustomAttributes(), "BepInEx", "BepInDependency");
    Require(dependencies.Length == 1, "Expected one hard in-game plugin dependency.");
    BlobReader dependency = AttributeArguments(dependencies[0]);
    Require(dependency.ReadSerializedString() == Sounding.ControlsDependency.Id && dependency.ReadSerializedString() == "0.4.0",
        "The Controls loader dependency differs from the packaged version.");
    ControlsDependencyFixture.Run(Path.Combine(package, "Controls.dll"));

    dll.Position = 0;
    Console.WriteLine($"Sounding.dll SHA-256 {Convert.ToHexStringLower(SHA256.HashData(dll))}");
    return 0;

    CustomAttribute[] Attributes(CustomAttributeHandleCollection handles, string @namespace, string name) =>
        handles.Select(metadata.GetCustomAttribute)
            .Where(attribute => attribute.Constructor.Kind == HandleKind.MemberReference &&
                IsType(metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent, @namespace, name))
            .ToArray();

    bool IsType(EntityHandle handle, string @namespace, string name)
    {
        if (handle.Kind != HandleKind.TypeReference)
            return false;

        TypeReference type = metadata.GetTypeReference((TypeReferenceHandle)handle);
        return metadata.StringComparer.Equals(type.Namespace, @namespace) && metadata.StringComparer.Equals(type.Name, name);
    }

    BlobReader AttributeArguments(CustomAttribute attribute)
    {
        BlobReader value = metadata.GetBlobReader(attribute.Value);
        Require(value.ReadUInt16() == 1, "Invalid custom attribute prologue.");
        return value;
    }
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException or NotSupportedException or BadImageFormatException or InvalidDataException or Sounding.SessionAllocationException)
{
    Console.Error.WriteLine($"FAIL {error.Message}");
    if (error is Sounding.SessionAllocationException) Console.Error.WriteLine(error);
    return 1;
}

static bool ContainsEntry(string[] descriptor, string section, string entry) =>
    descriptor.Select(line => line.Trim())
        .SkipWhile(line => line != section)
        .Skip(1)
        .TakeWhile(line => !line.StartsWith('['))
        .Contains(entry);

static void Require(bool condition, string message)
{
    if (!condition)
        throw new InvalidDataException(message);
}
