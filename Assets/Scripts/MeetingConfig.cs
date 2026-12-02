// All the numbers you tune for the meeting, in one asset: Assets/MeetingRoom/MeetingConfig.asset.
// The room builder reads it, so values set here survive every rebuild. Saving a change here
// rebuilds the meeting scene automatically (see MeetingAutoSync).
// Values you tweak on components during Play are lost when Play stops: copy them here.

using UnityEngine;

public class MeetingConfig : ScriptableObject
{
    public const string AssetPath = "Assets/MeetingRoom/MeetingConfig.asset";

    [Header("Kit")]
    [Tooltip("On: Kit is the Bluetooth speaker on the table (centre of the circle). Off: a glowing orb by the wall screen (outside the circle).")]
    public bool kitOnTableSpeaker = true;
    [Tooltip("Speaker height in metres.")]
    public float speakerHeight = 0.10f;

    [Header("Room")]
    public float ceilingHeight = 2.8f;

    [Header("Seating (everyone)")]
    [Tooltip("Cushion top as a fraction of the chair's height.")]
    public float seatHeightRatio = 0.47f / 0.82f;
    [Tooltip("Hips above the cushion top, in metres. Raise if people sink into the chairs.")]
    public float hipsAboveSeat = 0.09f;
    [Tooltip("Hips forward from the chair's centre, towards the table, in metres.")]
    public float seatForward = 0.04f;

    [Header("Your body (Alex)")]
    public Vector3 leftHandRotationOffset = new Vector3(0f, 0f, 90f);
    public Vector3 rightHandRotationOffset = new Vector3(0f, 0f, -90f);
    public Vector3 handPositionOffset = new Vector3(0f, -0.02f, -0.07f);
    public Vector3 eyeOffset = new Vector3(0f, 0.08f, 0.09f);
    public bool hideControllerModels = true;
    [Tooltip("Show your own seated body. Off: only the controllers show (the body cannot follow your torso).")]
    public bool showSelfBody = false;

    [Header("Microphone")]
    [Tooltip("Loudness that counts as you speaking. Watch Level on VoicePipeline > Mic Monitor during Play.")]
    public float micThreshold = 0.02f;
    public float othersSpeakingFactor = 2.5f;

    [Header("Kit behaviour (the operator panel can change mode and go-ahead before each run)")]
    [Tooltip("Auto: Kit bids by itself after silence. WizardOfOz: the operator makes Kit bid. Off: no Kit (comparison condition).")]
    public KitMode kitMode = KitMode.Auto;
    [Tooltip("ParticipantOnly: Kit speaks only if the participant accepts. ParticipantThenColleague: if the participant does not answer in time, a colleague says 'Go ahead, Kit'.")]
    public GoAheadPolicy goAhead = GoAheadPolicy.ParticipantThenColleague;
    [Tooltip("Silence from everyone, in seconds, before Kit bids at a blindspot or stall moment (Auto).")]
    public float silenceBeforeBid = 3f;
    [Tooltip("ParticipantThenColleague: seconds the participant has to accept or waive before a colleague gives the go-ahead.")]
    public float colleagueGoAheadAfter = 1.2f;
    [Tooltip("ParticipantOnly: if the participant neither accepts nor waives within this time, Kit yields (a safety limit).")]
    public float maxBidWait = 10f;
    [Tooltip("Kit stops when the participant talks over it for this many seconds.")]
    public float bargeInYield = 0.4f;

    [Header("Meeting")]
    public float startDelay = 2f;
    public float endOfTurnSilence = 1.6f;
    public float replyGap = 0.6f;
    public float bidToGoAhead = 0.6f;
    public float gapAfterAgent = 0.8f;
}

public enum KitMode { Auto, WizardOfOz, Off }
public enum GoAheadPolicy { ParticipantOnly, ParticipantThenColleague }
