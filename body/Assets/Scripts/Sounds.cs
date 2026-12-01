using UnityEngine;

namespace Nthplace
{
    // Short interface sounds, synthesised at start so the project needs no audio
    // files. Each is one or more soft sine notes with a fast attack and a decay.
    public static class Sounds
    {
        public static AudioClip Hover { get; private set; }
        public static AudioClip Select { get; private set; }
        public static AudioClip Deselect { get; private set; }
        public static AudioClip Send { get; private set; }
        public static AudioClip Key { get; private set; }
        public static AudioClip NeedsApproval { get; private set; }
        public static AudioClip Approve { get; private set; }
        public static AudioClip Deny { get; private set; }
        public static AudioClip Done { get; private set; }
        public static AudioClip Error { get; private set; }

        const int Rate = 44100;

        struct Note
        {
            public float frequency, start, length, gain;
            public Note(float frequency, float start, float length, float gain = 1f)
            {
                this.frequency = frequency; this.start = start; this.length = length; this.gain = gain;
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        static void Build()
        {
            Hover = Make("hover", new Note(1320f, 0f, 0.05f, 0.5f));
            Key = Make("key", new Note(1800f, 0f, 0.025f, 0.35f));
            Select = Make("select", new Note(660f, 0f, 0.12f), new Note(990f, 0.07f, 0.2f));
            Deselect = Make("deselect", new Note(880f, 0f, 0.1f), new Note(587f, 0.07f, 0.18f));
            Send = Make("send", new Note(523f, 0f, 0.09f), new Note(784f, 0.05f, 0.09f), new Note(1047f, 0.1f, 0.22f));
            NeedsApproval = Make("needs approval", new Note(880f, 0f, 0.18f), new Note(880f, 0.24f, 0.18f), new Note(1175f, 0.48f, 0.4f));
            Approve = Make("approve", new Note(784f, 0f, 0.1f), new Note(1175f, 0.08f, 0.3f));
            Deny = Make("deny", new Note(392f, 0f, 0.14f), new Note(294f, 0.1f, 0.3f));
            Done = Make("done", new Note(784f, 0f, 0.25f), new Note(988f, 0.1f, 0.25f), new Note(1175f, 0.2f, 0.6f));
            Error = Make("error", new Note(220f, 0f, 0.22f), new Note(185f, 0.2f, 0.45f));
        }

        static AudioClip Make(string name, params Note[] notes)
        {
            float total = 0f;
            foreach (Note n in notes) total = Mathf.Max(total, n.start + n.length);
            var samples = new float[Mathf.CeilToInt(total * Rate) + 1];
            foreach (Note n in notes)
            {
                int first = Mathf.FloorToInt(n.start * Rate);
                int count = Mathf.FloorToInt(n.length * Rate);
                for (int i = 0; i < count && first + i < samples.Length; i++)
                {
                    float t = i / (float)Rate;
                    float attack = Mathf.Clamp01(t / 0.006f);
                    float decay = Mathf.Exp(-5f * t / n.length);
                    float release = Mathf.Clamp01((n.length - t) / 0.01f);
                    samples[first + i] += Mathf.Sin(2f * Mathf.PI * n.frequency * t) * attack * decay * release * n.gain * 0.5f;
                }
            }
            var clip = AudioClip.Create(name, samples.Length, 1, Rate, false);
            clip.SetData(samples, 0);
            return clip;
        }
    }
}
