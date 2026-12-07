using System.Collections.Generic;
using UnityEngine;

namespace WizardDuel
{
    /// <summary>Background music + SFX. Any clip dropped in Assets/Resources/Audio/ with a matching name
    /// (e.g. "fireball", "music_menu") replaces the procedurally synthesized placeholder.</summary>
    public class AudioManager : MonoBehaviour
    {
        public static AudioManager I;
        const int SR = 22050;

        AudioSource music, sfx;
        readonly Dictionary<string, AudioClip> clips = new Dictionary<string, AudioClip>();
        public float musicVolume = 0.35f, sfxVolume = 0.8f;

        void Awake()
        {
            I = this;
            music = gameObject.AddComponent<AudioSource>();
            music.loop = true; music.volume = musicVolume; music.playOnAwake = false;
            sfx = gameObject.AddComponent<AudioSource>();
            sfx.playOnAwake = false; sfx.volume = sfxVolume;
            BuildClips();
        }

        public void Play(string name, float vol = 1f)
        {
            if (clips.TryGetValue(name, out var c)) sfx.PlayOneShot(c, vol);
        }

        public void PlayMusic(string name)
        {
            if (!clips.TryGetValue("music_" + name, out var c) || music.clip == c) return;
            music.clip = c; music.Play();
        }

        public void StopMusic() { music.Stop(); music.clip = null; }

        void Add(string name, float[] data)
        {
            var res = Resources.Load<AudioClip>("Audio/" + name);
            if (res != null) { clips[name] = res; return; }
            var c = AudioClip.Create(name, data.Length, 1, SR, false);
            c.SetData(data, 0);
            clips[name] = c;
        }

        // ---------------- synthesis ----------------
        static float Osc(int wave, float ph)
        {
            switch (wave)
            {
                case 1: return ph < 0.5f ? 0.6f : -0.6f;              // square
                case 2: return 4f * Mathf.Abs(ph - 0.5f) - 1f;          // triangle
                case 3: return (2f * ph - 1f) * 0.7f;                   // saw
                default: return Mathf.Sin(ph * 2f * Mathf.PI);          // sine
            }
        }

        static float[] Sweep(float f0, float f1, float dur, int wave, float noise, float vol)
        {
            int n = (int)(dur * SR);
            var d = new float[n];
            var r = new System.Random(n);
            float ph = 0;
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)n;
                ph += Mathf.Lerp(f0, f1, t) / SR; ph -= Mathf.Floor(ph);
                float env = Mathf.Min(1f, i / (0.004f * SR)) * (1 - t) * (1 - t);
                float s = Osc(wave, ph) * (1 - noise) + ((float)r.NextDouble() * 2 - 1) * noise;
                d[i] = s * env * vol;
            }
            return d;
        }

        static float Midi(int m) => 440f * Mathf.Pow(2f, (m - 69) / 12f);

        static void Note(float[] buf, int start, int len, float freq, int wave, float vol, float decay = 3f)
        {
            float ph = 0;
            for (int i = 0; i < len && start + i < buf.Length; i++)
            {
                float t = i / (float)len;
                ph += freq / SR; ph -= Mathf.Floor(ph);
                float env = Mathf.Min(1f, i / (0.005f * SR)) * Mathf.Exp(-decay * t) * Mathf.Min(1f, (len - i) / (0.01f * SR));
                buf[start + i] += Osc(wave, ph) * env * vol;
            }
        }

        static float[] Jingle(int[] notes, float stepDur, int wave, int root)
        {
            int step = (int)(stepDur * SR);
            var buf = new float[step * notes.Length + SR / 2];
            for (int k = 0; k < notes.Length; k++)
                if (notes[k] > -50) Note(buf, k * step, k == notes.Length - 1 ? step * 3 : step, Midi(root + notes[k]), wave, 0.3f, 2f);
            return buf;
        }

        static float[] Music(float bpm, int[][] chords, int[] pattern, int repeats, int melWave, bool pulseBass)
        {
            int step = (int)(60f / bpm / 2f * SR); // eighth notes
            int steps = chords.Length * pattern.Length * repeats;
            var buf = new float[step * steps];
            int k = 0;
            for (int r = 0; r < repeats; r++)
                foreach (var ch in chords)
                {
                    int barStart = k;
                    for (int p = 0; p < pattern.Length; p++, k++)
                    {
                        int idx = pattern[p];
                        int note = idx < 3 ? ch[idx] : ch[idx - 3] + 12;
                        if (r % 2 == 1 && p == pattern.Length - 1) note += 12; // little variation
                        Note(buf, k * step, step, Midi(69 + note), melWave, 0.09f, 3f);
                        if (pulseBass && p % 2 == 0) Note(buf, k * step, step * 2, Midi(45 + ch[0]), 2, 0.16f, 2f);
                    }
                    if (!pulseBass) Note(buf, barStart * step, step * pattern.Length, Midi(45 + ch[0]), 2, 0.18f, 1.2f);
                }
            return buf;
        }

        void BuildClips()
        {
            Add("click", Sweep(900, 1200, 0.05f, 1, 0, 0.25f));
            Add("move", Sweep(300, 220, 0.08f, 2, 0, 0.35f));
            Add("fireball", Sweep(500, 120, 0.35f, 3, 0.45f, 0.45f));
            Add("hit", Sweep(180, 50, 0.3f, 1, 0.7f, 0.5f));
            Add("wall", Sweep(110, 60, 0.3f, 2, 0.35f, 0.6f));
            Add("blink", Sweep(300, 1600, 0.25f, 0, 0, 0.35f));
            Add("summon", Jingle(new[] { 0, 3, 7, 10 }, 0.06f, 1, 69));
            Add("claw", Sweep(1200, 400, 0.1f, 3, 0.6f, 0.4f));
            Add("error", Sweep(160, 140, 0.15f, 1, 0, 0.3f));
            Add("turn", Sweep(1400, 1500, 0.04f, 0, 0, 0.2f));
            Add("cast", Sweep(600, 900, 0.12f, 2, 0.2f, 0.25f));
            Add("smash", Sweep(140, 60, 0.3f, 1, 0.8f, 0.5f));
            Add("victory", Jingle(new[] { 0, 4, 7, 12, 7, 12, 16 }, 0.13f, 1, 64));
            Add("defeat", Jingle(new[] { 7, 6, 5, 4, -100, 0 }, 0.22f, 2, 57));

            int[][] menuChords = { new[] { 0, 3, 7 }, new[] { -4, 0, 3 }, new[] { 3, 7, 10 }, new[] { -2, 2, 5 } };
            int[][] duelChords = { new[] { 0, 3, 7 }, new[] { -4, 0, 3 }, new[] { -2, 2, 5 }, new[] { -5, -1, 2 } };
            Add("music_menu", Music(84, menuChords, new[] { 0, 1, 2, 3, 2, 1, 0, 1 }, 2, 0, false));
            Add("music_duel", Music(132, duelChords, new[] { 0, 2, 1, 3, 0, 2, 1, 5 }, 2, 1, true));
        }
    }
}
