// Sounding · Installation-wide controller identity
//
// Purpose
//   Share one durable identity among invocations using the same controller name.
// Responsibilities
//   Validate portable names, arbitrate simultaneous creation, and isolate pending
//   mutations without redirecting storage to a user profile or capture location.
// Design references
//   §§57–59, 67, and 110 of the development specification.

using System.Text;
using System.Text.Json;

namespace Sounding.Client;

internal sealed class ControllerStore
{
    internal Installation Installation { get; }
    internal Guid Id { get; }
    internal string Name => name;
    internal string Pending { get; }
    private readonly string name, directory, identity;

    /// <summary>Reads the installed identity after any creation race and refuses a malformed winner.</summary>
    internal ControllerStore(Installation installation, string name, bool create = true)
    {
        ValidateName(name);
        Installation = installation;
        this.name = name;
        installation.CheckDirectories();
        string root = Path.Combine(installation.GameDirectory, "BepInEx");
        foreach (string part in new[] { "Sounding", "Client", "Controllers", name })
        {
            if (create) root = Child(root, part);
            else
            {
                root = Path.Combine(root, part);
                Paths.Generated(installation, root);
                if (!Paths.Check(root, directory: true)) throw new DirectoryNotFoundException();
            }
        }
        directory = root;
        identity = Path.Combine(directory, "controller.json");
        Pending = Path.Combine(directory, "Pending");
        Paths.Generated(installation, identity);
        if (!Paths.Check(identity))
        {
            if (!create)
                throw new ClientException("conflicting_evidence", "The controller directory has no identity.");
            var bytes = JsonSerializer.SerializeToUtf8Bytes(new
            {
                file_type = "sounding.client.controller", schema_version = "1.0",
                controller_name = name, controller_guid = Guid.NewGuid()
            });
            ControlFiles.Save(installation, identity, bytes, replace: false);
        }
        Id = ReadIdentity();
    }

    /// <summary>Rejects names that would select another directory or a Windows device on either platform.</summary>
    internal static void ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name) || name != name.Trim() || name.EndsWith('.') ||
            name.Any(c => char.IsControl(c) || "<>:\"/\\|?*".Contains(c)) ||
            name.EnumerateRunes().Any(r => r == Rune.ReplacementChar))
            throw new ClientException("invalid_parameters", "Expected one portable controller directory name.");
        string device = name.Split('.')[0].TrimEnd().ToUpperInvariant();
        if (device is "CON" or "PRN" or "AUX" or "NUL" or "CONIN$" or "CONOUT$" ||
            device.Length == 4 && device[..3] is "COM" or "LPT" && "123456789¹²³".Contains(device[3]))
            throw new ClientException("invalid_parameters", "Reserved controller directory name.");
        if (Encoding.UTF8.GetByteCount(name) > 255)
            throw new ClientException("path_too_long", "Controller name exceeds the portable component limit.");
    }

    /// <summary>Checks the spelling and kind of each component before and after first use.</summary>
    private string Child(string parent, string leaf)
    {
        Paths.Check(parent, directory: true, required: true);
        string path = Path.Combine(parent, leaf);
        Paths.Generated(Installation, path);
        if (!Paths.Check(path, directory: true)) Directory.CreateDirectory(path);
        Paths.Check(path, directory: true, required: true);
        return path;
    }

    /// <summary>Validates the name and GUID together so a copied or damaged file cannot assume ownership.</summary>
    private Guid ReadIdentity()
    {
        byte[] bytes = ControlFiles.ReadDocument(Installation, identity, Wire.MaxBytes) ??
            throw new ClientException("path_not_found", "Controller identity is missing.");
        var value = Wire.Parse(bytes);
        Wire.Header(value, "controller", "client");
        if (value.GetProperty("controller_name").GetString() != name) throw new FormatException();
        return Wire.OptionalId(value, "controller_guid") ?? throw new FormatException();
    }

    /// <summary>Checks for an identity replacement or redirected ancestor since the handle was opened.</summary>
    internal bool Check(bool createPending = false)
    {
        Installation.CheckDirectories();
        Paths.Check(Installation.ClientDirectory, directory: true, required: true);
        Paths.Check(Path.GetDirectoryName(directory)!, directory: true, required: true);
        Paths.Check(directory, directory: true, required: true);
        if (ReadIdentity() != Id)
            throw new ClientException("conflicting_evidence", "The stored controller has changed.");
        if (createPending) Child(directory, "Pending");
        return Paths.Check(Pending, directory: true);
    }

    /// <summary>Lists candidate IDs without treating filenames as evidence of submission.</summary>
    internal IReadOnlyList<Guid> List()
    {
        if (!Check()) return [];
        var result = new List<Guid>();
        foreach (string path in Directory.EnumerateFiles(Pending))
        {
            if (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(path), "D", out var id) ||
                !path.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            if (id == Guid.Empty || Path.GetFileName(path) != $"{id:D}.json")
                throw new ClientException("conflicting_evidence", "Unexpected pending filename.");
            result.Add(id);
        }
        return result;
    }

    /// <summary>Maps storage failures without discarding the underlying filesystem or format diagnostic.</summary>
    internal static ClientException Failure(Exception error) => error switch
    {
        ClientException client => client,
        IOException or UnauthorizedAccessException => ClientException.FromFile(error),
        _ => new ClientException("conflicting_evidence", "The stored client record is invalid.", error)
    };
}
