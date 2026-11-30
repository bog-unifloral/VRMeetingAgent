// Plays the scripted meeting. Press B on the right controller (or Enter) to start or stop.
//
// What it does with each kind of script row:
//   A: / B:        a colleague line from that colleague's head, after its gap.
//   A~: / B~:      a bridge line: if Alex just spoke, a short acknowledgment ("Fair point.") comes first.
//   ALEX / ALEX?   an open slot for you (Alex). It waits for you to speak and for you to finish.
//                  If you stay silent, a colleague asks you once by name (ALEX only), then the meeting moves on.
//   IF-KIT / IF-NO-KIT   only plays if Kit did / did not just speak.
//   KIT-SAYS x     Kit speaks its line x now (an invocation), after its cue.
//   BARGE s A:     starts s seconds after Kit starts speaking and cuts Kit off (Kit yields).
//   PAUSE s label  a labelled silence. During blindspot / stall pauses the operator can press K:
//                  Kit chimes (its bid), a colleague gives the go-ahead, and Kit says its line.
//
// {NAME} in a line is the participant's name (see ParticipantName: the operator enters it before the start).
// Bridges pick an acknowledgment at random, never the same one twice in a row; after a long Alex turn
// (longTurn seconds or more) they prefer the "ACK long" ones, which park the point and steer back.
//
// It reports who is speaking and when (CurrentSpeaker, events, Console, and a timeline at the end).
// If Kit speaks during a pause (for example after push-to-talk), the colleagues wait for it to finish.

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.XR;

public class ColleaguePlayer : MonoBehaviour
{
    public MeetingScript script;
    public AudioSource colleagueA;
    public AudioSource colleagueB;
    [Tooltip("Optional. Lets the colleagues wait while Kit speaks, and runs Kit's lines.")]
    public AgentVoice agent;
    [Tooltip("Optional. Needed for the Alex slots to hear you.")]
    public MicMonitor mic;

    public bool playOnStart = false;
    public float startDelay = 2f;
    [Tooltip("Silence after Kit finishes before the next colleague line starts.")]
    public float gapAfterAgent = 0.8f;

    [Header("Alex slots")]
    [Tooltip("How long you must be quiet before your turn counts as finished.")]
    public float endOfTurnSilence = 0.9f;
    public float maxAlexTurn = 30f;
    [Tooltip("Gap between you finishing and the colleague's reply.")]
    public float replyGap = 0.6f;
    [Tooltip("An Alex turn this long or longer gets a 'let's park that' acknowledgment.")]
    public float longTurn = 6f;

    [Header("Wizard of Oz")]
    [Tooltip("Seconds between Kit's chime and the colleague's go-ahead.")]
    public float bidToGoAhead = 0.6f;

    public class Turn
    {
        public string speaker;   // "A", "B", "Alex" or "Kit"
        public float start, end;
        public string text, note;
    }

    public string CurrentSpeaker { get; private set; } = "";
    public bool IsColleagueSpeaking => CurrentSpeaker.Length > 0;
    public string CurrentPauseLabel { get; private set; } = "";
    public string CurrentScene { get; private set; } = "";
    public bool InAlexSlot { get; private set; }
    public bool IsRunning { get; private set; }
    public float MeetingTime => IsRunning ? Time.time - startTime : 0f;
    public IReadOnlyList<Turn> Timeline => timeline;

    public event Action<int, string, string> OnLineStart;  // line index, speaker, text
    public event Action<int, string> OnLineEnd;
    public event Action<string, float> OnPauseStart;       // label, seconds
    public event Action<string> OnSceneStart;
    public event Action OnMeetingEnd;

    readonly List<Turn> timeline = new List<Turn>();
    Coroutine run;
    float startTime;
    bool wasStartPressed, wasKitPressed;
    bool kitSpoke;        // Kit spoke since the last unconditional colleague line
    bool alexSpoke;       // Alex spoke in the last slot (for bridges)
    Turn kitTurn;
    float lastAlexTurn;   // seconds Alex spoke in the last slot
    MeetingScript.Line lastAck;
    ParticipantName names;

    void Awake()
    {
        names = GetComponent<ParticipantName>();
        if (names == null) names = gameObject.AddComponent<ParticipantName>();
        names.script = script;
    }

    void OnEnable()
    {
        if (agent == null) return;
        agent.OnCue += AgentCue;
        agent.OnSpeechStart += AgentStart;
        agent.OnSpeechEnd += AgentEnd;
        agent.OnYield += AgentYield;
    }

    void OnDisable()
    {
        if (agent == null) return;
        agent.OnCue -= AgentCue;
        agent.OnSpeechStart -= AgentStart;
        agent.OnSpeechEnd -= AgentEnd;
        agent.OnYield -= AgentYield;
    }

