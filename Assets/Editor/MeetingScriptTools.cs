// Editor tools for the scripted meeting.
//
// VR Meeting > Generate Colleague Lines
//   Reads Assets/MeetingScript/meeting_script.txt, asks Kokoro (Speaches, http://localhost:8000)
//   to speak every line in the right voice (colleagues, their prompts and acknowledgments, and Kit's
//   prepared lines), saves the WAVs in Assets/MeetingScript/Audio, and writes
//   Assets/MeetingScript/MeetingScript.asset for the ColleaguePlayer.
//   A clip is only generated again when its text or voice changes. Speaches must be running.
//
// VR Meeting > Add Colleague Player to Open Scene
//   Adds (or updates) a "Meeting" object with a ColleaguePlayer, wired to the colleagues' heads,
//   the Agent and the meeting script.
//
// Script rows (see the comments at the top of meeting_script.txt):
//   VOICE A am_michael | NAME A Jordan | SCENE 2 Title | PAUSE 3 label
//   A: text | A~: text (bridge) | IF-KIT A: text | IF-NO-KIT A: text | BARGE 2.5 A: text
//   ALEX [wait] [A: prompt] | ALEX? [wait] | KIT-SAYS label | WITH-KIT <row> | NO-KIT <row>
//   ACK A: text | ACK long A: text | GOAHEAD B: text | KIT label: text
//   COLUMNS a | b | c | CARD Column: Title | BOARD Column: Title | note   (the Kanban board)
//   Prefixes, in any order: WITH-KIT, NO-KIT, IF-KIT, IF-NO-KIT
//   {NAME} in any text: generated as "Alex"; ParticipantName re-voices it with the real name in Play.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class MeetingScriptTools
{
    public const string ScriptTextPath = "Assets/MeetingScript/meeting_script.txt";
    public const string AssetPath = "Assets/MeetingScript/MeetingScript.asset";
    const string AudioFolder = "Assets/MeetingScript/Audio";
    const string TtsUrl = "http://127.0.0.1:8000/v1/audio/speech";   // not localhost: on Windows it tries IPv6 first and stalls ~2 s
    const string TtsModel = "speaches-ai/Kokoro-82M-v1.0-ONNX";
    const float DefaultGap = 0.5f;

    static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(120) };
    static readonly HttpClient Ping = new HttpClient { Timeout = TimeSpan.FromSeconds(3) };

    public static string ScriptHash()
    {
        var t = AssetDatabase.LoadAssetAtPath<TextAsset>(ScriptTextPath);
        return t == null ? "" : ShortHash(t.text) + ShortHash(t.text + "#");
    }

    // True when MeetingScript.asset was generated from the current meeting_script.txt and has all its audio.
    public static bool LinesUpToDate()
    {
        var a = AssetDatabase.LoadAssetAtPath<MeetingScript>(AssetPath);
        if (a == null || a.sourceHash != ScriptHash()) return false;
        bool Missing(MeetingScript.Line l) => l.kind == "line" && !string.IsNullOrEmpty(l.text) && l.clip == null;
        return !a.lines.Any(Missing) && !a.kitLines.Any(k => k.clip == null);
    }

    public static string LastPingError = "";

    public static bool SpeachesReachable()
    {
        // Task.Run: waiting on the main thread for an async call can deadlock in the Unity editor.
        try { Task.Run(() => Ping.GetAsync("http://127.0.0.1:8000/health")).GetAwaiter().GetResult(); LastPingError = ""; return true; }
        catch (Exception e) { LastPingError = e.GetBaseException().GetType().Name + ": " + e.GetBaseException().Message; return false; }
    }

    class Parsed
    {
        public List<MeetingScript.Line> lines = new List<MeetingScript.Line>();
        public List<MeetingScript.Line> acks = new List<MeetingScript.Line>();
        public List<MeetingScript.Line> goAheads = new List<MeetingScript.Line>();
        public List<MeetingScript.Line> kit = new List<MeetingScript.Line>();
        public List<string> columns = new List<string>();
        public List<MeetingScript.Line> cards = new List<MeetingScript.Line>();
        public Dictionary<string, string> voices = new Dictionary<string, string>();
        public Dictionary<string, string> names = new Dictionary<string, string>();
    }

    // One clip to generate: who says it, the text, and where to store the result.
    class Job { public string speaker, text, tag; public Action<AudioClip> assign; }

    // ---------- Generate ----------
    // Returns true when every clip exists and MeetingScript.asset is saved.
    public static bool Generate(bool interactive)
    {
        var textAsset = AssetDatabase.LoadAssetAtPath<TextAsset>(ScriptTextPath);
        if (textAsset == null) { Debug.LogError("[MeetingScript] Not found: " + ScriptTextPath); return false; }
        if (!Parse(textAsset.text, out var p, out string parseError)) { Debug.LogError("[MeetingScript] " + parseError); return false; }

        var jobs = new List<Job>();
        for (int i = 0; i < p.lines.Count; i++)
        {
            var l = p.lines[i];
            if ((l.kind == "line") && !string.IsNullOrEmpty(l.text))
                jobs.Add(new Job { speaker = l.speaker, text = l.text, tag = (i + 1).ToString("000"), assign = c => l.clip = c });
            if (l.kind == "alex" && !string.IsNullOrEmpty(l.promptText))
                jobs.Add(new Job { speaker = l.promptSpeaker, text = l.promptText, tag = (i + 1).ToString("000") + "p", assign = c => l.promptClip = c });
        }
        for (int i = 0; i < p.acks.Count; i++) { var l = p.acks[i]; jobs.Add(new Job { speaker = l.speaker, text = l.text, tag = "ack" + i, assign = c => l.clip = c }); }
        for (int i = 0; i < p.goAheads.Count; i++) { var l = p.goAheads[i]; jobs.Add(new Job { speaker = l.speaker, text = l.text, tag = "go" + i, assign = c => l.clip = c }); }
        for (int i = 0; i < p.kit.Count; i++) { var l = p.kit[i]; jobs.Add(new Job { speaker = "KIT", text = l.text, tag = "kit_" + l.label, assign = c => l.clip = c }); }

        EnsureFolder(AudioFolder);
        var files = new List<string>();
        int made = 0, reused = 0;
        try
        {
            for (int i = 0; i < jobs.Count; i++)
            {
                var j = jobs[i];
                string voice = p.voices.TryGetValue(j.speaker, out var v) ? v : (j.speaker == "KIT" ? "af_heart" : "am_michael");
                string file = AudioFolder + "/" + j.tag + "_" + j.speaker + "_" + ShortHash(voice + "|" + j.text) + ".wav";
                files.Add(file);

                if (EditorUtility.DisplayCancelableProgressBar("Generating meeting voices",
                        (i + 1) + " / " + jobs.Count + "  " + j.speaker + ": " + j.text, (float)i / jobs.Count))
                { Debug.LogWarning("[MeetingScript] Cancelled. Clips made so far are kept."); return false; }

                if (File.Exists(file)) { reused++; continue; }
                byte[] wav = RequestSpeech(Regex.Replace(j.text, @"\{NAME\}", ParticipantName.DefaultName, RegexOptions.IgnoreCase), voice, out string error);
                if (wav == null)
                {
                    Debug.LogError("[MeetingScript] Clip " + j.tag + " failed: " + error + "\nIs Speaches running (D:\\AI\\start-speaches.ps1)?");
                    return false;
                }
                File.WriteAllBytes(file, wav);
                made++;
            }
        }
        finally { EditorUtility.ClearProgressBar(); }

        var used = new HashSet<string>(files);
        foreach (var guid in AssetDatabase.FindAssets("t:AudioClip", new[] { AudioFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            if (!used.Contains(path)) AssetDatabase.DeleteAsset(path);
        }
        AssetDatabase.Refresh();
        for (int i = 0; i < jobs.Count; i++) jobs[i].assign(AssetDatabase.LoadAssetAtPath<AudioClip>(files[i]));

        var asset = AssetDatabase.LoadAssetAtPath<MeetingScript>(AssetPath);
        if (asset == null)
        {
            asset = ScriptableObject.CreateInstance<MeetingScript>();
            AssetDatabase.CreateAsset(asset, AssetPath);
        }
        asset.source = textAsset;
        asset.sourceHash = ScriptHash();
        asset.nameA = p.names.TryGetValue("A", out var na) ? na : "A";
        asset.nameB = p.names.TryGetValue("B", out var nb) ? nb : "B";
        asset.voiceA = p.voices.TryGetValue("A", out var va) ? va : "am_michael";
        asset.voiceB = p.voices.TryGetValue("B", out var vb) ? vb : "bf_emma";
        asset.voiceKit = p.voices.TryGetValue("KIT", out var vk) ? vk : "af_heart";
        asset.lines = p.lines;
        asset.acks = p.acks;
        asset.goAheads = p.goAheads;
        asset.kitLines = p.kit;
        asset.boardColumns = p.columns;
        asset.boardCards = p.cards;
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();

        float speech = p.lines.Where(l => l.clip != null).Sum(l => l.clip.length);
        float gaps = p.lines.Sum(l => l.gapBefore);
        Debug.Log("[MeetingScript] " + jobs.Count + " clips (" + made + " new, " + reused + " unchanged): " +
                  p.lines.Count + " rows, " + p.acks.Count + " acknowledgments, " + p.goAheads.Count + " go-aheads, " +
                  p.kit.Count + " Kit lines. Scripted speech about " + speech.ToString("0") + " s + pauses " +
                  gaps.ToString("0") + " s, plus Alex's turns. Saved " + AssetPath);
        if (interactive) Selection.activeObject = asset;
        return true;
    }

    static bool Parse(string text, out Parsed result, out string error)
    {
        var p = new Parsed();
        result = p;
        error = null;
        float? pendingGap = null;
        string pendingLabel = "", pendingScene = "";
        var rows = text.Replace("\r", "").Split('\n');

        for (int n = 0; n < rows.Length; n++)
        {
            string row = rows[n].Trim();
            if (row.Length == 0 || row.StartsWith("#")) continue;
            string where = "Line " + (n + 1) + ": ";
            // Prefixes in front of a row, in any order:
            //   WITH-KIT / NO-KIT    the row only runs with Kit (Auto, WizardOfOz) / without Kit (Off)
            //   IF-KIT / IF-NO-KIT   the row only runs if Kit did / did not just speak
            string modeCond = "", kitCond = "";
            while (true)
            {
                var first = row.Split(new[] { ' ', '\t' }, 2);
                string w0 = first[0].ToUpperInvariant();
                if (first.Length < 2) break;
                if (w0 == "WITH-KIT" || w0 == "NO-KIT") modeCond = w0 == "WITH-KIT" ? "on" : "off";
                else if (w0 == "IF-KIT" || w0 == "IF-NO-KIT") kitCond = w0 == "IF-KIT" ? "kit" : "nokit";
                else break;
                row = first[1].Trim();
            }
            var parts = row.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            string word = parts[0].ToUpperInvariant();

            MeetingScript.Line Add(MeetingScript.Line l)
            {
                l.kitMode = modeCond;
                if (kitCond.Length > 0) l.condition = kitCond;
                l.gapBefore = pendingGap ?? (p.lines.Count == 0 ? 0f : DefaultGap);
                l.pauseLabel = pendingLabel;
                l.scene = pendingScene;
                pendingGap = null; pendingLabel = ""; pendingScene = "";
                p.lines.Add(l);
                return l;
            }

            switch (word)
            {
                case "VOICE":
                case "NAME":
                    if (parts.Length < 3) { error = where + word + " needs a speaker and a value."; return false; }
                    (word == "VOICE" ? p.voices : p.names)[parts[1].ToUpperInvariant()] = string.Join(" ", parts, 2, parts.Length - 2);
                    continue;
                case "SCENE":
                    pendingScene = row.Substring(5).Trim();
                    continue;
                case "PAUSE":
                    if (parts.Length < 2 || !TryNum(parts[1], out float s)) { error = where + "PAUSE needs seconds, e.g. PAUSE 3 stall"; return false; }
                    pendingGap = s;
                    pendingLabel = parts.Length > 2 ? string.Join(" ", parts, 2, parts.Length - 2) : "";
                    continue;
                case "ACK":
                case "GOAHEAD":
                {
                    string rest = row.Substring(word.Length).Trim();
                    bool longTurn = word == "ACK" && rest.StartsWith("long ", StringComparison.OrdinalIgnoreCase);
                    if (longTurn) rest = rest.Substring(5).Trim();
                    if (!SplitSpeaker(rest, out string sp, out string said)) { error = where + word + " needs \"A: text\"."; return false; }
                    (word == "ACK" ? p.acks : p.goAheads).Add(new MeetingScript.Line { kind = "line", speaker = sp, text = said, longTurn = longTurn });
                    continue;
                }
                case "KIT":
                {
                    string rest = row.Substring(3).Trim();
                    int colon = rest.IndexOf(':');
                    if (colon <= 0) { error = where + "KIT needs \"label: text\"."; return false; }
                    p.kit.Add(new MeetingScript.Line { kind = "kit", speaker = "KIT", label = rest.Substring(0, colon).Trim().ToLowerInvariant(), text = rest.Substring(colon + 1).Trim() });
                    continue;
                }
                case "KIT-SAYS":
                    if (parts.Length < 2) { error = where + "KIT-SAYS needs a label."; return false; }
                    Add(new MeetingScript.Line { kind = "kit", label = parts[1].ToLowerInvariant() });
                    continue;
                case "ALEX":
                case "ALEX?":
                {
                    var l = new MeetingScript.Line { kind = word == "ALEX" ? "alex" : "alex?" };
                    string rest = row.Substring(word.Length).Trim();
                    var rp = rest.Split(new[] { ' ' }, 2, StringSplitOptions.RemoveEmptyEntries);
                    if (rp.Length > 0 && TryNum(rp[0], out float w)) { l.wait = w; rest = rp.Length > 1 ? rp[1] : ""; }
                    if (rest.Length > 0)
                    {
                        if (!SplitSpeaker(rest, out string sp, out string said)) { error = where + "ALEX prompt needs \"A: text\"."; return false; }
                        l.promptSpeaker = sp; l.promptText = said;
                    }
                    Add(l);
                    continue;
                }
                case "COLUMNS":
                    p.columns = row.Substring(7).Split('|').Select(c => c.Trim()).Where(c => c.Length > 0).ToList();
                    continue;
                case "CARD":
                case "BOARD":
                {
                    string rest = row.Substring(word.Length).Trim();
                    int colon = rest.IndexOf(':');
                    if (colon <= 0) { error = where + word + " needs \"Column: Card title\" (and optionally \"| note\")."; return false; }
                    string column = rest.Substring(0, colon).Trim(), card = rest.Substring(colon + 1).Trim();
                    string note = null;
                    int bar = card.IndexOf('|');
                    if (bar >= 0) { note = card.Substring(bar + 1).Trim(); card = card.Substring(0, bar).Trim(); }
                    if (card.Length == 0) { error = where + word + " has no card title."; return false; }
                    var l = new MeetingScript.Line { kind = "board", column = column, text = card, note = note, kitMode = modeCond, condition = kitCond };
                    // Board rows take no time and do not use up a pending PAUSE or SCENE.
                    (word == "CARD" ? p.cards : p.lines).Add(l);
                    continue;
                }
                case "BARGE":
                {
                    if (parts.Length < 3 || !TryNum(parts[1], out float b)) { error = where + "BARGE needs seconds and a line, e.g. BARGE 2.5 A: text"; return false; }
                    string rest = row.Substring(row.IndexOf(parts[1], StringComparison.Ordinal) + parts[1].Length).Trim();
                    if (!SplitSpeaker(rest, out string sp, out string said)) { error = where + "BARGE needs \"A: text\"."; return false; }
                    Add(new MeetingScript.Line { kind = "line", speaker = sp, text = said, bargeAfter = b });
                    continue;
                }
            }

            // A: text  or  A~: text
            int c = row.IndexOf(':');
            string head = c > 0 ? row.Substring(0, c).Trim().ToUpperInvariant() : "";
            bool bridge = head.EndsWith("~");
            string speaker = head.TrimEnd('~');
            if (speaker != "A" && speaker != "B") { error = where + "unknown row: " + row; return false; }
            string line = row.Substring(c + 1).Trim();
            if (line.Length == 0) { error = where + "empty line for " + speaker; return false; }
            Add(new MeetingScript.Line { kind = "line", speaker = speaker, text = line, bridge = bridge });
        }
        if (p.lines.Count == 0) { error = "The script has no lines."; return false; }
        foreach (var l in p.lines)
            if (l.kind == "kit" && !p.kit.Any(k => k.label == l.label)) { error = "KIT-SAYS " + l.label + " has no matching KIT " + l.label + ": line."; return false; }
        foreach (var l in p.lines.Concat(p.cards))
            if (l.kind == "board" && !p.columns.Contains(l.column)) { error = "Board row for \"" + l.text + "\": no column \"" + l.column + "\" in COLUMNS."; return false; }
        return true;
    }

    static bool SplitSpeaker(string s, out string speaker, out string text)
    {
        speaker = text = null;
        int c = s.IndexOf(':');
        if (c <= 0) return false;
        speaker = s.Substring(0, c).Trim().ToUpperInvariant();
        text = s.Substring(c + 1).Trim();
        return (speaker == "A" || speaker == "B") && text.Length > 0;
    }

    static bool TryNum(string s, out float v) =>
        float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 0;

    static byte[] RequestSpeech(string text, string voice, out string error)
    {
        error = null;
        var body = new SpeechRequest { model = TtsModel, voice = voice, input = text, response_format = "wav", speed = 1f };
        try
        {
            var content = new StringContent(JsonUtility.ToJson(body), Encoding.UTF8, "application/json");
            var response = Task.Run(() => Http.PostAsync(TtsUrl, content)).GetAwaiter().GetResult();
            byte[] data = Task.Run(() => response.Content.ReadAsByteArrayAsync()).GetAwaiter().GetResult();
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

    // Adds the ColleaguePlayer to the open scene, or updates the one already there.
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
