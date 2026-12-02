// Builds the office meeting scene, Assets/Scenes/OfficeMeeting.unity.
// Runs automatically (MeetingAutoSync) when this file, MeetingConfig.asset or a model changes. The scene is generated: change the config or this
// builder, not the scene, because the next build replaces it. VR Meeting > Sync Now forces a build. It contains:
//   - the trimmed office (office_meeting.fbx): table at the origin, chairs Seat_1..3 at 120 degrees
//   - you (XR Origin) in Seat_1
//   - Maya (Renderpeople Sophia) in Seat_2 and Jordan (Renderpeople Nathan) in Seat_3, seated, with
//     an Animator (sitting idle / talking / pointing / disbelief, plus a head-only nod layer),
//     a spatial voice on the head, and ColleagueAvatar (talking, jaw, gaze, nods)
//   - Kit: the speaker on the table (or an orb by the wall screen), with AgentVoice and KitOrb
//   - you (Manuel) in Seat_1 with SelfAvatar; a ceiling, lights and a floor collider
//   - VoicePipeline (push-to-talk) and Meeting (ColleaguePlayer) wired to all of the above
// Speaker letters in meeting_script.txt: A = Jordan (male voice), B = Maya (female voice).
// The old primitive room (VR Meeting > Build Meeting Room) is left as it is.

using System.Collections.Generic;
using System.Linq;
using UnityEditor;
using UnityEditor.Animations;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

public static class OfficeRoomBuilder
{
    const string ScenePath = "Assets/Scenes/OfficeMeeting.unity";
    const string OfficePath = "Assets/assets for build/office/office_meeting.fbx";
    const string MayaPath = "Assets/assets for build/35-rp_sophia_animated_003_idling_fbx/rp_sophia_animated_003_idling.fbx";
    const string JordanPath = "Assets/assets for build/55-rp_nathan_animated_003_walking_fbx/rp_nathan_animated_003_walking.fbx";
    const string SelfPath = "Assets/assets for build/22-rp_manuel_animated_001_dancing_fbx/rp_manuel_animated_001_dancing.fbx";
    const string MixamoFolder = "Assets/assets for build/mixamo/";
    const string XROriginPrefabPath = "Assets/VRTemplateAssets/Prefabs/Setup/Complete XR Origin Set Up Variant.prefab";
    const string GeneratedFolder = "Assets/MeetingRoom/Generated";
    const string ControllerPath = GeneratedFolder + "/Colleague.controller";
    const string HeadMaskPath = GeneratedFolder + "/HeadOnly.mask";
    const string OrbMaterialPath = GeneratedFolder + "/KitOrb.mat";
    const string SpeakerPath = "Assets/assets for build/bluetooth_speaker.glb";
    const string PlasterPath = "Assets/MeetingRoom/Generated/Materials/WallPlaster.mat";

    public const string SceneAssetPath = ScenePath;
    static MeetingConfig cfg;

    // The config asset; created with default values the first time.
    public static MeetingConfig Config()
    {
        var c = AssetDatabase.LoadAssetAtPath<MeetingConfig>(MeetingConfig.AssetPath);
        if (c != null) return c;
        EnsureFolder("Assets/MeetingRoom");
        c = ScriptableObject.CreateInstance<MeetingConfig>();
        AssetDatabase.CreateAsset(c, MeetingConfig.AssetPath);
        AssetDatabase.SaveAssets();
        return c;
    }

    // Every file the scene is built from. MeetingAutoSync rebuilds when any of them changes.
    public static string[] Inputs => new[]
    {
        "Assets/Editor/OfficeRoomBuilder.cs", MeetingConfig.AssetPath, OfficePath, MayaPath, JordanPath, SelfPath,
        SpeakerPath, XROriginPrefabPath, MeetingScriptTools.AssetPath,
        MixamoFolder + "X Bot@Sitting Idle.fbx", MixamoFolder + "X Bot@Sitting Talking.fbx",
        MixamoFolder + "X Bot@Sitting And Pointing.fbx", MixamoFolder + "X Bot@Sitting Disbelief.fbx",
        MixamoFolder + "X Bot@Thoughtful Head Nod.fbx",
    };