    void Start()
    {
        if (script == null || script.lines.Count == 0)
            Debug.LogWarning("[Meeting] No meeting script. Run VR Meeting > Generate Colleague Lines.");
        else
            Debug.Log("[Meeting] " + script.lines.Count + " rows ready. Press B (right controller) or Enter to start. " +
                      "Operator: press K during a blindspot or stall pause to let Kit bid.");
        if (mic == null) Debug.LogWarning("[Meeting] No MicMonitor: Alex slots will just wait and move on.");
        if (playOnStart) StartMeeting();
    }

    void Update()
    {
        bool pressed = StartButtonHeld();
        // OperatorTyping: Enter typed in the name panel does not start the meeting.
        if (pressed && !wasStartPressed && !ParticipantName.OperatorTyping) { if (IsRunning) StopMeeting(); else StartMeeting(); }
        wasStartPressed = pressed;

        if (mic != null)
            mic.othersSpeaking = IsColleagueSpeaking || (agent != null && agent.IsTalking);
    }

    public void StartMeeting()
    {
        if (IsRunning || script == null) return;
        run = StartCoroutine(Run());
    }

    public void StopMeeting()
    {
        if (!IsRunning) return;
        StopCoroutine(run);
        colleagueA.Stop();
        colleagueB.Stop();
        CurrentSpeaker = "";
        CurrentPauseLabel = "";
        InAlexSlot = false;
        Debug.Log("[Meeting] Stopped at " + MeetingTime.ToString("0.0") + " s.");
        IsRunning = false;
    }

    IEnumerator Run()
    {
        timeline.Clear();
        kitSpoke = alexSpoke = false;
        IsRunning = true;
        if (names.Preparing)
        {
            Debug.Log("[Meeting] Waiting for the named lines (" + names.Status + ")...");
            while (names.Preparing) yield return null;
        }
        Debug.Log("[Meeting] Participant: " + names.DisplayName);
        startTime = Time.time + startDelay;
        Debug.Log("[Meeting] Starting in " + startDelay + " s.");
        yield return new WaitForSeconds(startDelay);

        for (int i = 0; i < script.lines.Count; i++)
        {
            var line = script.lines[i];
            if (!string.IsNullOrEmpty(line.scene))
            {
                CurrentScene = line.scene;
                Debug.Log("[Meeting] " + Stamp(MeetingTime) + "===== " + line.scene + " =====");
                OnSceneStart?.Invoke(line.scene);
            }

            switch (line.kind)
            {
                case "alex":  yield return AlexSlot(line, false); continue;
                case "alex?": yield return AlexSlot(line, true); continue;
                case "kit":   yield return KitSays(line.label); continue;
            }

            // Labelled pauses run before the condition is checked, because Kit may speak in them.
            bool labelled = !string.IsNullOrEmpty(line.pauseLabel);
            if (!labelled && !ConditionMet(line)) continue;

            if (line.bargeAfter >= 0f) yield return WaitForBarge(line.bargeAfter);
            else yield return WaitGap(line);

            if (labelled && !ConditionMet(line)) continue;
            var clip = names.ClipFor(line);
            if (clip == null) { Debug.LogWarning("[Meeting] Row " + (i + 1) + " has no audio. Start Speaches so the voices generate."); continue; }

            if (line.bridge && alexSpoke)
            {
                var ack = PickAck(line.speaker);
                if (ack != null) { yield return PlayClip(-1, line.speaker, names.ClipFor(ack), names.Fill(ack.text), "bridge"); yield return new WaitForSeconds(0.2f); }
            }

            string note = "";
            if (agent != null && agent.IsSpeaking && !agent.IsTalking) note = "started during Kit's cue";
            if (agent != null && agent.IsTalking && line.bargeAfter >= 0f) { agent.Stop(); note = "barged in on Kit"; }
            yield return PlayClip(i, line.speaker, clip, names.Fill(line.text), note);

            if (string.IsNullOrEmpty(line.condition)) kitSpoke = false;
            alexSpoke = false;
        }

        while (agent != null && agent.IsTalking) yield return null;
        Report();
        IsRunning = false;
        OnMeetingEnd?.Invoke();
    }

    bool ConditionMet(MeetingScript.Line line)
    {
        if (line.condition == "kit") return kitSpoke;
        if (line.condition == "nokit") return !kitSpoke;
        return true;
    }

