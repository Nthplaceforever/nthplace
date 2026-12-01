using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Nthplace
{
    // Plays what the brain sends to be heard: a sentence an agent speaks when it
    // needs approval, finishes or fails, or the user's own sound for that moment.
    // It comes from the agent's place in the room, so the direction says who.
    //
    // Ctrl+Q ("quiet") turns speech off and on for this headset. The choice is
    // remembered. Ctrl+M belongs to the agent menu.
    public class Speech : MonoBehaviour
    {
        // Renamed once: an earlier build muted on Ctrl+M, which later became the menu key,
        // so headsets could be left silently muted.
        const string MutedKey = "nthplace.quiet";
        const float Volume = 1f;

        [Serializable]
        class SpeechMessage
        {
            public string agent;
            public string text;
            public int rate;
            public int channels;
            public string audio; // 16-bit little-endian samples, base64
        }

        AgentField field;
        bool muted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Boot()
        {
            var agentField = FindFirstObjectByType<AgentField>();
            if (agentField != null && agentField.GetComponent<Speech>() == null)
                agentField.gameObject.AddComponent<Speech>();
        }

        void Awake()
        {
            field = GetComponent<AgentField>();
            muted = PlayerPrefs.GetInt(MutedKey, 0) == 1;
        }

        void OnEnable()
        {
            if (field.brain != null) field.brain.SpeechReceived += OnSpeech;
        }

        void OnDisable()
        {
            if (field.brain != null) field.brain.SpeechReceived -= OnSpeech;
        }

        void Update()
        {
            Keyboard keyboard = Keyboard.current;
            if (keyboard == null || !keyboard.ctrlKey.isPressed || !keyboard.qKey.wasPressedThisFrame) return;
            muted = !muted;
            PlayerPrefs.SetInt(MutedKey, muted ? 1 : 0);
            PlayerPrefs.Save();
            field.Flash(muted ? "Agents are silent" : "Agents speak", 2f);
        }

        void OnSpeech(string json)
        {
            if (muted) { Debug.Log("[Nthplace] speech arrived but this headset is muted (Ctrl+Q)"); return; }
            SpeechMessage message;
            try { message = JsonUtility.FromJson<SpeechMessage>(json); }
            catch (Exception e) { Debug.LogWarning("[Nthplace] Bad speech message: " + e.Message); return; }
            if (message == null || string.IsNullOrEmpty(message.audio)) return;
            if (message.rate < 8000 || message.rate > 48000 || message.channels < 1 || message.channels > 2) return;

            byte[] bytes;
            try { bytes = Convert.FromBase64String(message.audio); }
            catch (FormatException) { return; }
            int count = bytes.Length / 2;
            if (count < message.channels) return;
            var samples = new float[count];
            for (int i = 0; i < count; i++)
                samples[i] = (short)(bytes[2 * i] | (bytes[2 * i + 1] << 8)) / 32768f;

            AudioClip clip = AudioClip.Create("speech", count / message.channels, message.channels, message.rate, false);
            clip.SetData(samples, 0);

            foreach (AgentView view in field.Views)
            {
                if (view == null || view.AgentName != message.agent) continue;
                view.Play(clip, Volume);
                Debug.Log($"[Nthplace] speech: playing {clip.length:F1} s for {message.agent}: {message.text}");
                Destroy(clip, clip.length + 1f);
                return;
            }
            Destroy(clip);
            Debug.LogWarning("[Nthplace] speech for an agent that is not in the scene: " + message.agent);
        }
    }
}
