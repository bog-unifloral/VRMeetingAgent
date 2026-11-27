// Plays the scripted meeting. Each colleague's lines come from the AudioSource on their head,
// with the silences written in the script. Press B on the right controller (or Enter) to start or stop.
//
// It reports who is speaking and when:
//   - CurrentSpeaker is "A", "B" or "" (no colleague speaking) at any moment
//   - events fire at the start and end of every line and at every labelled pause
//   - the Console shows each turn with its time, and a timeline of all turns at the end
//
// If the agent starts speaking during a pause, the colleagues wait until it finishes and then
// go on after a short gap. A colleague who starts during the agent's cue (its bid for the floor)
// does NOT wait: that is the collision the late-start pause is there to test.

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
    [Tooltip("Optional. Lets the colleagues wait while the agent speaks, and puts the agent's turns in the timeline.")]
    public AgentVoice agent;

    public bool playOnStart = false;
    [Tooltip("Seconds between pressing start and the first line.")]
    public float startDelay = 2f;
    [Tooltip("Silence after the agent finishes before the next colleague line starts.")]
    public float gapAfterAgent = 0.8f;

    public class Turn
    {
        public string speaker;   // "A", "B" or "Agent"
        public float start;      // seconds since the meeting started
        public float end;
        public string text;
        public string note;      // e.g. "started during agent cue"
    }

    public string CurrentSpeaker { get; private set; } = "";
    public bool IsColleagueSpeaking => CurrentSpeaker.Length > 0;
    public string CurrentPauseLabel { get; private set; } = "";
    public bool IsRunning { get; private set; }
    public float MeetingTime => IsRunning ? Time.time - startTime : 0f;
    public IReadOnlyList<Turn> Timeline => timeline;

    public event Action<int, string, string> OnLineStart;  // line index, speaker, text
    public event Action<int, string> OnLineEnd;            // line index, speaker
    public event Action<string, float> OnPauseStart;       // label, seconds
    public event Action OnMeetingEnd;

    readonly List<Turn> timeline = new List<Turn>();
    Coroutine run;
    float startTime;
    bool wasPressed;
    bool agentTalking;      // true from the agent's first word to its last (not during the cue)
    Turn agentTurn;

    void OnEnable()
    {
        if (agent == null) return;
        agent.OnCue += AgentCue;
        agent.OnSpeechStart += AgentStart;
        agent.OnSpeechEnd += AgentEnd;
    }

    void OnDisable()
    {
        if (agent == null) return;
        agent.OnCue -= AgentCue;
        agent.OnSpeechStart -= AgentStart;
        agent.OnSpeechEnd -= AgentEnd;
    }

    void Start()
    {
        if (script == null || script.lines.Count == 0)
            Debug.LogWarning("[Meeting] No meeting script. Run VR Meeting > Generate Colleague Lines.");
        else
            Debug.Log("[Meeting] " + script.lines.Count + " lines ready. Press B (right controller) or Enter to start.");
        if (playOnStart) StartMeeting();
    }

    void Update()
    {
        bool pressed = StartButtonHeld();
        if (pressed && !wasPressed)
        {
            if (IsRunning) StopMeeting();
            else StartMeeting();
        }
        wasPressed = pressed;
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
        Debug.Log("[Meeting] Stopped at " + MeetingTime.ToString("0.0") + " s.");
        IsRunning = false;
    }

    IEnumerator Run()
    {
        timeline.Clear();
        IsRunning = true;
        startTime = Time.time + startDelay;   // time 0 is the moment the first line can start
        Debug.Log("[Meeting] Starting in " + startDelay + " s.");
        yield return new WaitForSeconds(startDelay);

        for (int i = 0; i < script.lines.Count; i++)
        {
            var line = script.lines[i];
            if (line.clip == null)
            {
                Debug.LogWarning("[Meeting] Line " + (i + 1) + " has no audio. Run VR Meeting > Generate Colleague Lines.");
                continue;
            }

            yield return WaitGap(line);

            var source = line.speaker == "A" ? colleagueA : colleagueB;
            var turn = new Turn { speaker = line.speaker, start = MeetingTime, text = line.text, note = "" };
            if (agent != null && agent.IsSpeaking && !agentTalking) turn.note = "started during agent cue";

            CurrentSpeaker = line.speaker;
            Debug.Log("[Meeting] " + Stamp(turn.start) + script.NameOf(line.speaker) + " (" + line.speaker + "): \"" + line.text + "\"" +
                      (turn.note.Length > 0 ? "  <- " + turn.note : ""));
            OnLineStart?.Invoke(i, line.speaker, line.text);

            source.clip = line.clip;
            source.Play();
            while (source.isPlaying) yield return null;

            CurrentSpeaker = "";
            turn.end = MeetingTime;
            timeline.Add(turn);
            OnLineEnd?.Invoke(i, line.speaker);
        }

        // Let a last agent turn finish so it gets into the timeline.
        while (agentTalking) yield return null;

        Report();
        IsRunning = false;
        OnMeetingEnd?.Invoke();
    }

    IEnumerator WaitGap(MeetingScript.Line line)
    {
        if (!string.IsNullOrEmpty(line.pauseLabel))
        {
            CurrentPauseLabel = line.pauseLabel;
            Debug.Log("[Meeting] " + Stamp(MeetingTime) + "-- pause " + line.gapBefore + " s (" + line.pauseLabel + ") --");
            OnPauseStart?.Invoke(line.pauseLabel, line.gapBefore);
        }

        float waited = 0f;
        while (waited < line.gapBefore && !agentTalking)
        {
            waited += Time.deltaTime;
            yield return null;
        }

        // The agent took the floor: wait for it to finish, then answer after a short gap.
        if (agentTalking)
        {
            while (agentTalking) yield return null;
            yield return new WaitForSeconds(gapAfterAgent);
        }

        CurrentPauseLabel = "";
    }

    // ---------- agent turns ----------
    void AgentCue()
    {
        if (!IsRunning) return;
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "Agent cue" +
                  (CurrentPauseLabel.Length > 0 ? " (during " + CurrentPauseLabel + " pause)" : "") +
                  (IsColleagueSpeaking ? " while " + script.NameOf(CurrentSpeaker) + " is speaking" : ""));
    }

    void AgentStart()
    {
        agentTalking = true;
        if (!IsRunning) return;
        agentTurn = new Turn { speaker = "Agent", start = MeetingTime, text = "", note = "" };
        if (IsColleagueSpeaking) agentTurn.note = "overlaps " + script.NameOf(CurrentSpeaker);
    }

    void AgentEnd()
    {
        agentTalking = false;
        if (!IsRunning || agentTurn == null) return;
        agentTurn.end = MeetingTime;
        timeline.Add(agentTurn);
        Debug.Log("[Meeting] " + Stamp(agentTurn.end) + "Agent finished (" + (agentTurn.end - agentTurn.start).ToString("0.0") + " s)");
        agentTurn = null;
    }

    // ---------- report ----------
    void Report()
    {
        timeline.Sort((x, y) => x.start.CompareTo(y.start));
        var sb = new StringBuilder("[Meeting] Finished. Timeline (seconds from start):\n");
        float talkA = 0, talkB = 0, talkAgent = 0, lastEnd = 0, silence = 0, longest = 0;
        foreach (var t in timeline)
        {
            string who = t.speaker == "Agent" ? "Agent" : script.NameOf(t.speaker);
            sb.AppendFormat("  {0,6:0.0} - {1,6:0.0}  {2,-6} {3}{4}\n", t.start, t.end, who,
                Shorten(t.text), t.note.Length > 0 ? "  [" + t.note + "]" : "");
            float len = t.end - t.start;
            if (t.speaker == "A") talkA += len; else if (t.speaker == "B") talkB += len; else talkAgent += len;
            float gap = t.start - lastEnd;
            if (gap > 0) { silence += gap; longest = Mathf.Max(longest, gap); }
            lastEnd = Mathf.Max(lastEnd, t.end);
        }
        sb.AppendFormat("Total {0:0.0} s. {1} {2:0.0} s, {3} {4:0.0} s, agent {5:0.0} s, silence {6:0.0} s (longest {7:0.0} s).",
            lastEnd, script.nameA, talkA, script.nameB, talkB, talkAgent, silence, longest);
        Debug.Log(sb.ToString());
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
}
