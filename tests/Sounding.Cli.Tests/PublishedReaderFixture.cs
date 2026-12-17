// Sounding · Published reader fixtures
//
// Purpose
//   Detect lost data contracts in the standalone, trimmed executable.
// Responsibilities
//   Use the recorder fixtures to supply both historical schemas, pass them across
//   the process boundary, and check their identities and nested report fields.

extern alias recorder;

using System.Text.Json;
using static Sounding.Cli.Tests.ProcessFixture;

namespace Sounding.Cli.Tests;

internal static class PublishedReaderFixture
{
    /// <summary>Requires the selected executable to read each legacy directory without an installation.</summary>
    internal static async Task RunAsync(string cli)
    {
        var root = Directory.CreateTempSubdirectory("sounding-history-");
        try
        {
            string home = root.CreateSubdirectory("home").FullName;
            foreach (int minor in new[] { 0, 1 })
            {
                Guid session = Guid.NewGuid();
                string path = recorder::RecordingLibraryFixture.Legacy(root.FullName, session, minor);
                var read = await InvokeAsync(cli, home, "inspect", "--path", path, "--verbose", "--json");
                Check(read.ExitCode == 0 && read.Error.Length == 0, $"Could not inspect schema 1.{minor}.");
                using var document = JsonDocument.Parse(read.Output);
                var result = document.RootElement.GetProperty("result");
                var capture = result.GetProperty("capture");
                Check(capture.GetProperty("session_guid").GetGuid() == session &&
                    capture.GetProperty("capture_guid").GetGuid() == Guid.Parse(Path.GetFileName(path)) &&
                    capture.GetProperty("scenario").GetString() == "Legacy" &&
                    result.GetProperty("details").GetProperty("segments")[0].GetProperty("segment").GetInt32() == 1,
                    $"Schema 1.{minor} lost historical capture evidence.");
            }
        }
        finally { root.Delete(recursive: true); }
    }
}
