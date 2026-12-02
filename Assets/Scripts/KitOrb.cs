// Kit's status light. Sits on the Agent object next to AgentVoice.
//   Blue, breathing   idle
//   Blue, one pulse   the cue before Kit speaks (a bid)
//   Blue, bright      Kit is speaking
//   Red               Kit is listening to you (left trigger held, push-to-talk)
//   Amber, pulsing    Kit is thinking (working on its answer)

using UnityEngine;

public class KitOrb : MonoBehaviour
{
    public AgentVoice agent;
    public Renderer orb;
    public Light glow;
    public Color color = new Color(0.55f, 0.8f, 1f);
    public Color listeningColor = new Color(1f, 0.15f, 0.1f);
    public Color thinkingColor = new Color(1f, 0.62f, 0.1f);
    public PushToTalk pushToTalk;
    public float idleIntensity = 0.6f;
    public float speakingIntensity = 2.5f;
    public float pulseIntensity = 4f;
    public float lightRange = 0.8f;

    Material mat;
    Color current;
    float level, pulse;
    bool speaking;

    void Awake()
    {
        if (orb != null)
        {
            mat = orb.material;   // own copy, so the glow does not change other objects
            mat.EnableKeyword("_EMISSION");
        }
        if (glow != null) { glow.color = color; glow.range = lightRange; }
        level = idleIntensity;
        current = color;
        if (pushToTalk == null) pushToTalk = FindAnyObjectByType<PushToTalk>();
    }

    void OnEnable()
    {
        if (agent == null) return;
        agent.OnCue += Cue;
        agent.OnSpeechStart += SpeechStart;
        agent.OnSpeechEnd += SpeechEnd;
    }

    void OnDisable()
    {
        if (agent == null) return;
        agent.OnCue -= Cue;
        agent.OnSpeechStart -= SpeechStart;
        agent.OnSpeechEnd -= SpeechEnd;
    }

    // Off condition: Kit is not in the meeting, so the speaker shows no light.
    public void SetPresent(bool present)
    {
        enabled = present;
        if (present) return;
        if (mat != null) mat.SetColor("_EmissionColor", Color.black);
        if (glow != null) glow.intensity = 0f;
    }

    void Cue() => pulse = 1f;
    void SpeechStart() => speaking = true;
    void SpeechEnd() => speaking = false;

    void Update()
    {
        bool listening = pushToTalk != null && pushToTalk.enabled && pushToTalk.IsListening;
        bool thinking = pushToTalk != null && pushToTalk.enabled && pushToTalk.IsThinking;
        Color want = listening ? listeningColor : thinking ? thinkingColor : color;
        current = Color.Lerp(current, want, 1f - Mathf.Exp(-12f * Time.deltaTime));

        float breathe = speaking || listening ? 0f
                      : Mathf.Sin(Time.time * (thinking ? 6f : 1.2f)) * (thinking ? 0.35f : 0.15f) * idleIntensity;
        float target = (speaking ? speakingIntensity : listening ? speakingIntensity * 0.8f : idleIntensity * (thinking ? 1.5f : 1f)) + breathe;
        level = Mathf.Lerp(level, target, 1f - Mathf.Exp(-6f * Time.deltaTime));
        pulse = Mathf.MoveTowards(pulse, 0f, Time.deltaTime * 2.5f);
        float value = level + pulse * pulseIntensity;

        if (mat != null)
        {
            mat.SetColor("_EmissionColor", current * value);
            mat.SetColor("_BaseColor", Color.Lerp(Color.white, current, 0.5f));
        }
        if (glow != null) { glow.color = current; glow.intensity = value * 0.4f; }
    }
}
