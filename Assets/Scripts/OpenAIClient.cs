// Voice pipeline client. Everything runs locally on this computer, for free:
//   1. Transcribe: your recorded speech -> text      (Speaches, faster-whisper, http://localhost:8000)
//   2. Respond:    conversation so far -> reply text (Ollama, http://localhost:11434)
//   3. Speak:      reply text -> audio               (Speaches, Kokoro voice, http://localhost:8000)
//
// The class keeps the name OpenAIClient because Speaches uses OpenAI's API format,
// but nothing here talks to OpenAI. Addresses and model names are Inspector fields.
//
// Before pressing Play, make sure Ollama is running (tray icon) and the Speaches window is open.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.Networking;

public class OpenAIClient : MonoBehaviour
{
    [Header("1. Speech to text (Speaches)")]
    public string sttBaseUrl = "http://127.0.0.1:8000/v1/";
    public string sttModel = "Systran/faster-distil-whisper-small.en";

    [Header("2. Reply (Ollama)")]
    public string llmBaseUrl = "http://127.0.0.1:11434/";
    public string llmModel = "gemma4:e2b";
    [Tooltip("Keep thinking off: it adds seconds of hidden reasoning before every reply.")]
    public bool llmThink = false;
    [Tooltip("How long Ollama keeps the model in GPU memory after a reply, so the next reply starts fast.")]
    public string llmKeepAlive = "30m";

    [Header("3. Text to speech (Speaches)")]
    public string ttsBaseUrl = "http://127.0.0.1:8000/v1/";
    public string ttsModel = "speaches-ai/Kokoro-82M-v1.0-ONNX";
    public string ttsVoice = "af_heart";
    [Range(0.5f, 2f)] public float ttsSpeed = 1f;

    // Speaches does not check keys, but OpenAI-style clients send one, so we send a placeholder.
    const string PlaceholderKey = "local";

    // "localhost" on Windows tries IPv6 (::1) first. Speaches and Ollama listen on IPv4 only, so each
    // request would stall about 2 s before it falls back. Use 127.0.0.1 directly.
    void Awake()
    {
        sttBaseUrl = Ipv4(sttBaseUrl);
        llmBaseUrl = Ipv4(llmBaseUrl);
        ttsBaseUrl = Ipv4(ttsBaseUrl);
    }

    static string Ipv4(string url) => string.IsNullOrEmpty(url) ? url : url.Replace("://localhost:", "://127.0.0.1:");

