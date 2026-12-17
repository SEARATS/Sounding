// Sounding · Installed assembly metadata
//
// Purpose
//   Identify local build files without executing code from the installation.
// Responsibilities
//   Read managed metadata, inspect the Keel API shape, and retain only safe build identifiers.
// Design references
//   Sections 02, 41, 42, 118, and 147.

using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Text.RegularExpressions;

namespace Sounding.Cli;

internal sealed record ComponentMetadata(Version Version, string? Revision, bool? KeelApi)
{
    /// <summary>Checks the assembly identity and reads a literal Keel version when the assembly supplies it.</summary>
    /// <param name="file">Validated regular file under a known installation directory.</param>
    /// <param name="expected">Simple name of the requested component.</param>
    /// <returns>Version and available API evidence, or null for an invalid or different assembly.</returns>
    internal static ComponentMetadata? Read(string file, string expected)
    {
        try
        {
            using var stream = File.OpenRead(file);
            using var pe = new PEReader(stream);
            if (!pe.HasMetadata) return null;
            var reader = pe.GetMetadataReader();
            if (!reader.IsAssembly) return null;
            var assembly = reader.GetAssemblyDefinition();
            if (reader.GetString(assembly.Name) != expected) return null;
            Version version = assembly.Version;
            bool? api = expected == "SeaPowerKeel" ? CheckKeel(reader, ref version) : null;
            return new(version, RevisionOf(reader, assembly), api);
        }
        catch (Exception e) when (e is BadImageFormatException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>Accepts only a hexadecimal commit suffix from informational version metadata.</summary>
    internal static string? Commit(string? value)
    {
        var parts = value?.Split('+');
        return parts is [_, var suffix] && Regex.IsMatch(suffix, @"\A[0-9A-Fa-f]{7,64}\z") ? suffix : null;
    }

    /// <summary>Reads only the assembly informational version and discards arbitrary build text.</summary>
    private static string? RevisionOf(MetadataReader reader, AssemblyDefinition assembly)
    {
        foreach (var handle in assembly.GetCustomAttributes())
        {
            var attribute = reader.GetCustomAttribute(handle);
            if (attribute.Constructor.Kind != HandleKind.MemberReference) continue;
            var parent = reader.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent;
            if (parent.Kind != HandleKind.TypeReference) continue;
            var type = reader.GetTypeReference((TypeReferenceHandle)parent);
            if (reader.GetString(type.Name) != nameof(AssemblyInformationalVersionAttribute)) continue;
            var blob = reader.GetBlobReader(attribute.Value);
            if (blob.ReadUInt16() == 1) return Commit(blob.ReadSerializedString());
        }
        return null;
    }

    /// <summary>Finds a public, parameterless method with the expected static or instance binding.</summary>
    private static BlobReader? Method(MetadataReader reader, TypeDefinition type, string name, bool shared)
    {
        foreach (var handle in type.GetMethods())
        {
            var method = reader.GetMethodDefinition(handle);
            if ((method.Attributes & MethodAttributes.MemberAccessMask) != MethodAttributes.Public ||
                method.Attributes.HasFlag(MethodAttributes.Static) != shared || reader.GetString(method.Name) != name)
                continue;
            var signature = reader.GetBlobReader(method.Signature);
            if (!signature.ReadSignatureHeader().IsGeneric && signature.ReadCompressedInteger() == 0) return signature;
        }
        return null;
    }

    /// <summary>Checks the same two public Boolean properties required by the plugin's Keel UI probe.</summary>
    private static bool HasFlag(MetadataReader reader, TypeDefinition type, string name)
    {
        foreach (var handle in type.GetProperties())
        {
            var property = reader.GetPropertyDefinition(handle);
            if (reader.GetString(property.Name) != name) continue;
            var getter = property.GetAccessors().Getter;
            if (getter.IsNil) return false;
            string method = reader.GetString(reader.GetMethodDefinition(getter).Name);
            return Method(reader, type, method, false)?.ReadSignatureTypeCode() == SignatureTypeCode.Boolean;
        }
        return false;
    }

    /// <summary>Leaves computed versions and external state types unverified without invoking the plugin.</summary>
    private static bool? CheckKeel(MetadataReader reader, ref Version version)
    {
        foreach (var handle in reader.TypeDefinitions)
        {
            var type = reader.GetTypeDefinition(handle);
            if (reader.GetString(type.Namespace) != "SeaPowerKeel" || reader.GetString(type.Name) != "Keel") continue;
            if (Method(reader, type, "GetUiState", true) is not { } signature ||
                signature.ReadSignatureTypeCode() != SignatureTypeCode.TypeHandle) return false;
            var result = signature.ReadTypeHandle();
            if (result.Kind != HandleKind.TypeDefinition) return null;
            var state = reader.GetTypeDefinition((TypeDefinitionHandle)result);
            if (!HasFlag(reader, state, "StartupComplete") || !HasFlag(reader, state, "ReportOpen")) return false;
            foreach (var fieldHandle in type.GetFields())
            {
                var field = reader.GetFieldDefinition(fieldHandle);
                if (reader.GetString(field.Name) != "Version" ||
                    (field.Attributes & FieldAttributes.FieldAccessMask) != FieldAttributes.Public ||
                    !field.Attributes.HasFlag(FieldAttributes.Static)) continue;
                var data = reader.GetBlobReader(field.Signature);
                data.ReadSignatureHeader();
                if (data.ReadSignatureTypeCode() != SignatureTypeCode.String) return false;
                var literal = field.GetDefaultValue();
                if (literal.IsNil) return null;
                var text = reader.GetBlobReader(reader.GetConstant(literal).Value);
                if (!Version.TryParse(text.ReadUTF16(text.Length), out var value) || value.Build < 0) return false;
                version = value;
                return true;
            }
            return false;
        }
        return false;
    }
}
