// Builds the VR meeting room scene from simple shapes.
// Run it from the Unity menu: VR Meeting > Build Meeting Room.
// It creates Assets/Scenes/MeetingRoom.unity with:
//   - a room, a round table and three chairs
//   - the template's XR Origin in one chair (you), facing the table
//   - two placeholder colleagues (Colleague_A, Colleague_B), each with a 3D AudioSource on the head
//   - an invisible Agent above the table with its own 3D AudioSource (the non-embodied voice)
//   - an AudioTest object that plays a tone from each speaker in turn, to check spatial audio (off by default)
//   - a VoicePipeline object: hold A (or Space), talk, and the Agent answers out loud
//   - a Meeting object: the scripted colleagues; press B (or Enter) to start the meeting

using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

public static class MeetingRoomBuilder
{
    const string ScenePath = "Assets/Scenes/MeetingRoom.unity";
    const string MaterialFolder = "Assets/MeetingRoom/Materials";
    const string XROriginPrefabPath = "Assets/VRTemplateAssets/Prefabs/Setup/Complete XR Origin Set Up Variant.prefab";
    const float SeatRadius = 1.1f;

    // Seat angles around the table, in degrees. 270 puts you on the -Z side.
    const float PlayerAngle = 270f;
    const float ColleagueAAngle = 30f;
    const float ColleagueBAngle = 150f;

    [MenuItem("VR Meeting/Build Meeting Room")]
    public static void Build()
    {
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        if (System.IO.File.Exists(ScenePath) &&
            !EditorUtility.DisplayDialog("Rebuild meeting room?",
                "MeetingRoom.unity already exists. Replace it with a fresh build?", "Replace", "Cancel"))
            return;

        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        EnsureFolder("Assets/MeetingRoom");
        EnsureFolder(MaterialFolder);
        var wallMat = GetMaterial("Wall", new Color(0.86f, 0.85f, 0.82f));
        var floorMat = GetMaterial("Floor", new Color(0.35f, 0.33f, 0.30f));
        var tableMat = GetMaterial("Table", new Color(0.45f, 0.30f, 0.18f));
        var chairMat = GetMaterial("Chair", new Color(0.15f, 0.15f, 0.17f));
        var colleagueAMat = GetMaterial("Colleague_A", new Color(0.20f, 0.45f, 0.80f));
        var colleagueBMat = GetMaterial("Colleague_B", new Color(0.85f, 0.45f, 0.20f));
        var skinMat = GetMaterial("Head", new Color(0.80f, 0.65f, 0.55f));

        // Lighting
        var sun = new GameObject("Directional Light").AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.intensity = 1.1f;
        sun.transform.rotation = Quaternion.Euler(50f, -30f, 0f);

        var lamp = new GameObject("Room Light").AddComponent<Light>();
        lamp.type = LightType.Point;
        lamp.range = 8f;
        lamp.intensity = 1.5f;
        lamp.transform.position = new Vector3(0f, 2.6f, 0f);

        // Room (open ceiling for now, so the directional light reaches in)
        var room = new GameObject("Room").transform;
        Prim(PrimitiveType.Plane, "Floor", room, Vector3.zero, new Vector3(0.6f, 1f, 0.6f), floorMat);
        Prim(PrimitiveType.Cube, "Wall_North", room, new Vector3(0f, 1.5f, 3f), new Vector3(6f, 3f, 0.1f), wallMat);
        Prim(PrimitiveType.Cube, "Wall_South", room, new Vector3(0f, 1.5f, -3f), new Vector3(6f, 3f, 0.1f), wallMat);
        Prim(PrimitiveType.Cube, "Wall_East", room, new Vector3(3f, 1.5f, 0f), new Vector3(0.1f, 3f, 6f), wallMat);
        Prim(PrimitiveType.Cube, "Wall_West", room, new Vector3(-3f, 1.5f, 0f), new Vector3(0.1f, 3f, 6f), wallMat);

        // Round table at the centre
        var table = new GameObject("Table").transform;
        Prim(PrimitiveType.Cylinder, "Top", table, new Vector3(0f, 0.75f, 0f), new Vector3(1.4f, 0.025f, 1.4f), tableMat);
        Prim(PrimitiveType.Cylinder, "Leg", table, new Vector3(0f, 0.37f, 0f), new Vector3(0.12f, 0.37f, 0.12f), tableMat);
        Prim(PrimitiveType.Cylinder, "Base", table, new Vector3(0f, 0.02f, 0f), new Vector3(0.6f, 0.02f, 0.6f), tableMat);

        // Chairs
        var chairs = new GameObject("Chairs").transform;
        var playerChair = Chair("Chair_Player", PlayerAngle, chairs, chairMat);
        var chairA = Chair("Chair_A", ColleagueAAngle, chairs, chairMat);
        var chairB = Chair("Chair_B", ColleagueBAngle, chairs, chairMat);

        // Colleagues
        var people = new GameObject("People").transform;
        var headA = Colleague("Colleague_A", chairA, people, colleagueAMat, skinMat);
        var headB = Colleague("Colleague_B", chairB, people, colleagueBMat, skinMat);

        // The non-embodied agent: a voice above the centre of the table, no body
        var agent = new GameObject("Agent");
        agent.transform.position = new Vector3(0f, 1.4f, 0f);
        var agentSource = AddSpatialSource(agent);
        var agentVoice = agent.AddComponent<AgentVoice>();

        // Voice pipeline: push-to-talk -> transcribe -> reply -> speech -> agent's cue and voice
        var pipeline = new GameObject("VoicePipeline");
        var client = pipeline.AddComponent<OpenAIClient>();
        var ptt = pipeline.AddComponent<PushToTalk>();
        ptt.client = client;
        ptt.agent = agentVoice;

        // You: the template's XR Origin, placed at your chair and facing the table
        var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(XROriginPrefabPath);
        if (prefab != null)
        {
            var origin = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            origin.transform.SetPositionAndRotation(playerChair.position, playerChair.rotation);
        }
        else
        {
            Debug.LogWarning("[MeetingRoomBuilder] XR Origin prefab not found at " + XROriginPrefabPath +
                             ". Drag an XR Origin into the scene by hand and place it at Chair_Player.");
        }

        // Spatial audio check
        var test = new GameObject("AudioTest").AddComponent<SpatialAudioTest>();
        test.speakers = new[] { headA, headB, agentSource };
        test.runOnStart = false; // tick "Run On Start" on AudioTest to hear the tones again

        // Scripted colleagues: lines from Assets/MeetingScript/MeetingScript.asset
        // (made by VR Meeting > Generate Colleague Lines). Press B or Enter in Play mode to start.
        MeetingScriptTools.AddPlayer(headA, headB, agentVoice);

        EnsureFolder("Assets/Scenes");
        EditorSceneManager.SaveScene(scene, ScenePath);

        var buildScenes = new List<EditorBuildSettingsScene>(EditorBuildSettings.scenes);
        buildScenes.RemoveAll(s => s.path == ScenePath);
        buildScenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
        EditorBuildSettings.scenes = buildScenes.ToArray();

        Debug.Log("[MeetingRoomBuilder] Built and saved " + ScenePath);
    }

