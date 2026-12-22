using System;
using System.Collections.Generic;
using System.Reflection;
using UBOAT.Game.Core.Serialization;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// The one way mod code listens to the game's SavesManager events
    /// (LoadingInitialization, Loaded, SavingStarted).
    ///
    /// Each participant still attaches at its own moment, so its position among
    /// the game's own handlers is unchanged — several restores depend on it.
    /// What this owns:
    ///  * one hook per key: attaching again (also from another assembly copy)
    ///    first removes the previous hook with that key and the participant's
    ///    pre-SaveHooks handlers;
    ///  * isolation: a participant's exception, in a handler or in an action it
    ///    queued on Loaded (<see cref="Enqueue"/>), is logged and swallowed. It
    ///    can no longer abort the game's save or load, nor skip the others.
    ///
    /// CelestialWorldHost keeps its own instance-scoped subscription: it has a
    /// dedicated lifecycle harness (Dev/CelestialSky.HostTests).
    /// </summary>
    internal static class SaveHooks
    {
        private static readonly string[] EventNames = { "LoadingInitialization", "Loaded", "SavingStarted" };

        internal static void Attach(SavesManager manager, string key,
            Action loadingInitialization = null,
            Action<Queue<Action>> loaded = null,
            Action savingStarted = null,
            Type legacyOwner = null)
        {
            if (manager == null)
                return;
            Detach(manager, key, legacyOwner);
            if (loadingInitialization != null)
                manager.LoadingInitialization += new SaveHook(key, "LoadingInitialization", loadingInitialization).Run;
            if (loaded != null)
                manager.Loaded += new SaveHook(key, "Loaded", loaded).RunLoaded;
            if (savingStarted != null)
                manager.SavingStarted += new SaveHook(key, "SavingStarted", savingStarted).Run;
        }

        /// <summary>Removes the hooks with this key (and the legacy owner's
        /// direct handlers) from all three events.</summary>
        internal static void Detach(SavesManager manager, string key, Type legacyOwner = null)
        {
            if (ReferenceEquals(manager, null))
                return;
            string legacy = legacyOwner != null ? legacyOwner.FullName : null;
            for (int i = 0; i < EventNames.Length; i++)
            {
                FieldInfo field = typeof(SavesManager).GetField(EventNames[i],
                    BindingFlags.Instance | BindingFlags.NonPublic);
                if (field == null)
                    continue;
                Delegate current = field.GetValue(manager) as Delegate;
                Delegate kept = SaveHook.RemoveKeyed(current, key, legacy);
                if (!ReferenceEquals(kept, current))
                    field.SetValue(manager, kept);
            }
        }

        /// <summary>Queues a guarded load step; see <see cref="SaveHook.Enqueue"/>.</summary>
        internal static void Enqueue(Queue<Action> queue, string key, Action action, bool atTail)
        {
            SaveHook.Enqueue(queue, key, action, atTail);
        }
    }
}
