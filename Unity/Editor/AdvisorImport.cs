using UnityEditor;
using UnityEngine;

// Makes sure Unity imports the Advisor's body the right way. Runs by itself.
static class AdvisorImport
{
    [InitializeOnLoadMethod]
    static void Check() { EditorApplication.delayCall += Fix; }

    static void Fix()
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        const string folder = "Assets/Resources/Advisor/";

        var model = AssetImporter.GetAtPath(folder + "Advisor.fbx") as ModelImporter;
        if (model != null && (model.animationType != ModelImporterAnimationType.Legacy
                              || model.materialImportMode != ModelImporterMaterialImportMode.None))
        {
            model.animationType = ModelImporterAnimationType.Legacy;
            model.materialImportMode = ModelImporterMaterialImportMode.None;
            model.importAnimation = true;
            model.importBlendShapes = true;
            model.SaveAndReimport();
            Debug.Log("The Advisor's body is ready.");
        }
        foreach (string name in new[] { "Advisor_body_normal.jpg", "Advisor_head_normal.jpg" })
        {
            var bumps = AssetImporter.GetAtPath(folder + name) as TextureImporter;
            if (bumps == null || bumps.textureType == TextureImporterType.NormalMap) continue;
            bumps.textureType = TextureImporterType.NormalMap;
            bumps.SaveAndReimport();
        }
        var hair = AssetImporter.GetAtPath(folder + "Advisor_hair.png") as TextureImporter;
        if (hair != null && !hair.alphaIsTransparency)
        {
            hair.alphaIsTransparency = true;
            hair.SaveAndReimport();
        }
    }
}
