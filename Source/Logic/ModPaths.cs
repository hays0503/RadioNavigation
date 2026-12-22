using System;
using System.IO;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Mods;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Location of the mod's own folder. The game reports it through
    /// <see cref="ModManager"/>, so the mod also works from a Steam Workshop
    /// folder or under another folder name. Falls back to the manual-install
    /// location (persistentDataPath/Mods/RadioNavigation) when the lookup fails.
    /// </summary>
    internal static class ModPaths
    {
        private const string FolderName = "RadioNavigation";
        private static string root;

        /// <summary>Absolute path of the mod folder.</summary>
        internal static string Root
        {
            get
            {
                if (root == null)
                {
                    string resolved = ResolveFromModManager();
                    if (resolved != null)
                        root = resolved;
                    else
                        return Path.Combine(Path.Combine(Application.persistentDataPath, "Mods"), FolderName);
                }
                return root;
            }
        }

        /// <summary>Path inside the mod folder, e.g. Combine("Source", "Data").</summary>
        internal static string Combine(params string[] parts)
        {
            string path = Root;
            for (int i = 0; i < parts.Length; i++)
                path = Path.Combine(path, parts[i]);
            return path;
        }

        private static string ResolveFromModManager()
        {
            try
            {
                ModManager manager = ScriptableObjectSingleton.LoadSingleton<ModManager>();
                if (manager == null)
                    return null;
                Mod mod = manager.GetMod(typeof(ModPaths).Assembly);
                if (mod == null || string.IsNullOrEmpty(mod.Path) || !Directory.Exists(mod.Path))
                    return null;
                return mod.Path;
            }
            catch (Exception ex)
            {
                if (WarnOnce.ShouldLog("ModPaths.Resolve"))
                    Debug.LogWarning("[RadioNav][Main] mod folder lookup failed, using the default Mods path: " + ex.Message);
                return null;
            }
        }
    }
}
