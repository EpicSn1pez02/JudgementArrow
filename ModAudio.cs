using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;

namespace JudgementArrow
{
    /// <summary>
    /// Plays sounds made in code through the game's own sound engine (Wwise). Unity audio is switched off in this game
    /// (the log shows output 0 Hz), so an AudioSource is silent.
    ///
    /// How: a tiny Wwise bank with an "Audio Input" event (taken from TavernVoice, which uses it for voice chat; it holds
    /// no sound, only the event) is loaded, and each sound posts that event on its own emitter and feeds its samples
    /// when Wwise asks. If TavernVoice is installed it loads the same bank itself, so this leaves loading to it.
    /// </summary>
    internal static class ModAudio
    {
        private const string Event = "Play_ModVoice";
        private const int OutRate = 48000;

        private sealed class Voice
        {
            public float[] Data;
            public double Pos, Step;
            public float Gain;
            public volatile bool Done;
            public GameObject Emitter;
            public AkAudioInputManager.AudioSamplesDelegate Samples;
            public AkAudioInputManager.AudioFormatDelegate Format;
            public uint Id;
            public float Started;
        }

        private static readonly List<Voice> voices = new List<Voice>();
        private static bool loaded, failed, tavernVoice, checkedTavern;
        private static float nextTry;
        private static uint bankId;

        public static bool Ready => loaded;

        /// <summary>Loads the bank once Wwise is up (retried every few seconds). Call every frame from the client.</summary>
        public static void Tick()
        {
            if (!loaded && !failed && Time.unscaledTime >= nextTry) TryLoad();
            for (int i = voices.Count - 1; i >= 0; i--)
            {
                Voice v = voices[i];
                if (!v.Done && Time.unscaledTime - v.Started < v.Data.Length / 22050f + 3f) continue;
                if (v.Emitter != null) UnityEngine.Object.Destroy(v.Emitter, 0.5f);
                voices.RemoveAt(i);
            }
        }

        private static void TryLoad()
        {
            nextTry = Time.unscaledTime + 3f;
            try
            {
                if (!AkSoundEngine.IsInitialized()) return;
                if (!checkedTavern)
                {
                    checkedTavern = true;
                    tavernVoice = AppDomain.CurrentDomain.GetAssemblies().Any(a => a.GetName().Name == "TavernVoice");
                    if (tavernVoice) Core.Log.Msg("TavernVoice is installed: using its sound bank for the storm's own sounds.");
                }
                if (tavernVoice) { loaded = true; return; }   // it loads the same bank; loading it twice would make it fail

                byte[] bank;
                using (Stream s = typeof(ModAudio).Assembly.GetManifestResourceStream("JudgementArrow.ModAudio.bnk"))
                {
                    if (s == null) { failed = true; Core.Log.Error("The embedded sound bank is missing: the storm's own sounds are off."); return; }
                    bank = new byte[s.Length];
                    for (int read = 0; read < bank.Length;) read += s.Read(bank, read, bank.Length - read);
                }
                GCHandle h = GCHandle.Alloc(bank, GCHandleType.Pinned);
                try
                {
                    AKRESULT r = AkSoundEngine.LoadBankMemoryCopy(h.AddrOfPinnedObject(), (uint)bank.Length, out bankId);
                    if (r == AKRESULT.AK_Success || r == AKRESULT.AK_BankAlreadyLoaded)
                    {
                        loaded = true;
                        Core.Log.Msg($"Storm sounds ready (sound bank {r}).");
                    }
                    else Core.Log.Warning("Couldn't load the storm's sound bank (" + r + "); retrying.");
                }
                finally { h.Free(); }
            }
            catch (Exception e)
            {
                failed = true;
                Core.Log.Warning("The storm's own sounds are off: " + e.Message);
            }
        }

        /// <summary>
        /// Plays <paramref name="data"/> (mono, <see cref="FxAssets.Rate"/> samples a second) at <paramref name="at"/>,
        /// pulled to within <paramref name="within"/> metres of you so a storm high up is still loud.
        /// </summary>
        public static void Play(float[] data, Vector3 at, float volume, float pitch = 1f, float within = 8f)
        {
            if (!loaded || data == null || data.Length == 0) return;
            try
            {
                var go = new GameObject("Judgement Voice");
                UnityEngine.Object.DontDestroyOnLoad(go);
                go.transform.position = Sounds.Near(at, within);
                var ak = go.AddComponent<AkGameObj>();
                ak.Register();
                ak.AttachToTransform(go.transform);

                var v = new Voice
                {
                    Data = data,
                    Step = FxAssets.Rate * Mathf.Clamp(pitch, 0.25f, 4f) / (double)OutRate,
                    Gain = Mathf.Clamp01(Core.Volume.Value) * Mathf.Clamp(volume, 0f, 2f),
                    Emitter = go,
                    Started = Time.unscaledTime,
                };
                v.Samples = (id, channel, samples) => Fill(v, samples);
                v.Format = (id, format) =>
                {
                    format.channelConfig.SetStandard(4u);   // mono
                    format.uSampleRate = OutRate;
                };
                v.Id = AkAudioInputManager.PostAudioInputEvent(Event, go, v.Samples, v.Format);
                if (v.Id == 0)
                {
                    UnityEngine.Object.Destroy(go);
                    if (Core.Verbose.Value) Core.Log.Warning("Wwise refused the storm sound.");
                    return;
                }
                voices.Add(v);
            }
            catch (Exception e)
            {
                if (Core.Verbose.Value) Core.Log.Warning("Couldn't play a storm sound: " + e.Message);
            }
        }

        /// <summary>Called by Wwise (on its own thread): fills the next block, stretched to 48 kHz; false once the sound is over.</summary>
        private static bool Fill(Voice v, float[] samples)
        {
            float[] d = v.Data;
            int last = d.Length - 1;
            for (int i = 0; i < samples.Length; i++)
            {
                double p = v.Pos;
                if (p >= last) { samples[i] = 0f; continue; }
                int k = (int)p;
                float f = (float)(p - k);
                samples[i] = Mathf.Clamp((d[k] + (d[k + 1] - d[k]) * f) * v.Gain, -1f, 1f);
                v.Pos = p + v.Step;
            }
            if (v.Pos >= last) { v.Done = true; return false; }
            return true;
        }
    }
}
