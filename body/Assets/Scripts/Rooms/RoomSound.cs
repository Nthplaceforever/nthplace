using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace Nthplace
{
    // A room's sound (docs/rooms-plan.md 1.11): up to two beds, each a quiet loop
    // made in code when the room is built. No audio files travel.
    //
    //   wind       soft rushing air that swells and eases
    //   fire       a low burn with small crackles
    //   crickets   two crickets chirping
    //   rain       steady rain
    //   stream     running water
    //   hum        a low steady machine hum
    //   chimes     a few slow, soft bells
    //
    // Each loop is eight seconds and joins itself without a click. A bed fades in
    // over two seconds when its room appears. It is silent while the headset is
    // set to quiet (the dock's Sound button), in Desk mode, and while the room is
    // hidden. The same recipe always gives the same sound.
    public class RoomSound : MonoBehaviour
    {
        const int Rate = 22050;
        const float Seconds = 8f;
        const float FadeIn = 2f;
        const float Loudness = 0.18f;               // what every bed is brought to (root mean square), if its peaks allow
        const string QuietKey = "nthplace.quiet";     // the same switch that silences the agents' voices

        // Hidden while the room it replaces is still showing.
        public bool Hidden;

        RoomRecipe recipe;
        ModeSwitch mode;
        readonly List<AudioSource> sources = new List<AudioSource>();
        readonly List<float> volumes = new List<float>();
        readonly List<UnityEngine.Object> made = new List<UnityEngine.Object>();
        float heard, quietCheckedAt = -10f;
        bool quiet;

        // Null when the recipe has no sound.
        public static RoomSound Build(RoomRecipe recipe, ModeSwitch mode, bool hidden)
        {
            if (recipe.sound.Length == 0) return null;
            var sound = new GameObject("Room Sound (" + recipe.id + ")").AddComponent<RoomSound>();
            sound.recipe = recipe;
            sound.mode = mode;
            sound.Hidden = hidden;
            sound.StartCoroutine(sound.Make());
            return sound;
        }

        IEnumerator Make()
        {
            for (int i = 0; i < recipe.sound.Length; i++)
            {
                RoomBed bed = recipe.sound[i];
                float[] samples = Bed(bed.bed, recipe.seed + i * 101);
                var clip = AudioClip.Create("Room " + bed.bed, samples.Length, 1, Rate, false);
                clip.SetData(samples, 0);
                made.Add(clip);
                var source = gameObject.AddComponent<AudioSource>();
                source.clip = clip;
                source.loop = true;
                source.spatialBlend = 0f;       // all around, not from a place
                source.playOnAwake = false;
                source.volume = 0f;
                source.Play();
                sources.Add(source);
                volumes.Add(bed.volume);
                yield return null;              // one bed a frame
            }
        }

        void Update()
        {
            if (Time.unscaledTime - quietCheckedAt > 0.5f)
            {
                quietCheckedAt = Time.unscaledTime;
                quiet = PlayerPrefs.GetInt(QuietKey, 0) == 1;
            }
            bool on = !Hidden && !quiet && mode != null && !mode.Desk;
            heard = Mathf.MoveTowards(heard, on ? 1f : 0f, Time.unscaledDeltaTime / (on ? FadeIn : 0.4f));
            for (int i = 0; i < sources.Count; i++) sources[i].volume = volumes[i] * heard;
        }

        void OnDestroy()
        {
            foreach (UnityEngine.Object thing in made) Destroy(thing);
        }

        // ---- making a bed ----

        // Eight seconds of a bed, between -1 and 1, that joins itself end to start.
        public static float[] Bed(string bed, int seed)
        {
            int count = Mathf.RoundToInt(Seconds * Rate);
            var random = new System.Random(seed);
            float[] samples;
            switch (bed)
            {
                case "wind": samples = Wind(count, random); break;
                case "fire": samples = Fire(count, random); break;
                case "crickets": samples = Crickets(count, random); break;
                case "rain": samples = Rain(count, random); break;
                case "stream": samples = Stream(count, random); break;
                case "hum": samples = Hum(count); break;
                case "chimes": samples = Chimes(count, random); break;
                default: samples = new float[count]; break;
            }
            // Every bed about as loud as every other, and never clipped, whatever
            // the numbers above add up to. `volume` in the recipe does the rest.
            float peak = 0f;
            double squares = 0.0;
            foreach (float sample in samples)
            {
                peak = Mathf.Max(peak, Mathf.Abs(sample));
                squares += sample * sample;
            }
            float loudness = Mathf.Sqrt((float)(squares / samples.Length));
            if (peak > 0f)
            {
                float scale = Mathf.Min(Loudness / Mathf.Max(loudness, 1e-6f), 0.9f / peak);
                for (int i = 0; i < samples.Length; i++) samples[i] *= scale;
            }
            return samples;
        }

        static float White(System.Random random) => (float)(random.NextDouble() * 2.0 - 1.0);

        // A wave that fits the loop a whole number of times, so it joins itself.
        static float Swell(int i, int count, int times, float phase) => Mathf.Sin(2f * Mathf.PI * (times * i / (float)count + phase));

        // Noise with the high end taken off (`smooth` near 0 is dull, near 1 is bright),
        // made longer than the loop and folded so the end runs into the start.
        static float[] Noise(int count, System.Random random, float smooth, float lowCut = 0f)
        {
            int fold = Rate / 4;
            var raw = new float[count + fold];
            float low = 0f, lower = 0f;
            for (int i = 0; i < raw.Length; i++)
            {
                low += smooth * (White(random) - low);
                lower += lowCut * (low - lower);
                raw[i] = lowCut > 0f ? low - lower : low;
            }
            var looped = new float[count];
            for (int i = 0; i < count; i++) looped[i] = raw[i];
            for (int i = 0; i < fold; i++)
            {
                float t = i / (float)fold;
                looped[i] = raw[i] * t + raw[count + i] * (1f - t);
            }
            return looped;
        }

        static float[] Wind(int count, System.Random random)
        {
            float[] air = Noise(count, random, 0.035f), hiss = Noise(count, random, 0.25f, 0.05f);
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                float swell = 0.55f + 0.25f * Swell(i, count, 1, 0.1f) + 0.2f * Swell(i, count, 3, 0.4f);
                samples[i] = air[i] * 5f * swell + hiss[i] * 0.25f * swell * swell;
            }
            return samples;
        }

        static float[] Rain(int count, System.Random random)
        {
            float[] hiss = Noise(count, random, 0.6f, 0.12f), body = Noise(count, random, 0.08f);
            var samples = new float[count];
            for (int i = 0; i < count; i++) samples[i] = hiss[i] * 0.55f + body[i] * 1.2f;
            // Drops landing near: short soft ticks.
            for (int drop = 0; drop < 90; drop++) Tick(samples, random.Next(count), 0.004f + 0.008f * (float)random.NextDouble(), 0.12f + 0.2f * (float)random.NextDouble(), random);
            return samples;
        }

        static float[] Stream(int count, System.Random random)
        {
            float[] water = Noise(count, random, 0.3f, 0.03f), deep = Noise(count, random, 0.02f);
            var samples = new float[count];
            for (int i = 0; i < count; i++)
            {
                // Uneven burbling: a few waves that never line up for long.
                float burble = 0.6f + 0.2f * Swell(i, count, 13, 0f) + 0.12f * Swell(i, count, 29, 0.3f) + 0.08f * Swell(i, count, 47, 0.7f);
                samples[i] = water[i] * 1.6f * burble + deep[i] * 2.5f;
            }
            return samples;
        }

        static float[] Fire(int count, System.Random random)
        {
            float[] burn = Noise(count, random, 0.012f), breath = Noise(count, random, 0.1f, 0.02f);
            var samples = new float[count];
            for (int i = 0; i < count; i++)
                samples[i] = burn[i] * 9f * (0.8f + 0.2f * Swell(i, count, 2, 0.2f)) + breath[i] * 0.35f;
            // Crackles: about nine a second, most of them small.
            for (int crackle = 0; crackle < 70; crackle++)
            {
                float size = (float)random.NextDouble();
                Tick(samples, random.Next(count), 0.003f + 0.02f * size * size, 0.15f + 0.5f * size * size, random);
            }
            return samples;
        }

        // A short burst of noise that dies away, wrapped round the loop's end.
        static void Tick(float[] samples, int at, float seconds, float gain, System.Random random)
        {
            int length = Mathf.Max(8, Mathf.RoundToInt(seconds * Rate));
            float low = 0f;
            for (int i = 0; i < length; i++)
            {
                low += 0.5f * (White(random) - low);
                float fade = 1f - i / (float)length;
                samples[(at + i) % samples.Length] += low * gain * fade * fade;
            }
        }

        static float[] Crickets(int count, System.Random random)
        {
            var samples = new float[count];
            // Two crickets: its pitch, how many chirps fit the loop, where in the loop it starts, how loud.
            Chirps(samples, 4300f, 16, 0.02f, 0.2f);
            Chirps(samples, 3850f, 10, 0.31f, 0.13f);
            float[] night = Noise(count, random, 0.02f);
            for (int i = 0; i < count; i++) samples[i] += night[i] * 0.6f;
            return samples;
        }

        // A cricket: three quick pulses, again and again, evenly round the loop.
        static void Chirps(float[] samples, float pitch, int chirps, float offset, float gain)
        {
            int count = samples.Length;
            int pulse = Mathf.RoundToInt(0.017f * Rate), gap = Mathf.RoundToInt(0.034f * Rate);
            for (int chirp = 0; chirp < chirps; chirp++)
            {
                int start = Mathf.RoundToInt((chirp + offset) / chirps * count);
                for (int beat = 0; beat < 3; beat++)
                    for (int i = 0; i < pulse; i++)
                    {
                        float shape = Mathf.Sin(Mathf.PI * i / pulse);
                        samples[(start + beat * gap + i) % count] += Mathf.Sin(2f * Mathf.PI * pitch * i / Rate) * shape * shape * gain;
                    }
            }
        }

        static float[] Hum(int count)
        {
            var samples = new float[count];
            // Pitches that fit the loop a whole number of times. Two close ones beat slowly.
            float[] pitches = { 55f, 110f, 110.25f, 165.125f, 220f };
            float[] gains = { 0.3f, 0.16f, 0.12f, 0.06f, 0.03f };
            for (int i = 0; i < count; i++)
            {
                float t = i / (float)Rate, sum = 0f;
                for (int p = 0; p < pitches.Length; p++) sum += Mathf.Sin(2f * Mathf.PI * pitches[p] * t) * gains[p];
                samples[i] = sum;
            }
            return samples;
        }

        static float[] Chimes(int count, System.Random random)
        {
            var samples = new float[count];
            float[] notes = { 523.25f, 587.33f, 659.25f, 783.99f, 880f, 1046.5f };
            for (int bell = 0; bell < 7; bell++)
            {
                float pitch = notes[random.Next(notes.Length)];
                int start = random.Next(count);
                float gain = 0.1f + 0.12f * (float)random.NextDouble();
                int length = Mathf.RoundToInt(3.5f * Rate);
                for (int i = 0; i < length; i++)
                {
                    float t = i / (float)Rate;
                    float ring = Mathf.Exp(-1.6f * t) * Mathf.Clamp01(t / 0.004f) * Mathf.Clamp01((length - i) / (0.05f * Rate));
                    // The note, and a quieter, shorter-lived overtone a little out of tune, as a bell has.
                    samples[(start + i) % count] += (Mathf.Sin(2f * Mathf.PI * pitch * t) + 0.35f * Mathf.Exp(-3f * t) * Mathf.Sin(2f * Mathf.PI * pitch * 2.76f * t)) * ring * gain;
                }
            }
            return samples;
        }
    }
}
