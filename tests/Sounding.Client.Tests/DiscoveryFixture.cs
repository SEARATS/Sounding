// -----------------------------------------------------------------------------
// Sounding
// Client installation discovery fixture
// -----------------------------------------------------------------------------
//
// Purpose
//   Exercise explicit and Steam-based discovery with disposable installations.
//
// Responsibilities
//   Check exact path mapping, rejection of ambiguous or unsafe layouts, and
//   preservation of installation and client state during discovery.
//
// Design references
//   Sections 03, 58, 110, and 143 of the development specification.
//
// -----------------------------------------------------------------------------

using System.Text;

namespace Sounding.Client.Tests;

/// <summary>Exercises discovery using placeholder game files and Steam metadata.</summary>
internal static class DiscoveryFixture
{
    private const string AppId = "1286220";

    /// <summary>Creates isolated discovery cases below the caller's scratch directory.</summary>
    internal static void Run(string root)
    {
        root = Path.GetFullPath(root);
        CheckDefaultLibrary(Path.Combine(root, "default"));
        CheckCustomLibrary(Path.Combine(root, "custom"));
        CheckAmbiguousLibraries(Path.Combine(root, "ambiguous"));
        CheckInvalidMetadata(Path.Combine(root, "metadata"));
        CheckInvalidInstallations(Path.Combine(root, "invalid"));
        CheckCaseConflicts(Path.Combine(root, "casing"));
        CheckLinkEscapes(Path.Combine(root, "links"));
        CheckAccessDenial(Path.Combine(root, "access"));
    }

    /// <summary>Checks that discovery computes storage paths before Sounding creates them.</summary>
    private static void CheckDefaultLibrary(string root)
    {
        string game = SteamInstall(root);
        WriteLibraries(root);
        string[] before = Snapshot(root);

        CheckPaths(game, Installation.Open(game));
        CheckPaths(game, Installation.Discover(root));

        CheckUnchanged(root, before);
    }

    /// <summary>Checks a custom install and verifies the supplied running installation path.</summary>
    private static void CheckCustomLibrary(string root)
    {
        string steam = Path.Combine(root, "Steam");
        string library = Path.Combine(root, "Custom Bibliothèque");
        string game = SteamInstall(library, "Sea PoWer Flotte");
        string otherGame = Path.Combine(steam, "steamapps", "common", "Sea Power");
        CreateGame(otherGame);
        WriteLibraries(steam, library);

        string control = Path.Combine(game, "BepInEx", "Sounding", "Control");
        string client = Path.Combine(game, "BepInEx", "Sounding", "Client", "Controllers", "default");
        Directory.CreateDirectory(control);
        Directory.CreateDirectory(client);
        File.WriteAllText(Path.Combine(control, "session.json"), "existing session");
        File.WriteAllText(Path.Combine(client, "controller.json"), "existing controller");
        string[] before = Snapshot(root);

        CheckPaths(game, Installation.Discover(steam));
        CheckPaths(game, Installation.Discover(steam, runningGameDirectory: game));
        Reject(() => Installation.Discover(steam, runningGameDirectory: otherGame), "a different running Sea Power installation");

        CheckUnchanged(root, before);
    }

    /// <summary>Checks that two valid Steam installations require further identification.</summary>
    private static void CheckAmbiguousLibraries(string root)
    {
        string steam = Path.Combine(root, "Steam");
        string custom = Path.Combine(root, "Other library");
        string firstGame = SteamInstall(steam);
        string secondGame = SteamInstall(custom);
        WriteLibraries(steam, custom);

        CheckPaths(firstGame, Installation.Open(firstGame));
        CheckPaths(secondGame, Installation.Open(secondGame));
        Reject(() => Installation.Discover(steam), "two manifest-backed installations");
    }

    /// <summary>Checks that invalid Steam metadata cannot select an otherwise valid game.</summary>
    private static void CheckInvalidMetadata(string steam)
    {
        SteamInstall(steam);
        WriteLibraries(steam);
        string escaped = Path.Combine(steam, "steamapps", "Escaped");
        CreateGame(escaped);
        string manifest = ManifestPath(steam);
        (string Scenario, string Content)[] invalid =
        [
            ("an incorrect app ID", AppManifest("1286221", "Sea Power")),
            ("a missing install directory field", """ "AppState" { "appid" "1286220" } """),
            ("a truncated app manifest", """ "AppState" { "appid" "1286220" "installdir" "Sea Power" """),
            ("parent traversal", AppManifest(AppId, "../Escaped")),
            ("parent traversal with a backslash", AppManifest(AppId, @"..\Escaped")),
            ("traversal that normalizes back into the library", AppManifest(AppId, "unused/../Sea Power")),
            ("a rooted install directory", AppManifest(AppId, escaped)),
        ];

        foreach ((string scenario, string content) in invalid)
        {
            File.WriteAllText(manifest, content);
            string[] before = Snapshot(steam);
            Reject(() => Installation.Discover(steam), scenario);
            CheckUnchanged(steam, before);
        }

        File.WriteAllText(manifest, AppManifest(AppId, "Sea Power"));
        File.WriteAllText(Path.Combine(steam, "steamapps", "libraryfolders.vdf"), "\"libraryfolders\" {");
        Reject(() => Installation.Discover(steam), "a truncated library list");
    }

