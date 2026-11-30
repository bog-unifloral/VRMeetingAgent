// Gives the office and the Renderpeople characters proper URP materials.
// Menu: VR Meeting > Apply Room And Character Materials
//
// Office (office_meeting.fbx): most of its original materials were Blender-only and arrived as plain grey.
// This creates URP Lit materials from the textures in Assets/MeetingRoom/Textures (wood floor, marble,
// wall plaster, tile, fabric) plus a few plain ones (glossy white, black metal, leaves, screen), and
// remaps the FBX's materials to them by name. Materials that already had image textures are left alone.
//
// Characters (rp_*.fbx): creates a URP Lit material from each character's tex/*_dif.jpg and *_norm.jpg.
//
// The remaps are stored in each model's import settings, so every scene that uses the models updates.
// Runs automatically (MeetingAutoSync) when the models or textures change; models are only re-imported
// when a remap actually changes.
// Tune colours, tiling and smoothness on the generated materials in Assets/MeetingRoom/Generated/Materials.

using System.IO;
using System.Linq;
using UnityEditor;
using UnityEngine;

public static class RoomMaterials
{
    const string OfficePath = "Assets/assets for build/office/office_meeting.fbx";
    const string BuildFolder = "Assets/assets for build";
    const string TexFolder = "Assets/MeetingRoom/Textures";
    const string MatFolder = "Assets/MeetingRoom/Generated/Materials";

    class Spec
    {
        public string name, tex; public Color tint = Color.white; public Vector2 tiling = Vector2.one;
        public float smooth = 0.4f, metal = 0f, bump = 1f;
    }

    // First rule whose key is contained in the FBX material name (lower case) wins.
    static readonly (string key, bool exact, Spec spec)[] Rules =
    {
        ("herringbone",       false, new Spec { name = "WoodFloor",  tex = "wood_floor",   tiling = new Vector2(2.3f, 3.8f), smooth = 0.45f }),
        ("ceramic tiles",     false, new Spec { name = "Tile",       tex = "tile",         tiling = new Vector2(6f, 6f),     smooth = 0.7f }),
        ("porcelain",         false, new Spec { name = "Tile",       tex = "tile",         tiling = new Vector2(6f, 6f),     smooth = 0.7f }),
        ("arabescato",        false, new Spec { name = "Marble",     tex = "marble",       smooth = 0.85f, bump = 0.3f }),
        ("laqueado",          false, new Spec { name = "GlossWhite", tint = new Color(0.93f, 0.93f, 0.92f), smooth = 0.85f }),
        ("cloth",             false, new Spec { name = "ChairFabric", tex = "fabric", tint = new Color(0.80f, 0.77f, 0.72f), tiling = new Vector2(3f, 3f), smooth = 0.15f }),
        ("base",              true,  new Spec { name = "ChairShell", tex = "fabric", tint = new Color(0.62f, 0.60f, 0.57f), tiling = new Vector2(3f, 3f), smooth = 0.2f }),
        ("black",             true,  new Spec { name = "BlackMetal", tint = new Color(0.05f, 0.05f, 0.05f), smooth = 0.55f, metal = 0.6f }),
        ("daun",              false, new Spec { name = "Leaf",       tint = new Color(0.13f, 0.32f, 0.12f), smooth = 0.45f }),
        ("material.004",      true,  new Spec { name = "ScreenBlack", tint = new Color(0.02f, 0.02f, 0.025f), smooth = 0.92f }),
        ("material.005",      true,  new Spec { name = "ScreenBlack", tint = new Color(0.02f, 0.02f, 0.025f), smooth = 0.92f }),
        ("material.011",      true,  new Spec { name = "ScreenBlack", tint = new Color(0.02f, 0.02f, 0.025f), smooth = 0.92f }),
        ("material",          true,  new Spec { name = "WallPlaster", tex = "wall_plaster", tiling = new Vector2(3f, 3f), smooth = 0.2f }),
        ("material.012",      true,  new Spec { name = "WallPlaster", tex = "wall_plaster", tiling = new Vector2(3f, 3f), smooth = 0.2f }),
        ("no name",           false, new Spec { name = "WallPlaster", tex = "wall_plaster", tiling = new Vector2(3f, 3f), smooth = 0.2f }),
        ("default",           false, new Spec { name = "WallPlaster", tex = "wall_plaster", tiling = new Vector2(3f, 3f), smooth = 0.2f }),
    };

    [MenuItem("VR Meeting/Apply Room And Character Materials")]
    public static void Apply()
    {
        EnsureFolder(MatFolder);
        PrepareTextures();
        int office = RemapOffice();
        int people = RemapCharacters();
        AssetDatabase.SaveAssets();
        Debug.Log("[RoomMaterials] Materials checked: office " + office + ", characters " + people + ".");
    }

    // ---------- office ----------
    static int RemapOffice()
    {
        var importer = AssetImporter.GetAtPath(OfficePath) as ModelImporter;
        if (importer == null) { Debug.LogError("[RoomMaterials] Not found: " + OfficePath); return 0; }

        int count = 0;
        bool changed = false;
        var unmatched = new System.Collections.Generic.List<string>();
        foreach (var src in SourceMaterialNames(OfficePath))
        {
            string lower = src.ToLowerInvariant();
            var rule = Rules.FirstOrDefault(r => r.exact ? lower == r.key : lower.Contains(r.key));
            if (rule.spec == null) { unmatched.Add(src); continue; }
            if (Remap(importer, src, Make(rule.spec))) changed = true;
            count++;
        }
        if (changed) importer.SaveAndReimport();
        if (unmatched.Count > 0)
            Debug.Log("[RoomMaterials] Office materials kept as imported (they have their own textures or colours): " +
                      string.Join(", ", unmatched));
        return count;
    }

