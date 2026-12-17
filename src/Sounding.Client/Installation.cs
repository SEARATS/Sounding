// Sounding · Sea Power installation discovery
//
// Purpose
//   Bind the native client to one installation shared with the Windows player.
// Responsibilities
//   Resolve Steam app 1286220, check the observed game path when supplied, and
//   derive control and client paths without creating files or loading assemblies.
// Design references
//   §§03, 58, 110, and 143 of the development specification.

using Microsoft.Win32;

namespace Sounding.Client;

/// <summary>The verified game root and its installation-wide Sounding locations.</summary>
public sealed class Installation
{
    private const string AppId = "1286220";
    public string GameDirectory { get; }
    public string ControlDirectory { get; }
    public string ClientDirectory { get; }
    public string? ProtonGameDirectory { get; }

    // Count application bytes across all controllers sharing this installation handle.
    private long readBytes, writtenBytes;
    public long BytesRead => Interlocked.Read(ref readBytes);
    public long BytesWritten => Interlocked.Read(ref writtenBytes);

    // A fixture can retire a checked document on this installation without racing a timer.
    internal Action<string>? BeforeDocumentOpen { get; set; }

    /// <summary>Reads the assembly identity of the local StreamingAssets package without loading the plugin.</summary>
    /// <returns>The Sounding assembly version, or null when this installation has no identifiable local package.
    /// This cannot establish which mod is enabled or running.</returns>
    /// <exception cref="ClientException">The package path is unsafe or the metadata cannot be read.</exception>
    public Version? LocalPackageVersion()
    {
        try
        {
            var path = GameDirectory;
            foreach (var folder in new[] { "Sea Power_Data", "StreamingAssets", "Sounding" })
            {
                path = Path.Combine(path, folder);
                if (!Paths.Check(path, directory: true)) return null;
            }
            path = Path.Combine(path, "Sounding.dll");
            if (!Paths.Check(path)) return null;
            var name = System.Reflection.AssemblyName.GetAssemblyName(path);
            return name.Name == "Sounding" ? name.Version : null;
        }
        catch (BadImageFormatException) { return null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw ClientException.FromFile(e);
        }
    }

    /// <summary>Accounts for client file reads separately from Steam discovery and directory enumeration.</summary>
    internal void RecordRead(int count) => Interlocked.Add(ref readBytes, count);

    /// <summary>Charges each attempted payload write, including staging and retries.</summary>
    internal void RecordWrite(int count) => Interlocked.Add(ref writtenBytes, count);

    /// <summary>Checks existing directories without requiring a first run or creating client state.</summary>
    private Installation(string game, string? protonGameDirectory)
    {
        if (protonGameDirectory != null && (protonGameDirectory.Length < 3 ||
            !char.IsAsciiLetter(protonGameDirectory[0]) || protonGameDirectory[1..3] != ":\\" ||
            protonGameDirectory.Contains('/') || protonGameDirectory.Contains('\0') ||
            protonGameDirectory[3..].Split('\\').Any(component => component is "" or "." or "..")))
            throw new ClientException("invalid_parameters", "Expected the player's absolute Windows game path.");
        ProtonGameDirectory = protonGameDirectory;
        GameDirectory = game;
        string root = Path.Combine(game, "BepInEx", "Sounding");
        ControlDirectory = Path.Combine(root, "Control");
        ClientDirectory = Path.Combine(root, "Client");
        CheckDirectories();
        Paths.Check(ClientDirectory, directory: true);
    }

    /// <summary>Rechecks mutable directories before communication, including after a game restart.</summary>
    internal void CheckDirectories()
    {
        Paths.Check(GameDirectory, directory: true, required: true);
        Paths.Check(Path.Combine(GameDirectory, "BepInEx"), directory: true, required: true);
        Paths.Check(Path.GetDirectoryName(ControlDirectory)!, directory: true);
        Paths.Check(ControlDirectory, directory: true);
        Paths.Check(Path.Combine(ControlDirectory, "Responses"), directory: true);
    }

