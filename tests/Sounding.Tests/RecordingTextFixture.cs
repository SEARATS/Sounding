// Sounding · Recording text validation fixture
//
// Purpose
//   Exercise the boundaries for shareable recording and investigation text.
// Responsibilities
//   Check empty fields, Unicode text elements, and the storage limit. Exercise
//   rejection of common paths, local identifiers, line breaks, and malformed UTF-16.

using Sounding;

internal static class RecordingTextFixture
{
    /// <summary>Tests both length limits and the specific character and privacy checks applied at input.</summary>
    internal static void Run()
    {
        Check(RecordingText.Valid("", 64, allowEmpty: true), "Optional empty input was rejected.");
        Check(!RecordingText.Valid("", 64, allowEmpty: false), "Required text accepted empty input.");
        Check(!RecordingText.Valid(" \u00a0\u3000", 64, allowEmpty: true), "Whitespace was treated as empty.");

        Check(RecordingText.Valid("Air/Sea", 64, true), "An ordinary slash was treated as a path.");
        Check(!RecordingText.Valid("Log `/var/log/game`", 64, true), "Accepted a backtick-delimited path.");

        const string combined = "\u6d77\u0301";
        foreach (int limit in new[] { 32, 64, 96, 128, 256 })
        {
            string boundary = string.Concat(Enumerable.Repeat(combined, limit));
            Check(RecordingText.Valid(boundary, limit, allowEmpty: false), $"Rejected {limit} text elements.");
            Check(!RecordingText.Valid(boundary + combined, limit, allowEmpty: false),
                $"Accepted more than {limit} text elements.");
        }
        // Keep the text-element count at one while crossing the separate storage limit.
        string longElement = "\u6d77" + new string('\u0301', 7);
        Check(RecordingText.Valid(longElement, 1, allowEmpty: false), "Rejected one text element at the storage bound.");
        Check(!RecordingText.Valid(longElement + "\u0301", 1, allowEmpty: false), "Exceeded the text storage bound.");
        Check(RecordingText.Valid("\U0001f680", 1, allowEmpty: false), "Rejected a supplementary character.");
        Check(RecordingText.Valid(" + 海/空, \"تجربة\" 🧑‍🚀 ", 64, allowEmpty: false),
            "Rejected international text, an ordinary slash, spaces, or other punctuation.");

        foreach ((string value, string subject) in new[]
        {
            ("A\0B", "NUL"), ("A\tB", "tab"), ("A\rB", "carriage return"), ("A\nB", "line feed"),
            ("A\u0085B", "Unicode next line"), ("A\u2028B", "Unicode line separator"),
            ("A\u2029B", "Unicode paragraph separator"), ("A\ud800", "unpaired high surrogate"),
            ("A\udc00B", "unpaired low surrogate"), ("\ud800\ud800\udc00", "consecutive high surrogates"),
            (@"C:\Games\Sea Power", "Windows path"), (@"\\host\share", "UNC path"),
            ("D:/Games/Sea Power", "drive path with forward slashes"), ("/var/log/game", "absolute path"),
            ("Log (/var/log/game)", "embedded absolute path"), ("Log\u00a0/var/log/game", "path after Unicode space"),
            ("Log=\"/var/log/game\"", "quoted path")
        }) Check(!RecordingText.Valid(value, 64, allowEmpty: true), "Accepted " + subject + ".");

        foreach (var (identifier, subject) in new[]
        {
            (Environment.UserName, "account name"), (Environment.MachineName, "machine name")
        })
            if (identifier.Length > 0)
            {
                string text = "Before " + identifier.ToUpperInvariant() + " after";
                Check(!RecordingText.Valid(text, text.Length, allowEmpty: false), "Accepted the local " + subject + ".");
            }
    }

    /// <summary>Fails the fixture with the case-specific message when an expectation is unmet.</summary>
    private static void Check(bool valid, string message)
    {
        if (!valid) throw new InvalidDataException(message);
    }
}
