using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using Object = UnityEngine.Object;

namespace UBOAT.Mods.RadioNavigation
{
    /// <summary>
    /// Reception of one finite radiogram offered by the Enigma mod, as heard and
    /// copied at the notepad (extracted from DeskNotepadRig). Owns the transmitter
    /// timeline (<see cref="RadioTelegramFeed"/>), its audible clip and speaker,
    /// the Morse decoder, and the copy the Enigma mod reads back.
    ///
    /// The notepad stays the recorder: it starts and stops the REC session and
    /// inks marks; this class only tells it what was received.
    /// </summary>
    internal sealed class TelegramReception : IDisposable
    {
        private const float SpeakerVolume = .72f;

        private readonly RadioTelegramFeed feed = new RadioTelegramFeed();
        private readonly CwPatternSymbolTracker tracker = new CwPatternSymbolTracker(true);
        private readonly StringBuilder inked = new StringBuilder(512);
        private readonly List<char> symbols = new List<char>(16);
        private AudioSource speaker;
        private AudioSource mixerSource;
        private AudioClip clip;
        private string recordedId, completedText, completedMorse;
        private bool copying, gap, manual;

        /// <summary>The current REC session copies the radiogram (not a beacon).</summary>
        internal bool IsCopying { get { return copying; } }

        internal bool ManualCopy => manual && copying;
        internal bool AudioUnavailable => manual && (clip == null || clip.samples <= 0);
        internal bool Tone => ManualCopy && !gap && KeyIsDown(feed);
        internal bool NeedsRetry => manual && recordedId == feed.Id && string.IsNullOrEmpty(completedText);
        /// <summary>Marks heard so far in the running manual copy (letters separated by spaces),
        /// or null when no manual copy is running. Lets a crew operator write along with the signal.</summary>
        internal string HeardMarks => manual && copying ? inked.ToString() : null;

        internal static bool KeyIsDown(RadioTelegramFeed signal)
        {
            if (!signal.Tuned || signal.Ended || signal.Units == null) return false;
            int index = (int)(signal.Elapsed / RadioTelegramFeed.DotSeconds);
            return index >= 0 && index < signal.Units.Length && signal.Units[index] != 0;
        }

        /// <summary>Takes a new radiogram; the same id again is a no-op. The
        /// speaker is added to <paramref name="receiver"/> and routed like the
        /// notepad's own <paramref name="mixerSource"/>.</summary>
        internal bool Offer(T3PLLa38Rig receiver, AudioSource mixerSource, string id, byte[] pattern, bool training, bool manualCopy = false)
        {
            if (receiver == null)
                return false;
            if (feed.Id == id && manual == manualCopy)
                return true;
            if (!feed.Offer(id, pattern, training))
                return false;
            StopClip();
            ResetCopy();
            manual = manualCopy;
            this.mixerSource = mixerSource;
            EnsureSpeaker(receiver);
            float[] wave = RadioTelegramFeed.BuildWave(pattern);
            clip = AudioClip.Create("Marine CW", wave.Length, 1, RadioTelegramFeed.SampleRate, false);
            if (clip != null && clip.samples == wave.Length && clip.SetData(wave, 0)) return true;
            StopClip();
            if (manual)
            {
                Debug.LogWarning("[RadioNav] CW audio unavailable. The receiver signal lamp remains active.");
                return true;
            }
            Clear();
            return false;
        }

        /// <summary>Moves the traffic to another channel of this receiver; false when no band has it.</summary>
        internal bool SetWave(float kHz) => feed.SetWave(kHz);
        internal float WaveKHz => feed.WaveKHz;
        internal int WaveBand => feed.WaveBand;

        internal void Clear()
        {
            manual = false;
            feed.Clear();
            StopClip();
            ResetCopy();
        }

        /// <summary>{decoded text, inked Morse} once <paramref name="id"/> was
        /// copied completely and without a gap; otherwise null.</summary>
        internal string[] Read(string id)
        {
            if (id != recordedId || string.IsNullOrEmpty(completedText))
                return null;
            return new[] { completedText, completedMorse };
        }

        /// <summary>Called when the operator presses REC: a REC on the tuned
        /// radiogram (re)starts its copy. Returns whether this session copies it.</summary>
        internal bool BeginCopy()
        {
            feed.RequestFreshReception();
            copying = feed.Tuned && !feed.Ended;
            if (copying)
            {
                recordedId = feed.Id;
                completedText = completedMorse = null;
                gap = false;
                inked.Clear();
                tracker.Reset();
            }
            return copying;
        }

        /// <summary>Advances the transmitter and plays what the receiver hears.
        /// Audio lost while copying marks the copy as incomplete.</summary>
        internal void StepAudio(float dt, T3PLLa38Rig receiver, bool recorderOn)
        {
            if (feed.Units == null || receiver == null)
                return;
            // The speaker lives on the receiver rig. A rig rebuilt by the DF
            // installer's retry takes it along; follow the current rig instead of
            // leaving the radiogram stalled for good.
            EnsureSpeaker(receiver);
            bool running = ClockRunning();
            feed.Step(dt, receiver.PowerOn, receiver.BandIndex, receiver.CurrentFrequencyKHz, running, recorderOn);
            if (!IsAudible(running))
            {
                if (speaker.isPlaying)
                    speaker.Stop();
                if (running && copying && recorderOn && !feed.Ended && feed.Elapsed >= RadioTelegramFeed.LeadInSeconds)
                    gap = true;
                return;
            }
            if (clip == null) return;
            speaker.volume = SpeakerVolume * OutputVolume();
            if (!speaker.isPlaying)
            {
                speaker.clip = clip;
                speaker.timeSamples = Math.Min(clip.samples - 1, (int)(feed.Elapsed * RadioTelegramFeed.SampleRate));
                speaker.Play();
            }
        }

