// Import settings for everything under "Assets/assets for build".
// Applies once per file (it leaves a marker in the file's import settings), so changes
// you make by hand in the Inspector afterwards are kept.
//
//   Mixamo animations (mixamo/*.fbx):  Humanoid rig, root height and rotation baked into the pose
//                                       (so the body stays in the chair), Loop Time on idle and talking.
//   Renderpeople characters (rp_*.fbx): Humanoid rig. The _u3d / _ue4 files are left alone.
//   Textures:                           Max Size 2048; "_norm" textures imported as normal maps.
//
// Files that Unity has already imported: run  VR Meeting > Apply Import Settings to Build Assets.

using System.IO;
using UnityEditor;
using UnityEngine;

public class BuildAssetImportSettings : AssetPostprocessor
{
    const string Folder = "Assets/assets for build/";
    const string Marker = "vrmeeting-import-v1";

    static bool InScope(string path) => path.Replace('\\', '/').StartsWith(Folder);

    bool AlreadyApplied() => assetImporter.userData == Marker;

    static bool IsMixamo(string path) => path.Replace('\\', '/').Contains("/mixamo/");

    static bool IsRenderpeopleCharacter(string path)
    {
        string name = Path.GetFileNameWithoutExtension(path);
        return name.StartsWith("rp_") && !name.EndsWith("_u3d") && !name.EndsWith("_ue4");
    }

    void OnPreprocessModel()
    {
        if (!InScope(assetPath) || AlreadyApplied()) return;
        var mi = (ModelImporter)assetImporter;

        if (IsMixamo(assetPath) || IsRenderpeopleCharacter(assetPath))
        {
            mi.animationType = ModelImporterAnimationType.Human;
            mi.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
        }
        // The marker is set in OnPreprocessAnimation for Mixamo files, after the clips are set.
        if (!IsMixamo(assetPath)) mi.userData = Marker;
    }

    void OnPreprocessAnimation()
    {
        if (!InScope(assetPath) || !IsMixamo(assetPath) || AlreadyApplied()) return;
        var mi = (ModelImporter)assetImporter;

        string file = Path.GetFileNameWithoutExtension(assetPath);           // "X Bot@Sitting Idle"
        string clipName = file.Contains("@") ? file.Substring(file.IndexOf('@') + 1) : file;
        bool loop = clipName.Contains("Idle") || clipName.Contains("Talking");

        var clips = mi.defaultClipAnimations;
        foreach (var c in clips)
        {
            c.name = clipName;
            c.loopTime = loop;
            c.loopPose = loop;

            // Keep the body where it is placed: bake root rotation, height and position into the pose.
            c.lockRootRotation = true;
            c.keepOriginalOrientation = true;
            c.lockRootHeightY = true;
            c.keepOriginalPositionY = true;   // "Based Upon: Original"
            c.heightFromFeet = false;
            c.lockRootPositionXZ = true;
            c.keepOriginalPositionXZ = true;
        }
        mi.clipAnimations = clips;
        mi.userData = Marker;
    }

    void OnPreprocessTexture()
    {
        if (!InScope(assetPath) || AlreadyApplied()) return;
        var ti = (TextureImporter)assetImporter;

        if (ti.maxTextureSize > 2048) ti.maxTextureSize = 2048;
        string name = Path.GetFileNameWithoutExtension(assetPath).ToLowerInvariant();
        if (name.EndsWith("_norm") || name.EndsWith("_normal")) ti.textureType = TextureImporterType.NormalMap;

        ti.userData = Marker;
    }

    // Re-imports every model and texture in the folder that has not had the settings yet.
    [MenuItem("VR Meeting/Apply Import Settings to Build Assets")]
    static void ApplyToExisting()
    {
        var guids = AssetDatabase.FindAssets("t:Model t:Texture2D", new[] { Folder.TrimEnd('/') });
        int count = 0;
        try
        {
            AssetDatabase.StartAssetEditing();
            foreach (var guid in guids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var importer = AssetImporter.GetAtPath(path);
                if (importer == null || importer.userData == Marker) continue;
                if (!(importer is ModelImporter) && !(importer is TextureImporter)) continue;   // skip GLBs
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
                count++;
            }
        }
        finally { AssetDatabase.StopAssetEditing(); }

        Debug.Log("[ImportSettings] Applied to " + count + " files in " + Folder +
                  (count == 0 ? " (all were already done)." : ". Check the Console for rig warnings."));
    }
}