    /// <summary>Checks that the executable, scripts, and loader directory are all required.</summary>
    private static void CheckInvalidInstallations(string root)
    {
        Reject(() => Installation.Open(Path.Combine(root, "missing")), "a nonexistent explicit path");
        string game = SteamInstall(root);
        WriteLibraries(root);
        string executable = Path.Combine(game, "Sea Power.exe");
        File.Delete(executable);
        Directory.CreateDirectory(executable);
        Reject(() => Installation.Discover(root), "a directory in place of the game executable");
        Directory.Delete(executable);
        File.WriteAllText(executable, string.Empty);
        File.Delete(Path.Combine(game, "Sea Power_Data", "Managed", "Seapower-Scripts.dll"));
        Reject(() => Installation.Open(game), "missing game scripts");
        CreateGame(game);
        Directory.Delete(Path.Combine(game, "BepInEx"));
        Reject(() => Installation.Open(game), "a missing loader directory");
    }

    /// <summary>Checks casing when a case-insensitive filesystem could mask a misspelling.</summary>
    private static void CheckCaseConflicts(string root)
    {
        string game = SteamInstall(root);
        WriteLibraries(root);
        File.WriteAllText(ManifestPath(root), AppManifest(AppId, "Sea power"));
        Reject(() => Installation.Discover(root), "incorrect casing in the manifest's installation directory");

        string sounding = Path.Combine(game, "BepInEx", "Sounding");
        Directory.CreateDirectory(Path.Combine(sounding, "control"));
        string[] before = Snapshot(game);
        Reject(() => Installation.Open(game), "an incorrectly cased control directory");
        CheckUnchanged(game, before);

        Directory.CreateDirectory(Path.Combine(sounding, "Control"));
        if (Directory.GetDirectories(sounding).Length == 2)
            Reject(() => Installation.Open(game), "both Control and control in one installation");
    }

    /// <summary>Checks that links cannot redirect discovery or Sounding storage outside the expected root.</summary>
    private static void CheckLinkEscapes(string root)
    {
        string steam = Path.Combine(root, "Steam");
        string externalGame = Path.Combine(root, "Outside library");
        CreateGame(externalGame);
        string common = Directory.CreateDirectory(Path.Combine(steam, "steamapps", "common")).FullName;
        File.WriteAllText(ManifestPath(steam), AppManifest(AppId, "Sea Power"));
        WriteLibraries(steam);
        if (!TryLink(Path.Combine(common, "Sea Power"), externalGame))
            return;

        Reject(() => Installation.Discover(steam), "a manifest-backed game link outside steamapps/common");

        string game = Path.Combine(root, "Explicit game");
        CreateGame(game);
        string sounding = Directory.CreateDirectory(Path.Combine(game, "BepInEx", "Sounding")).FullName;
        if (TryLink(Path.Combine(sounding, "Control"), externalGame))
            Reject(() => Installation.Open(game), "a Control link outside BepInEx/Sounding");
    }

    /// <summary>Checks that Linux reports inaccessible installation data separately from missing data.</summary>
    private static void CheckAccessDenial(string root)
    {
        if (!OperatingSystem.IsLinux())
            return;

        string game = SteamInstall(root);
        WriteLibraries(root);
        UnixFileMode original = File.GetUnixFileMode(game);
        try
        {
            File.SetUnixFileMode(game, UnixFileMode.None);
            try
            {
                Directory.GetFileSystemEntries(game);
            }
            catch (UnauthorizedAccessException)
            {
                Reject(() => Installation.Open(game), "an inaccessible installation", "permission_denied");
                Reject(() => Installation.Discover(root), "an inaccessible Steam installation", "permission_denied");
                return;
            }

            Console.WriteLine("  Skipped installation access-denial check because this process can read the restricted directory.");
        }
        finally
        {
            File.SetUnixFileMode(game, original);
        }
    }