    static Material Make(Spec s)
    {
        string path = MatFolder + "/" + s.name + ".mat";
        var m = AssetDatabase.LoadAssetAtPath<Material>(path);
        if (m != null) return m;   // keep your Inspector tweaks on later runs

        m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
        m.SetColor("_BaseColor", s.tint);
        m.SetFloat("_Smoothness", s.smooth);
        m.SetFloat("_Metallic", s.metal);
        if (!string.IsNullOrEmpty(s.tex))
        {
            var albedo = AssetDatabase.LoadAssetAtPath<Texture2D>(TexFolder + "/" + s.tex + "_albedo.png");
            var normal = AssetDatabase.LoadAssetAtPath<Texture2D>(TexFolder + "/" + s.tex + "_normal.png");
            if (albedo != null) { m.SetTexture("_BaseMap", albedo); m.SetTextureScale("_BaseMap", s.tiling); }
            if (normal != null) { m.SetTexture("_BumpMap", normal); m.SetFloat("_BumpScale", s.bump); m.EnableKeyword("_NORMALMAP"); }
        }
        AssetDatabase.CreateAsset(m, path);
        return m;
    }

    static void PrepareTextures()
    {
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { TexFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            var ti = AssetImporter.GetAtPath(path) as TextureImporter;
            if (ti == null) continue;
            bool normal = path.EndsWith("_normal.png");
            bool changed = false;
            if (normal && ti.textureType != TextureImporterType.NormalMap) { ti.textureType = TextureImporterType.NormalMap; changed = true; }
            if (ti.wrapMode != TextureWrapMode.Repeat) { ti.wrapMode = TextureWrapMode.Repeat; changed = true; }
            if (changed) ti.SaveAndReimport();
        }
    }

    // ---------- characters ----------
    static int RemapCharacters()
    {
        int count = 0;
        foreach (var guid in AssetDatabase.FindAssets("t:Model", new[] { BuildFolder }))
        {
            string path = AssetDatabase.GUIDToAssetPath(guid);
            string file = Path.GetFileNameWithoutExtension(path);
            if (!file.StartsWith("rp_") || file.EndsWith("_u3d") || file.EndsWith("_ue4")) continue;

            string texDir = Path.GetDirectoryName(path).Replace('\\', '/') + "/tex";
            var dif = FindTex(texDir, "_dif");
            var norm = FindTex(texDir, "_norm");
            if (dif == null) { Debug.LogWarning("[RoomMaterials] No *_dif texture in " + texDir); continue; }

            var importer = (ModelImporter)AssetImporter.GetAtPath(path);
            bool changed = false;
            foreach (var src in SourceMaterialNames(path))
            {
                string matPath = MatFolder + "/" + src + ".mat";
                var m = AssetDatabase.LoadAssetAtPath<Material>(matPath);
                if (m == null)
                {
                    m = new Material(Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard"));
                    m.SetTexture("_BaseMap", dif);
                    m.SetColor("_BaseColor", Color.white);
                    m.SetFloat("_Smoothness", 0.3f);
                    if (norm != null) { m.SetTexture("_BumpMap", norm); m.EnableKeyword("_NORMALMAP"); }
                    AssetDatabase.CreateAsset(m, matPath);
                }
                if (Remap(importer, src, m)) changed = true;
                count++;
            }
            if (changed) importer.SaveAndReimport();
        }
        return count;
    }

    // Adds the remap only if it is not already there. Returns true if it changed.
    static bool Remap(ModelImporter importer, string source, Material target)
    {
        var id = new AssetImporter.SourceAssetIdentifier(typeof(Material), source);
        if (importer.GetExternalObjectMap().TryGetValue(id, out var current) && current == target) return false;
        importer.AddRemap(id, target);
        return true;
    }

    static Texture2D FindTex(string dir, string suffix)
    {
        if (!AssetDatabase.IsValidFolder(dir)) return null;
        foreach (var guid in AssetDatabase.FindAssets("t:Texture2D", new[] { dir }))
        {
            string p = AssetDatabase.GUIDToAssetPath(guid);
            if (Path.GetFileNameWithoutExtension(p).EndsWith(suffix)) return AssetDatabase.LoadAssetAtPath<Texture2D>(p);
        }
        return null;
    }

    // Names of the materials the FBX itself defines (what remaps are keyed on).
    static string[] SourceMaterialNames(string modelPath)
    {
        var importer = (ModelImporter)AssetImporter.GetAtPath(modelPath);
        var existing = importer.GetExternalObjectMap().Keys.Where(k => k.type == typeof(Material)).Select(k => k.name);
        var embedded = AssetDatabase.LoadAllAssetRepresentationsAtPath(modelPath).OfType<Material>().Select(m => m.name);
        return embedded.Concat(existing).Distinct().ToArray();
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
