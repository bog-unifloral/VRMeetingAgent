// The participant's name, entered by the operator on the laptop before the meeting starts.
//
// In meeting_script.txt, {NAME} marks where a colleague says the participant's name.
// The editor generates those lines with "Alex". When the operator enters another name here,
// the lines with {NAME} are spoken again with that name (Kokoro, through Speaches) before the
// meeting starts. All other lines stay as they are. Speaches must be running for this.
//
// The panel shows in the top-left of the Game view (the laptop screen) at the start of Play and
// hides once the name is ready. Press N (meeting not running) to show it again. "Say it as" is optional: a spelling that Kokoro pronounces better, e.g. "TAH-yo".
// The last name entered is remembered for the next Play.

using System.Collections;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using UnityEngine;

public class ParticipantName : MonoBehaviour
{
    public const string DefaultName = "Alex";
    const string Token = "{NAME}";

    public OpenAIClient client;
    public MeetingScript script;

    public string DisplayName { get; private set; } = DefaultName;
    public bool Preparing { get; private set; }
    public string Status { get; private set; } = "";

    // True while the operator types in the panel, so Enter, K and Space do not trigger the meeting keys.
    public static bool OperatorTyping { get; private set; }

    readonly Dictionary<MeetingScript.Line, AudioClip> clips = new Dictionary<MeetingScript.Line, AudioClip>();
    readonly Dictionary<MeetingScript.Line, AudioClip> prompts = new Dictionary<MeetingScript.Line, AudioClip>();
    string nameField, sayAsField;
    ColleaguePlayer player;
    GUIStyle box, label;
    bool panelOpen = true;

    void Awake()
    {
        player = GetComponent<ColleaguePlayer>();
        if (client == null) client = FindAnyObjectByType<OpenAIClient>();
        nameField = PlayerPrefs.GetString("VRMeeting.Name", "");
        sayAsField = PlayerPrefs.GetString("VRMeeting.SayAs", "");
    }

    void OnDisable() => OperatorTyping = false;

    void Update()
    {
        if (panelOpen || Preparing || (player != null && player.IsRunning)) return;
        bool n;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        n = kb != null && kb.nKey.wasPressedThisFrame;
#else
        n = Input.GetKeyDown(KeyCode.N);
#endif
        if (n) panelOpen = true;
    }

    // ---------- used by ColleaguePlayer ----------
    public AudioClip ClipFor(MeetingScript.Line l) => l != null && clips.TryGetValue(l, out var c) ? c : l?.clip;
    public AudioClip PromptFor(MeetingScript.Line l) => l != null && prompts.TryGetValue(l, out var c) ? c : l?.promptClip;
    public string Fill(string text) => Replace(text, DisplayName);

    static bool HasToken(string text) => !string.IsNullOrEmpty(text) && text.IndexOf(Token, System.StringComparison.OrdinalIgnoreCase) >= 0;
    static string Replace(string text, string name) =>
        string.IsNullOrEmpty(text) ? text : Regex.Replace(text, Regex.Escape(Token), name, RegexOptions.IgnoreCase);

    // ---------- panel ----------
    void OnGUI()
    {
        if (!panelOpen || (player != null && player.IsRunning))
        {
            OperatorTyping = false;
            return;
        }

        if (box == null)
        {
            box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14 };
            label = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
        }

        // Enter in a field confirms the name and leaves the field.
        var e = Event.current;
        bool enter = e.type == EventType.KeyDown && (e.keyCode == KeyCode.Return || e.keyCode == KeyCode.KeypadEnter)
                     && GUIUtility.keyboardControl != 0;

        GUILayout.BeginArea(new Rect(10, 10, 340, 190), "Participant", box);
        GUILayout.Space(18);
        GUILayout.Label("Name", label);
        GUI.SetNextControlName("name");
        nameField = GUILayout.TextField(nameField ?? "", 40);
        GUILayout.Label("Say it as (optional)", label);
        sayAsField = GUILayout.TextField(sayAsField ?? "", 40);
        GUILayout.BeginHorizontal();
        GUI.enabled = !Preparing;
        bool use = GUILayout.Button("Use name", GUILayout.Width(110));
        GUI.enabled = true;
        GUILayout.Label(Status, label);
        GUILayout.EndHorizontal();
        GUILayout.Label("Then start the meeting (Enter outside the fields, or the panel).", label);
        GUILayout.EndArea();

