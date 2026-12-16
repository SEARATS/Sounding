// Sounding · Steam library metadata
//
// Purpose
//   Resolve the manifest Steam registered for the game instead of guessing an executable.
// Responsibilities
//   Read bounded KeyValues documents and extract library paths and a single safe game name.

using System.Text;

namespace Sounding.Client;

internal sealed class SteamMetadata
{
    private readonly Dictionary<string, string> values = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, SteamMetadata> groups = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Reads both the numbered path layout and the newer nested library records.</summary>
    internal static IEnumerable<string> Libraries(string path)
    {
        var folders = Read(path, "libraryfolders");
        foreach (var (index, entry) in folders.groups)
            if (uint.TryParse(index, out _)) yield return entry.Required("path");
        foreach (var (index, value) in folders.values)
            if (uint.TryParse(index, out _)) yield return value;
    }

    /// <summary>Accepts only the expected app and a single portable directory component.</summary>
    internal static string GameName(string path, string appId)
    {
        var app = Read(path, "AppState");
        string name = app.Required("installdir");
        if (app.Required("appid") != appId || name.IndexOfAny(['/', '\\', ':', '\0']) >= 0 ||
            name.EndsWith('.') || name.EndsWith(' ') || name.Any(char.IsControl))
            throw Invalid();
        return name;
    }

    /// <summary>Reads one top-level section with bounded depth and no duplicate keys.</summary>
    private static SteamMetadata Read(string path, string section)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        if (file.Length > 4 * 1024 * 1024) throw Invalid();
        var bytes = new byte[file.Length];
        file.ReadExactly(bytes);
        try
        {
            string text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
            int cursor = 0;
            // Preserve the opening quote as a token marker so empty values and braces
            // in quoted strings are distinct from end of input and section delimiters.
            string Token()
            {
                while (cursor < text.Length)
                {
                    if (char.IsWhiteSpace(text[cursor])) { cursor++; continue; }
                    if (!text.AsSpan(cursor).StartsWith("//")) break;
                    while (cursor < text.Length && text[cursor] != '\n') cursor++;
                }
                if (cursor == text.Length) return "";
                char c = text[cursor++];
                if (c is '{' or '}') return c.ToString();
                if (c != '"') throw Invalid();
                var value = new StringBuilder();
                while (cursor < text.Length)
                {
                    c = text[cursor++];
                    if (c == '"') return "\"" + value;
                    if (c == '\\' && cursor < text.Length && text[cursor] is '\\' or '"') c = text[cursor++];
                    value.Append(c);
                }
                throw Invalid();
            }

            SteamMetadata Group(int depth)
            {
                if (depth > 16) throw Invalid();
                var result = new SteamMetadata();
                while (true)
                {
                    string key = Token();
                    if (key == "}") return result;
                    if (!key.StartsWith('"')) throw Invalid();
                    key = key[1..];
                    if (result.groups.ContainsKey(key) || result.values.ContainsKey(key)) throw Invalid();
                    string value = Token();
                    if (value == "{") result.groups.Add(key, Group(depth + 1));
                    else if (value.StartsWith('"')) result.values.Add(key, value[1..]);
                    else throw Invalid();
                }
            }

            if (!string.Equals(Token(), "\"" + section, StringComparison.OrdinalIgnoreCase) || Token() != "{") throw Invalid();
            var root = Group(1);
            return Token() == "" ? root : throw Invalid();
        }
        catch (DecoderFallbackException) { throw Invalid(); }
    }

    /// <summary>Rejects a missing or empty field before resolving a path.</summary>
    private string Required(string name) =>
        values.TryGetValue(name, out string? value) && !string.IsNullOrWhiteSpace(value) ? value : throw Invalid();

    /// <summary>Reports a malformed manifest without exposing its contents.</summary>
    private static ClientException Invalid() => new("invalid_parameters", "Invalid Steam installation metadata.");
}