    static Transform Chair(string name, float angleDeg, Transform parent, Material mat)
    {
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);
        float a = angleDeg * Mathf.Deg2Rad;
        var pos = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a)) * SeatRadius;
        root.position = pos;
        root.rotation = Quaternion.LookRotation(-pos.normalized, Vector3.up); // face the table
        Prim(PrimitiveType.Cube, "Seat", root, new Vector3(0f, 0.45f, 0f), new Vector3(0.45f, 0.05f, 0.45f), mat);
        Prim(PrimitiveType.Cube, "Back", root, new Vector3(0f, 0.72f, -0.2f), new Vector3(0.45f, 0.5f, 0.05f), mat);
        return root;
    }

    // Returns the AudioSource on the colleague's head.
    static AudioSource Colleague(string name, Transform chair, Transform parent, Material bodyMat, Material headMat)
    {
        var root = new GameObject(name).transform;
        root.SetParent(parent, false);
        root.SetPositionAndRotation(chair.position, chair.rotation);
        Prim(PrimitiveType.Capsule, "Body", root, new Vector3(0f, 0.83f, 0f), new Vector3(0.4f, 0.35f, 0.3f), bodyMat);
        var head = Prim(PrimitiveType.Sphere, "Head", root, new Vector3(0f, 1.32f, 0f), Vector3.one * 0.24f, headMat);
        return AddSpatialSource(head);
    }

    static AudioSource AddSpatialSource(GameObject go)
    {
        var a = go.AddComponent<AudioSource>();
        a.playOnAwake = false;
        a.spatialBlend = 1f;              // fully 3D
        a.rolloffMode = AudioRolloffMode.Logarithmic;
        a.minDistance = 1f;
        a.maxDistance = 15f;
        a.dopplerLevel = 0f;
        return a;
    }

    static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 localPos, Vector3 scale, Material mat)
    {
        var go = GameObject.CreatePrimitive(type);
        go.name = name;
        go.transform.SetParent(parent, false);
        go.transform.localPosition = localPos;
        go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = mat;
        return go;
    }

    static Material GetMaterial(string name, Color color)
    {
        string path = MaterialFolder + "/" + name + ".mat";
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (mat == null)
        {
            var shader = Shader.Find("Universal Render Pipeline/Lit");
            if (shader == null) shader = Shader.Find("Standard");
            mat = new Material(shader);
            AssetDatabase.CreateAsset(mat, path);
        }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        EditorUtility.SetDirty(mat);
        return mat;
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