        /// <summary>
        /// Inks the marks keyed since the last frame into <paramref name="recorder"/>
        /// (through <paramref name="inkMark"/>, the notepad's pencil) and, at the end
        /// of the radiogram, stops the recorder and publishes the copy. Returns true
        /// when the copy was finished this frame (the page textures need a refresh).
        /// </summary>
        internal bool StepInk(MorseNotepadState recorder, Action<char> inkMark, Action<NotepadStopReason> notify)
        {
            if (manual && gap && copying && recorder.IsRecording)
            {
                recorder.StopRecording(NotepadStopReason.UserRequested);
                copying = false;
                return true;
            }
            if (!CanInk(recorder))
                return false;
            InkNewMarks(recorder, inkMark);
            if (!recorder.IsRecording || !feed.Ended)
                return false;
            FinishCopy(recorder, notify);
            return true;
        }

        /// <summary>Removes the speaker and releases the clip (notepad destroyed).</summary>
        public void Dispose()
        {
            StopClip();
            if (speaker != null)
                Object.Destroy(speaker);
            speaker = null;
        }

        private bool CanInk(MorseNotepadState recorder)
        {
            if (!recorder.IsRecording || !copying || feed.Id != recordedId)
                return false;
            if (!feed.Tuned || speaker == null || !ClockRunning())
                return false;
            // The looping or restarting Unity clip cursor can move backward. Record
            // against the transmitter position that also drives the audible waveform.
            return speaker.isPlaying || feed.Ended || AudioUnavailable;
        }

        // Rounding a final subtraction to the preceding sample can appear as a rewind.
        internal static double TelegramSampleTime(RadioTelegramFeed signal)
        {
            return Math.Min(signal.Elapsed, (signal.Units.Length - .5) * RadioTelegramFeed.DotSeconds);
        }

        private void InkNewMarks(MorseNotepadState recorder, Action<char> inkMark)
        {
            symbols.Clear();
            tracker.Step(feed.Units, TelegramSampleTime(feed), RadioTelegramFeed.DotSeconds, symbols);
            for (int i = 0; i < symbols.Count; i++)
            {
                if (!manual)
                {
                    inkMark(symbols[i]);
                    // Writing the last free cell can stop the hardware recorder.
                    if (!recorder.IsRecording) break;
                }
                inked.Append(symbols[i]);
            }
        }

        private void FinishCopy(MorseNotepadState recorder, Action<NotepadStopReason> notify)
        {
            // Manual copies use the tracker only for verification. No transcription or
            // decoded hint is shown until the operator has entered the marks.
            tracker.FinishTelegram();
            string decoded = tracker.DecodedLine;
            bool complete = !gap && !string.IsNullOrWhiteSpace(decoded);
            if (complete)
            {
                completedMorse = inked.ToString();
                if (!manual)
                    recorder.UpdateDecodedHint(decoded.Length > NotepadPage.MaxDecodedLength
                        ? decoded.Substring(0, NotepadPage.MaxDecodedLength).TrimEnd() : decoded);
            }
            recorder.StopRecording(NotepadStopReason.UserRequested);
            if (complete)
            {
                if (manual || decoded.Length <= NotepadPage.MaxDecodedLength || recorder.AppendEnigmaCopyLeaves(decoded))
                    completedText = decoded;
                else
                    notify(NotepadStopReason.PadFull);
            }
            copying = false;
        }

        private bool IsAudible(bool running)
        {
            if (!running || !feed.Tuned || feed.Ended)
                return false;
            T3AudioPowerSnapshot power = RadioPowerBus.ReadPowerSnapshot();
            return power.RadioOn && power.TubeAudioGain >= DeskNotepadRig.MinTubeAudioGain
                && OutputVolume() > .001f && RadioDirectionFinderController.IsPlayerAtChair;
        }

        private static bool ClockRunning()
        {
            SonneController sonne = SonneController.Instance;
            return Time.timeScale > .0001f && (sonne == null || !sonne.IsAudioSuppressedForTimeCompression);
        }

        private static float OutputVolume()
        {
            SonneController sonne = SonneController.Instance;
            return sonne == null ? 1f : sonne.OutputVolume;
        }

        private void EnsureSpeaker(T3PLLa38Rig receiver)
        {
            if (speaker != null && speaker.gameObject == receiver.gameObject)
                return;
            if (speaker != null)
                Object.Destroy(speaker); // still on an older rig that was not destroyed
            speaker = receiver.gameObject.AddComponent<AudioSource>();
            speaker.playOnAwake = false;
            speaker.spatialBlend = 0f;
            if (mixerSource != null)
                speaker.outputAudioMixerGroup = mixerSource.outputAudioMixerGroup;
        }

        private void StopClip()
        {
            if (speaker != null)
            {
                speaker.Stop();
                speaker.clip = null;
            }
            if (clip != null)
                Object.Destroy(clip);
            clip = null;
        }

        private void ResetCopy()
        {
            recordedId = completedText = completedMorse = null;
            copying = gap = false;
            tracker.Reset();
            inked.Clear();
        }
    }
}