    // Builds the scene in the background: it opens as an extra scene, is saved, and is closed again,
    // so the scene you are editing is not touched. If OfficeMeeting itself is open, it is replaced
    // (unsaved edits in it are dropped, because it is generated). Returns false if it could not build.
    public static bool Build()
    {
        cfg = Config();
        foreach (var path in OpenScenePaths())
            if (path.Length == 0)
            {
                Debug.LogWarning("[OfficeBuilder] An unsaved, untitled scene is open. Save or close it and the meeting room will build.");
                return false;
            }

        var office = AssetDatabase.LoadAssetAtPath<GameObject>(OfficePath);
        var mayaModel = AssetDatabase.LoadAssetAtPath<GameObject>(MayaPath);
        var jordanModel = AssetDatabase.LoadAssetAtPath<GameObject>(JordanPath);
        if (office == null || mayaModel == null || jordanModel == null)
        {
            Debug.LogError("[OfficeBuilder] Missing asset. Expected:\n" + OfficePath + "\n" + MayaPath + "\n" + JordanPath);
            return false;
        }
        var controller = BuildController();
        if (controller == null) return false;

        var previousActive = UnityEngine.SceneManagement.SceneManager.GetActiveScene();
        var oldScene = UnityEngine.SceneManagement.SceneManager.GetSceneByPath(ScenePath);
        bool wasOpen = oldScene.IsValid() && oldScene.isLoaded;
        bool wasActive = wasOpen && previousActive == oldScene;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Additive);
        UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
        bool ok = false;
        try
        {
            ok = Populate(controller, office, mayaModel, jordanModel);
        }
        finally
        {
            if (ok)
            {
                if (wasOpen) EditorSceneManager.CloseScene(oldScene, true);
                EnsureFolder("Assets/Scenes");
                EditorSceneManager.SaveScene(scene, ScenePath);
            }
            if (!ok || !wasOpen)
            {
                if (previousActive.IsValid() && previousActive.isLoaded && previousActive != scene)
                    UnityEngine.SceneManagement.SceneManager.SetActiveScene(previousActive);
                EditorSceneManager.CloseScene(scene, true);
            }
            else if (wasActive) UnityEngine.SceneManagement.SceneManager.SetActiveScene(scene);
        }
        if (!ok) return false;

