using System;
using System.Collections.Generic;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Tracks temporarily hidden obstructing crew renderers while seated at the DF station,
    /// keeping renderer lists synchronized across dynamic equipment swaps and guaranteeing idempotent restore.
    /// Zero UnityEngine dependency; offline-testable in RadioNavigation.Tests.
    /// </summary>
    internal sealed class RadioDFCrewVisibility<TChar, TRenderer>
        where TChar : class
        where TRenderer : class
    {
        private sealed class HiddenEntry
        {
            public TChar Character;
            public readonly List<TRenderer> Renderers = new List<TRenderer>();
            public readonly List<bool> PreviousEnabled = new List<bool>();
        }

        private readonly List<HiddenEntry> entries = new List<HiddenEntry>();
        private readonly Func<TChar, bool> isCharAlive;
        private readonly Func<TRenderer, bool> isRendererAlive;
        private readonly Action<TChar, List<TRenderer>> collectRenderers;
        private readonly Func<TRenderer, bool> getEnabled;
        private readonly Action<TRenderer, bool> setEnabled;
        private readonly Action<TChar> subscribeChanged;
        private readonly Action<TChar> unsubscribeChanged;

        private readonly List<TRenderer> rendererScratch = new List<TRenderer>();

        internal RadioDFCrewVisibility(
            Func<TChar, bool> isCharAlive,
            Func<TRenderer, bool> isRendererAlive,
            Action<TChar, List<TRenderer>> collectRenderers,
            Func<TRenderer, bool> getEnabled,
            Action<TRenderer, bool> setEnabled,
            Action<TChar> subscribeChanged,
            Action<TChar> unsubscribeChanged)
        {
            this.isCharAlive = isCharAlive;
            this.isRendererAlive = isRendererAlive;
            this.collectRenderers = collectRenderers;
            this.getEnabled = getEnabled;
            this.setEnabled = setEnabled;
            this.subscribeChanged = subscribeChanged;
            this.unsubscribeChanged = unsubscribeChanged;
        }

        internal int HiddenCount
        {
            get { return entries.Count; }
        }

        internal bool IsHidden(TChar ch)
        {
            return FindEntryIndex(ch) >= 0;
        }

        internal void HideCharacter(TChar ch)
        {
            if (!IsAliveChar(ch) || FindEntryIndex(ch) >= 0)
                return;

            HiddenEntry entry = new HiddenEntry { Character = ch };
            subscribeChanged?.Invoke(ch);
            CollectAndHideMissingRenderers(entry);

            if (entry.Renderers.Count > 0)
                entries.Add(entry);
            else
                unsubscribeChanged?.Invoke(ch);
        }

        internal void HandleRenderersChanged(TChar ch)
        {
            int idx = FindEntryIndex(ch);
            if (idx < 0 || !IsAliveChar(ch))
                return;
            CollectAndHideMissingRenderers(entries[idx]);
        }

        internal void Prune(TChar excludedChar, Func<TChar, bool> shouldKeepHidden)
        {
            for (int i = entries.Count - 1; i >= 0; i--)
            {
                TChar ch = entries[i].Character;
                bool keep = IsAliveChar(ch)
                    && !ReferenceEquals(ch, excludedChar)
                    && (shouldKeepHidden == null || shouldKeepHidden(ch));
                if (!keep)
                {
                    RestoreEntry(entries[i]);
                    entries.RemoveAt(i);
                }
            }
        }

        internal void RestoreAll()
        {
            for (int i = 0; i < entries.Count; i++)
                RestoreEntry(entries[i]);
            entries.Clear();
        }

        private void CollectAndHideMissingRenderers(HiddenEntry entry)
        {
            if (collectRenderers == null)
                return;
            rendererScratch.Clear();
            collectRenderers(entry.Character, rendererScratch);

            for (int i = 0; i < rendererScratch.Count; i++)
            {
                TRenderer r = rendererScratch[i];
                if (!IsAliveRenderer(r) || ContainsRef(entry.Renderers, r))
                    continue;
                bool prev = getEnabled != null && getEnabled(r);
                entry.Renderers.Add(r);
                entry.PreviousEnabled.Add(prev);
                setEnabled?.Invoke(r, false);
            }
        }

        private void RestoreEntry(HiddenEntry entry)
        {
            if (IsAliveChar(entry.Character))
                unsubscribeChanged?.Invoke(entry.Character);
            for (int i = 0; i < entry.Renderers.Count; i++)
            {
                TRenderer r = entry.Renderers[i];
                if (IsAliveRenderer(r))
                    setEnabled?.Invoke(r, entry.PreviousEnabled[i]);
            }
        }

        private int FindEntryIndex(TChar ch)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (ReferenceEquals(entries[i].Character, ch))
                    return i;
            }
            return -1;
        }

        private bool IsAliveChar(TChar ch)
        {
            return ch != null && (isCharAlive == null || isCharAlive(ch));
        }

        private bool IsAliveRenderer(TRenderer r)
        {
            return r != null && (isRendererAlive == null || isRendererAlive(r));
        }

        private static bool ContainsRef(List<TRenderer> list, TRenderer target)
        {
            for (int i = 0; i < list.Count; i++)
            {
                if (ReferenceEquals(list[i], target))
                    return true;
            }
            return false;
        }
    }
}
