// Your own body in the meeting. Sits on the avatar in Seat_1, next to its Animator.
//   - The body stays seated (Sitting Idle from the Animator).
//   - Hands follow the controllers (humanoid IK); the head turns with the headset.
//   - Your head is hidden from your own view, so you do not see the inside of it.
//   - About a second after Play starts, the XR Origin is shifted so your eyes sit in the avatar's head.
//     Press C, or click the right thumbstick, to line up again after you move in your chair.
// Hand offsets differ per model: tune them in the Inspector during Play, then copy them back.
// showBody off (MeetingConfig.showSelfBody): the body is not drawn and the controllers show instead.
// The view still lines up at the avatar's seated eye height.

using UnityEngine;
using UnityEngine.XR;

[RequireComponent(typeof(Animator))]
public class SelfAvatar : MonoBehaviour
{
    public Transform hmd;
    public Transform xrOrigin;
    public Transform leftController;
    public Transform rightController;

    [Header("Hands")]
    [Range(0f, 1f)] public float handWeight = 1f;
    [Tooltip("Rotation from the controller to the hand, in degrees.")]
    public Vector3 leftRotationOffset = new Vector3(0f, 0f, 90f);
    public Vector3 rightRotationOffset = new Vector3(0f, 0f, -90f);
    [Tooltip("Where the wrist sits relative to the controller, in the controller's space (metres).")]
    public Vector3 handPositionOffset = new Vector3(0f, -0.02f, -0.07f);

    [Header("Head and view")]
    public bool hideHead = true;
    [Tooltip("From the head bone to the eyes, in the avatar's space (metres).")]
    public Vector3 eyeOffset = new Vector3(0f, 0.08f, 0.09f);
    public float calibrateDelay = 1f;

    [Tooltip("Draw the body. Off: only the controllers show.")]
    public bool showBody = true;

    [Header("Controllers")]
    [Tooltip("Hide the controller models so they do not poke through your hands. Pointer rays stay.")]
    public bool hideControllerModels = true;

    Animator anim;
    Transform headBone;
    Vector3 headScale = Vector3.one;
    bool wasPressed;

    void Start()
    {
        anim = GetComponent<Animator>();
        headBone = anim.GetBoneTransform(HumanBodyBones.Head);
        if (headBone != null) headScale = headBone.localScale;
        if (hmd == null && Camera.main != null) hmd = Camera.main.transform;
        if (!showBody)
        {
            foreach (var r in GetComponentsInChildren<Renderer>(true)) r.enabled = false;
            hideControllerModels = false;
            handWeight = 0f;
        }
        Invoke(nameof(Calibrate), calibrateDelay);
    }

    float nextHide;

    void Update()
    {
        // Controller models can appear a moment after Play starts, so check twice a second.
        if (hideControllerModels && Time.time > nextHide)
        {
            HideModels(leftController);
            HideModels(rightController);
            nextHide = Time.time + 0.5f;
        }

        bool pressed = CalibratePressed();
        if (pressed && !wasPressed) Calibrate();
        wasPressed = pressed;
    }

    // Moves the XR Origin so the headset sits at the avatar's eyes. The body stays in the chair.
    public void Calibrate()
    {
        if (hmd == null || xrOrigin == null || headBone == null) return;
        Vector3 eyes = headBone.position + transform.rotation * eyeOffset;
        xrOrigin.position += eyes - hmd.position;
        Debug.Log("[SelfAvatar] View lined up with the avatar's eyes.");
    }

    void OnAnimatorIK(int layerIndex)
    {
        if (layerIndex != 0) return;
        Hand(AvatarIKGoal.LeftHand, leftController, leftRotationOffset);
        Hand(AvatarIKGoal.RightHand, rightController, rightRotationOffset);
        if (hmd != null)
        {
            anim.SetLookAtWeight(1f, 0.25f, 1f, 0f, 0.6f);
            anim.SetLookAtPosition(hmd.position + hmd.forward * 2f);
        }
    }

    void Hand(AvatarIKGoal goal, Transform controller, Vector3 rotationOffset)
    {
        float w = controller != null && controller.gameObject.activeInHierarchy ? handWeight : 0f;
        anim.SetIKPositionWeight(goal, w);
        anim.SetIKRotationWeight(goal, w);
        if (w <= 0f) return;
        anim.SetIKPosition(goal, controller.TransformPoint(handPositionOffset));
        anim.SetIKRotation(goal, controller.rotation * Quaternion.Euler(rotationOffset));
    }

    void LateUpdate()
    {
        if (headBone != null && showBody) headBone.localScale = hideHead ? Vector3.one * 0.001f : headScale;
    }

    static void HideModels(Transform controller)
    {
        if (controller == null) return;
        foreach (var r in controller.GetComponentsInChildren<Renderer>(true))
            if (!(r is LineRenderer) && !(r is TrailRenderer) && r.enabled) r.enabled = false;
    }

    static bool CalibratePressed()
    {
        var right = InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if (right.isValid && right.TryGetFeatureValue(UnityEngine.XR.CommonUsages.primary2DAxisClick, out bool click) && click)
            return true;
#if ENABLE_INPUT_SYSTEM
        var kb = UnityEngine.InputSystem.Keyboard.current;
        if (kb != null && kb.cKey.isPressed) return true;
#else
        if (Input.GetKey(KeyCode.C)) return true;
#endif
        return false;
    }
}
