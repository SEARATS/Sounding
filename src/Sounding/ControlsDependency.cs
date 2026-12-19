// Sounding · Bundled Controls compatibility
//
// Purpose
//   Validate the effective Controls image selected by Keel before enabling Sounding.
// Responsibilities
//   Require the approved release and keep a failed startup from reaching the UI or recorder.

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;

namespace Sounding
{
    internal static class ControlsDependency
    {
        internal const string Id = "crimean-tom.controls";
        internal const string ReleaseHash = "3D24A34A08AB0688F711721A533708C248095B29F065DEF8D4800E93283BF15F";
        private static readonly Version ReleaseVersion = new Version(0, 4, 0, 0);

        /// <summary>Checks the loader's running state and the single loaded Controls assembly.</summary>
        /// <param name="keel">The compatible Keel entry type found by the startup probe.</param>
        /// <param name="assemblies">A snapshot of the process's loaded assemblies.</param>
        /// <returns>Null for the approved release, otherwise a diagnostic for the user.</returns>
        /// <remarks>Call once per enable on the game thread. The caller handles reflection and file failures.</remarks>
        internal static string? Check(Type? keel, IEnumerable<Assembly> assemblies)
        {
            var running = keel?.GetMethod("IsRunning", BindingFlags.Public | BindingFlags.Static,
                binder: null, types: new[] { typeof(string) }, modifiers: null);
            if (running?.ReturnType != typeof(bool) || !true.Equals(running.Invoke(null, new object[] { Id })))
                return "Keel has no running Controls & Settings plugin";

            var images = assemblies.Where(image => image.GetName().Name == "Controls").Take(2).ToArray();
            if (images.Length != 1)
                return images.Length == 0 ? "No Controls assembly is loaded" : "Multiple Controls assemblies are loaded";

            Assembly image = images[0];
            var version = image.GetName().Version;
            if (version != ReleaseVersion)
                return $"Controls assembly version {version} differs from the approved {ReleaseVersion}";
            if (image.IsDynamic || string.IsNullOrEmpty(image.Location))
                return "The loaded Controls assembly has no verifiable file";

            using var file = File.OpenRead(image.Location);
            using var sha256 = SHA256.Create();
            string digest = BitConverter.ToString(sha256.ComputeHash(file)).Replace("-", "");
            return digest == ReleaseHash ? null : "The loaded Controls.dll does not match the release hash";
        }
    }
}
