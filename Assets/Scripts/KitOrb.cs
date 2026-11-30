// Kit's body: a small glowing orb. It breathes softly when idle, pulses once with the
// pre-speech cue, and glows brighter while Kit speaks. Sits on the Agent object next to AgentVoice.

using UnityEngine;

public class KitOrb : MonoBehaviour
{
    public AgentVoice agent;
    public Renderer orb;
    public Light glow;
    public Color color = new Color(0.55f, 0.8f, 1f);
    public float idleIntensity = 0.6f;
    public float speakingIntensity = 2.5f;
    public float pulseIntensity = 4f;
    public float lightRange = 0.8f;

    Material mat;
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
        float breathe = speaking ? 0f : Mathf.Sin(Time.time * 1.2f) * 0.15f * idleIntensity;
        float target = (speaking ? speakingIntensity : idleIntensity) + breathe;
        level = Mathf.Lerp(level, target, 1f - Mathf.Exp(-6f * Time.deltaTime));
        pulse = Mathf.MoveTowards(pulse, 0f, Time.deltaTime * 2.5f);
        float value = level + pulse * pulseIntensity;

        if (mat != null)
        {
            mat.SetColor("_EmissionColor", color * value);
            mat.SetColor("_BaseColor", Color.Lerp(Color.white, color, 0.5f));
        }
        if (glow != null) glow.intensity = value * 0.4f;
    }
}
