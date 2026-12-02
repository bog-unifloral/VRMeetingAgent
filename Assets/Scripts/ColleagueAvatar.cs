// Brings a seated colleague to life. Sits on the avatar root, next to its Animator.
//   - Talking: switches the body to the "Sitting Talking" animation while this colleague's voice plays.
//   - Mouth:   opens the jaw bone with the loudness of the voice.
//   - Gaze:    turns the head to whoever is speaking (the other colleague, Kit, or you),
//              and between you and the other colleague while speaking.
//   - Nods:    sometimes nods when someone else finishes a line.
//   - Variety: each colleague starts the idle animation at a random point and runs it at a slightly
//              different speed, looks at you when you speak, and glances at the other colleague now and then.
// Tune the numbers in the Inspector during Play mode, then copy them back (Play mode changes are not saved).

using UnityEngine;

[RequireComponent(typeof(Animator))]
public class ColleagueAvatar : MonoBehaviour
{
    [Tooltip("The speaker letter in meeting_script.txt: A or B.")]
    public string speakerId = "A";
    public AudioSource voice;
    public ColleaguePlayer meeting;
    public AgentVoice agent;
    public Transform otherColleagueHead;
    public Transform kit;

    [Header("Mouth")]
    [Tooltip("How far the jaw opens at full loudness, in degrees.")]
    public float jawMaxAngle = 14f;
    [Tooltip("Axis the jaw turns around, in the jaw bone's own space. Try X, Y or Z if the mouth moves sideways.")]
    public Vector3 jawAxis = Vector3.forward;
    public float jawGain = 10f;
    [Tooltip("The jaw's closed rotation, read from the original model by the room builder.")]
    public Quaternion jawClosed = Quaternion.identity;
    public bool hasJawClosed;
    [Range(0.01f, 0.5f)] public float jawSmoothing = 0.07f;

    [Header("Gaze")]
    [Range(0f, 1f)] public float lookWeight = 0.85f;
    [Range(0f, 1f)] public float headWeight = 0.9f;
    [Range(0f, 1f)] public float bodyWeight = 0.15f;
    public float gazeSpeed = 5f;
    [Tooltip("While speaking, how often the gaze moves between you and the other colleague, in seconds.")]
    public Vector2 speakingGlance = new Vector2(1.5f, 3.5f);

    [Tooltip("When nobody speaks: seconds between glances at the other colleague, and how long a glance lasts.")]
    public Vector2 idleGlanceEvery = new Vector2(3f, 8f);
    public float idleGlanceLength = 1.2f;

    [Header("Reactions")]
    [Range(0f, 1f)] public float nodChance = 0.35f;
    [Tooltip("Animation speed is picked at random in this range, so the two colleagues do not move in step.")]
    public Vector2 animSpeed = new Vector2(0.9f, 1.1f);

    static readonly int TalkingId = Animator.StringToHash("Talking");
    static readonly int NodId = Animator.StringToHash("Nod");

    Animator anim;
    Transform jaw;
    Quaternion jawRest;
    float jawOpen;
    readonly float[] samples = new float[256];
    Transform user;
    Vector3 lookPos;
    bool lookAtUserWhileSpeaking = true;
    float nextGlance;
    float nextIdleGlance, idleGlanceUntil;

    void Awake()
    {
        anim = GetComponent<Animator>();
        jaw = FindJaw(anim, transform);
        if (jaw != null) jawRest = hasJawClosed ? jawClosed : jaw.localRotation;
        else Debug.LogWarning("[ColleagueAvatar] " + name + ": no jaw bone found, the mouth will not move.");
    }

    void OnEnable()
    {
        if (meeting != null) meeting.OnLineEnd += LineEnded;
        if (agent != null) agent.OnSpeechEnd += AgentEnded;
    }

    void OnDisable()
    {
        if (meeting != null) meeting.OnLineEnd -= LineEnded;
        if (agent != null) agent.OnSpeechEnd -= AgentEnded;
    }

