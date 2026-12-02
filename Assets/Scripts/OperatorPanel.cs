// The operator's controls, top-right of the Game view (the laptop screen; the headset does not show it).
// Press O to hide or show it.
//
// Before a run: choose Kit's mode (Auto, Wizard of Oz, Off) and the go-ahead rule, then Start.
// The choices start from MeetingConfig and are not saved back to it.
// During a run:
//   Kit bids now        Wizard of Oz only, in a blindspot or stall pause (K does the same)
//   Accept / Waive      answer Kit's bid for the participant (they use X / Y on the left controller)
//   Colleague go-ahead  a colleague says "Go ahead, Kit" now
//   Stop Kit            Kit yields at once

using UnityEngine;

public class OperatorPanel : MonoBehaviour
{
    ColleaguePlayer player;
    bool visible = true;
    GUIStyle box, label, small;

    static readonly string[] Modes = { "Auto", "Wizard of Oz", "Off" };
    static readonly string[] Policies = { "Participant only", "Participant, then colleague" };

    void Awake() => player = GetComponent<ColleaguePlayer>();

    void Update()
    {
        if (ParticipantName.OperatorTyping) return;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.oKey.wasPressedThisFrame) visible = !visible;
#else
        if (Input.GetKeyDown(KeyCode.O)) visible = !visible;
#endif
    }

    // Live mic level against the threshold, and a calibrate button (everyone quiet for 3 s).
    void MicRow()
    {
        var mic = player.mic;
        if (mic == null) return;
        GUILayout.BeginHorizontal();
        GUILayout.Label(mic.Calibrating ? "Mic: calibrating, stay quiet..." :
                        "Mic " + (mic.IsSpeaking ? "SPEECH" : "quiet") + "  (" + mic.level.ToString("0.000") + " / " + mic.threshold.ToString("0.000") + ")", small, GUILayout.Width(220));
        GUI.enabled = !mic.Calibrating && !player.IsRunning;
        if (GUILayout.Button("Calibrate")) mic.Calibrate();
        GUI.enabled = true;
        GUILayout.EndHorizontal();
        var r = GUILayoutUtility.GetRect(1, 8, GUILayout.ExpandWidth(true));
        float max = Mathf.Max(mic.threshold * 3f, 0.01f);
        GUI.DrawTexture(new Rect(r.x, r.y, r.width, r.height), Texture2D.grayTexture);
        var bar = mic.IsSpeaking ? Texture2D.whiteTexture : Texture2D.blackTexture;
        GUI.DrawTexture(new Rect(r.x, r.y, r.width * Mathf.Clamp01(mic.level / max), r.height), bar);
        GUI.DrawTexture(new Rect(r.x + r.width * (mic.threshold / max) - 1, r.y - 2, 2, r.height + 4), Texture2D.whiteTexture);
    }

    void OnGUI()
    {
        if (player == null || !visible) return;
        if (box == null)
        {
            box = new GUIStyle(GUI.skin.box) { alignment = TextAnchor.UpperLeft, fontSize = 14 };
            label = new GUIStyle(GUI.skin.label) { fontSize = 13, wordWrap = true };
            small = new GUIStyle(label) { fontSize = 11 };
        }

        const float w = 330f;
        float h = player.IsRunning ? 345f : 245f;
        GUILayout.BeginArea(new Rect(Screen.width - w - 10, 10, w, h), "Operator   (O hides)", box);
        GUILayout.Space(18);

        bool running = player.IsRunning;
        GUI.enabled = !running;
        GUILayout.Label("Kit: " + Modes[(int)player.Mode], label);
        player.Mode = (KitMode)GUILayout.Toolbar((int)player.Mode, Modes);
        GUI.enabled = !running && player.Mode != KitMode.Off;
        GUILayout.Label("Go-ahead: " + (player.Mode == KitMode.Off ? "-" : Policies[(int)player.Policy]), label);
        player.Policy = (GoAheadPolicy)GUILayout.Toolbar((int)player.Policy, Policies);
        GUI.enabled = true;

        MicRow();
        GUILayout.Space(4);
        if (GUILayout.Button(running ? "Stop meeting" : "Start meeting")) { if (running) player.StopMeeting(); else player.StartMeeting(); }

        if (running)
        {
            string speaking = player.IsColleagueSpeaking ? player.script.NameOf(player.CurrentSpeaker)
                            : player.InAlexSlot ? "participant's turn" : "-";
            GUILayout.Label(player.MeetingTime.ToString("0") + " s   " + player.CurrentScene, label);
            GUILayout.Label("Speaking: " + speaking +
                            (player.CurrentPauseLabel.Length > 0 ? "   Pause: " + player.CurrentPauseLabel : ""), label);
            if (player.KitState.Length > 0) GUILayout.Label("Kit: " + player.KitState, label);

            if (player.Mode == KitMode.WizardOfOz)
            {
                GUI.enabled = player.CanOperatorBid;
                if (GUILayout.Button("Kit bids now  (K)")) player.RequestBid();
                GUI.enabled = true;
            }

            GUI.enabled = player.BidOpen;
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Accept")) player.Respond(ColleaguePlayer.Answer.Accept, "operator");
            if (GUILayout.Button("Waive")) player.Respond(ColleaguePlayer.Answer.Waive, "operator");
            if (GUILayout.Button("Colleague go-ahead")) player.Respond(ColleaguePlayer.Answer.Colleague, "operator");
            GUILayout.EndHorizontal();
            GUI.enabled = player.agent != null && player.agent.IsTalking;
            if (GUILayout.Button("Stop Kit")) player.StopKit("operator");
            GUI.enabled = true;
        }
        else if (!string.IsNullOrEmpty(player.LogPath))
        {
            GUILayout.Label("Last log:", small);
            GUILayout.Label(player.LogPath, small);
        }
        GUILayout.EndArea();
    }
}
