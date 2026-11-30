// One-step save to GitHub from Unity.
//   VR Meeting > Save to GitHub           (Ctrl+Alt+S)  saves scenes and assets, commits everything with a
//                                                        message that lists what changed, and pushes.
//   VR Meeting > Save to GitHub With Message...          the same, with your own message.
// The push runs in the background, so Unity does not freeze; the Console shows the result.
// If GitHub has commits you do not have (for example from another computer), it pulls them first
// (rebase) and pushes again. Sign-in is handled by Git Credential Manager, as in a normal git push.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Debug = UnityEngine.Debug;

public static class GitSync
{
    static bool busy;

    [MenuItem("VR Meeting/Save to GitHub %&s")]
    static void SaveToGitHub() => Save(null);

    [MenuItem("VR Meeting/Save to GitHub With Message...")]
    static void SaveWithMessage() => MessageWindow.Open();

    public static void Save(string message)
    {
        if (busy) { Debug.Log("[Git] Still pushing the last save."); return; }
        if (EditorApplication.isPlayingOrWillChangePlaymode) { Debug.LogWarning("[Git] Stop Play mode first."); return; }

        EditorSceneManager.SaveOpenScenes();
        AssetDatabase.SaveAssets();
        string root = Directory.GetParent(Application.dataPath).FullName;

        var status = Git(root, "status --porcelain");
        if (status.code != 0) { Debug.LogError("[Git] git status failed. Is git installed and is this a repository?\n" + status.output); return; }

        var changed = status.output.Split('\n').Where(l => l.Trim().Length > 3).Select(l => l.Substring(3).Trim().Trim('"')).ToList();
        if (changed.Count > 0)
        {
            if (string.IsNullOrWhiteSpace(message)) message = AutoMessage(changed);
            string msgFile = Path.Combine(root, "Library", "git_commit_message.txt");
            File.WriteAllText(msgFile, message + "\n");
            var add = Git(root, "add -A");
            if (add.code != 0) { Debug.LogError("[Git] git add failed:\n" + add.output); return; }
            var commit = Git(root, "commit -F \"" + msgFile + "\"");
            if (commit.code != 0) { Debug.LogError("[Git] git commit failed:\n" + commit.output); return; }
            Debug.Log("[Git] Committed " + changed.Count + " changes: " + message.Split('\n')[0]);
        }
        else Debug.Log("[Git] Nothing new to commit; pushing any earlier commits.");

        busy = true;
        Task.Run(() =>
        {
            try
            {
                var push = Git(root, "push");
                if (push.code != 0 && (push.output.Contains("rejected") || push.output.Contains("fetch first")))
                {
                    Debug.Log("[Git] GitHub has newer commits; pulling them first.");
                    var pull = Git(root, "pull --rebase --autostash");
                    if (pull.code != 0) { Debug.LogError("[Git] Pull failed (resolve it in a terminal):\n" + pull.output); return; }
                    push = Git(root, "push");
                }
                if (push.code == 0) Debug.Log("[Git] Pushed to GitHub.\n" + push.output);
                else Debug.LogError("[Git] Push failed:\n" + push.output);
            }
            finally { busy = false; }
        });
    }

    // "Update scripts, meeting script, scene (14 files)" plus the file list.
    static string AutoMessage(List<string> files)
    {
        var areas = new List<string>();
        void Area(string label, Func<string, bool> match) { if (files.Any(match)) areas.Add(label); }
        Area("scripts", f => f.StartsWith("Assets/Scripts/"));
        Area("editor tools", f => f.StartsWith("Assets/Editor/"));
        Area("meeting script", f => f.StartsWith("Assets/MeetingScript/meeting_script"));
        Area("meeting voices", f => f.StartsWith("Assets/MeetingScript/Audio") || f.EndsWith("MeetingScript.asset"));
        Area("config", f => f.Contains("MeetingConfig"));
        Area("scene", f => f.StartsWith("Assets/Scenes/"));
        Area("materials", f => f.StartsWith("Assets/MeetingRoom/"));
        Area("models and assets", f => f.StartsWith("Assets/assets for build/"));
        Area("project settings", f => f.StartsWith("ProjectSettings/") || f.StartsWith("Packages/"));
        string head = "Update " + (areas.Count > 0 ? string.Join(", ", areas) : "project") + " (" + files.Count + " files)";
        var list = files.Take(30).Select(f => "- " + f).ToList();
        if (files.Count > 30) list.Add("- ... and " + (files.Count - 30) + " more");
        return head + "\n\n" + string.Join("\n", list);
    }

    static (int code, string output) Git(string root, string args)
    {
        try
        {
            var psi = new ProcessStartInfo("git", args)
            {
                WorkingDirectory = root,
                UseShellExecute = false,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                CreateNoWindow = true,
            };
            using (var p = Process.Start(psi))
            {
                var outTask = p.StandardOutput.ReadToEndAsync();
                var errTask = p.StandardError.ReadToEndAsync();
                p.WaitForExit();
                return (p.ExitCode, (outTask.Result + errTask.Result).Trim());
            }
        }
        catch (Exception e) { return (-1, e.Message); }
    }

    class MessageWindow : EditorWindow
    {
        string message = "";

        public static void Open()
        {
            var w = CreateInstance<MessageWindow>();
            w.titleContent = new GUIContent("Save to GitHub");
            w.minSize = new Vector2(420, 140);
            w.ShowUtility();
        }

        void OnGUI()
        {
            EditorGUILayout.LabelField("Commit message (leave empty for an automatic one):");
            message = EditorGUILayout.TextArea(message, GUILayout.MinHeight(60));
            GUILayout.FlexibleSpace();
            using (new EditorGUILayout.HorizontalScope())
            {
                GUILayout.FlexibleSpace();
                if (GUILayout.Button("Cancel", GUILayout.Width(90))) Close();
                if (GUILayout.Button("Save and push", GUILayout.Width(120))) { Close(); Save(message); }
            }
        }
    }
}
