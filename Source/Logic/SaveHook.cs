using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Game-independent half of <see cref="SaveHooks"/>: one guarded handler on a
    /// SavesManager event, its removal by key, and the guarded Loaded-queue helper.
    ///
    /// A hook is recognised by type name and by its public <see cref="Key"/> field
    /// read through reflection, so the hook of another assembly copy (the game
    /// loads a new copy on every hot reload and never unloads the old one) is
    /// found and replaced as well.
    /// </summary>
    internal sealed class SaveHook
    {
        internal const string KeyFieldName = "Key";
        private const string LogPrefix = "[RadioNav][SaveHooks] ";

        /// <summary>Participant key, e.g. "SextantSave". Public instance field on purpose: see the class summary.</summary>
        public readonly string Key;
        private readonly string eventName;
        private readonly Action action;
        private readonly Action<Queue<Action>> loadedAction;

        internal SaveHook(string key, string eventName, Action action)
        {
            Key = key;
            this.eventName = eventName;
            this.action = action;
        }

        internal SaveHook(string key, string eventName, Action<Queue<Action>> loadedAction)
        {
            Key = key;
            this.eventName = eventName;
            this.loadedAction = loadedAction;
        }

        /// <summary>Handler for the parameterless events (LoadingInitialization, SavingStarted).</summary>
        public void Run()
        {
            Guard(Key, eventName, action);
        }

        /// <summary>Handler for SavesManager.Loaded.</summary>
        public void RunLoaded(Queue<Action> queue)
        {
            Guard(Key, eventName, delegate { loadedAction(queue); });
        }

        /// <summary>
        /// Runs a participant's step. An exception is logged and swallowed: thrown
        /// back into the game it would abort the game's own save or load, and skip
        /// every handler subscribed after this one.
        /// </summary>
        internal static void Guard(string key, string what, Action body)
        {
            if (body == null)
                return;
            try
            {
                body();
            }
            catch (Exception e)
            {
                Debug.LogError(LogPrefix + key + " " + what + " failed; the game's save/load continues: " + e);
            }
        }

        /// <summary>
        /// Queues a guarded action on the game's Loaded queue (drained one action
        /// per frame after all Loaded handlers ran). With <paramref name="atTail"/>
        /// the action is queued from the queue itself, i.e. after every action the
        /// other Loaded handlers queue in the same call. A null queue runs it now.
        /// </summary>
        internal static void Enqueue(Queue<Action> queue, string key, Action action, bool atTail)
        {
            Action guarded = delegate { Guard(key, "queued load step", action); };
            if (queue == null)
            {
                guarded();
                return;
            }
            if (atTail)
                queue.Enqueue(delegate { queue.Enqueue(guarded); });
            else
                queue.Enqueue(guarded);
        }

        /// <summary>
        /// Removes from an event's invocation list every hook with this key (from
        /// any assembly copy) and every handler declared directly on
        /// <paramref name="legacyOwnerFullName"/>, i.e. subscribed by code from
        /// before SaveHooks. Returns <paramref name="handlers"/> unchanged when
        /// nothing matched.
        /// </summary>
        internal static Delegate RemoveKeyed(Delegate handlers, string key, string legacyOwnerFullName)
        {
            if (handlers == null)
                return null;
            Delegate[] list = handlers.GetInvocationList();
            var kept = new List<Delegate>(list.Length);
            for (int i = 0; i < list.Length; i++)
            {
                if (!Matches(list[i], key, legacyOwnerFullName))
                    kept.Add(list[i]);
            }
            return kept.Count == list.Length ? handlers : Delegate.Combine(kept.ToArray());
        }

        private static bool Matches(Delegate handler, string key, string legacyOwnerFullName)
        {
            object target = handler.Target;
            if (target != null && target.GetType().FullName == typeof(SaveHook).FullName)
            {
                FieldInfo field = target.GetType().GetField(KeyFieldName, BindingFlags.Public | BindingFlags.Instance);
                return field != null && string.Equals(field.GetValue(target) as string, key, StringComparison.Ordinal);
            }
            MethodInfo method = handler.Method;
            return legacyOwnerFullName != null && method != null && method.DeclaringType != null
                && string.Equals(method.DeclaringType.FullName, legacyOwnerFullName, StringComparison.Ordinal);
        }
    }
}
