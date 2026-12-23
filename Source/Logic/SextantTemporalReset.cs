using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Rate-gated reset of the render pipeline's temporal history while the
    /// aim is swinging fast. Pure decision; the Unity writes live in
    /// SextantPipPose.
    ///
    /// Covers the view camera and both PIPs, because each accumulates its own
    /// history. The 2026-10-02 finding that only the main camera smears was
    /// measured while all three still shared one (until 2026-12-22, see
    /// SextantEffectMirror.GetMirrorMembers) and no longer applies. The
    /// pipeline keeps temporal history the game itself resets on camera
    /// transitions; a fast rotation outruns history convergence, and smeared
    /// bright content next to the sharp black bezel reads as ragged bright
    /// arcs hugging the rim. Resetting while fast keeps the presented frame
    /// sharp; when the turn stops the history rebuilds on its own.
    /// </summary>
    public static class SextantTemporalReset
    {
        /// <summary>PlayerPrefs kill-switch. 1 = reset while fast (default).</summary>
        public const string PrefsKey = "RadioNav.TemporalReset";

        /// <summary>
        /// Aim rate at and above which history is dropped, in deg/s. Sits
        /// above normal hand motion and well below a mouse flick; resetting a
        /// little early only costs shimmer-free sharp frames, while resetting
        /// late leaves the smear.
        /// </summary>
        public const double ResetRateDegPerSec = 25.0;

        /// <summary>Pure decision: drop temporal history this frame?</summary>
        public static bool ShouldReset(double rateDegPerSec, bool prefEnabled)
        {
            if (!prefEnabled)
                return false;
            if (double.IsNaN(rateDegPerSec) || double.IsInfinity(rateDegPerSec))
                return false;
            if (rateDegPerSec < 0d)
                return false;
            return rateDegPerSec >= ResetRateDegPerSec;
        }

        /// <summary>Reads the kill-switch.</summary>
        public static bool IsEnabled()
        {
            return PlayerPrefs.GetInt(PrefsKey, 1) != 0;
        }
    }
}