    /// <summary>Verifies an explicitly selected Sea Power installation without loading it.</summary>
    /// <param name="gameDirectory">Absolute native game directory containing Sea Power.exe,
    /// the managed game scripts, and BepInEx. Use the installed spelling without traversal.</param>
    /// <param name="protonGameDirectory">Observed Windows path to the same game in Proton, or null
    /// if unavailable. Used only to check the player's path length.</param>
    /// <returns>Paths for that installation, even if External Control has never run.</returns>
    /// <exception cref="ClientException">The path, casing, required files, or access rights are invalid.</exception>
    public static Installation Open(string gameDirectory, string? protonGameDirectory = null)
    {
        try
        {
            string game = Paths.Root(gameDirectory);
            Paths.Check(Path.Combine(game, "Sea Power.exe"), required: true);
            string data = Paths.DirectoryIn(game, "Sea Power_Data");
            string managed = Paths.DirectoryIn(data, "Managed");
            Paths.Check(Path.Combine(managed, "Seapower-Scripts.dll"), required: true);
            return new Installation(game, protonGameDirectory);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw ClientException.FromFile(e);
        }
    }

    /// <summary>Finds Sea Power in registered Steam libraries, including custom Proton libraries.</summary>
    /// <param name="steamDirectory">Native Steam root, or null to use the Windows registry or the Linux Steam link.</param>
    /// <param name="runningGameDirectory">Optional native path observed for the player, such as
    /// STEAM_COMPAT_INSTALL_PATH under Proton. Supply it to disambiguate or verify the installation.</param>
    /// <param name="protonGameDirectory">Optional Windows game path observed inside Proton.
    /// It contributes a second path budget and never redirects native file access.</param>
    /// <returns>The unique matching installation. A manifest alone does not establish liveness.</returns>
    /// <exception cref="ClientException">Steam metadata is unreadable or unsafe, no install matches,
    /// or multiple installations remain possible.</exception>
    public static Installation Discover(string? steamDirectory = null, string? runningGameDirectory = null,
        string? protonGameDirectory = null)
    {
        try
        {
            string steam = Paths.Absolute(steamDirectory ?? DefaultSteam());
            var link = new DirectoryInfo(steam).ResolveLinkTarget(true);
            steam = Paths.Root(link?.FullName ?? steam);
            string apps = Paths.DirectoryIn(steam, "steamapps");
            var libraries = new HashSet<string>(StringComparer.Ordinal) { steam };
            string metadata = Path.Combine(apps, "libraryfolders.vdf");
            if (Paths.Check(metadata))
            {
                foreach (string path in SteamMetadata.Libraries(metadata))
                    libraries.Add(Paths.Absolute(path));
            }

            string? observed = runningGameDirectory == null ? null : Paths.Root(runningGameDirectory);
            Installation? match = null;
            foreach (string library in libraries)
            {
                // A disconnected secondary drive is common. Never guess a game path from the library order.
                if (!Paths.Check(library, directory: true)) continue;
                string folder = Path.Combine(library, "steamapps");
                if (!Paths.Check(folder, directory: true)) continue;
                string manifest = Path.Combine(folder, $"appmanifest_{AppId}.acf");
                if (!Paths.Check(manifest)) continue;
                string common = Paths.DirectoryIn(folder, "common");
                string game = Path.Combine(common, SteamMetadata.GameName(manifest, AppId));
                if (observed != null && observed != game) continue;
                if (match != null) throw new ClientException("invalid_parameters", "Multiple Sea Power installations match.");
                match = Open(game, protonGameDirectory);
            }
            return match ?? throw new ClientException("path_not_found", "No matching Sea Power installation was found.");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw ClientException.FromFile(e);
        }
    }

    /// <summary>Uses Steam's per-user registration on Windows or the user's native Steam location on Linux.</summary>
    private static string DefaultSteam()
    {
        if (OperatingSystem.IsWindows())
        {
            using var valve = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam");
            if (valve?.GetValue("SteamPath") is string path)
            {
                // Steam can lowercase its registry value. Recover the installed spelling
                // before comparing it with the absolute paths in libraryfolders.vdf.
                string full = Paths.Absolute(path);
                string current = Path.GetPathRoot(full)!.ToUpperInvariant();
                foreach (string part in full[current.Length..].Split(Path.DirectorySeparatorChar))
                {
                    var matches = Directory.EnumerateDirectories(current)
                        .Where(p => string.Equals(Path.GetFileName(p), part, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (matches.Length != 1) throw new ClientException("path_not_found", "Unable to resolve Steam registration.");
                    current = matches[0];
                }
                return current;
            }
            throw new ClientException("path_not_found", "Steam is not registered for this user.");
        }
        string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string steam = Path.Combine(home, ".steam", "steam");
        return Directory.Exists(steam) ? steam : Path.Combine(home, ".local", "share", "Steam");
    }
}
