// Listens to your microphone all the time and says when you are speaking.
// It keeps the last 30 seconds of audio in a loop, so push-to-talk can take its recording from here
// (Unity can only record one stream per microphone). Sits on the VoicePipeline object.
//
// Speech detection is a simple loudness gate: you count as speaking once the level stays above the
// threshold for minSpeech seconds, and you stop when it stays below for hangover seconds.
// While a colleague or Kit is talking, the threshold is raised so their voices in your headset
// are less likely to count as you.

using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

public class MicMonitor : MonoBehaviour
{
    [Tooltip("Leave empty to use the Windows default microphone.")]
    public string microphoneDevice = "";
    [Tooltip("Loudness (RMS) that counts as speech. Watch 'Level' in the Inspector while you talk and stay quiet.")]
    public float threshold = 0.02f;
    [Tooltip("Multiplier on the threshold while others are speaking.")]
    public float othersSpeakingFactor = 2.5f;
    public float minSpeech = 0.15f;
    public float hangover = 0.5f;

    [Header("Live values (read only)")]
    public float level;
    public bool othersSpeaking;   // set by the meeting player each frame

    public const int Rate = 16000;
    const int LoopSeconds = 30;
    const int Window = 512;

    public bool IsSpeaking { get; private set; }
    public float LastVoiceTime { get; private set; } = -999f;
    public float SpeechStartTime { get; private set; }
    public float SilenceDuration => IsSpeaking ? 0f : Time.time - LastVoiceTime;
    public long SamplePosition => totalSamples;
    public bool Running => clip != null;

    public event Action OnSpeechStart;
    public event Action OnSpeechEnd;

    [Header("Calibration")]
    [Tooltip("Threshold = room noise level x this. Lower catches quiet speech; higher ignores more noise.")]
    public float calibrationFactor = 3f;
    public float minThreshold = 0.006f;
    public bool Calibrating { get; private set; }
    public float NoiseLevel { get; private set; }

    AudioClip clip;
    int lastPos;
    long totalSamples;
    float voicedSince = -1f;
    readonly float[] window = new float[Window];

    string Device => string.IsNullOrEmpty(microphoneDevice) ? null : microphoneDevice;

    void Start()
    {
        if (Microphone.devices.Length == 0) { Debug.LogWarning("[Mic] No microphone found."); return; }
        clip = Microphone.Start(Device, true, LoopSeconds, Rate);
        Debug.Log("[Mic] Listening on " + (Device ?? "the default microphone") + ".");
        StartCoroutine(CalibrateOnStart());
    }

    void OnDisable()
    {
        if (clip != null) Microphone.End(Device);
        clip = null;
    }

    void Update()
    {
        if (clip == null) return;
        int pos = Microphone.GetPosition(Device);
        int delta = pos - lastPos;
        if (delta < 0) delta += clip.samples;
        totalSamples += delta;
        lastPos = pos;

        int start = pos - Window;
        if (start < 0) start += clip.samples;
        clip.GetData(window, start);
        float sum = 0f;
        for (int i = 0; i < Window; i++) sum += window[i] * window[i];
        level = Mathf.Sqrt(sum / Window);

        float gate = threshold * (othersSpeaking ? othersSpeakingFactor : 1f);
        bool voiced = level > gate;
        float now = Time.time;
        if (voiced)
        {
            LastVoiceTime = now;
            if (voicedSince < 0f) voicedSince = now;
            if (!IsSpeaking && now - voicedSince >= minSpeech)
            {
                IsSpeaking = true;
                SpeechStartTime = voicedSince;
                OnSpeechStart?.Invoke();
            }
        }
        else
        {
            voicedSince = -1f;
            if (IsSpeaking && now - LastVoiceTime > hangover)
            {
                IsSpeaking = false;
                OnSpeechEnd?.Invoke();
            }
        }
    }

    // Measures the room for a few seconds (everyone quiet) and sets the threshold above the noise.
    public void Calibrate(float seconds = 3f)
    {
        if (clip != null && !Calibrating) StartCoroutine(CalibrateRoutine(seconds));
    }

    // At the start of Play: wait for the mic to settle, then calibrate once. Keep the room quiet for the first 4 s.
    IEnumerator CalibrateOnStart()
    {
        yield return new WaitForSeconds(1f);
        Calibrate();
    }

    IEnumerator CalibrateRoutine(float seconds)
    {
        Calibrating = true;
        var levels = new List<float>();
        float end = Time.time + seconds;
        while (Time.time < end) { levels.Add(level); yield return null; }
        levels.Sort();
        NoiseLevel = levels.Count > 0 ? levels[(int)(levels.Count * 0.95f)] : 0f;   // loud end of the room noise
        threshold = Mathf.Max(NoiseLevel * calibrationFactor, minThreshold);
        Calibrating = false;
        Debug.Log("[Mic] Calibrated: room noise " + NoiseLevel.ToString("0.0000") + ", threshold " + threshold.ToString("0.0000") +
                  ". Copy it to micThreshold in MeetingConfig to keep it.");
    }

    // Audio recorded since the given sample position (from SamplePosition), at 16 kHz mono.
    public float[] GetSince(long fromSample)
    {
        if (clip == null) return new float[0];
        long n = Math.Min(totalSamples - fromSample, clip.samples - Rate);
        if (n <= 0) return new float[0];
        var data = new float[n];
        int start = (int)(((lastPos - n) % clip.samples + clip.samples) % clip.samples);
        clip.GetData(data, start);
        return data;
    }
}
