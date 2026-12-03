using System;
using System.Threading;

namespace UBOAT.Mods.RadioNavigation
{
    public enum OscilloscopeTriggerMode
    {
        Auto = 0,
        FreeRun = 1,
        Hold = 2
    }

    public enum OscilloscopeSourceMode
    {
        Mix = 0,
        DspOnly = 1,
        BroadcastOnly = 2,
        CalibrationWave = 3
    }

    public struct OscilloscopeMetrics
    {
        public float PeakLinear;
        public float RmsLinear;
        public float PeakDbm;
        public float RmsDbm;
        public bool TriggerLocked;
    }

    /// <summary>
    /// Lock-free, zero-allocation audio ring buffer and signal analysis helper
    /// for the T3PLLa38 debug oscilloscope.
    ///
    /// Threading contract:
    ///  - PushInterleaved runs on Unity's audio thread (OnAudioFilterRead).
    ///    Zero allocations, zero locks, zero Unity API calls (RN0007-clean).
    ///  - CopyWindow / FindRisingTrigger / Measure run on the main thread.
    /// </summary>
    public sealed class RadioOscilloscopeBuffer
    {
        /// <summary>Power-of-two capacity (~0.68 s at 48 kHz — enough for 50 ms/div x 10 divs).</summary>
        public const int Capacity = 32768;
        private const int CapacityMask = Capacity - 1;

        /// <summary>Reference dBm corresponding to full-scale linear amplitude 1.0 (+20 dBm scale).</summary>
        public const float FullScaleDbm = 20.0f;

        /// <summary>Noise floor clamp for silent signal dBm readout.</summary>
        public const float FloorDbm = -60.0f;

        /// <summary>Minimum rising-edge slope hysteresis to lock trigger on a real signal.</summary>
        public const float TriggerHysteresis = 0.008f;

        private readonly float[] ring = new float[Capacity];
        private int writeHead;
        private volatile bool active;

        /// <summary>When false, PushInterleaved returns immediately with zero work.</summary>
        public bool Active
        {
            get { return active; }
            set { active = value; }
        }

        /// <summary>
        /// Audio-thread tap: mixes interleaved channels to mono into the ring buffer.
        /// Strictly allocation-free and exception-safe.
        /// </summary>
        public void PushInterleaved(float[] interleaved, int channels)
        {
            if (!active || interleaved == null || channels <= 0)
                return;

            int length = interleaved.Length;
            if (length < channels)
                return;

            int head = Volatile.Read(ref writeHead);
            float invChannels = channels == 1 ? 1f : 1f / channels;
            int idx = 0;

            while (idx + channels <= length)
            {
                float sum = 0f;
                for (int c = 0; c < channels; c++)
                    sum += interleaved[idx + c];

                ring[head & CapacityMask] = sum * invChannels;
                head++;
                idx += channels;
            }

            Volatile.Write(ref writeHead, head);
        }

        /// <summary>Clears buffered samples and resets the write cursor.</summary>
        public void Clear()
        {
            Array.Clear(ring, 0, Capacity);
            Volatile.Write(ref writeHead, 0);
        }

        /// <summary>
        /// Copies the most recent <paramref name="count"/> samples in chronological
        /// order into <paramref name="destination"/> (starting at index 0).
        /// </summary>
        public int CopyRecent(float[] destination, int count)
        {
            if (destination == null || count <= 0)
                return 0;

            int n = Math.Min(count, Math.Min(destination.Length, Capacity));
            int head = Volatile.Read(ref writeHead);
            int start = head - n;

            for (int i = 0; i < n; i++)
                destination[i] = ring[(start + i) & CapacityMask];

            return n;
        }

        /// <summary>
        /// Finds the latest rising zero-crossing (with negative-to-positive hysteresis)
        /// that leaves at least <paramref name="windowSamples"/> samples available.
        /// Returns -1 if no clean rising edge exists in the search region.
        /// </summary>
        public static int FindRisingTrigger(float[] samples, int sampleCount, int windowSamples)
        {
            if (samples == null || sampleCount <= 0 || windowSamples <= 0 || sampleCount < windowSamples)
                return -1;

            int maxStart = sampleCount - windowSamples;
            if (maxStart <= 1)
                return -1;

            bool armed = false;
            int found = -1;
            for (int i = 1; i <= maxStart; i++)
            {
                float prev = samples[i - 1];
                float curr = samples[i];
                if (prev <= -TriggerHysteresis)
                    armed = true;
                if (armed && prev <= 0f && curr > 0f)
                {
                    found = i;
                    armed = false;
                }
            }

            return found;
        }

        /// <summary>Computes peak/RMS linear levels and dBm calibrated to +20 dBm full scale.</summary>
        public static OscilloscopeMetrics Measure(float[] samples, int startIndex, int count, bool triggerLocked)
        {
            OscilloscopeMetrics m = new OscilloscopeMetrics
            {
                PeakDbm = FloorDbm,
                RmsDbm = FloorDbm,
                TriggerLocked = triggerLocked
            };

            if (samples == null || count <= 0 || startIndex < 0 || startIndex + count > samples.Length)
                return m;

            float peak = 0f;
            double sumSq = 0.0;
            for (int i = 0; i < count; i++)
            {
                float s = samples[startIndex + i];
                if (float.IsNaN(s) || float.IsInfinity(s))
                    continue;
                float abs = Math.Abs(s);
                if (abs > peak)
                    peak = abs;
                sumSq += (double)s * s;
            }

            float rms = (float)Math.Sqrt(sumSq / count);
            m.PeakLinear = peak;
            m.RmsLinear = rms;
            m.PeakDbm = LinearToDbm(peak);
            m.RmsDbm = LinearToDbm(rms);
            return m;
        }

        /// <summary>Converts linear amplitude in [0..1+] to dBm where 1.0 = +20 dBm.</summary>
        public static float LinearToDbm(float linear)
        {
            if (float.IsNaN(linear) || float.IsInfinity(linear) || linear <= 1e-6f)
                return FloorDbm;
            float dbm = FullScaleDbm + (float)(20.0 * Math.Log10(linear));
            return dbm < FloorDbm ? FloorDbm : dbm;
        }

        /// <summary>
        /// Generates a damped calibration sine wave matching the classic RF burst
        /// reference trace (3 full-scale cycles then exponential decay to 0).
        /// </summary>
        public static void FillCalibrationWave(float[] destination, int count)
        {
            if (destination == null || count <= 0)
                return;
            int n = Math.Min(count, destination.Length);
            double inv = n > 1 ? 1.0 / (n - 1) : 1.0;

            for (int i = 0; i < n; i++)
            {
                double u = i * inv;
                double envelope;
                if (u <= 0.36)
                    envelope = 1.0;
                else if (u >= 0.88)
                    envelope = 0.0;
                else
                {
                    double t = (u - 0.36) / 0.52;
                    double smooth = 1.0 - t;
                    envelope = smooth * smooth * Math.Exp(-1.6 * t);
                }

                destination[i] = (float)(envelope * Math.Sin(u * 2.0 * Math.PI * 6.9));
            }
        }
    }
}