    // ---------- colleague audio ----------
    IEnumerator PlayClip(int index, string speaker, AudioClip clip, string text, string note)
    {
        var source = speaker == "A" ? colleagueA : colleagueB;
        var turn = new Turn { speaker = speaker, start = MeetingTime, text = text, note = note ?? "" };
        CurrentSpeaker = speaker;
        Debug.Log("[Meeting] " + Stamp(turn.start) + script.NameOf(speaker) + ": \"" + text + "\"" +
                  (turn.note.Length > 0 ? "  <- " + turn.note : ""));
        if (index >= 0) OnLineStart?.Invoke(index, speaker, text);
        source.clip = clip;
        source.Play();
        while (source.isPlaying) yield return null;
        CurrentSpeaker = "";
        turn.end = MeetingTime;
        timeline.Add(turn);
        if (index >= 0) OnLineEnd?.Invoke(index, speaker);
    }

    IEnumerator WaitGap(MeetingScript.Line line)
    {
        string label = line.pauseLabel ?? "";
        if (label.Length > 0)
        {
            CurrentPauseLabel = label;
            Debug.Log("[Meeting] " + Stamp(MeetingTime) + "-- pause " + line.gapBefore + " s (" + label + ") --");
            OnPauseStart?.Invoke(label, line.gapBefore);
        }

        float waited = 0f;
        while (waited < line.gapBefore && !(agent != null && agent.IsTalking))
        {
            if (label.Length > 0 && KitKeyDown() && script.KitLine(label) != null)
            {
                yield return KitBid(label);
                break;
            }
            waited += Time.deltaTime;
            yield return null;
        }

        if (agent != null && agent.IsSpeaking)
        {
            while (agent.IsSpeaking) yield return null;
            yield return new WaitForSeconds(gapAfterAgent);
        }
        CurrentPauseLabel = "";
    }

    IEnumerator WaitForBarge(float seconds)
    {
        // Wait for Kit to start talking (it was invoked just before), then cut in after the given time.
        float limit = Time.time + 5f;
        while (agent != null && !agent.IsTalking && Time.time < limit) yield return null;
        if (agent == null || !agent.IsTalking) yield break;
        while (agent.IsTalking && Time.time - agent.SpeechStartTime < seconds) yield return null;
    }

    // ---------- Alex ----------
    IEnumerator AlexSlot(MeetingScript.Line line, bool optional)
    {
        InAlexSlot = true;
        alexSpoke = false;
        float wait = line.wait > 0f ? line.wait : (optional ? 2f : 3f);
        bool prompted = false;
        lastAlexTurn = 0f;
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "-- " + names.DisplayName + "'s turn" + (optional ? " (optional)" : "") + " --");

