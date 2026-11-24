// The agent's voice in the room. Before it speaks it plays a short, soft cue,
// waits a moment, and then plays the speech. Sits on the Agent object, which has a 3D AudioSource.
// The events let other scripts (logging, timing rules) know exactly when the cue and speech happen.

using System;
using System.Collections;
using UnityEngine;

[RequireComponent(typeof(AudioSource))]
public class AgentVoice : MonoBehaviour
{
    [Tooltip("Silence between the end of the cue and the start of speech, in seconds.")]
    public float pauseAfterCue = 0.4f;
    [Range(0f, 1f)] public float cueVolume = 0.35f;

    public bool IsSpeaking { get; private set; }
    public event Action OnCue;
    public event Action OnSpeechStart;
    public event Action OnSpeechEnd;

    AudioSource source;
    AudioClip cue;

    void Awake()
    {
        source = GetComponent<AudioSource>();
        cue = MakeCue();
    }

    public IEnumerator Say(AudioClip speech)
    {
        IsSpeaking = true;

        OnCue?.Invoke();
        source.PlayOneShot(cue, cueVolume);
        yield return new WaitForSeconds(cue.length + pauseAfterCue);

        OnSpeechStart?.Invoke();
        source.clip = speech;
        source.Play();
        while (source.isPlaying) yield return null;

        OnSpeechEnd?.Invoke();
        IsSpeaking = false;
    }

    // Two soft rising notes, about a third of a second in total.
    static AudioClip MakeCue()
    {
        const int rate = 44100;
        float[] notes = { 523.25f, 659.25f }; // C5 then E5
        const float noteLen = 0.14f;
        int perNote = (int)(rate * noteLen);
        var data = new float[perNote * notes.Length];
        for (int k = 0; k < notes.Length; k++)
            for (int i = 0; i < perNote; i++)
            {
                float t = (float)i / rate;
                float fade = Mathf.Min(1f, t * 40f) * Mathf.Exp(-t * 12f); // quick attack, gentle decay
                data[k * perNote + i] = Mathf.Sin(2f * Mathf.PI * notes[k] * t) * fade;
            }
        var clip = AudioClip.Create("AgentCue", data.Length, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