    // ---------- 1. Speech to text ----------
    public IEnumerator Transcribe(byte[] wav, Action<string> onDone, Action<string> onError)
    {
        var form = new WWWForm();
        form.AddField("model", sttModel);
        form.AddBinaryData("file", wav, "speech.wav", "audio/wav");

        using (var req = UnityWebRequest.Post(sttBaseUrl + "audio/transcriptions", form))
        {
            req.SetRequestHeader("Authorization", "Bearer " + PlaceholderKey);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) { onError(Describe(req, "Is Speaches running?")); yield break; }

            var res = JsonUtility.FromJson<TranscriptionResult>(req.downloadHandler.text);
            onDone(res != null && res.text != null ? res.text.Trim() : "");
        }
    }

    // ---------- 2. Reply from the local language model (Ollama native chat API) ----------
    public IEnumerator Respond(string instructions, List<ChatMessage> history, Action<string> onDone, Action<string> onError)
    {
        var messages = new List<ChatMessage> { new ChatMessage("system", instructions) };
        messages.AddRange(history);
        var body = new OllamaChatRequest
        {
            model = llmModel, messages = messages.ToArray(),
            stream = false, think = llmThink, keep_alive = llmKeepAlive
        };

        using (var req = JsonPost(llmBaseUrl + "api/chat", JsonUtility.ToJson(body)))
        {
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) { onError(Describe(req, "Is Ollama running?")); yield break; }

            var res = JsonUtility.FromJson<OllamaChatResponse>(req.downloadHandler.text);
            string reply = res != null && res.message != null ? res.message.content : "";
            reply = Regex.Replace(reply ?? "", "<think>.*?</think>", "", RegexOptions.Singleline).Trim();
            if (reply.Length == 0) { onError("Empty reply. Raw response:\n" + req.downloadHandler.text); yield break; }
            onDone(reply);
        }
    }

    // ---------- 3. Text to speech ----------
    // voice: a Kokoro voice name; leave empty for Kit's voice (ttsVoice).
    public IEnumerator Speak(string text, Action<AudioClip> onDone, Action<string> onError, string voice = null)
    {
        var body = new SpeechRequest
        {
            model = ttsModel, voice = string.IsNullOrEmpty(voice) ? ttsVoice : voice, input = text,
            response_format = "wav", speed = ttsSpeed
        };

        using (var req = JsonPost(ttsBaseUrl + "audio/speech", JsonUtility.ToJson(body)))
        {
            req.SetRequestHeader("Authorization", "Bearer " + PlaceholderKey);
            yield return req.SendWebRequest();
            if (req.result != UnityWebRequest.Result.Success) { onError(Describe(req, "Is Speaches running, with the Kokoro model downloaded?")); yield break; }

            var clip = WavToClip(req.downloadHandler.data, out string problem);
            if (clip == null) { onError("Could not read the audio: " + problem); yield break; }
            onDone(clip);
        }
    }

    // ---------- helpers ----------
    static UnityWebRequest JsonPost(string url, string json)
    {
        var req = new UnityWebRequest(url, "POST");
        req.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
        req.downloadHandler = new DownloadHandlerBuffer();
        req.SetRequestHeader("Content-Type", "application/json");
        return req;
    }

    static string Describe(UnityWebRequest req, string hint)
    {
        string body = req.downloadHandler != null ? req.downloadHandler.text : "";
        return req.responseCode + " " + req.error + " (" + hint + ")\n" + body;
    }

    // Reads a 16-bit PCM WAV file into an AudioClip, whatever its sample rate and channel count.
    static AudioClip WavToClip(byte[] wav, out string problem)
    {
        problem = null;
        if (wav == null || wav.Length < 44 || Encoding.ASCII.GetString(wav, 0, 4) != "RIFF")
        { problem = "not a WAV file"; return null; }

        int channels = 1, rate = 24000, bits = 16, dataStart = -1, dataLen = 0;
        int pos = 12;
        while (pos + 8 <= wav.Length)
        {
            string id = Encoding.ASCII.GetString(wav, pos, 4);
            int size = BitConverter.ToInt32(wav, pos + 4);
            if (id == "fmt ")
            {
                channels = BitConverter.ToInt16(wav, pos + 10);
                rate = BitConverter.ToInt32(wav, pos + 12);
                bits = BitConverter.ToInt16(wav, pos + 22);
            }
            else if (id == "data")
            {
                dataStart = pos + 8;
                // Streamed WAVs sometimes write a placeholder size; fall back to the rest of the file.
                dataLen = (size <= 0 || dataStart + size > wav.Length) ? wav.Length - dataStart : size;
                break;
            }
            pos += 8 + size + (size & 1);
        }
        if (dataStart < 0) { problem = "no data chunk"; return null; }
        if (bits != 16) { problem = bits + "-bit audio is not supported"; return null; }

        int samples = dataLen / 2;
        var data = new float[Mathf.Max(samples, 1)];
        for (int i = 0; i < samples; i++)
            data[i] = BitConverter.ToInt16(wav, dataStart + 2 * i) / 32768f;

        var clip = AudioClip.Create("AgentSpeech", Mathf.Max(samples / channels, 1), channels, rate, false);
        clip.SetData(data, 0);
        return clip;
    }

    // ---------- JSON shapes ----------
    [Serializable] public class ChatMessage
    {
        public string role;
        public string content;
        public ChatMessage() { }
        public ChatMessage(string role, string content) { this.role = role; this.content = content; }
    }

    [Serializable] class OllamaChatRequest
    {
        public string model; public ChatMessage[] messages;
        public bool stream; public bool think; public string keep_alive;
    }
    [Serializable] class OllamaChatResponse { public ChatMessage message; }
    [Serializable] class TranscriptionResult { public string text; }
    [Serializable] class SpeechRequest
    {
        public string model; public string voice; public string input;
        public string response_format; public float speed;
    }
}
