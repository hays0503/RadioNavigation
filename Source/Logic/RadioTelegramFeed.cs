using UnityEngine;

namespace UBOAT.Mods.RadioNavigation
{
    // A finite ordinary transmission on an explicitly labelled scenario channel.
    // Waveform samples are not a transcript: only the existing paper recorder sees audible keying.
    internal sealed class RadioTelegramFeed
    {
        // The channel of an Enigma mod that does not name one.
        internal const float FrequencyKHz = 302f;
        internal const int BandIndex = 1;
        private const float LongestWaveKHz = 70f; // below it the dial moves 0.11 kHz per degree
        internal const float DotSeconds = .06f;
        /// <summary>Silent units the Enigma mod puts before the keying: the
        /// listening window before a lost signal counts as a gap.</summary>
        internal const int LeadInUnits = 72;
        internal const float LeadInSeconds = LeadInUnits * DotSeconds;
        internal const int SampleRate = 12000;
        private const int SamplesPerUnit = 720; // DotSeconds x SampleRate
        private const int EdgeSamples = 30;     // 2.5 ms rise/fall: no key clicks
        private const float ToneHz = 700f;
        private const float ToneLevel = .38f;
        internal string Id { get; private set; }
        /// <summary>The channel the traffic is keyed on, and the receiver band that has it.</summary>
        internal float WaveKHz { get; private set; } = FrequencyKHz;
        internal int WaveBand { get; private set; } = BandIndex;
        internal byte[] Units { get; private set; }
        internal float Elapsed { get; private set; }
        // Mono can compare the stored float with an unrounded length * dot period.
        // Store completion on crossing the end so a frame cannot get stuck at the clip edge.
        internal bool Ended { get; private set; }
        internal bool Tuned { get; private set; }
        private bool armed;
        private bool training;
        private float trainingWait;

        internal bool SetWave(float kHz)
        {
            int band = DialConfig.BandOf(kHz);
            if (band < 0) return false;
            WaveKHz = kHz;
            WaveBand = band;
            return true;
        }

        private bool OnWave(int band, float kHz)
        {
            float slack = Tuned ? 1.15f : .78f;
            if (WaveKHz < LongestWaveKHz) slack *= .2f;
            return band == WaveBand && Mathf.Abs(kHz - WaveKHz) <= slack;
        }

        internal bool Offer(string id, byte[] units, bool canRepeat)
        {
            if (string.IsNullOrEmpty(id) || units == null || units.Length < 20 || units.Length > 7200) return false;
            if (Id == id) return true;
            Id = id; Units = units; training = canRepeat; Elapsed = 0f;
            Tuned = armed = Ended = false; trainingWait = 0f;
            return true;
        }

        // An explicit new REC on the same powered frequency can request
        // the next complete copy after the first keying has already passed.
        // Staying tuned without REC does not loop normal traffic.
        internal void RequestFreshReception()
        {
            if(!Tuned || Units==null || (!Ended && Elapsed<LeadInSeconds))return;
            Elapsed=0f;
            Ended=false;
            armed=true;
            trainingWait=0f;
        }

        /// <summary>The audible 700 Hz keying of <paramref name="units"/> (1 = key
        /// down) at <see cref="SampleRate"/>, with soft edges where the key changes.</summary>
        internal static float[] BuildWave(byte[] units)
        {
            var wave = new float[units.Length * SamplesPerUnit];
            for (int u = 0; u < units.Length; u++)
            {
                if (units[u] == 0) continue;
                bool rises = u == 0 || units[u - 1] == 0;
                bool falls = u + 1 == units.Length || units[u + 1] == 0;
                for (int j = 0; j < SamplesPerUnit; j++)
                {
                    int pos = u * SamplesPerUnit + j;
                    float entry = rises ? Mathf.Clamp01(j / (float)EdgeSamples) : 1f;
                    float exit = falls ? Mathf.Clamp01((SamplesPerUnit - 1 - j) / (float)EdgeSamples) : 1f;
                    wave[pos] = ToneLevel * Mathf.Min(entry, exit) * Mathf.Sin(2f * Mathf.PI * ToneHz * pos / SampleRate);
                }
            }
            return wave;
        }

        internal void Clear()
        {
            Id = null; Units = null; Elapsed = 0f;
            armed = Tuned = training = Ended = false; trainingWait = 0f;
        }

        internal void Step(float dt, bool receiverOn, int band, float kHz, bool running, bool recording)
        {
            Tuned = Units != null && receiverOn && OnWave(band, kHz);
            if (Units == null || !running) return;
            if (Ended)
            {
                if (!training || !Tuned || recording) return;
                trainingWait += dt;
                if (trainingWait < 5f) return;
                Elapsed = 0f; trainingWait = 0f; armed = Ended = false;
            }
            // The delivery is announced in the journal. The first listening window
            // starts when the operator finds the assigned channel. A lost signal
            // never rewinds the window; normal traffic is never looped.
            if (!armed)
            {
                if (Tuned) armed = true;
                return;
            }
            float duration = Units.Length * DotSeconds;
            float next = Elapsed + dt;
            Ended = next >= duration - .0001f;
            Elapsed = Ended ? duration : next;
        }
    }
}