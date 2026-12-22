using System;
using Xunit;

namespace UBOAT.Mods.RadioNavigation.Tests
{
    /// <summary>
    /// The transmitter timeline of a finite Enigma radiogram (RadioTelegramFeed)
    /// and its audible waveform, as used by TelegramReception at the notepad.
    /// </summary>
    public sealed class RadioTelegramFeedTests
    {
        private const float Dt = .02f;

        private static byte[] Pattern(int silentLead, params byte[] keying)
        {
            var units = new byte[silentLead + keying.Length + 13];
            Array.Copy(keying, 0, units, silentLead, keying.Length);
            return units;
        }

        private static void Step(RadioTelegramFeed feed, float seconds, bool tuned = true, bool recording = false)
        {
            for (float t = 0; t < seconds; t += Dt)
                feed.Step(Dt, true, RadioTelegramFeed.BandIndex,
                    tuned ? RadioTelegramFeed.FrequencyKHz : RadioTelegramFeed.FrequencyKHz + 5f, true, recording);
        }

        [Fact]
        public void Offer_RejectsTooShortOrTooLongPatterns_AndKeepsTheSameId()
        {
            var feed = new RadioTelegramFeed();
            Assert.False(feed.Offer("a", new byte[19], false));
            Assert.False(feed.Offer("a", new byte[7201], false));
            Assert.True(feed.Offer("a", new byte[100], false));
            Assert.True(feed.Offer("a", new byte[30], false));
            Assert.Equal(100, feed.Units.Length); // the same id is not replaced
        }

        [Fact]
        public void Transmission_StartsOnlyOnceTuned_AndEndsAtItsLength()
        {
            var feed = new RadioTelegramFeed();
            byte[] units = Pattern(RadioTelegramFeed.LeadInUnits, 1, 0, 1, 1, 1);
            feed.Offer("a", units, false);

            Step(feed, 2f, tuned: false);
            Assert.Equal(0f, feed.Elapsed);   // nobody listening: the window has not opened

            Step(feed, units.Length * RadioTelegramFeed.DotSeconds + 1f);
            Assert.True(feed.Ended);
            Assert.Equal(units.Length * RadioTelegramFeed.DotSeconds, feed.Elapsed, 4);
        }

        [Fact]
        public void NormalTraffic_IsNotRepeated_ButAFreshRecRestartsIt()
        {
            var feed = new RadioTelegramFeed();
            byte[] units = Pattern(RadioTelegramFeed.LeadInUnits, 1, 1, 1);
            feed.Offer("a", units, false);
            Step(feed, units.Length * RadioTelegramFeed.DotSeconds + 10f);
            Assert.True(feed.Ended);

            feed.RequestFreshReception();
            Assert.False(feed.Ended);
            Assert.Equal(0f, feed.Elapsed);
        }

        [Fact]
        public void NamedWave_IsHeardOnlyThere()
        {
            var feed = new RadioTelegramFeed();
            Assert.False(feed.SetWave(50f)); // no band of the receiver has it
            Assert.True(feed.SetWave(16.55f));
            feed.Offer("a", Pattern(RadioTelegramFeed.LeadInUnits, 1, 1, 1), false);
            feed.Step(Dt, true, RadioTelegramFeed.BandIndex, RadioTelegramFeed.FrequencyKHz, true, false);
            Assert.False(feed.Tuned);
            feed.Step(Dt, true, DialConfig.LaengstwelleIndex, 15.22f, true, false);
            Assert.False(feed.Tuned);
            feed.Step(Dt, true, DialConfig.LaengstwelleIndex, 16.6f, true, false);
            Assert.True(feed.Tuned);
        }

        [Fact]
        public void TrainingTraffic_RepeatsAfterAPause()
        {
            var feed = new RadioTelegramFeed();
            byte[] units = Pattern(RadioTelegramFeed.LeadInUnits, 1, 1, 1);
            feed.Offer("a", units, true);
            Step(feed, units.Length * RadioTelegramFeed.DotSeconds + .1f);
            Assert.True(feed.Ended);
            Step(feed, 6f);
            Assert.False(feed.Ended);
        }

        [Fact]
        public void BuildWave_IsSilentBetweenMarks_AndRisesSoftly()
        {
            byte[] units = { 0, 1, 1, 0 };
            float[] wave = RadioTelegramFeed.BuildWave(units);
            int perUnit = (int)Math.Round(RadioTelegramFeed.DotSeconds * RadioTelegramFeed.SampleRate);

            Assert.Equal(units.Length * perUnit, wave.Length);
            for (int i = 0; i < perUnit; i++)
            {
                Assert.Equal(0f, wave[i]);                  // key up before
                Assert.Equal(0f, wave[3 * perUnit + i]);    // key up after
            }
            Assert.Equal(0f, wave[perUnit]);                // first sample of the mark: no click
            float peak = 0f;
            for (int i = perUnit; i < 3 * perUnit; i++)
                peak = Math.Max(peak, Math.Abs(wave[i]));
            Assert.InRange(peak, .3f, .38f);
        }
    }
}