    void Start()
    {
        if (Camera.main != null) user = Camera.main.transform;
        lookPos = Target();
        nextIdleGlance = Time.time + Random.Range(idleGlanceEvery.x, idleGlanceEvery.y);
        StartCoroutine(Desync());
    }

    System.Collections.IEnumerator Desync()
    {
        yield return null;   // the Animator has its first state after one frame
        anim.speed = Random.Range(animSpeed.x, animSpeed.y);
        anim.Play(anim.GetCurrentAnimatorStateInfo(0).fullPathHash, 0, Random.value);
    }

    void Update()
    {
        bool talking = voice != null && voice.isPlaying;
        anim.SetBool(TalkingId, talking);

        if (talking && Time.time > nextGlance)
        {
            lookAtUserWhileSpeaking = !lookAtUserWhileSpeaking || otherColleagueHead == null;
            nextGlance = Time.time + Random.Range(speakingGlance.x, speakingGlance.y);
        }
        lookPos = Vector3.Lerp(lookPos, Target(), 1f - Mathf.Exp(-gazeSpeed * Time.deltaTime));
    }

    Vector3 Target()
    {
        Vector3 userPos = user != null ? user.position : transform.position + transform.forward * 2f + Vector3.up * 1.2f;
        bool talking = voice != null && voice.isPlaying;

        if (talking)
            return lookAtUserWhileSpeaking || otherColleagueHead == null ? userPos : otherColleagueHead.position;
        if (meeting != null && meeting.mic != null && meeting.mic.IsSpeaking)
            return userPos;   // you are talking: look at you
        if (meeting != null && meeting.IsColleagueSpeaking && meeting.CurrentSpeaker != speakerId && otherColleagueHead != null)
            return otherColleagueHead.position;
        if (agent != null && agent.IsSpeaking && kit != null)
            return kit.position;
        // Nobody speaks: mostly look at you, now and then glance at the other colleague.
        if (otherColleagueHead != null)
        {
            if (Time.time > nextIdleGlance)
            {
                idleGlanceUntil = Time.time + idleGlanceLength;
                nextIdleGlance = Time.time + Random.Range(idleGlanceEvery.x, idleGlanceEvery.y);
            }
            if (Time.time < idleGlanceUntil) return otherColleagueHead.position;
        }
        return userPos;
    }

    void OnAnimatorIK(int layerIndex)
    {
        if (layerIndex != 0) return;
        anim.SetLookAtWeight(lookWeight, bodyWeight, headWeight, 0.6f, 0.5f);
        anim.SetLookAtPosition(lookPos);
    }

    void LateUpdate()
    {
        if (jaw == null) return;
        float target = 0f;
        if (voice != null && voice.isPlaying)
        {
            voice.GetOutputData(samples, 0);
            float sum = 0f;
            for (int i = 0; i < samples.Length; i++) sum += samples[i] * samples[i];
            target = Mathf.Clamp01(Mathf.Sqrt(sum / samples.Length) * jawGain);
        }
        jawOpen = Mathf.Lerp(jawOpen, target, 1f - Mathf.Exp(-Time.deltaTime / jawSmoothing));
        jaw.localRotation = jawRest * Quaternion.AngleAxis(jawOpen * jawMaxAngle, jawAxis);
    }

    void LineEnded(int index, string speaker)
    {
        if (speaker != speakerId && Random.value < nodChance) anim.SetTrigger(NodId);
    }

    void AgentEnded()
    {
        if (Random.value < nodChance) anim.SetTrigger(NodId);
    }

    // The humanoid jaw if mapped, else a bone whose name ends in "jaw" (Renderpeople: ..._jaw).
    public static Transform FindJaw(Animator anim, Transform root)
    {
        var j = anim != null && anim.isHuman ? anim.GetBoneTransform(HumanBodyBones.Jaw) : null;
        if (j != null) return j;
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
            if (t.name.ToLowerInvariant().EndsWith("jaw")) return t;
        return null;
    }
}
