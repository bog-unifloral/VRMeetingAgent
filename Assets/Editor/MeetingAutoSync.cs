// Keeps the meeting up to date without menu clicks. Runs when Unity starts, after every script
// compile, and when a watched file changes. Each step only runs if its inputs changed:
//   1. Materials  (RoomMaterials)       when the models, textures or RoomMaterials.cs change
//   2. Voices     (MeetingScriptTools)  when meeting_script.txt changes; needs Speaches, retries every 30 s
//   3. Scene      (OfficeRoomBuilder)   when the builder, MeetingConfig.asset or a model changes
// It also opens OfficeMeeting when Unity starts, and makes Play start it, whichever scene is open.
// If Speaches is not running, it starts it once per Unity session (SpeachesScript, in its own window).
// What it last did is remembered in Library/VRMeeting (not in git).
// VR Meeting > Sync Now runs all three steps, forced.

using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

[InitializeOnLoad]
public static class MeetingAutoSync
{
    const string StateFolder = "Library/VRMeeting";
    const string TextureFolder = "Assets/MeetingRoom/Textures";
    const string SpeachesScript = @"D:\AI\start-speaches.ps1";

    static bool scheduled;
    static double retryAt;
    static bool warnedSpeaches, warnedUntitled;

    static readonly string[] MaterialInputs =
    {
        "Assets/Editor/RoomMaterials.cs",
        "Assets/assets for build/office/office_meeting.fbx",
        "Assets/assets for build/35-rp_sophia_animated_003_idling_fbx/rp_sophia_animated_003_idling.fbx",
        "Assets/assets for build/55-rp_nathan_animated_003_walking_fbx/rp_nathan_animated_003_walking.fbx",
        "Assets/assets for build/22-rp_manuel_animated_001_dancing_fbx/rp_manuel_animated_001_dancing.fbx",
    };

    static MeetingAutoSync()
    {
        Schedule();
        EditorApplication.update += Poll;
    }

    public static void Schedule()
    {
        if (scheduled) return;
        scheduled = true;
        EditorApplication.delayCall += () => Run(false);
    }

    static void Poll()
    {
        if (retryAt > 0 && EditorApplication.timeSinceStartup > retryAt) { retryAt = 0; Schedule(); }
    }

    static void RetryIn(double seconds)
    {
        double t = EditorApplication.timeSinceStartup + seconds;
        if (retryAt <= 0 || t < retryAt) retryAt = t;
    }

    [MenuItem("VR Meeting/Sync Now")]
    static void SyncNow() => Run(true);

    static void Run(bool force)
    {
        scheduled = false;
        if (EditorApplication.isPlayingOrWillChangePlaymode || EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            RetryIn(3);
            return;
        }
        OfficeRoomBuilder.Config();   // creates MeetingConfig.asset the first time
        StartSpeachesOncePerSession();
        OpenMeetingOncePerSession();
        EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(OfficeRoomBuilder.SceneAssetPath);

        // 1. Materials
        string mh = Hash(MaterialInputs.Concat(Directory.Exists(TextureFolder)
            ? Directory.GetFiles(TextureFolder, "*.png").OrderBy(f => f) : Enumerable.Empty<string>()));
        if (force || mh != Read("materials"))
        {
            BuildAssetImportSettings.ApplyToExisting();
            RoomMaterials.Apply();
            Write("materials", mh);
        }

        // 2. Voices
        if (!MeetingScriptTools.LinesUpToDate())
        {
            if (MeetingScriptTools.SpeachesReachable())
            {
                warnedSpeaches = false;
                if (!MeetingScriptTools.Generate(false)) RetryIn(120);
            }
            else
            {
                if (!warnedSpeaches || force)
                    Debug.LogWarning("[AutoSync] meeting_script.txt changed but Speaches is not reachable (" +
                                     MeetingScriptTools.LastPingError + "). " +
                                     "Start D:\\AI\\start-speaches.ps1; the voices generate automatically (checking every 30 s).");
                warnedSpeaches = true;
                RetryIn(30);
            }
        }

        // 3. Scene
        {
            string sh = SceneHash();
            if (force || sh != Read("scene") || !File.Exists(OfficeRoomBuilder.SceneAssetPath))
            {
                bool untitled = Enumerable.Range(0, UnityEngine.SceneManagement.SceneManager.sceneCount)
                    .Any(i => UnityEngine.SceneManagement.SceneManager.GetSceneAt(i).path.Length == 0);
                if (untitled)
                {
                    if (!warnedUntitled)
                        Debug.LogWarning("[AutoSync] The meeting room needs a rebuild, but an untitled scene is open. Save or close it.");
                    warnedUntitled = true;
                    RetryIn(10);
                }
                else if (OfficeRoomBuilder.Build())
                {
                    warnedUntitled = false;
                    Write("scene", SceneHash());
                    EditorSceneManager.playModeStartScene = AssetDatabase.LoadAssetAtPath<SceneAsset>(OfficeRoomBuilder.SceneAssetPath);
                    OpenMeetingOncePerSession();
                }
                else RetryIn(30);
            }
        }
    }

