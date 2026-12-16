// Sounding · Protocol path checks
//
// Purpose
//   Keep both native clients on the same paths as the plugin.
// Responsibilities
//   Reject redirects and case collisions, and budget generated paths separately
//   from existing data that may still be readable.

namespace Sounding.Client;

internal static class Paths
{
    /// <summary>Requires a native absolute path before applying platform normalization.</summary>
    internal static string Absolute(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathFullyQualified(path) || path.Contains('\0') ||
            path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).Any(p => p is ".." or "."))
            throw new ClientException("invalid_parameters", "An absolute installation path without traversal is required.");
        return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path));
    }

    /// <summary>Checks the selected directory itself and rejects a misspelled leaf on Windows too.</summary>
    internal static string Root(string path)
    {
        string root = Absolute(path);
        Check(root, directory: true, required: true);
        return root;
    }

    /// <summary>Returns a required child directory after inspecting the exact entry.</summary>
    internal static string DirectoryIn(string parent, string name)
    {
        string path = Path.Combine(parent, name);
        Check(path, directory: true, required: true);
        return path;
    }

    /// <summary>Allows an absent optional entry, but rejects aliases, links, and the wrong file kind.</summary>
    internal static bool Check(string path, bool directory = false, bool required = false)
    {
        string? parent = Path.GetDirectoryName(path);
        if (parent == null) throw new ClientException("invalid_parameters", "A filesystem root is not an installation.");
        string name = Path.GetFileName(path);
        bool found = false;
        try
        {
            foreach (string entry in Directory.EnumerateFileSystemEntries(parent))
            {
                string actual = Path.GetFileName(entry);
                if (!string.Equals(actual, name, StringComparison.OrdinalIgnoreCase)) continue;
                var attributes = File.GetAttributes(entry);
                if (found || actual != name || attributes.HasFlag(FileAttributes.ReparsePoint) ||
                    directory != attributes.HasFlag(FileAttributes.Directory))
                    throw new ClientException("invalid_parameters", "Conflicting case, link, or unexpected path type.");
                found = true;
            }
        }
        catch (DirectoryNotFoundException) when (!required) { return false; }
        if (!found && required) throw new ClientException("path_not_found", "A required installation component is missing.");
        return found;
    }

    /// <summary>Checks both observed absolute names. A Proton drive may map to any library prefix.</summary>
    internal static void Generated(Installation installation, string path)
    {
        int suffix = path.Length - installation.GameDirectory.Length;
        if (path.Length > 240 || installation.ProtonGameDirectory?.Length + suffix > 240)
            throw new ClientException("path_budget_exceeded", "The generated control path exceeds 240 UTF-16 code units.");
    }
}
