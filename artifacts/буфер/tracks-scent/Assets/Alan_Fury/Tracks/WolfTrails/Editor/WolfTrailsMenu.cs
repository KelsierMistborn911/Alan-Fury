using UnityEditor;
using UnityEngine;

/// <summary>Меню Alan Fury → Звериные тропы: гизмо вкл/выкл, добавить сеть в сцену, перестроить.</summary>
public static class WolfTrailsMenu
{
    const string GizmoMenu = "Alan Fury/Звериные тропы/Показывать гизмо";
    const string GizmoPref = "AF_WolfTrails_Gizmos";

    [InitializeOnLoadMethod]
    static void LoadPref()
    {
        WolfTrailNetwork.GizmosEnabled = EditorPrefs.GetBool(GizmoPref, true);
    }

    [MenuItem(GizmoMenu)]
    static void ToggleGizmos()
    {
        WolfTrailNetwork.GizmosEnabled = !WolfTrailNetwork.GizmosEnabled;
        EditorPrefs.SetBool(GizmoPref, WolfTrailNetwork.GizmosEnabled);
        SceneView.RepaintAll();
    }

    [MenuItem(GizmoMenu, true)]
    static bool ToggleGizmosValidate()
    {
        Menu.SetChecked(GizmoMenu, WolfTrailNetwork.GizmosEnabled);
        return true;
    }

    [MenuItem("Alan Fury/Звериные тропы/Добавить в сцену")]
    static void AddToScene()
    {
        var existing = Object.FindObjectOfType<WolfTrailNetwork>();
        if (existing != null)
        {
            Selection.activeObject = existing.gameObject;
            Debug.Log("WolfTrailNetwork уже есть в сцене.");
            return;
        }
        var go = new GameObject("WolfTrailNetwork");
        go.AddComponent<WolfTrailNetwork>();
        go.AddComponent<WolfTrailReader>();
        Undo.RegisterCreatedObjectUndo(go, "Add WolfTrailNetwork");
        Selection.activeObject = go;
    }

    [MenuItem("Alan Fury/Звериные тропы/Перестроить сеть")]
    static void Rebuild()
    {
        var net = Object.FindObjectOfType<WolfTrailNetwork>();
        if (net == null) { Debug.LogWarning("WolfTrailNetwork в сцене нет."); return; }
        net.Rebuild();
        SceneView.RepaintAll();
    }
}