        while (true)
        {
            float t = 0f;
            while (t < wait && !(mic != null && mic.IsSpeaking)) { t += Time.deltaTime; yield return null; }

            if (mic != null && mic.IsSpeaking)
            {
                var turn = new Turn { speaker = "Alex", start = MeetingTime, text = "", note = "" };
                float started = Time.time;
                while ((mic.IsSpeaking || mic.SilenceDuration < endOfTurnSilence) && Time.time - started < maxAlexTurn)
                    yield return null;
                turn.end = MeetingTime;
                timeline.Add(turn);
                alexSpoke = true;
                lastAlexTurn = turn.end - turn.start;
                Debug.Log("[Meeting] " + Stamp(turn.end) + names.DisplayName + " finished (" + (turn.end - turn.start).ToString("0.0") + " s)");
                yield return new WaitForSeconds(replyGap);
                break;
            }

            var promptClip = names.PromptFor(line);
            if (!optional && !prompted && promptClip != null)
            {
                prompted = true;
                yield return PlayClip(-1, line.promptSpeaker, promptClip, names.Fill(line.promptText), "prompting Alex");
                continue;
            }
            break;
        }
        InAlexSlot = false;
    }

    // ---------- Kit ----------
    // Wizard of Oz bid during a labelled pause: chime, colleague's go-ahead, then Kit's line.
    IEnumerator KitBid(string label)
    {
        var kit = script.KitLine(label);
        if (agent == null || kit == null || names.ClipFor(kit) == null) yield break;
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "Kit bids for the floor (" + label + ")");
        yield return agent.Bid();
        yield return new WaitForSeconds(bidToGoAhead);
        var go = RandomOf(script.goAheads, "B") ?? RandomOf(script.goAheads, "A");
        if (go != null) yield return PlayClip(-1, go.speaker, names.ClipFor(go), names.Fill(go.text), "go-ahead");
        yield return new WaitForSeconds(0.25f);
        yield return agent.Speak(names.ClipFor(kit));
        kitSpoke = true;
    }

    // Kit was invoked by name in the script: cue, then its line. Returns once Kit has started talking,
    // so a BARGE line can cut in; other lines wait for Kit to finish.
    IEnumerator KitSays(string label)
    {
        var kit = script.KitLine(label);
        if (agent == null || kit == null || names.ClipFor(kit) == null)
        {
            Debug.LogWarning("[Meeting] No Kit line '" + label + "' or no agent.");
            yield break;
        }
        yield return new WaitForSeconds(0.5f);
        StartCoroutine(agent.Say(names.ClipFor(kit)));
        kitSpoke = true;
        float limit = Time.time + 3f;
        while (!agent.IsTalking && Time.time < limit) yield return null;
    }

    void AgentCue()
    {
        if (!IsRunning) return;
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "Kit's cue" +
                  (CurrentPauseLabel.Length > 0 ? " (during " + CurrentPauseLabel + " pause)" : "") +
                  (IsColleagueSpeaking ? " while " + script.NameOf(CurrentSpeaker) + " is speaking" : ""));
    }

    void AgentStart()
    {
        if (!IsRunning) return;
        kitTurn = new Turn { speaker = "Kit", start = MeetingTime, text = "", note = "" };
    }

    void AgentYield()
    {
        if (kitTurn != null) kitTurn.note = "yielded";
        if (IsRunning) Debug.Log("[Meeting] " + Stamp(MeetingTime) + "Kit yields");
    }

    void AgentEnd()
    {
        if (!IsRunning || kitTurn == null) return;
        kitTurn.end = MeetingTime;
        timeline.Add(kitTurn);
        Debug.Log("[Meeting] " + Stamp(kitTurn.end) + "Kit finished (" + (kitTurn.end - kitTurn.start).ToString("0.0") + " s)");
        kitTurn = null;
    }

    // ---------- report ----------
    void Report()
    {
        timeline.Sort((x, y) => x.start.CompareTo(y.start));
        var sb = new StringBuilder("[Meeting] Finished. Timeline (seconds from start):\n");
        var talk = new Dictionary<string, float>();
        float lastEnd = 0, silence = 0, longest = 0;
        foreach (var t in timeline)
        {
            string who = t.speaker == "A" || t.speaker == "B" ? script.NameOf(t.speaker)
                       : t.speaker == "Alex" ? names.DisplayName : t.speaker;
            sb.AppendFormat("  {0,6:0.0} - {1,6:0.0}  {2,-7} {3}{4}\n", t.start, t.end, who,
                Shorten(t.text), t.note.Length > 0 ? "  [" + t.note + "]" : "");
            talk[who] = (talk.TryGetValue(who, out var v) ? v : 0f) + (t.end - t.start);
            float gap = t.start - lastEnd;
            if (gap > 0) { silence += gap; longest = Mathf.Max(longest, gap); }
            lastEnd = Mathf.Max(lastEnd, t.end);
        }
        sb.AppendFormat("Total {0:0.0} s. ", lastEnd);
        foreach (var kv in talk) sb.AppendFormat("{0} {1:0.0} s, ", kv.Key, kv.Value);
        sb.AppendFormat("silence {0:0.0} s (longest {1:0.0} s).", silence, longest);
        Debug.Log(sb.ToString());
    }

    // ---------- helpers ----------
    // A random acknowledgment for the speaker, not the one used last. After a long Alex turn,
    // the "ACK long" ones (park the point, steer back) are preferred; otherwise the short ones.
    MeetingScript.Line PickAck(string speaker)
    {
        bool wantLong = lastAlexTurn >= longTurn;
        var options = script.acks.FindAll(l => l.speaker == speaker && l.clip != null && l.longTurn == wantLong && l != lastAck);
        if (options.Count == 0) options = script.acks.FindAll(l => l.speaker == speaker && l.clip != null && l != lastAck);
        if (options.Count == 0) return null;
        lastAck = options[UnityEngine.Random.Range(0, options.Count)];
        return lastAck;
    }

    static MeetingScript.Line RandomOf(List<MeetingScript.Line> list, string speaker)
    {
        var options = list.FindAll(l => l.speaker == speaker && l.clip != null);
        return options.Count == 0 ? null : options[UnityEngine.Random.Range(0, options.Count)];
    }

    static string Stamp(float t) => t.ToString("0.0").PadLeft(6) + " s  ";
    static string Shorten(string s) => string.IsNullOrEmpty(s) ? "" : s.Length <= 60 ? s : s.Substring(0, 57) + "...";

    static bool StartButtonHeld()
    {
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (right.isValid && right.TryGetFeatureValue(UnityEngine.XR.CommonUsages.secondaryButton, out bool b) && b)
            return true;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && (kb.enterKey.isPressed || kb.numpadEnterKey.isPressed)) return true;
#else
        if (Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter)) return true;
#endif
        return false;
    }

    bool KitKeyDown()
    {
        bool pressed;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        pressed = kb != null && kb.kKey.isPressed;
#else
        pressed = Input.GetKey(KeyCode.K);
#endif
        bool down = pressed && !wasKitPressed && !ParticipantName.OperatorTyping;
        wasKitPressed = pressed;
        return down;
    }
}
