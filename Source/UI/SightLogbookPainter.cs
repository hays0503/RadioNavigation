using System;
using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Writes the current sextant series in graphite onto the blank Rechenformular pages of the
    /// observation logbook (Books/sight-logbook). Attached to that book's DeskBookRig as its
    /// PageDecorator; the printed form itself comes from Tools/build_books.py.
    /// </summary>
    internal sealed class SightLogbookPainter
    {
        /// <summary>Must match SIGHT_FORM_* in Tools/build_books.py (page px, 1024 x 1448).</summary>
        internal const int ValueX = 470;
        internal const int FirstRowTopY = 300;
        internal const int RowStepY = 72;
        internal const int RightLimitX = 930;

        internal const string ManualReductionPrefsKey = SightLogbookText.ManualReductionPrefsKey;

        private static readonly Color32 Graphite = new Color32(40, 36, 32, 255);

        private readonly DeskBookRig book;
        private readonly GraphiteAtlasText atlas;
        private readonly Func<SextantSaveSnapshot> stateSource;
        private SextantSaveSnapshot shownState;
        private string shownFingerprint = string.Empty;

        internal static bool IsManualReductionEnabled()
        {
            return PlayerPrefs.GetInt(ManualReductionPrefsKey, 0) != 0;
        }

        internal static void SetManualReductionEnabled(bool enabled)
        {
            PlayerPrefs.SetInt(ManualReductionPrefsKey, enabled ? 1 : 0);
            PlayerPrefs.Save();
        }

        internal SightLogbookPainter(DeskBookRig book, GraphiteAtlasText atlas, Func<SextantSaveSnapshot> stateSource)
        {
            this.book = book;
            this.atlas = atlas;
            this.stateSource = stateSource;
            book.PageDecorator = Paint;
        }

        internal static SightLogbookPainter Attach(DeskBookRig book)
        {
            if (!book.IsNotNull())
                return null;
            GraphiteAtlasText atlas = GraphiteAtlasText.TryLoad(DeskBookRig.ResolveCompiledDirectory("morse-notepad"));
            if (atlas == null)
            {
                Debug.LogWarning("[RadioNav][Logbook] morse-notepad font_atlas.png missing; logbook stays blank.");
                return null;
            }
            return new SightLogbookPainter(book, atlas, CaptureLiveSeries);
        }

        /// <summary>
        /// Re-reads the live series; when anything changed, the book drops its cached pages so
        /// they are reloaded and repainted. Cheap: called when the logbook is picked up.
        /// </summary>
        internal void Refresh()
        {
            SextantSaveSnapshot state = stateSource != null ? stateSource() : null;
            bool manual = IsManualReductionEnabled();
            string fp = Fingerprint(state, manual);
            shownState = state;
            if (string.Equals(fp, shownFingerprint, StringComparison.Ordinal))
                return;
            shownFingerprint = fp;
            book.RefreshPages();
        }

        internal static string Fingerprint(SextantSaveSnapshot state, bool manualReduction = false)
        {
            if (state == null)
                return string.Empty;
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            sb.Append(manualReduction ? "M1;" : "M0;");
            for (int page = SightLogbookText.FirstObservationPage; page <= SightLogbookText.FixPage; page++)
            {
                string[] rows = SightLogbookText.RowsForPage(page, state, "en", manualReduction);
                sb.Append(page).Append(':');
                if (rows != null)
                    sb.Append(string.Join("|", rows));
                sb.Append(';');
            }
            return sb.ToString();
        }

        private void Paint(int pageIndex, Texture2D tex)
        {
            string[] rows = SightLogbookText.RowsForPage(pageIndex, shownState, book.ActiveLangCode, IsManualReductionEnabled());
            if (rows == null || !tex.IsNotNull())
                return;
            int w = tex.width;
            int h = tex.height;
            float sx = w / 1024f;
            float sy = h / 1448f;
            Color32[] px = tex.GetPixels32();
            for (int r = 0; r < rows.Length; r++)
            {
                int topY = Mathf.RoundToInt((FirstRowTopY + r * RowStepY) * sy);
                int x = Mathf.RoundToInt(ValueX * sx);
                int right = Mathf.RoundToInt(RightLimitX * sx);
                atlas.DrawText(px, w, h, x, topY, rows[r], Graphite, 0.92f, right);
            }
            tex.SetPixels32(px);
            tex.Apply(true, false);
        }

        private static SextantSaveSnapshot CaptureLiveSeries()
        {
            SextantController ctrl = SextantController.Instance;
            return ctrl.IsNotNull() ? ctrl.CaptureSeriesState() : null;
        }
    }
}
