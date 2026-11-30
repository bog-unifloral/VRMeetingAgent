// Shows a character in a pose (Sitting Idle) while you edit, so the Scene view looks like Play.
// It only works in the editor outside Play; in Play the Animator takes over. Added by the room builder.

using UnityEngine;
#if UNITY_EDITOR
using UnityEngine.Animations;
using UnityEngine.Playables;
#endif

[ExecuteAlways]
[RequireComponent(typeof(Animator))]
public class EditModePose : MonoBehaviour
{
    public AnimationClip clip;

#if UNITY_EDITOR
    PlayableGraph graph;

    void OnEnable()
    {
        if (Application.isPlaying) return;
        UnityEditor.EditorApplication.delayCall += Apply;
    }

    void OnDisable()
    {
        if (graph.IsValid()) graph.Destroy();   // puts the default pose back
    }

    void Apply()
    {
        if (this == null || Application.isPlaying || !isActiveAndEnabled) return;
        if (graph.IsValid()) graph.Destroy();
        var t = transform;
        Vector3 pos = t.localPosition;
        Quaternion rot = t.localRotation;

        var anim = GetComponent<Animator>();
        if (anim.runtimeAnimatorController != null)
        {
            // Step the Animator once: its default state is Sitting Idle.
            anim.Rebind();
            anim.Update(0f);
        }
        else
        {
            graph = PlayableGraph.Create("EditModePose");
            var output = AnimationPlayableOutput.Create(graph, "pose", anim);
            var playable = AnimationClipPlayable.Create(graph, clip);
            playable.SetApplyFootIK(false);
            output.SetSourcePlayable(playable);
            graph.Evaluate(0f);
        }

        t.localPosition = pos;
        t.localRotation = rot;
    }
#endif
}