    /// <summary>Creates a Steam installation whose manifest names the game directory.</summary>
    private static string SteamInstall(string library, string installName = "Sea Power")
    {
        string game = Path.Combine(library, "steamapps", "common", installName);
        CreateGame(game);
        File.WriteAllText(ManifestPath(library), AppManifest(AppId, installName));
        return game;
    }

    /// <summary>Creates the markers needed for discovery without loading game code.</summary>
    private static void CreateGame(string game)
    {
        string managed = Directory.CreateDirectory(Path.Combine(game, "Sea Power_Data", "Managed")).FullName;
        Directory.CreateDirectory(Path.Combine(game, "BepInEx"));
        File.WriteAllText(Path.Combine(game, "Sea Power.exe"), "placeholder executable");
        File.WriteAllText(Path.Combine(managed, "Seapower-Scripts.dll"), "placeholder scripts");
    }

    /// <summary>Returns the app manifest path for the specified Steam library.</summary>
    private static string ManifestPath(string library) => Path.Combine(library, "steamapps", "appmanifest_1286220.acf");

    /// <summary>Produces a Steam app manifest with the requested app ID and install directory.</summary>
    private static string AppManifest(string appId, string installDirectory) =>
        $$""" "AppState" { "appid" {{Quote(appId)}} "installdir" {{Quote(installDirectory)}} } """;

    /// <summary>Lists the default and additional Steam libraries in the current nested format.</summary>
    private static void WriteLibraries(string steam, params string[] additionalLibraries)
    {
        string steamApps = Directory.CreateDirectory(Path.Combine(steam, "steamapps")).FullName;
        string[] libraries = [steam, .. additionalLibraries];
        var content = new StringBuilder().AppendLine("\"libraryfolders\" {");
        for (int index = 0; index < libraries.Length; index++)
        {
            string library = libraries[index];
            string apps = File.Exists(ManifestPath(library)) ? """ "1286220" "1" """ : string.Empty;
            content.AppendLine($$""" "{{index}}" { "path" {{Quote(library)}} "apps" { {{apps}} } } """);
        }

        File.WriteAllText(Path.Combine(steamApps, "libraryfolders.vdf"), content.AppendLine("}").ToString());
    }

    /// <summary>Quotes a value and escapes Windows path separators and embedded quotes.</summary>
    private static string Quote(string value) => "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";

    /// <summary>Attempts to create the escape used by the link checks on the current filesystem.</summary>
    private static bool TryLink(string path, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(path, target);
            return true;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException)
        {
            Console.WriteLine($"  Skipped directory link check because link creation failed ({exception.GetType().Name}).");
            return false;
        }
    }

    /// <summary>Checks the exact native paths used for discovery, live control, and client state.</summary>
    private static void CheckPaths(string game, Installation installation)
    {
        string sounding = Path.Combine(game, "BepInEx", "Sounding");
        if (installation.GameDirectory != game ||
            installation.ControlDirectory != Path.Combine(sounding, "Control") ||
            installation.ClientDirectory != Path.Combine(sounding, "Client"))
        {
            throw new InvalidOperationException($"Discovery resolved incorrect installation or storage paths for '{game}'.");
        }
    }

    /// <summary>Requires a structured client diagnostic for the given rejected discovery.</summary>
    private static void Reject(Func<Installation> discover, string scenario, string? expectedCode = null)
    {
        try
        {
            discover();
        }
        catch (ClientException exception)
        {
            if (!string.IsNullOrWhiteSpace(exception.Code) && (expectedCode is null || exception.Code == expectedCode))
                return;

            throw new InvalidOperationException($"Unexpected discovery code '{exception.Code}' for {scenario}.", exception);
        }

        throw new InvalidOperationException($"Discovery accepted {scenario}.");
    }

    /// <summary>Records entry names and file bytes in a small fixture tree without links.</summary>
    private static string[] Snapshot(string root) => Directory
        .EnumerateFileSystemEntries(root, "*", SearchOption.AllDirectories)
        .Order(StringComparer.Ordinal)
        .Select(path => Directory.Exists(path)
            ? Path.GetRelativePath(root, path) + Path.DirectorySeparatorChar
            : Path.GetRelativePath(root, path) + "\n" + Convert.ToHexString(File.ReadAllBytes(path)))
        .ToArray();

    /// <summary>Checks that discovery left the fixture's entries and contents intact.</summary>
    private static void CheckUnchanged(string root, string[] before)
    {
        if (!before.SequenceEqual(Snapshot(root), StringComparer.Ordinal))
            throw new InvalidOperationException("Installation discovery changed the fixture's directories or files.");
    }
}
