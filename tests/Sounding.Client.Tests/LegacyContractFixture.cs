// Sounding · Historical contract preservation
//
// Purpose
//   Check the limited trimming exception for the 1.x data contract reader.
// Responsibilities
//   Walk each declared data member and reject new unpreserved types or open-ended payloads.

using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using System.Runtime.Serialization;

namespace Sounding.Client.Tests;

internal static class LegacyContractFixture
{
    /// <summary>Compares the complete contract graph with the reader's explicit linker dependencies.</summary>
    internal static void Run()
    {
        var read = typeof(CaptureReader).GetMethod("ReadLegacy", BindingFlags.NonPublic | BindingFlags.Static)!;
        var preserved = read.GetCustomAttributes<DynamicDependencyAttribute>()
            .Where(a => a.MemberTypes == DynamicallyAccessedMemberTypes.All).Select(a => a.Type).ToHashSet();
        var visited = new HashSet<Type>();
        Visit(typeof(CaptureManifest));
        if (!preserved.SetEquals(visited)) throw new InvalidOperationException("Update the historical reader dependencies.");

        void Visit(Type type)
        {
            if (type.IsArray) { Visit(type.GetElementType()!); return; }
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsPrimitive || type == typeof(string) || !visited.Add(type)) return;
            if (!type.IsDefined(typeof(DataContractAttribute)) || !type.IsSealed || type.IsDefined(typeof(KnownTypeAttribute)))
                throw new InvalidOperationException($"Review the historical contract for {type.Name}.");
            foreach (var member in type.GetMembers(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
                if (member.IsDefined(typeof(DataMemberAttribute)))
                    Visit(member is FieldInfo field ? field.FieldType : ((PropertyInfo)member).PropertyType);
        }
    }
}
