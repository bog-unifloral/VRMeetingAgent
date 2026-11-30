// The agent's voice in the room. Sits on the Agent object, which has a 3D AudioSource.
//   Say(clip):  cue, short pause, then speech (used for push-to-talk replies and invocations).
//   Bid():      the cue alone, as a bid for the floor; Speak(clip) follows once someone gives the go-ahead.
//   Stop(fade): yields at once when a peer barges in (fade-out within the 250 ms limit).
// The events let other scripts (logging, timing rules, the orb) know exactly when each part happens.

using System;
using System.Collections;
using UnityEngine;

[RequireComponent(typeof(AudioSource))]
public class AgentVoice : MonoBehaviour
{
    [Tooltip("Silence between the end of the cue and the start of speech, in seconds.")]
    public float pauseAfterCue = 0.4f;
    [Range(0f, 1f)] public float cueVolume = 0.35f;

    /// True from the cue to the end of speech in Say(), during the cue in Bid(), and during Speak().
    public bool IsSpeaking { get; private set; }
    /// True only while words are playing.
    public bool IsTalking { get; private set; }
    public float SpeechStartTime { get; private set; } = -1f;

    public event Action OnCue;
    public event Action OnSpeechStart;
    public event Action OnSpeechEnd;
    public event Action OnYield;

    AudioSource source;
    AudioClip cue;
    float baseVolume = 1f;
    bool stopping;

    void Awake()
    {
        source = GetComponent<AudioSource>();
        baseVolume = source.volume;
        cue = MakeCue();
    }

    public IEnumerator Say(AudioClip speech)
    {
        IsSpeaking = true;
        OnCue?.Invoke();
        source.PlayOneShot(cue, cueVolume);
        yield return new WaitForSeconds(cue.length + pauseAfterCue);
        yield return Speak(speech);
    }

    public IEnumerator Bid()
    {
        IsSpeaking = true;
        OnCue?.Invoke();
        source.PlayOneShot(cue, cueVolume);
        yield return new WaitForSeconds(cue.length);
        if (!IsTalking) IsSpeaking = false;
    }

    public IEnumerator Speak(AudioClip speech)
    {
        IsSpeaking = true;
        IsTalking = true;
        stopping = false;
        SpeechStartTime = Time.time;
        OnSpeechStart?.Invoke();
        source.volume = baseVolume;
        source.clip = speech;
        source.Play();
        while (source.isPlaying) yield return null;
        source.volume = baseVolume;
        IsTalking = false;
        IsSpeaking = false;
        OnSpeechEnd?.Invoke();
    }

    public void Stop(float fadeSeconds = 0.18f)
    {
        if (!IsTalking || stopping) return;
        stopping = true;
        OnYield?.Invoke();
        StartCoroutine(FadeOut(fadeSeconds));
    }

    IEnumerator FadeOut(float seconds)
    {
        float start = source.volume, t = 0f;
        while (t < seconds && source.isPlaying)
        {
            t += Time.deltaTime;
            source.volume = Mathf.Lerp(start, 0f, t / seconds);
            yield return null;
        }
        source.Stop();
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