        var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        buildScenes.RemoveAll(sc => sc.path == ScenePath);
        buildScenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = buildScenes.ToArray();
        Debug.Log("[OfficeBuilder] Built " + ScenePath + " from the current config and models.");
        return true;
    }

    static IEnumerable<string> OpenScenePaths()
    {
        for (int i = 0; i < UnityEngine.SceneManagement.SceneManager.sceneCount; i++)
            yield return UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path;
    }

    // Fills the active (new) scene. Returns false if something essential is missing.
    static bool Populate(AnimatorController controller, GameObject office, GameObject mayaModel, GameObject jordanModel)
    {
        // Office
        var room = (GameObject)PrefabUtility.InstantiatePrefab(office);
        room.name = "Office";
        var seats = new Transform[3];
        for (int i = 0; i < 3; i++)
        {
            seats[i] = FindDeep(room.transform, "Seat_" + (i + 1));
            if (seats[i] == null) { Debug.LogError("[OfficeBuilder] Seat_" + (i + 1) + " not found in the office model."); return false; }
        }
        Vector3 tableCentre = new Vector3(0f, 0f, 0f);
        var tableT = FindDeep(room.transform, "MeetingTable");
        if (tableT != null) tableCentre = new Vector3(tableT.position.x, 0f, tableT.position.z);

        var roomBounds = RoomBounds(room.transform, tableCentre);
        AddCeiling(roomBounds);
        AddLighting(tableCentre, roomBounds);
        var floor = new GameObject("Floor Collider").AddComponent<BoxCollider>();
        floor.size = new Vector3(roomBounds.size.x + 2f, 0.1f, roomBounds.size.z + 2f);
        floor.transform.position = new Vector3(roomBounds.center.x, -0.05f, roomBounds.center.z);

        // Kit: orb at the edge of the wall screen (or above the table if the screen is not found)
        var screen = FindDeep(room.transform, "Cube.011") ?? FindDeep(room.transform, "Cube_011");
        var agentGo = new GameObject("Agent (Kit)");
        float orbSize = 0.12f;
        Vector3 orbOffset = Vector3.zero;
        if (cfg.kitOnTableSpeaker && PlaceSpeaker(agentGo, room.transform, tableT, tableCentre, out float speakerTop))
        {
            orbSize = 0.035f;                                   // small status light on top of the speaker
            orbOffset = Vector3.up * (speakerTop + orbSize * 0.3f);
        }
        else agentGo.transform.position = KitPosition(screen, tableCentre);
        var agentSource = AddSpatialSource(agentGo);
        var agentVoice = agentGo.AddComponent<AgentVoice>();
        BuildOrb(agentGo, agentVoice, orbSize, orbOffset);

        // You
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefabPath);
        GameObject origin = null;
        if (prefab != null)
        {
            origin = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            origin.transform.SetPositionAndRotation(seats[0].position, FaceTable(seats[0].position, tableCentre));
            // Seated study: no walking, turning or teleporting. This also removes the template's gravity,
            // which otherwise pulls you through the office (the model has no colliders).
            var locomotion = FindDeep(origin.transform, "Locomotion");
            if (locomotion != null) locomotion.gameObject.SetActive(false);
        }
        else Debug.LogWarning("[OfficeBuilder] XR Origin prefab not found at " + XROriginPrefabPath);

        // Colleagues
        var people = new GameObject("People").transform;
        var maya = Seat(mayaModel, "Maya", seats[1], tableCentre, people, controller);
        var jordan = Seat(jordanModel, "Jordan", seats[2], tableCentre, people, controller);
        if (maya == null || jordan == null) return false;
        SeatSelf(seats[0], tableCentre, people, controller, origin);

        // Voice pipeline (push-to-talk to Kit)
        var pipeline = new GameObject("VoicePipeline");
        var client = pipeline.AddComponent<OpenAIClient>();
        var micMonitor = pipeline.AddComponent<MicMonitor>();
        micMonitor.threshold = cfg.micThreshold;
        micMonitor.othersSpeakingFactor = cfg.othersSpeakingFactor;
        var ptt = pipeline.AddComponent<PushToTalk>();
        ptt.client = client;
        ptt.agent = agentVoice;
        ptt.mic = micMonitor;

        // Scripted meeting: A = Jordan, B = Maya
        var player = new GameObject("Meeting").AddComponent<ColleaguePlayer>();
        player.colleagueA = jordan.voice;
        player.colleagueB = maya.voice;
        player.agent = agentVoice;
        player.mic = micMonitor;
        player.script = AssetDatabase.LoadAssetAtPath<MeetingScript>(MeetingScriptTools.AssetPath);
        player.startDelay = cfg.startDelay;
        player.endOfTurnSilence = cfg.endOfTurnSilence;
        player.replyGap = cfg.replyGap;
        player.bidToGoAhead = cfg.bidToGoAhead;
        player.gapAfterAgent = cfg.gapAfterAgent;
        player.config = cfg;   // Kit mode, go-ahead and timings are read from here at the start of each run

        // Kanban board on the wall screen (filled from meeting_script.txt at the start of Play)
        var kanban = new GameObject("Kanban Board").AddComponent<KanbanBoard>();
        kanban.script = player.script;
        PlaceBoard(kanban, screen, tableCentre, seats[0].position, roomBounds);
        player.board = kanban;
        if (player.script == null) Debug.LogWarning("[OfficeBuilder] No meeting lines yet; they are added when they are generated.");

        Wire(maya, "B", player, agentVoice, jordan.head, agentGo.transform);
        Wire(jordan, "A", player, agentVoice, maya.head, agentGo.transform);

        return true;
    }

    // ---------- people ----------
    class Person { public ColleagueAvatar avatar; public AudioSource voice; public Transform head; }

    static Person Seat(GameObject model, string name, Transform seat, Vector3 tableCentre, Transform parent, AnimatorController controller)
    {
        var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
        go.name = name;
        go.transform.SetParent(parent, true);
        go.transform.SetPositionAndRotation(seat.position, FaceTable(seat.position, tableCentre));

        var anim = go.GetComponent<Animator>();
        if (anim == null) anim = go.AddComponent<Animator>();
        if (anim.avatar == null || !anim.avatar.isHuman)
        {
            Debug.LogError("[OfficeBuilder] " + name + " has no Humanoid avatar. Set Rig > Humanoid on " +
                           AssetDatabase.GetAssetPath(model) + " (VR Meeting > Apply Import Settings to Build Assets).");
            return null;
        }
        anim.runtimeAnimatorController = controller;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        var bounds = RendererBounds(go);
        if (bounds.size.y < 1.3f || bounds.size.y > 2.2f)
            Debug.LogWarning("[OfficeBuilder] " + name + " is " + bounds.size.y.ToString("0.00") +
                             " m tall in the bind pose. Check the model's Scale Factor in its import settings.");

        var head = anim.GetBoneTransform(HumanBodyBones.Head);
        var voiceGo = new GameObject("Voice");
        voiceGo.transform.SetParent(head != null ? head : go.transform, false);
        voiceGo.transform.localPosition = Vector3.zero;
        var voice = AddSpatialSource(voiceGo);

        var avatar = go.AddComponent<ColleagueAvatar>();
        avatar.voice = voice;
        // Closed jaw = the jaw's rotation in the original model (the clips have no jaw data).
        var modelJaw = ColleagueAvatar.FindJaw(model.GetComponent<Animator>(), model.transform);
        if (modelJaw != null) { avatar.jawClosed = modelJaw.localRotation; avatar.hasJawClosed = true; }
        FitToChair(go, anim, seat, tableCentre);   // last: adding objects or components resets the pose
        return new Person { avatar = avatar, voice = voice, head = head != null ? head : go.transform };
    }

    // Your own body (Manuel) in Seat_1: seated, hands on the controllers, head hidden from your view.
    static void SeatSelf(Transform seat, Vector3 tableCentre, Transform parent, AnimatorController controller, GameObject origin)
    {
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(SelfPath);
        if (model == null) { Debug.LogWarning("[OfficeBuilder] No body for you: not found " + SelfPath); return; }
        var go = (GameObject)PrefabUtility.InstantiatePrefab(model);
        go.name = "You (Alex)";
        go.transform.SetParent(parent, true);
        go.transform.SetPositionAndRotation(seat.position, FaceTable(seat.position, tableCentre));

        var anim = go.GetComponent<Animator>();
        if (anim == null) anim = go.AddComponent<Animator>();
        if (anim.avatar == null || !anim.avatar.isHuman)
        {
            Debug.LogError("[OfficeBuilder] Your body has no Humanoid avatar. Set Rig > Humanoid on " + SelfPath);
            Object.DestroyImmediate(go);
            return;
        }
        anim.runtimeAnimatorController = controller;
        anim.applyRootMotion = false;
        anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

        var self = go.AddComponent<SelfAvatar>();
        self.leftRotationOffset = cfg.leftHandRotationOffset;
        self.rightRotationOffset = cfg.rightHandRotationOffset;
        self.handPositionOffset = cfg.handPositionOffset;
        self.eyeOffset = cfg.eyeOffset;
        self.showBody = cfg.showSelfBody;
        self.hideControllerModels = cfg.hideControllerModels && cfg.showSelfBody;
        if (origin != null)
        {
            self.xrOrigin = origin.transform;
            var cam = origin.GetComponentInChildren<Camera>(true);
            if (cam != null) self.hmd = cam.transform;
            self.leftController = FindDeep(origin.transform, "Left Controller");
            self.rightController = FindDeep(origin.transform, "Right Controller");
        }
        EditorUtility.SetDirty(self);
        FitToChair(go, anim, seat, tableCentre);   // last: adding objects or components resets the pose
    }

    // Poses the avatar in Sitting Idle, measures where its hips are, and moves it so the hips
    // sit on this chair's seat (centre of the cushion, about 9 cm above the seat surface).
    static void FitToChair(GameObject go, Animator anim, Transform seat, Vector3 tableCentre)
    {
        var idle = Clip("Sitting Idle");
        var chair = RendererBounds(seat.gameObject);
        if (idle == null || chair.size == Vector3.zero) return;

        // Seat surface: the Bontempi chair is 0.82 m tall with the cushion top at about 0.47 m.
        float seatTop = chair.min.y + chair.size.y * cfg.seatHeightRatio;
        var toTable = Vector3.ProjectOnPlane(tableCentre - chair.center, Vector3.up).normalized;
        var seatCentre = new Vector3(chair.center.x, seatTop, chair.center.z) + toTable * cfg.seatForward;

        var rot = go.transform.rotation;
        var pos = go.transform.position;

        // Evaluate Sitting Idle once on this avatar. The pose stays on the bones, so the Scene view shows
        // people sitting (Play animates from here), and we can measure where the hips end up.
        var hips = anim.GetBoneTransform(HumanBodyBones.Hips);
        if (hips == null) return;
        var bones = go.GetComponentsInChildren<Transform>(true).Where(t => t != go.transform).ToArray();
        var pose = new (Vector3 p, Quaternion r)[bones.Length];
        Vector3 hipsLocal;
        var graph = PlayableGraph.Create("SeatPose");
        try
        {
            var output = AnimationPlayableOutput.Create(graph, "pose", anim);
            var clipPlayable = AnimationClipPlayable.Create(graph, idle);
            clipPlayable.SetApplyFootIK(false);
            output.SetSourcePlayable(clipPlayable);
            graph.Evaluate(0f);
            go.transform.SetPositionAndRotation(pos, rot);
            hipsLocal = Quaternion.Inverse(rot) * (hips.position - pos);
            for (int i = 0; i < bones.Length; i++) pose[i] = (bones[i].localPosition, bones[i].localRotation);
        }
        finally { graph.Destroy(); }   // this puts the default pose back, so write the seated one again

        go.transform.SetPositionAndRotation(pos, rot);
        for (int i = 0; i < bones.Length; i++)
        {
            bones[i].SetLocalPositionAndRotation(pose[i].p, pose[i].r);
            PrefabUtility.RecordPrefabInstancePropertyModifications(bones[i]);   // keep the pose when saved
        }
        var target = seatCentre + Vector3.up * cfg.hipsAboveSeat;
        go.transform.position = target - rot * hipsLocal;
        PrefabUtility.RecordPrefabInstancePropertyModifications(go.transform);
    }

    static void Wire(Person p, string id, ColleaguePlayer player, AgentVoice agent, Transform otherHead, Transform kit)
    {
        p.avatar.speakerId = id;
        p.avatar.meeting = player;
        p.avatar.agent = agent;
        p.avatar.otherColleagueHead = otherHead;
        p.avatar.kit = kit;
        EditorUtility.SetDirty(p.avatar);
    }

    // ---------- animator ----------
    static AnimatorController BuildController()
    {
        var idle = Clip("Sitting Idle");
        var talking = Clip("Sitting Talking");
        var point = Clip("Sitting And Pointing");
        var disbelief = Clip("Sitting Disbelief");
        var nod = Clip("Thoughtful Head Nod");
        if (idle == null || talking == null)
        {
            Debug.LogError("[OfficeBuilder] Sitting Idle and Sitting Talking are required in " + MixamoFolder);
            return null;
        }

        EnsureFolder(GeneratedFolder);
        AssetDatabase.DeleteAsset(ControllerPath);
        var c = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
        c.AddParameter("Talking", AnimatorControllerParameterType.Bool);
        c.AddParameter("Point", AnimatorControllerParameterType.Trigger);
        c.AddParameter("Disbelief", AnimatorControllerParameterType.Trigger);
        c.AddParameter("Nod", AnimatorControllerParameterType.Trigger);

        var sm = c.layers[0].stateMachine;
        var sIdle = sm.AddState("Idle"); sIdle.motion = idle; sm.defaultState = sIdle;
        var sTalk = sm.AddState("Talking"); sTalk.motion = talking;
        Link(sIdle, sTalk, 0.3f).AddCondition(AnimatorConditionMode.If, 0, "Talking");
        Link(sTalk, sIdle, 0.4f).AddCondition(AnimatorConditionMode.IfNot, 0, "Talking");
        OneShot(sm, sIdle, sTalk, point, "Point");
        OneShot(sm, sIdle, sTalk, disbelief, "Disbelief");

        // Head-only layer for the nod; empty state = no effect
        c.AddLayer("Head");
        var layers = c.layers;
        layers[0].iKPass = true;
        layers[1].defaultWeight = 1f;
        layers[1].avatarMask = HeadMask();
        c.layers = layers;
        if (nod != null)
        {
            var hsm = c.layers[1].stateMachine;
            var empty = hsm.AddState("Empty"); hsm.defaultState = empty;
            var sNod = hsm.AddState("Nod"); sNod.motion = nod;
            Link(empty, sNod, 0.2f).AddCondition(AnimatorConditionMode.If, 0, "Nod");
            var back = sNod.AddTransition(empty); back.hasExitTime = true; back.exitTime = 0.9f; back.duration = 0.25f;
        }
        AssetDatabase.SaveAssets();
        return c;
    }

    static void OneShot(AnimatorStateMachine sm, AnimatorState idle, AnimatorState talk, AnimationClip clip, string trigger)
    {
        if (clip == null) return;
        var s = sm.AddState(trigger); s.motion = clip;
        Link(idle, s, 0.3f).AddCondition(AnimatorConditionMode.If, 0, trigger);
        Link(talk, s, 0.3f).AddCondition(AnimatorConditionMode.If, 0, trigger);
        var back = s.AddTransition(idle); back.hasExitTime = true; back.exitTime = 0.9f; back.duration = 0.3f;
    }

    static AnimatorStateTransition Link(AnimatorState from, AnimatorState to, float duration)
    {
        var t = from.AddTransition(to);
        t.hasExitTime = false;
        t.duration = duration;
        return t;
    }

    static AvatarMask HeadMask()
    {
        AssetDatabase.DeleteAsset(HeadMaskPath);
        var m = new AvatarMask();
        for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
            m.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, (AvatarMaskBodyPart)i == AvatarMaskBodyPart.Head);
        AssetDatabase.CreateAsset(m, HeadMaskPath);
        return m;
    }

    static AnimationClip Clip(string name)
    {
        string path = MixamoFolder + "X Bot@" + name + ".fbx";
        var clip = AssetDatabase.LoadAllAssetsAtPath(path).OfType<AnimationClip>()
                                .FirstOrDefault(a => !a.name.StartsWith("__preview__"));
        if (clip == null) Debug.LogWarning("[OfficeBuilder] No animation clip in " + path);
        return clip;
    }

    // ---------- Kit ----------
    static Vector3 KitPosition(Transform screen, Vector3 tableCentre)
    {
        if (screen == null)
        {
            Debug.LogWarning("[OfficeBuilder] Wall screen (Cube.011) not found. Kit is placed above the table.");
            return tableCentre + Vector3.up * 1.4f;
        }
        var r = screen.GetComponentInChildren<Renderer>();
        var b = r != null ? r.bounds : new Bounds(screen.position, Vector3.one * 0.5f);
        var toTable = Vector3.ProjectOnPlane(tableCentre - b.center, Vector3.up).normalized;
        var side = Vector3.Cross(Vector3.up, toTable).normalized;
        float halfWidth = Mathf.Abs(Vector3.Dot(b.extents, new Vector3(Mathf.Abs(side.x), Mathf.Abs(side.y), Mathf.Abs(side.z))));
        return b.center + toTable * 0.2f + side * (halfWidth + 0.15f);
    }

    // The board goes where the participant (Seat_1) looks: on the wall screen if the screen is in front
    // of them, otherwise on the far wall straight ahead (at most 2 m past the table), above the colleagues' heads.
    static void PlaceBoard(KanbanBoard board, Transform screen, Vector3 tableCentre, Vector3 viewer, Bounds room)
    {
        Vector3 fwd = Vector3.ProjectOnPlane(tableCentre - viewer, Vector3.up).normalized;
        if (screen != null)
        {
            var r = screen.GetComponentInChildren<Renderer>();
            var b = r != null ? r.bounds : new Bounds(screen.position, new Vector3(1.6f, 0.9f, 0.05f));
            float angle = Vector3.Angle(fwd, Vector3.ProjectOnPlane(b.center - viewer, Vector3.up));
            if (angle <= 50f)
            {
                bool xThin = b.size.x < b.size.z;
                Vector3 n = xThin ? new Vector3(Mathf.Sign(tableCentre.x - b.center.x), 0f, 0f)
                                  : new Vector3(0f, 0f, Mathf.Sign(tableCentre.z - b.center.z));
                float thinHalf = xThin ? b.extents.x : b.extents.z;
                board.width = (xThin ? b.size.z : b.size.x) * 0.96f;
                board.height = b.size.y * 0.94f;
                board.transform.SetPositionAndRotation(b.center + n * (thinHalf + 0.01f), Quaternion.LookRotation(-n, Vector3.up));
                Debug.Log("[OfficeBuilder] Kanban board on the wall screen (" + angle.ToString("0") + " degrees from the participant's view).");
                return;
            }
            Debug.Log("[OfficeBuilder] The wall screen is " + angle.ToString("0") + " degrees to the side of the participant's view, so the Kanban board goes on the far wall.");
        }
        // Distance from the table centre to the room edge, straight ahead (at most 1.4 m: closer is easier
        // to read and stays clear of the partition walls).
        float t = 1.4f;
        if (Mathf.Abs(fwd.x) > 1e-4f) t = Mathf.Min(t, ((fwd.x > 0 ? room.max.x : room.min.x) - tableCentre.x) / fwd.x);
        if (Mathf.Abs(fwd.z) > 1e-4f) t = Mathf.Min(t, ((fwd.z > 0 ? room.max.z : room.min.z) - tableCentre.z) / fwd.z);
        t = Mathf.Max(t - 0.05f, 0.8f);
        board.width = 1.4f;
        board.height = 0.9f;
        var pos = tableCentre + fwd * t;
        pos.y = 1.7f;
        board.transform.SetPositionAndRotation(pos, Quaternion.LookRotation(fwd, Vector3.up));
        AddBoardStand(board.transform, board.width, board.height);
        Debug.Log("[OfficeBuilder] Kanban board " + t.ToString("0.0") + " m past the table centre, straight ahead of the participant.");
    }

    // A simple mobile display stand: a back panel, two posts to the floor and two feet.
    static void AddBoardStand(Transform board, float width, float height)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>("Assets/MeetingRoom/Generated/Materials/BlackMetal.mat");
        var stand = new GameObject("Stand").transform;
        stand.SetParent(board, false);
        float bottom = board.position.y - height * 0.5f;
        void Part(string name, Vector3 localPos, Vector3 size)
        {
            var p = GameObject.CreatePrimitive(PrimitiveType.Cube);
            p.name = name;
            Object.DestroyImmediate(p.GetComponent<Collider>());
            p.transform.SetParent(stand, false);
            p.transform.localPosition = localPos;
            p.transform.localScale = size;
            if (mat != null) p.GetComponent<Renderer>().sharedMaterial = mat;
        }
        // The board faces -Z of its own space towards the participant, so the stand sits at +Z (behind it).
        Part("Frame", new Vector3(0f, 0f, 0.02f), new Vector3(width + 0.04f, height + 0.04f, 0.03f));
        foreach (float x in new[] { -0.3f * width, 0.3f * width })
        {
            Part("Post", new Vector3(x, -height * 0.5f - bottom * 0.5f, 0.05f), new Vector3(0.05f, bottom, 0.05f));
            Part("Foot", new Vector3(x, -height * 0.5f - bottom + 0.02f, 0.05f), new Vector3(0.07f, 0.04f, 0.55f));
        }
    }

    static void BuildOrb(GameObject agentGo, AgentVoice agentVoice, float size, Vector3 offset)
    {
        var orb = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        orb.name = "Orb";
        Object.DestroyImmediate(orb.GetComponent<Collider>());
        orb.transform.SetParent(agentGo.transform, false);
        orb.transform.localPosition = offset;
        orb.transform.localScale = Vector3.one * size;

        EnsureFolder(GeneratedFolder);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(OrbMaterialPath);
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            mat = new Material(shader);
            mat.EnableKeyword("_EMISSION");
            mat.SetColor("_EmissionColor", new Color(0.55f, 0.8f, 1f) * 0.6f);
            AssetDatabase.CreateAsset(mat, OrbMaterialPath);
        }
        orb.GetComponent<Renderer>().sharedMaterial = mat;

        var light = new GameObject("Glow").AddComponent<Light>();
        light.transform.SetParent(agentGo.transform, false);
        light.transform.localPosition = offset;
        light.type = LightType.Point;
        light.range = 0.8f;
        light.intensity = 0.3f;

        var k = agentGo.AddComponent<KitOrb>();
        k.agent = agentVoice;
        k.orb = orb.GetComponent<Renderer>();
        k.glow = light;
    }

    // ---------- helpers ----------
    // ---------- speaker ----------
    // Puts the speaker model on the table top, scaled to SpeakerHeight, clear of the books and laptop.
    // agentGo ends up at the bottom centre of the speaker; speakerTop is its height above that point.
    static bool PlaceSpeaker(GameObject agentGo, Transform room, Transform table, Vector3 tableCentre, out float speakerTop)
    {
        speakerTop = 0f;
        var model = AssetDatabase.LoadAssetAtPath<GameObject>(SpeakerPath);
        if (model == null || table == null)
        {
            Debug.LogWarning("[OfficeBuilder] Speaker model or MeetingTable not found. Kit is placed as an orb by the screen." +
                             " Is glTFast installed? Expected " + SpeakerPath);
            return false;
        }
        float tableTop = RendererBounds(table.gameObject).max.y;

        var speaker = (GameObject)PrefabUtility.InstantiatePrefab(model);
        speaker.name = "Speaker";
        speaker.transform.SetParent(agentGo.transform, false);
        var b = RendererBounds(speaker);
        float scale = b.size.y > 1e-4f ? cfg.speakerHeight / b.size.y : 1f;
        speaker.transform.localScale *= scale;
        b = RendererBounds(speaker);
        // Move so the speaker's bottom centre sits at agentGo's origin
        speaker.transform.position += agentGo.transform.position - new Vector3(b.center.x, b.min.y, b.center.z);
        speakerTop = b.size.y;

        // Start at the table centre, then step away from the books and laptop until clear
        agentGo.transform.position = new Vector3(tableCentre.x, tableTop, tableCentre.z);
        var props = new[] { "Empty.011", "Lenovo laptop", "Stacked set of books" }
            .Select(n => FindDeep(room, n)).Where(t => t != null).Select(t => RendererBounds(t.gameObject)).ToList();
        for (int i = 0; i < 12; i++)
        {
            var sb = RendererBounds(speaker);
            sb.Expand(0.04f);
            var hit = props.FirstOrDefault(p => p.Intersects(sb));
            if (hit.size == Vector3.zero) break;
            var away = Vector3.ProjectOnPlane(sb.center - hit.center, Vector3.up);
            if (away.sqrMagnitude < 1e-6f) away = Vector3.right;
            agentGo.transform.position += away.normalized * 0.05f;
        }
        return true;
    }

    // ---------- room ----------
    static Bounds RoomBounds(Transform room, Vector3 tableCentre)
    {
        var shell = FindDeep(room, "Cube");
        if (shell != null)
        {
            var r = shell.GetComponent<Renderer>();
            if (r != null) return r.bounds;
        }
        Debug.LogWarning("[OfficeBuilder] Room shell (Cube) not found; using a 6 x 8 m room around the table.");
        return new Bounds(tableCentre + Vector3.up * cfg.ceilingHeight * 0.5f, new Vector3(6f, cfg.ceilingHeight, 8f));
    }

    static void AddCeiling(Bounds room)
    {
        var ceiling = GameObject.CreatePrimitive(PrimitiveType.Cube);
        ceiling.name = "Ceiling";
        Object.DestroyImmediate(ceiling.GetComponent<Collider>());
        float y = room.max.y > 0.5f ? room.max.y : cfg.ceilingHeight;
        ceiling.transform.position = new Vector3(room.center.x, y + 0.025f, room.center.z);
        ceiling.transform.localScale = new Vector3(room.size.x, 0.05f, room.size.z);
        var mat = AssetDatabase.LoadAssetAtPath<Material>(PlasterPath);
        if (mat == null)
        {
            EnsureFolder(GeneratedFolder);
            string p = GeneratedFolder + "/Ceiling.mat";
            mat = AssetDatabase.LoadAssetAtPath<Material>(p);
            if (mat == null)
            {
                mat = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                mat.SetColor("_BaseColor", new Color(0.92f, 0.92f, 0.9f));
                AssetDatabase.CreateAsset(mat, p);
            }
        }
        ceiling.GetComponent<Renderer>().sharedMaterial = mat;
    }

    static void AddLighting(Vector3 tableCentre, Bounds room)
    {
        float ceilingY = room.max.y > 0.5f ? room.max.y : cfg.ceilingHeight;

        // Soft fill from outside; the roof blocks direct sun, so no shadows from it
        var sun = new GameObject("Directional Light").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 0.35f;
        sun.shadows = LightShadows.None;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        // Ceiling panels: one over the table, one over the middle of the room
        var spots = new[] { new Vector3(tableCentre.x, ceilingY, tableCentre.z), new Vector3(room.center.x, ceilingY, room.center.z) };
        var panelMat = PanelMaterial();
        for (int i = 0; i < spots.Length; i++)
        {
            if (i > 0 && Vector3.Distance(spots[i], spots[0]) < 1.5f) continue;
            var panel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            panel.name = "Ceiling Panel";
            Object.DestroyImmediate(panel.GetComponent<Collider>());
            panel.transform.position = spots[i] - Vector3.up * 0.015f;
            panel.transform.localScale = new Vector3(0.6f, 0.02f, 0.6f);
            panel.GetComponent<Renderer>().sharedMaterial = panelMat;
            panel.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

            var l = new GameObject("Ceiling Light").AddComponent<Light>();
            l.type = LightType.Point;
            l.range = 7f;
            l.intensity = i == 0 ? 1.6f : 1.2f;
            l.shadows = i == 0 ? LightShadows.Soft : LightShadows.None;
            l.transform.position = spots[i] - Vector3.up * 0.15f;
        }

        RenderSettings.ambientMode = UnityEngine.Rendering.AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(0.8f, 0.8f, 0.82f);
        RenderSettings.ambientEquatorColor = new Color(0.6f, 0.6f, 0.6f);
        RenderSettings.ambientGroundColor = new Color(0.35f, 0.33f, 0.3f);
    }

    static Material PanelMaterial()
    {
        EnsureFolder(GeneratedFolder);
        string p = GeneratedFolder + "/CeilingPanel.mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(p);
        if (m != null) return m;
        m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        m.SetColor("_BaseColor", Color.white);
        m.EnableKeyword("_EMISSION");
        m.SetColor("_EmissionColor", new Color(1f, 0.97f, 0.9f) * 1.5f);
        AssetDatabase.CreateAsset(m, p);
        return m;
    }

    static Quaternion FaceTable(Vector3 from, Vector3 tableCentre)
    {
        var dir = Vector3.ProjectOnPlane(tableCentre - from, Vector3.up);
        return dir.sqrMagnitude > 1e-6f ? Quaternion.LookRotation(dir.normalized, Vector3.up) : Quaternion.identity;
    }

    static AudioSource AddSpatialSource(GameObject go)
    {
        var a = go.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 1f;
        a.rolloffMode = AudioRolloffMode.Logarithmic;
        a.minDistance = 1f;
        a.maxDistance = 15f;
        a.dopplerLevel = 0f;
        return a;
    }

    static Bounds RendererBounds(GameObject go)
    {
        var rs = go.GetComponentsInChildren<Renderer>();
        if (rs.Length == 0) return new Bounds(go.transform.position, Vector3.zero);
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    static Transform FindDeep(Transform t, string n)
    {
        if (t.name == n) return t;
        foreach (Transform c in t)
        {
            var r = FindDeep(c, n);
            if (r != null) return r;
        }
        return null;
    }

    static void EnsureFolder(string path)
    {
        if (AssetDatabase.IsValidFolder(path)) return;
        int slash = path.LastIndexOf('/');
        string parent = path.Substring(0, slash);
        EnsureFolder(parent);
        AssetDatabase.CreateFolder(parent, path.Substring(slash + 1));
    }
}
