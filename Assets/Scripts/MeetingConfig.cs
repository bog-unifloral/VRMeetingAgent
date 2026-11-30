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

    [Header("Microphone")]
    [Tooltip("Loudness that counts as you speaking. Watch Level on VoicePipeline > Mic Monitor during Play.")]
    public float micThreshold = 0.02f;
    public float othersSpeakingFactor = 2.5f;

    [Header("Meeting")]
    public float startDelay = 2f;
    public float endOfTurnSilence = 0.9f;
    public float replyGap = 0.6f;
    public float bidToGoAhead = 0.6f;
    public float gapAfterAgent = 0.8f;

    [Header("Editor")]
    [Tooltip("Rebuild the meeting scene automatically when the builder, this config or a model changes.")]
    public bool autoBuild = true;
    [Tooltip("Generate the meeting voices automatically when meeting_script.txt changes (needs Speaches running).")]
    public bool autoGenerateLines = true;
    [Tooltip("Pressing Play always starts OfficeMeeting, whichever scene is open.")]
    public bool playOfficeMeetingOnPlay = true;
}
