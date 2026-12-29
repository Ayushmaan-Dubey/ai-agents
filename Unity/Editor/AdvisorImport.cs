using System.IO;
using UnityEditor;
using UnityEngine;

// Makes sure Unity imports the agents' bodies the right way. Runs by itself.
static class AdvisorImport
{
    [InitializeOnLoadMethod]
    static void Check() { EditorApplication.delayCall += Fix; }

    static void Fix()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        foreach (string who in new[] { "Advisor", "Scout", "Skeptic" }) FixOne(who, "Assets/Resources/" + who + "/");
    }

    static void FixOne(string who, string folder)
    {
        if (!Directory.Exists(folder)) return;
        var model = AssetImporter.GetAtPath(folder + who + ".fbx") as ModelImporter;
        if (model != null && (model.animationType != ModelImporterAnimationType.Legacy
                              || model.materialImportMode != ModelImporterMaterialImportMode.None))
        {
            model.animationType = ModelImporterAnimationType.Legacy;
            model.materialImportMode = ModelImporterMaterialImportMode.None;
            model.importAnimation = true;
            model.importBlendShapes = true;
            model.SaveAndReimport();
            Debug.Log("The " + who + "'s body is ready.");
        }
        foreach (string file in Directory.GetFiles(folder))
        {
            string path = folder + Path.GetFileName(file);
            if (path.EndsWith("_normal.jpg"))
            {
                var bumps = AssetImporter.GetAtPath(path) as TextureImporter;
                if (bumps == null || bumps.textureType == TextureImporterType.NormalMap) continue;
                bumps.textureType = TextureImporterType.NormalMap;
                bumps.SaveAndReimport();
            }
            else if (path.EndsWith("_hair.png"))
            {
                var hair = AssetImporter.GetAtPath(path) as TextureImporter;
                if (hair == null || hair.alphaIsTransparency) continue;
                hair.alphaIsTransparency = true;
                hair.SaveAndReimport();
            }
        }
    }
}
