// Plays the scripted meeting and runs Kit's turn-taking.
//
// Start and stop: the operator only (Enter or the operator panel).
// All of Kit is on the participant's left controller: X accepts Kit's bid, Y waives it,
// and holding the trigger talks to Kit (push-to-talk, see PushToTalk).
//
// Script rows (see meeting_script.txt):
//   A: / B:        a colleague line from that colleague's head, after its gap.
//   A~: / B~:      a bridge line: if the participant just spoke, a short acknowledgment comes first.
//   ALEX / ALEX?   an open slot for the participant. It waits for them to speak and to finish.
//                  If they stay silent, a colleague asks them once by name (ALEX only).
//   IF-KIT / IF-NO-KIT   only plays if Kit did / did not just speak.
//   WITH-KIT / NO-KIT    in front of any row: only in runs with Kit (Auto, WizardOfOz) / without Kit (Off).
//   KIT-SAYS x     Kit speaks its line x now (it was asked by name), after its cue.
//   BARGE s A:     starts s seconds after Kit starts speaking and cuts Kit off (Kit yields).
//   PAUSE s label  a labelled silence: the blindspot and stall moments where Kit can bid.
//   BOARD Col: Card | note   a change on the Kanban board (KanbanBoard), at once, no audio.
//
// Kit (mode and go-ahead come from MeetingConfig; the operator panel can change them before a run):
//   Auto        At a labelled pause, Kit bids (its chime) after silenceBeforeBid seconds of silence from
//               everyone. If the participant speaks first, Kit stays quiet and the colleagues reply.
//   WizardOfOz  Same, but the operator makes Kit bid (panel button or K) during the labelled pause.
//   Off         No Kit: no bids, no push-to-talk, the speaker shows no light.
//   After a bid, the participant accepts (X) or waives (Y), both on the left controller.
//     ParticipantOnly           Kit speaks only if accepted. No answer in maxBidWait s: Kit yields.
//     ParticipantThenColleague  No answer in colleagueGoAheadAfter s: a colleague says "Go ahead, Kit".
//   While Kit speaks, if the participant talks over it for bargeInYield s, Kit stops (yields).
//
// {NAME} in a line is the participant's name (ParticipantName). Every event goes to a CSV file in
// <project>/SessionLogs (SessionLog), and a timeline goes to the Console at the end.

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
    [Tooltip("Kit's voice. Needed for bids, invocations and push-to-talk.")]
    public AgentVoice agent;
    [Tooltip("Needed to hear the participant.")]
    public MicMonitor mic;
    [Tooltip("Kit mode, go-ahead policy and Kit timings.")]
    public MeetingConfig config;
    [Tooltip("Optional. The Kanban board on the wall screen; BOARD rows change it.")]
    public KanbanBoard board;

    public bool playOnStart = false;
    public float startDelay = 2f;
    [Tooltip("Silence after Kit finishes before the next colleague line starts.")]
    public float gapAfterAgent = 0.8f;

    [Header("Participant turns")]
    [Tooltip("How long the participant must be quiet before their turn counts as finished.")]
    public float endOfTurnSilence = 0.9f;
    public float maxAlexTurn = 30f;
    [Tooltip("Gap between the participant finishing and the colleague's reply.")]
    public float replyGap = 0.6f;
    [Tooltip("A turn this long or longer gets a 'let's park that' acknowledgment.")]
    public float longTurn = 6f;
    [Tooltip("Not used. Kept so older scenes still load.")]
    public float bidToGoAhead = 0.6f;

    public class Turn
    {
        public string speaker;   // "A", "B", "Alex" or "Kit"
        public float start, end;
        public string text, note;
    }

    public enum Answer { None, Accept, Waive, Colleague }

    // Set from MeetingConfig in Awake; the operator panel may change them while no meeting runs.
    public KitMode Mode { get; set; } = KitMode.Auto;
    public GoAheadPolicy Policy { get; set; } = GoAheadPolicy.ParticipantThenColleague;

    public string CurrentSpeaker { get; private set; } = "";
    public bool IsColleagueSpeaking => CurrentSpeaker.Length > 0;
    public string CurrentPauseLabel { get; private set; } = "";
    public string CurrentScene { get; private set; } = "";
    public bool InAlexSlot { get; private set; }
    public bool IsRunning { get; private set; }
    public bool BidOpen { get; private set; }
    public string KitState { get; private set; } = "";
    public string LogPath => log.FilePath;
    public float MeetingTime => IsRunning ? Time.time - startTime : 0f;
    public IReadOnlyList<Turn> Timeline => timeline;
    public bool CanOperatorBid => IsRunning && Mode == KitMode.WizardOfOz && CurrentPauseLabel.Length > 0 &&
                                  script.KitLine(CurrentPauseLabel) != null && !BidOpen && agent != null && !agent.IsSpeaking;

    public event Action<int, string, string> OnLineStart;  // line index, speaker, text
    public event Action<int, string> OnLineEnd;
    public event Action<string, float> OnPauseStart;       // label, seconds
    public event Action<string> OnSceneStart;
    public event Action OnMeetingEnd;

    readonly List<Turn> timeline = new List<Turn>();
    SessionLog log;
    Coroutine run;
    float startTime;
    bool wasEnter, wasX, wasY, wasKitPressed;
    bool kitSpoke;        // Kit spoke since the last unconditional colleague line
    bool alexSpoke;       // the participant spoke in the last slot (for bridges)
    bool ackNext;         // the participant spoke in a labelled pause: acknowledge before the next line
    bool operatorBid;     // the operator asked for a bid
    Answer answer;
    string answerSource = "";
    string kitLabel = "";
    string yieldReason = "";
    Turn kitTurn;
    float lastAlexTurn;
    float othersLastHeard = -99f;
    const float EchoTail = 0.5f;
    MeetingScript.Line lastAck;
    ParticipantName names;

    float SilenceBeforeBid => config != null ? config.silenceBeforeBid : 3f;
    float ColleagueGoAheadAfter => config != null ? config.colleagueGoAheadAfter : 1.2f;
    float MaxBidWait => config != null ? config.maxBidWait : 10f;
    float BargeInYield => config != null ? config.bargeInYield : 0.4f;

    void Awake()
    {
        names = GetComponent<ParticipantName>();
        if (names == null) names = gameObject.AddComponent<ParticipantName>();
        names.script = script;
        if (GetComponent<OperatorPanel>() == null) gameObject.AddComponent<OperatorPanel>();
        if (config != null) { Mode = config.kitMode; Policy = config.goAhead; }
        log = new SessionLog(() => MeetingTime, () => CurrentScene);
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
        log?.Close();
    }

    void Start()
    {
        if (script == null || script.lines.Count == 0)
            Debug.LogWarning("[Meeting] No meeting lines yet. Start Speaches; the voices generate automatically.");
        else
            Debug.Log("[Meeting] " + script.lines.Count + " rows ready. Kit: " + Mode + ", go-ahead: " + Policy +
                      ". Start with Enter or the operator panel.");
        if (mic == null) Debug.LogWarning("[Meeting] No MicMonitor: participant turns will just wait and move on.");
        if (playOnStart) StartMeeting();
    }

    void Update()
    {
        bool typing = ParticipantName.OperatorTyping;
        bool enter = EnterHeld(), x = Button(XRNode.LeftHand, true), y = Button(XRNode.LeftHand, false);

        if (enter && !wasEnter && !typing) { if (IsRunning) StopMeeting(); else StartMeeting(); }
        if (x && !wasX && BidOpen) Respond(Answer.Accept, "controller");
        if (y && !wasY && BidOpen) Respond(Answer.Waive, "controller");
        wasEnter = enter; wasX = x; wasY = y;

        if (mic != null)
        {
            // Others speaking, plus a short tail after they stop: their voice from the speakers can echo into the mic.
            bool others = IsColleagueSpeaking || (agent != null && agent.IsSpeaking);
            if (others) othersLastHeard = Time.time;
            mic.othersSpeaking = others || Time.time - othersLastHeard < EchoTail;
            // The participant talks over Kit: Kit yields.
            if (IsRunning && agent != null && agent.IsTalking && mic.IsSpeaking &&
                mic.SpeechStartTime > agent.SpeechStartTime && Time.time - mic.SpeechStartTime >= BargeInYield)
                StopKit("participant talked over Kit");
        }
    }

    // ---------- control (also used by the operator panel) ----------
    public void StartMeeting()
    {
        if (IsRunning || script == null) return;
        var ptt = FindAnyObjectByType<PushToTalk>();
        if (ptt != null) ptt.enabled = Mode != KitMode.Off;
        var orb = FindAnyObjectByType<KitOrb>();
        if (orb != null) orb.SetPresent(Mode != KitMode.Off);
        run = StartCoroutine(Run());
    }

    public void StopMeeting()
    {
        if (!IsRunning) return;
        StopCoroutine(run);
        colleagueA.Stop();
        colleagueB.Stop();
        StopKit("meeting stopped");
        CurrentSpeaker = "";
        CurrentPauseLabel = "";
        InAlexSlot = BidOpen = false;
        KitState = "";
        Debug.Log("[Meeting] Stopped at " + MeetingTime.ToString("0.0") + " s. Log: " + log.FilePath);
        log.Write("meeting_stopped");
        log.Close();
        IsRunning = false;
    }

    // Wizard of Oz: make Kit bid now (only in a blindspot or stall pause).
    public void RequestBid()
    {
        if (CanOperatorBid) operatorBid = true;
    }

    // The participant's answer to a bid (or the operator's, from the panel).
    public void Respond(Answer a, string source)
    {
        if (!BidOpen || answer != Answer.None) return;
        answer = a;
        answerSource = source;
    }

    public void StopKit(string reason)
    {
        if (agent == null || !agent.IsTalking) return;
        yieldReason = reason;
        agent.Stop();
    }

    IEnumerator Run()
    {
        timeline.Clear();
        kitSpoke = alexSpoke = ackNext = false;
        IsRunning = true;
        if (names.Preparing)
        {
            Debug.Log("[Meeting] Waiting for the named lines (" + names.Status + ")...");
            while (names.Preparing) yield return null;
        }
        if (board != null) board.ResetBoard();
        startTime = Time.time + startDelay;
        log.Open(names.DisplayName, Mode, Policy);
        Debug.Log("[Meeting] Participant: " + names.DisplayName + ". Kit: " + Mode + ", go-ahead: " + Policy +
                  ". Starting in " + startDelay + " s.");
        yield return new WaitForSeconds(startDelay);
        log.Write("meeting_start", names.DisplayName, Mode + " / " + Policy);

        for (int i = 0; i < script.lines.Count; i++)
        {
            var line = script.lines[i];
            if (!string.IsNullOrEmpty(line.scene))
            {
                CurrentScene = line.scene;
                Debug.Log("[Meeting] " + Stamp(MeetingTime) + "===== " + line.scene + " =====");
                OnSceneStart?.Invoke(line.scene);
            }
            if (!ModeMet(line)) continue;

            switch (line.kind)
            {
                case "board":
                    if (ConditionMet(line) && board != null)
                    {
                        board.Apply(line.column, line.text, line.note);
                        log.Write("board", "", line.column + ": " + line.text + (line.note != null ? " | " + line.note : ""));
                    }
                    continue;
                case "alex":  yield return AlexSlot(line, false); continue;
                case "alex?": yield return AlexSlot(line, true); continue;
                case "kit":   if (Mode != KitMode.Off) yield return KitSays(line.label); continue;
            }

            // Labelled pauses run before the condition is checked, because Kit may speak in them.
            bool labelled = !string.IsNullOrEmpty(line.pauseLabel);
            if (!labelled && !ConditionMet(line)) continue;

            if (line.bargeAfter >= 0f) yield return WaitForBarge(line.bargeAfter);
            else if (labelled) yield return LabelledPause(line);
            else yield return WaitGap(line.gapBefore);

            if (labelled && !ConditionMet(line)) continue;
            var clip = names.ClipFor(line);
            if (clip == null) { Debug.LogWarning("[Meeting] Row " + (i + 1) + " has no audio. Start Speaches so the voices generate."); continue; }

            if ((line.bridge && alexSpoke) || ackNext)
            {
                var ack = PickAck(line.speaker);
                if (ack != null) { yield return PlayClip(-1, line.speaker, names.ClipFor(ack), names.Fill(ack.text), "bridge"); yield return new WaitForSeconds(0.2f); }
            }
            ackNext = false;

            string note = "";
            if (agent != null && agent.IsSpeaking && !agent.IsTalking) note = "started during Kit's cue";
            if (agent != null && agent.IsTalking && line.bargeAfter >= 0f)
            {
                StopKit(script.NameOf(line.speaker) + " barged in (scripted)");
                note = "barged in on Kit";
            }
            yield return PlayClip(i, line.speaker, clip, names.Fill(line.text), note);

            if (string.IsNullOrEmpty(line.condition)) kitSpoke = false;
            alexSpoke = false;
        }

        while (agent != null && agent.IsTalking) yield return null;
        log.Write("meeting_end");
        Report();
        Debug.Log("[Meeting] Log: " + log.FilePath);
        log.Close();
        IsRunning = false;
        OnMeetingEnd?.Invoke();
    }

    bool ModeMet(MeetingScript.Line line)
    {
        if (line.kitMode == "on") return Mode != KitMode.Off;
        if (line.kitMode == "off") return Mode == KitMode.Off;
        return true;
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
        log.Write("line_start", script.NameOf(speaker), text, turn.note);
        if (index >= 0) OnLineStart?.Invoke(index, speaker, text);
        source.clip = clip;
        source.Play();
        while (source.isPlaying) yield return null;
        CurrentSpeaker = "";
        turn.end = MeetingTime;
        timeline.Add(turn);
        log.Write("line_end", script.NameOf(speaker));
        if (index >= 0) OnLineEnd?.Invoke(index, speaker);
    }

    // An ordinary gap. If Kit speaks in it (push-to-talk), the colleagues wait for Kit to finish.
    // If the participant starts talking, the colleagues let them finish and acknowledge them first.
    IEnumerator WaitGap(float seconds)
    {
        float waited = 0f;
        while (waited < seconds && !(agent != null && agent.IsSpeaking))
        {
            if (mic != null && mic.IsSpeaking) { yield return ParticipantFloor("between lines"); ackNext = true; yield break; }
            waited += Time.deltaTime;
            yield return null;
        }
        yield return WaitForKit();
        if (mic != null && mic.IsSpeaking) { yield return ParticipantFloor("between lines"); ackNext = true; }
    }

    IEnumerator WaitForKit()
    {
        if (agent == null || !agent.IsSpeaking) yield break;
        while (agent.IsSpeaking || BidOpen) yield return null;
        yield return new WaitForSeconds(gapAfterAgent);
    }

    // A blindspot or stall moment. Kit may bid here (Auto: after silence; WizardOfOz: when the operator says).
    // If the participant speaks first, they have the floor: no bid, and the colleagues reply after them.
    IEnumerator LabelledPause(MeetingScript.Line line)
    {
        string label = line.pauseLabel;
        CurrentPauseLabel = label;
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "-- pause " + line.gapBefore + " s (" + label + ") --");
        log.Write("pause_start", "", line.gapBefore.ToString("0.0"), label);
        OnPauseStart?.Invoke(label, line.gapBefore);

        bool canBid = Mode != KitMode.Off && agent != null && script.KitLine(label) != null;
        float wait = line.gapBefore;
        if (canBid && Mode == KitMode.Auto) wait = Mathf.Max(wait, SilenceBeforeBid + 0.25f);
        float start = Time.time;
        operatorBid = false;

        while (Time.time - start < wait)
        {
            if (mic != null && mic.IsSpeaking)
            {
                yield return ParticipantFloor("pause");
                ackNext = true;
                break;
            }
            if (agent != null && agent.IsSpeaking) break;   // push-to-talk reply

            float silent = Time.time - start;
            if (mic != null) silent = Mathf.Min(silent, mic.SilenceDuration);
            bool keyBid = Mode == KitMode.WizardOfOz && KitKeyDown();
            if (canBid && ((Mode == KitMode.Auto && silent >= SilenceBeforeBid) ||
                           (Mode == KitMode.WizardOfOz && (operatorBid || keyBid))))
            {
                bool spokeBefore = kitSpoke;
                yield return KitBid(label, Mode == KitMode.Auto ? "auto" : "operator");
                if (kitSpoke && !spokeBefore) yield return new WaitForSeconds(gapAfterAgent);
                // The participant cut Kit off, or speaks after a waive: let them finish first.
                if (mic != null && mic.IsSpeaking) { yield return ParticipantFloor("after Kit's bid"); ackNext = true; }
                break;
            }
            yield return null;
        }
        operatorBid = false;
        yield return WaitForKit();
        CurrentPauseLabel = "";
    }

    // The participant took the floor outside a slot: wait until they finish.
    IEnumerator ParticipantFloor(string where)
    {
        var turn = new Turn { speaker = "Alex", start = MeetingTime, text = "", note = where };
        log.Write("participant_start", names.DisplayName, where);
        float started = Time.time;
        while ((mic.IsSpeaking || mic.SilenceDuration < endOfTurnSilence) && Time.time - started < maxAlexTurn)
            yield return null;
        turn.end = MeetingTime;
        timeline.Add(turn);
        alexSpoke = true;
        lastAlexTurn = turn.end - turn.start;
        log.Write("participant_end", names.DisplayName, where, lastAlexTurn.ToString("0.0") + " s");
        Debug.Log("[Meeting] " + Stamp(turn.end) + names.DisplayName + " finished (" + lastAlexTurn.ToString("0.0") + " s, " + where + ")");
        yield return new WaitForSeconds(replyGap);
    }

    IEnumerator WaitForBarge(float seconds)
    {
        // Wait for Kit to start talking (it was invoked just before), then cut in after the given time.
        float limit = Time.time + 5f;
        while (agent != null && !agent.IsTalking && Time.time < limit) yield return null;
        if (agent == null || !agent.IsTalking) yield break;
        while (agent.IsTalking && Time.time - agent.SpeechStartTime < seconds) yield return null;
    }

    // ---------- participant slots ----------
    IEnumerator AlexSlot(MeetingScript.Line line, bool optional)
    {
        InAlexSlot = true;
        alexSpoke = false;
        lastAlexTurn = 0f;
        float wait = line.wait > 0f ? line.wait : (optional ? 2f : 3f);
        bool prompted = false;
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "-- " + names.DisplayName + "'s turn" + (optional ? " (optional)" : "") + " --");

        while (true)
        {
            float t = 0f;
            while (t < wait && !(mic != null && mic.IsSpeaking)) { t += Time.deltaTime; yield return null; }

            if (mic != null && mic.IsSpeaking)
            {
                yield return ParticipantFloor(optional ? "optional slot" : "slot");
                break;
            }

            var promptClip = names.PromptFor(line);
            if (!optional && !prompted && promptClip != null)
            {
                prompted = true;
                yield return PlayClip(-1, line.promptSpeaker, promptClip, names.Fill(line.promptText), "prompting the participant");
                continue;
            }
            break;
        }
        InAlexSlot = false;
    }

    // ---------- Kit ----------
    // A bid: Kit's chime, then the go-ahead rule decides whether Kit speaks.
    IEnumerator KitBid(string label, string trigger)
    {
        var kit = script.KitLine(label);
        var clip = names.ClipFor(kit);
        if (agent == null || clip == null) yield break;

        answer = Answer.None;
        answerSource = "";
        BidOpen = true;
        KitState = "Bid open: waiting for accept or waive";
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "Kit bids for the floor (" + label + ", " + trigger + ")");
        log.Write("kit_bid", "Kit", trigger, label);
        yield return agent.Bid();

        float t0 = Time.time;
        bool colleague = false;
        while (true)
        {
            if (answer == Answer.Accept) { log.Write("kit_accept", names.DisplayName, answerSource, label); break; }
            if (answer == Answer.Waive)
            {
                log.Write("kit_waive", names.DisplayName, answerSource, label);
                log.Write("kit_yield", "Kit", "waived", label);
                Debug.Log("[Meeting] " + Stamp(MeetingTime) + names.DisplayName + " waived Kit (" + answerSource + "). Kit yields.");
                EndBid();
                yield break;
            }
            if (answer == Answer.Colleague) { colleague = true; break; }

            float t = Time.time - t0;
            if (Policy == GoAheadPolicy.ParticipantThenColleague && t >= ColleagueGoAheadAfter) { colleague = true; break; }
            if (Policy == GoAheadPolicy.ParticipantOnly && t >= MaxBidWait)
            {
                log.Write("kit_no_answer", "Kit", MaxBidWait.ToString("0.0") + " s", label);
                log.Write("kit_yield", "Kit", "no answer", label);
                Debug.Log("[Meeting] " + Stamp(MeetingTime) + "No answer to Kit's bid. Kit yields.");
                EndBid();
                yield break;
            }
            yield return null;
        }

        if (colleague)
        {
            var go = RandomOf(script.goAheads, "B") ?? RandomOf(script.goAheads, "A");
            if (go != null)
            {
                log.Write("kit_goahead_colleague", script.NameOf(go.speaker), answerSource.Length > 0 ? answerSource : "timeout", label);
                KitState = "Colleague gives the go-ahead";
                yield return PlayClip(-1, go.speaker, names.ClipFor(go), names.Fill(go.text), "go-ahead");
            }
        }
        else Debug.Log("[Meeting] " + Stamp(MeetingTime) + names.DisplayName + " accepted Kit (" + answerSource + ").");

        BidOpen = false;
        // Let the participant finish a sentence before Kit starts.
        float limit = Time.time + 3f;
        while (mic != null && mic.IsSpeaking && Time.time < limit) yield return null;
        yield return new WaitForSeconds(0.25f);

        kitLabel = label;
        KitState = "Kit speaking";
        kitSpoke = true;
        yield return agent.Speak(clip);
        KitState = "";
    }

    void EndBid()
    {
        BidOpen = false;
        KitState = "";
    }

    // Kit was asked by name in the script: cue, then its line. Returns once Kit has started talking,
    // so a BARGE line can cut in; other lines wait for Kit to finish.
    IEnumerator KitSays(string label)
    {
        var kit = script.KitLine(label);
        var clip = names.ClipFor(kit);
        if (agent == null || clip == null)
        {
            Debug.LogWarning("[Meeting] No Kit line '" + label + "' or no agent.");
            yield break;
        }
        yield return new WaitForSeconds(0.5f);
        log.Write("kit_invoked", "Kit", "", label);
        kitLabel = label;
        StartCoroutine(agent.Say(clip));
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
        kitTurn = new Turn { speaker = "Kit", start = MeetingTime, text = kitLabel, note = "" };
        log.Write("kit_speech_start", "Kit", "", kitLabel.Length > 0 ? kitLabel : "push-to-talk");
    }

    void AgentYield()
    {
        string reason = yieldReason.Length > 0 ? yieldReason : "stopped";
        yieldReason = "";
        if (kitTurn != null) kitTurn.note = "yielded: " + reason;
        if (!IsRunning) return;
        log.Write("kit_yield", "Kit", reason, kitLabel);
        Debug.Log("[Meeting] " + Stamp(MeetingTime) + "Kit yields (" + reason + ")");
    }

    void AgentEnd()
    {
        if (!IsRunning || kitTurn == null) return;
        kitTurn.end = MeetingTime;
        timeline.Add(kitTurn);
        log.Write("kit_speech_end", "Kit", (kitTurn.end - kitTurn.start).ToString("0.0") + " s", kitLabel);
        Debug.Log("[Meeting] " + Stamp(kitTurn.end) + "Kit finished (" + (kitTurn.end - kitTurn.start).ToString("0.0") + " s)");
        kitTurn = null;
        kitLabel = "";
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
    // A random acknowledgment for the speaker, not the one used last. After a long participant turn,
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

    // Quest buttons: primary is A (right) / X (left), secondary is B (right) / Y (left).
    static bool Button(XRNode hand, bool primary)
    {
        var d = InputDevices.GetDeviceAtXRNode(hand);
        var usage = primary ? UnityEngine.XR.CommonUsages.primaryButton : UnityEngine.XR.CommonUsages.secondaryButton;
        return d.isValid && d.TryGetFeatureValue(usage, out bool v) && v;
    }

    static bool EnterHeld()
    {
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        return kb != null && (kb.enterKey.isPressed || kb.numpadEnterKey.isPressed);
#else
        return Input.GetKey(KeyCode.Return) || Input.GetKey(KeyCode.KeypadEnter);
#endif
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
