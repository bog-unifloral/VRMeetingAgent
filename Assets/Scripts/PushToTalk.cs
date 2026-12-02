// Push-to-talk test of the full pipeline.
// Hold the trigger on the left controller (or Space on the keyboard), speak, and let go.
// The left controller is Kit's alone: trigger talks to Kit, X accepts its bid, Y waives it.
// The agent transcribes what you said, writes a short reply, turns it into speech,
// plays its cue, and speaks from the middle of the table.
// The Console shows what it heard, what it said, and how long each step took.

using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

public class PushToTalk : MonoBehaviour
{
    public OpenAIClient client;
    public AgentVoice agent;
    [Tooltip("If set, the recording comes from the always-on microphone (needed when MicMonitor is running).")]
    public MicMonitor mic;

    [Tooltip("Leave empty to use the Windows default microphone. The Console lists the names on Play.")]
    public string microphoneDevice = "";
    public int maxRecordSeconds = 20;
    public int historyLimit = 12;

    [TextArea(5, 12)]
    public string agentInstructions =
        "You are a meeting assistant sitting in on a small team meeting in virtual reality. " +
        "You are a voice in the room, not a person at the table. Your job is to help the conversation, not to lead it. " +
        "Answer in one or two short sentences, the way someone would speak out loud in a meeting. " +
        "Do not use lists, headings, or symbols. If someone asks you something, answer briefly. " +
        "If someone shares an idea, you may reflect it back or ask one short question that helps the group think it through.";

    const int MicRate = 16000;

    readonly List<OpenAIClient.ChatMessage> history = new List<OpenAIClient.ChatMessage>();
    AudioClip recording;
    bool isRecording;
    bool busy;

    // For Kit's light: listening while the trigger is held, thinking until Kit starts to answer.
    public bool IsListening => isRecording;
    public bool IsThinking => busy && !isRecording && !(agent != null && agent.IsSpeaking);
    bool wasPressed;
    long micStart;
    bool UseMonitor => mic != null && mic.Running;

    string Device => string.IsNullOrEmpty(microphoneDevice) ? null : microphoneDevice;

    void Start()
    {
        Debug.Log("[PTT] Microphones found: " + string.Join(" | ", Microphone.devices));
        Debug.Log("[PTT] Hold the left trigger (or Space) to talk to Kit.");
    }

    void Update()
    {
        bool pressed = TalkButtonHeld();
        if (ParticipantName.OperatorTyping && !isRecording) { wasPressed = pressed; return; }   // Space typed in the name panel
        if (pressed && !wasPressed && !busy) StartRecording();
        if (!pressed && wasPressed && isRecording) StartCoroutine(StopAndProcess());
        wasPressed = pressed;
    }

    static bool TalkButtonHeld()
    {
        var left = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if (left.isValid && left.TryGetFeatureValue(UnityEngine.XR.CommonUsages.triggerButton, out bool held) && held)
            return true;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.spaceKey.isPressed) return true;
#else
        if (Input.GetKey(KeyCode.Space)) return true;
#endif
        return false;
    }

    void StartRecording()
    {
        if (UseMonitor) micStart = mic.SamplePosition;
        else recording = Microphone.Start(Device, false, maxRecordSeconds, MicRate);
        isRecording = true;
        Debug.Log("[PTT] Listening...");
    }

    IEnumerator StopAndProcess()
    {
        float[] data;
        int channels = 1;
        if (UseMonitor)
        {
            data = mic.GetSince(micStart);
        }
        else
        {
            int samples = Microphone.GetPosition(Device);
            Microphone.End(Device);
            if (recording == null) samples = 0;
            channels = recording != null ? recording.channels : 1;
            data = new float[samples * channels];
            if (samples > 0) recording.GetData(data, 0);
        }
        isRecording = false;

        if (data.Length / channels < MicRate / 4)
        {
            Debug.Log("[PTT] Too short, ignored.");
            yield break;
        }

        busy = true;
        byte[] wav = WavUtil.FromFloats(data, channels, MicRate);

        var timer = System.Diagnostics.Stopwatch.StartNew();
        string error = null;

        // 1. Speech to text
        string heard = null;
        yield return client.Transcribe(wav, t => heard = t, e => error = e);
        if (error != null) { Fail("transcription", error); yield break; }
        long tHeard = timer.ElapsedMilliseconds;
        Debug.Log("[PTT] Heard: \"" + heard + "\"");
        if (string.IsNullOrWhiteSpace(heard)) { busy = false; yield break; }
        Remember("user", heard);

        // 2. Reply
        string reply = null;
        yield return client.Respond(agentInstructions, history, r => reply = r, e => error = e);
        if (error != null) { Fail("reply", error); yield break; }
        long tReply = timer.ElapsedMilliseconds;
        Debug.Log("[PTT] Agent: \"" + reply + "\"");
        Remember("assistant", reply);

        // 3. Text to speech
        AudioClip speech = null;
        yield return client.Speak(reply, c => speech = c, e => error = e);
        if (error != null) { Fail("speech", error); yield break; }
        long tVoice = timer.ElapsedMilliseconds;

        Debug.Log("[PTT] Latency: transcribe " + tHeard + " ms, reply " + (tReply - tHeard) +
                  " ms, voice " + (tVoice - tReply) + " ms, total " + tVoice + " ms before the cue.");

        yield return agent.Say(speech);
        busy = false;
    }

    void Remember(string role, string text)
    {
        history.Add(new OpenAIClient.ChatMessage(role, text));
        while (history.Count > historyLimit) history.RemoveAt(0);
    }

    void Fail(string step, string error)
    {
        Debug.LogError("[PTT] " + step + " failed: " + error);
        busy = false;
    }
}

public static class WavUtil
{
    // 16-bit PCM WAV from Unity float samples.
    public static byte[] FromFloats(float[] samples, int channels, int rate)
    {
        int dataBytes = samples.Length * 2;
        using (var ms = new MemoryStream(44 + dataBytes))
        using (var w = new BinaryWriter(ms))
        {
            w.Write(Encoding.ASCII.GetBytes("RIFF"));
            w.Write(36 + dataBytes);
            w.Write(Encoding.ASCII.GetBytes("WAVE"));
            w.Write(Encoding.ASCII.GetBytes("fmt "));
            w.Write(16);
            w.Write((short)1);                 // PCM
            w.Write((short)channels);
            w.Write(rate);
            w.Write(rate * channels * 2);      // byte rate
            w.Write((short)(channels * 2));    // block align
            w.Write((short)16);                // bits per sample
            w.Write(Encoding.ASCII.GetBytes("data"));
            w.Write(dataBytes);
            foreach (var s in samples) w.Write((short)(Mathf.Clamp(s, -1f, 1f) * 32767f));
            w.Flush();
            return ms.ToArray();
        }
    }
}