        if ((use || enter) && !Preparing)
        {
            if (enter) e.Use();
            GUIUtility.keyboardControl = 0;
            Confirm();
        }
        OperatorTyping = GUIUtility.keyboardControl != 0;
    }

    void Confirm()
    {
        string name = (nameField ?? "").Trim();
        string sayAs = (sayAsField ?? "").Trim();
        PlayerPrefs.SetString("VRMeeting.Name", name);
        PlayerPrefs.SetString("VRMeeting.SayAs", sayAs);
        PlayerPrefs.Save();
        StopAllCoroutines();
        StartCoroutine(Prepare(name.Length > 0 ? name : DefaultName, sayAs.Length > 0 ? sayAs : name));
    }

    // Speaks every line with {NAME} again with the new name.
    IEnumerator Prepare(string display, string spoken)
    {
        clips.Clear();
        prompts.Clear();
        DisplayName = display;
        if (string.IsNullOrEmpty(spoken) || spoken == DefaultName)
        {
            Status = "Ready";
            panelOpen = false;
            Debug.Log("[Name] Participant: " + display + " (the generated lines already use \"" + DefaultName + "\").");
            yield break;
        }
        if (script == null && player != null) script = player.script;
        if (client == null) client = FindAnyObjectByType<OpenAIClient>();
        if (script == null || client == null)
        {
            Status = (script == null ? "No meeting lines yet" : "No voice client") + ": using \"" + DefaultName + "\"";
            Debug.LogWarning("[Name] " + Status + ". " + (script == null
                ? "The voices have not been generated: start Speaches (D:\\AI\\start-speaches.ps1), click into Unity, and wait for [MeetingScript] in the Console."
                : "No OpenAIClient in the scene (VoicePipeline)."));
            yield break;
        }

        var jobs = new List<(MeetingScript.Line line, bool prompt, string speaker, string text)>();
        foreach (var l in script.lines)
        {
            if (HasToken(l.text)) jobs.Add((l, false, l.speaker, l.text));
            if (HasToken(l.promptText)) jobs.Add((l, true, l.promptSpeaker, l.promptText));
        }
        foreach (var l in script.acks) if (HasToken(l.text)) jobs.Add((l, false, l.speaker, l.text));
        foreach (var l in script.goAheads) if (HasToken(l.text)) jobs.Add((l, false, l.speaker, l.text));
        foreach (var l in script.kitLines) if (HasToken(l.text)) jobs.Add((l, false, "KIT", l.text));

        Preparing = true;
        var timer = System.Diagnostics.Stopwatch.StartNew();
        int failed = 0;
        for (int i = 0; i < jobs.Count; i++)
        {
            var j = jobs[i];
            Status = "Preparing voices " + (i + 1) + " / " + jobs.Count;
            AudioClip clip = null;
            string error = null;
            yield return client.Speak(Replace(j.text, spoken), c => clip = c, err => error = err, script.VoiceOf(j.speaker));
            if (clip == null) { failed++; Debug.LogWarning("[Name] Could not voice \"" + j.text + "\": " + error); continue; }
            (j.prompt ? prompts : clips)[j.line] = clip;
        }
        Preparing = false;
        if (failed == 0) panelOpen = false;   // keep it open to show a problem
        Status = failed == 0 ? "Ready" : failed + " lines still say \"" + DefaultName + "\". Is Speaches running?";
        Debug.Log("[Name] Participant: " + display + " (said as \"" + spoken + "\"). " + (jobs.Count - failed) + " of " +
                  jobs.Count + " named lines voiced in " + (timer.ElapsedMilliseconds / 1000f).ToString("0.0") + " s.");
    }
}
