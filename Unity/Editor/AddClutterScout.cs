using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Adds a menu item: Tools > Add Clutter Scout.
public static class AddClutterScout
{
    [MenuItem("Tools/Add Clutter Scout")]
    static void Add()
    {
        if (EditorApplication.isPlaying)
        {
            EditorUtility.DisplayDialog("Clutter Scout", "Stop Play first, then try again.", "OK");
            return;
        }
        if (GameObject.Find("My Room") == null)
        {
            EditorUtility.DisplayDialog("Clutter Scout", "Load the room first: Tools > Load My Room.", "OK");
            return;
        }
        GameObject scout = GameObject.Find("Clutter Scout");
        if (scout == null) scout = new GameObject("Clutter Scout");
        if (scout.GetComponent<ClutterScout>() == null) scout.AddComponent<ClutterScout>();
        EditorSceneManager.MarkSceneDirty(scout.scene);
        EditorSceneManager.SaveScene(scout.scene);
        Debug.Log("Clutter Scout added. Press Play, then X on the controller or C on the keyboard.");
    }
}
