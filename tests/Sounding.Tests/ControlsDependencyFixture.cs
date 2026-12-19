// Sounding · Bundled Controls checks
//
// Purpose
//   Exercise the production dependency check without starting Sea Power.
// Responsibilities
//   Verify the staged image and reject missing, inactive, ambiguous, and altered images.

using System.Reflection;
using System.Reflection.Emit;
using Sounding;
using static WriterFixture;

internal static class ControlsDependencyFixture
{
    private static bool running;

    /// <summary>Reports the requested plugin's state through the same method signature as Keel.</summary>
    public static bool IsRunning(string id) => running && id == ControlsDependency.Id;

    /// <summary>Checks loader and image failures and verifies the actual packaged release.</summary>
    internal static void Run(string path)
    {
        var image = Assembly.LoadFile(Path.GetFullPath(path));
        var keel = typeof(ControlsDependencyFixture);
        running = false;
        Check(ControlsDependency.Check(keel, [image])?.Contains("no running") == true,
            "An inactive Controls plugin was accepted.");
        running = true;
        Check(ControlsDependency.Check(keel, [])?.Contains("No Controls assembly") == true,
            "A missing image was accepted.");
        var old = AssemblyBuilder.DefineDynamicAssembly(new AssemblyName("Controls, Version=0.3.0.0"), AssemblyBuilderAccess.Run);
        Check(ControlsDependency.Check(keel, [old])?.Contains("version") == true,
            "An old Controls image was accepted.");
        Check(ControlsDependency.Check(keel, [image, old])?.Contains("Multiple") == true,
            "Ambiguous Controls assemblies were accepted.");
        Check(ControlsDependency.Check(keel, [image]) == null, "The staged Controls release failed validation.");

        string folder = Scratch();
        try
        {
            string changed = Path.Combine(folder, "Controls.dll");
            File.Copy(path, changed);
            using (var file = File.Open(changed, FileMode.Append)) file.WriteByte(0);
            var altered = Assembly.Load(File.ReadAllBytes(changed));
            Check(ControlsDependency.Check(keel, [altered])?.Contains("no verifiable file") == true,
                "An image loaded without an on-disk path was accepted.");
        }
        finally { Directory.Delete(folder, true); }
        Console.WriteLine($"PASS Controls dependency and staged release SHA-256 {ControlsDependency.ReleaseHash}");
    }
}
