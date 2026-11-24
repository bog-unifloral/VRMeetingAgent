// Plays a short tone from each speaker in turn, so you can check in the headset
// that sound comes from the right place: Colleague_A (low), Colleague_B (middle), Agent (high).
// Turn it off by unticking "Run On Start" on the AudioTest object.

using System.Collections;
using UnityEngine;

public class SpatialAudioTest : MonoBehaviour
{
    public bool runOnStart = true;
    public AudioSource[] speakers;
    public float[] pitchesHz = { 330f, 440f, 660f };
    public float gapSeconds = 1.5f;

    IEnumerator Start()
    {
        if (!runOnStart || speakers == null || speakers.Length == 0) yield break;
        yield return new WaitForSeconds(2f);

        var clips = new AudioClip[speakers.Length];
        for (int i = 0; i < speakers.Length; i++)
            clips[i] = MakeTone(pitchesHz[i % pitchesHz.Length], 0.5f);

        while (true)
        {
            for (int i = 0; i < speakers.Length; i++)
            {
                var s = speakers[i];
                if (s == null) continue;
                string label = s.transform.parent != null ? s.transform.parent.name : s.name;
                Debug.Log("[AudioTest] Tone from " + label);
                s.PlayOneShot(clips[i]);
                yield return new WaitForSeconds(gapSeconds);
            }
            yield return new WaitForSeconds(gapSeconds);
        }
    }

    static AudioClip MakeTone(float hz, float seconds)
    {
        const int rate = 44100;
        int n = (int)(rate * seconds);
        var data = new float[n];
        for (int i = 0; i < n; i++)
        {
            float t = (float)i / rate;
            float fade = Mathf.Min(1f, t * 20f) * Mathf.Min(1f, (seconds - t) * 20f); // avoid clicks
            data[i] = Mathf.Sin(2f * Mathf.PI * hz * t) * 0.4f * fade;
        }
        var clip = AudioClip.Create("Tone_" + hz, n, 1, rate, false);
        clip.SetData(data, 0);
        return clip;
    }
}
