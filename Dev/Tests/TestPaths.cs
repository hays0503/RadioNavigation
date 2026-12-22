using System;
using System.IO;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// Where the tests start looking for the mod's own files (Source/Data,
    /// Books, T3PLLa38, Manifest.json): they walk up from <see cref="SearchStart"/>.
    ///
    /// By default that is the test binary folder, which only finds the mod when
    /// the tests are built inside it. Set RADIONAV_MOD_ROOT to the mod folder to
    /// build and run them anywhere else (e.g. --artifacts-path outside the mod);
    /// otherwise every data-backed test fails with "not found" and real
    /// regressions hide among them.
    /// </summary>
    internal static class TestPaths
    {
        internal const string ModRootVariable = "RADIONAV_MOD_ROOT";

        internal static string SearchStart
        {
            get
            {
                string root = Environment.GetEnvironmentVariable(ModRootVariable);
                return !string.IsNullOrEmpty(root) && Directory.Exists(root) ? root : AppContext.BaseDirectory;
            }
        }
    }
}
