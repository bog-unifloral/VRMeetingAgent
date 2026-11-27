// Editor tools for the scripted colleagues.
//
// VR Meeting > Generate Colleague Lines
//   Reads Assets/MeetingScript/meeting_script.txt, asks Kokoro (Speaches, http://localhost:8000)
//   to speak every line in that colleague's voice, saves the WAVs in Assets/MeetingScript/Audio,
//   and writes Assets/MeetingScript/MeetingScript.asset for the ColleaguePlayer.
//   A line is only generated again when its text or voice changes. Speaches must be running.
//
// VR Meeting > Add Colleague Player to Open Scene
//   Adds (or updates) a "Meeting" object with a ColleaguePlayer, wired to the colleagues' heads,
//   the Agent and the meeting script. Use it on an existing scene instead of rebuilding the room.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class MeetingScriptTools
{
    const string ScriptTextPath = "Assets/MeetingScript/meeting_script.txt";
    const string AssetPath = "Assets/MeetingScript/MeetingScript.asset";
    const string AudioFolder = "Assets/MeetingScript/Audio";
    const string TtsUrl = "http://localhost:8000/v1/audio/speech";
    const string TtsModel = "speaches-ai/Kokoro-82M-v1.0-ONNX";
    const float DefaultGap = 0.5f;

    static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };

    // ---------- Generate ----------
    [MenuItem("VR Meeting/Generate Colleague Lines")]
    public static void Generate()
    {
        var textAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ScriptTextPath);
        if (textAsset == null) { Debug.LogError("[MeetingScript] Not found: " + ScriptTextPath); return; }

        if (!Parse(textAsset.text, out var lines, out var voices, out var names, out string parseError))
        { Debug.LogError("[MeetingScript] " + parseError); return; }

        EnsureFolder(AudioFolder);
        var files = new List<string>();   // one per line, same order
        var used = new HashSet<string>();
        int made = 0, reused = 0;

        try
        {
            for (int i = 0; i < lines.Count; i++)
            {
                var line = lines[i];
                string voice = voices.TryGetValue(line.speaker, out var v) ? v : "af_heart";
                string file = AudioFolder + "/" + (i + 1).ToString("00") + "_" + line.speaker + "_" + ShortHash(voice + "|" + line.text) + ".wav";
                files.Add(file);
                used.Add(file);

                if (EditorUtility.DisplayCancelableProgressBar("Generating colleague lines",
                        (i + 1) + " / " + lines.Count + "  " + line.speaker + ": " + line.text, (float)i / lines.Count))
                { Debug.LogWarning("[MeetingScript] Cancelled. Lines made so far are kept."); return; }

                if (File.Exists(file)) { reused++; continue; }

                byte[] wav = RequestSpeech(line.text, voice, out string error);
                if (wav == null)
                {
                    Debug.LogError("[MeetingScript] Line " + (i + 1) + " failed: " + error + "\nIs Speaches running (D:\\AI\\start-speaches.ps1)?");
                    return;
                }
                File.WriteAllBytes(file, wav);
                made++;
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        // Remove audio for lines that changed or no longer exist.
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { AudioFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!used.Contains(path)) AssetDatabase.DeleteAsset(path);
        }
        AssetDatabase.Refresh();

        var asset = AssetDatabase.LoadAssetAtPath<MeetingScript>(AssetPath);
        if (asset == null)
        {
            asset = ScriptableObject.CreateInstance<MeetingScript>();
            AssetDatabase.CreateAsset(asset, AssetPath);
        }
        asset.source = textAsset;
        asset.nameA = names.TryGetValue("A", out var na) ? na : "A";
        asset.nameB = names.TryGetValue("B", out var nb) ? nb : "B";
        asset.lines = lines;

        float speech = 0f, gaps = 0f;
        for (int i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            line.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(files[i]);
            if (line.clip != null) speech += line.clip.length;
            gaps += line.gapBefore;
        }
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();

        Debug.Log("[MeetingScript] " + lines.Count + " lines (" + made + " new, " + reused + " unchanged). " +
                  "Speech " + speech.ToString("0") + " s + silence " + gaps.ToString("0") + " s = about " +
                  ((speech + gaps) / 60f).ToString("0.0") + " min. Saved " + AssetPath);
        Selection.activeObject = asset;
    }

    static bool Parse(string text, out List<MeetingScript.Line> lines,
                      out Dictionary<string, string> voices, out Dictionary<string, string> names, out string error)
    {
        lines = new List<MeetingScript.Line>();
        voices = new Dictionary<string, string>();
        names = new Dictionary<string, string>();
        error = null;

        float? pendingGap = null;
        string pendingLabel = "";
        var rows = text.Replace("\r", "").Split('\n');

        for (int n = 0; n < rows.Length; n++)
        {
            string row = rows[n].Trim();
            if (row.Length == 0 || row.StartsWith("#")) continue;
            var parts = row.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string word = parts[0].ToUpperInvariant();

            if (word == "VOICE" || word == "NAME")
            {
                if (parts.Length < 3) { error = "Line " + (n + 1) + ": " + word + " needs a speaker and a value."; return false; }
                (word == "VOICE" ? voices : names)[parts[1].ToUpperInvariant()] = string.Join(" ", parts, 2, parts.Length - 2);
            }
            else if (word == "PAUSE")
            {
                if (parts.Length < 2 || !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float s) || s < 0)
                { error = "Line " + (n + 1) + ": PAUSE needs a number of seconds, e.g. PAUSE 17 open-floor"; return false; }
                pendingGap = s;
                pendingLabel = parts.Length > 2 ? string.Join(" ", parts, 2, parts.Length - 2) : "";
            }
            else
            {
                int colon = row.IndexOf(':');
                string speaker = colon > 0 ? row.Substring(0, colon).Trim().ToUpperInvariant() : "";
                if (speaker != "A" && speaker != "B")
                { error = "Line " + (n + 1) + ": expected \"A: text\", \"B: text\", VOICE, NAME or PAUSE. Got: " + row; return false; }
                string said = row.Substring(colon + 1).Trim();
                if (said.Length == 0) { error = "Line " + (n + 1) + ": empty line for " + speaker; return false; }

                lines.Add(new MeetingScript.Line
                {
                    speaker = speaker,
                    gapBefore = pendingGap ?? (lines.Count == 0 ? 0f : DefaultGap),
                    pauseLabel = pendingLabel,
                    text = said
                });
                pendingGap = null;
                pendingLabel = "";
            }
        }
        if (lines.Count == 0) { error = "The script has no lines."; return false; }
        return true;
    }

    static byte[] RequestSpeech(string text, string voice, out string error)
    {
        error = null;
        var body = new SpeechRequest { model = TtsModel, voice = voice, input = text, response_format = "wav", speed = 1f };
        try
        {
            var content = new StringContent(JsonUtility.ToJson(body), Encoding.UTF8, "application/json");
            var response = Http.PostAsync(TtsUrl, content).GetAwaiter().GetResult();
            byte[] data = response.Content.ReadAsByteArrayAsync().GetAwaiter().GetResult();
            if (!response.IsSuccessStatusCode)
            { error = (int)response.StatusCode + " " + Encoding.UTF8.GetString(data); return null; }
            if (data.Length < 44 || Encoding.ASCII.GetString(data, 0, 4) != "RIFF")
            { error = "the reply is not a WAV file"; return null; }
            FixWavSizes(data);
            return data;
        }
        catch (Exception e) { error = e.GetBaseException().Message; return null; }
    }

    // Streamed WAVs can carry placeholder sizes in the header, which Unity's importer rejects.
    // Write the real sizes in.
    static void FixWavSizes(byte[] wav)
    {
        WriteInt(wav, 4, wav.Length - 8);
        int pos = 12;
        while (pos + 8 <= wav.Length)
        {
            string id = Encoding.ASCII.GetString(wav, pos, 4);
            int size = BitConverter.ToInt32(wav, pos + 4);
            if (id == "data") { WriteInt(wav, pos + 4, wav.Length - pos - 8); return; }
            if (size <= 0) return;
            pos += 8 + size + (size & 1);
        }
    }

    static void WriteInt(byte[] b, int at, int value)
    {
        var bytes = BitConverter.GetBytes(value);
        Buffer.BlockCopy(bytes, 0, b, at, 4);
    }

    static string ShortHash(string s)
    {
        using (var md5 = MD5.Create())
        {
            var h = md5.ComputeHash(Encoding.UTF8.GetBytes(s));
            return BitConverter.ToString(h, 0, 4).Replace("-", "").ToLowerInvariant();
        }
    }

    [Serializable] class SpeechRequest
    {
        public string model; public string voice; public string input;
        public string response_format; public float speed;
    }

    // ---------- Add the player to a scene ----------
    [MenuItem("VR Meeting/Add Colleague Player to Open Scene")]
    public static void AddToOpenScene()
    {
        var headA = FindHead("Colleague_A");
        var headB = FindHead("Colleague_B");
        if (headA == null || headB == null)
        { Debug.LogError("[MeetingScript] Could not find Colleague_A/Head and Colleague_B/Head with AudioSources in the open scene."); return; }

        var player = AddPlayer(headA, headB, UnityEngine.Object.FindFirstObjectByType<AgentVoice>());
        EditorSceneManager.MarkSceneDirty(player.gameObject.scene);
        Selection.activeGameObject = player.gameObject;
        Debug.Log("[MeetingScript] ColleaguePlayer is on the \"Meeting\" object. Save the scene to keep it.");
    }

    // Also called by MeetingRoomBuilder.
    public static ColleaguePlayer AddPlayer(AudioSource headA, AudioSource headB, AgentVoice agent)
    {
        var existing = UnityEngine.Object.FindFirstObjectByType<ColleaguePlayer>();
        var player = existing != null ? existing : new GameObject("Meeting").AddComponent<ColleaguePlayer>();
        if (existing == null) Undo.RegisterCreatedObjectUndo(player.gameObject, "Add Colleague Player");
        else Undo.RecordObject(player, "Update Colleague Player");

        player.colleagueA = headA;
        player.colleagueB = headB;
        player.agent = agent;
        player.script = AssetDatabase.LoadAssetAtPath<MeetingScript>(AssetPath);
        if (player.script == null)
            Debug.LogWarning("[MeetingScript] No " + AssetPath + " yet. Run VR Meeting > Generate Colleague Lines, then Add Colleague Player again.");
        EditorUtility.SetDirty(player);
        return player;
    }

    static AudioSource FindHead(string colleague)
    {
        var go = GameObject.Find(colleague);
        var head = go != null ? go.transform.Find("Head") : null;
        return head != null ? head.GetComponent<AudioSource>() : null;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
    }
}