    // Opens the Speaches window if Speaches is not running. -ExecutionPolicy Bypass applies to this run
    // only, so Windows' script policy does not block it. Once per Unity session, so a closed window stays closed.
    static void StartSpeachesOncePerSession()
    {
        const string key = "VRMeeting.StartedSpeaches";
        if (SessionState.GetBool(key, false)) return;
        SessionState.SetBool(key, true);
        if (MeetingScriptTools.SpeachesReachable()) return;
        if (!File.Exists(SpeachesScript)) { Debug.LogWarning("[AutoSync] Speaches is not running and " + SpeachesScript + " was not found."); return; }
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = "-NoExit -ExecutionPolicy Bypass -File \"" + SpeachesScript + "\"",
                UseShellExecute = true,
            });
            Debug.Log("[AutoSync] Started Speaches in a new window. Keep it open while you work.");
            RetryIn(20);
        }
        catch (System.Exception e) { Debug.LogWarning("[AutoSync] Could not start Speaches: " + e.Message); }
    }

    // When Unity starts, show the meeting scene instead of whatever was open last (often the template's SampleScene).
    static void OpenMeetingOncePerSession()
    {
        const string key = "VRMeeting.OpenedOnStart";
        if (SessionState.GetBool(key, false)) return;
        if (!File.Exists(OfficeRoomBuilder.SceneAssetPath)) return;   // opened after the first build instead
        SessionState.SetBool(key, true);
        if (UnityEngine.SceneManagement.SceneManager.GetActiveScene().path == OfficeRoomBuilder.SceneAssetPath) return;
        if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            EditorSceneManager.OpenScene(OfficeRoomBuilder.SceneAssetPath);
    }

    // The meeting lines asset only matters to the scene by existing (the scene links to it),
    // so regenerating voices does not rebuild the scene.
    static string SceneHash()
    {
        var files = OfficeRoomBuilder.Inputs.Where(p => p != MeetingScriptTools.AssetPath);
        return Hash(files) + (File.Exists(MeetingScriptTools.AssetPath) ? "+lines" : "-lines");
    }

    static string Hash(IEnumerable<string> paths)
    {
        var sb = new StringBuilder();
        foreach (var p in paths)
        {
            var fi = new FileInfo(p);
            sb.Append(p).Append('|');
            if (fi.Exists) sb.Append(fi.Length).Append('|').Append(fi.LastWriteTimeUtc.Ticks);
            sb.Append('\n');
        }
        using (var md5 = MD5.Create())
            return System.BitConverter.ToString(md5.ComputeHash(Encoding.UTF8.GetBytes(sb.ToString()))).Replace("-", "");
    }

    static string Read(string key)
    {
        string f = Path.Combine(StateFolder, key + ".hash");
        return File.Exists(f) ? File.ReadAllText(f) : "";
    }

    static void Write(string key, string value)
    {
        Directory.CreateDirectory(StateFolder);
        File.WriteAllText(Path.Combine(StateFolder, key + ".hash"), value);
    }

    // Re-check when a watched file is imported, changed or deleted.
    class Watcher : AssetPostprocessor
    {
        static void OnPostprocessAllAssets(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            var watched = new HashSet<string>(OfficeRoomBuilder.Inputs.Concat(MaterialInputs))
                { MeetingScriptTools.ScriptTextPath };
            if (imported.Concat(deleted).Concat(moved).Concat(movedFrom)
                .Any(p => watched.Contains(p) || p.StartsWith(TextureFolder)))
                Schedule();
        }
    }
}
