using UnityEditor;
using UnityEngine;

/// <summary>Меню Alan Fury → Охотничьи тропы: гизмо вкл/выкл, добавить в сцену, другие примеры троп.</summary>
public static class HunterTrailsMenu
{
    const string GizmoMenu = "Alan Fury/Охотничьи тропы/Показывать гизмо";
    const string GizmoPref = "AF_HunterTrails_Gizmos";

    [InitializeOnLoadMethod]
    static void LoadPref()
    {
        HunterTrailNetwork.GizmosEnabled = EditorPrefs.GetBool(GizmoPref, true);
    }

    [MenuItem(GizmoMenu)]
    static void ToggleGizmos()
    {
        HunterTrailNetwork.GizmosEnabled = !HunterTrailNetwork.GizmosEnabled;
        EditorPrefs.SetBool(GizmoPref, HunterTrailNetwork.GizmosEnabled);
        SceneView.RepaintAll();
    }

    [MenuItem(GizmoMenu, true)]
    static bool ToggleGizmosValidate()
    {
        Menu.SetChecked(GizmoMenu, HunterTrailNetwork.GizmosEnabled);
        return true;
    }

    [MenuItem("Alan Fury/Охотничьи тропы/Добавить в сцену")]
    static void AddToScene()
    {
        var existing = Object.FindObjectOfType<HunterTrailNetwork>();
        if (existing != null)
        {
            Selection.activeObject = existing.gameObject;
            Debug.Log("HunterTrailNetwork уже есть в сцене.");
            return;
        }
        var go = new GameObject("HunterTrailNetwork");
        go.AddComponent<HunterTrailNetwork>();
        Undo.RegisterCreatedObjectUndo(go, "Add HunterTrailNetwork");
        Selection.activeObject = go;
        if (Object.FindObjectOfType<WolfTrailNetwork>() == null)
            Debug.Log("Звериных троп (WolfTrailNetwork) в сцене нет — ключевые точки посчитаны формулой. " +
                      "Для точного совпадения: Alan Fury → Звериные тропы → Добавить в сцену.");
    }

    [MenuItem("Alan Fury/Охотничьи тропы/Другие примеры троп")]
    static void Reroll()
    {
        var net = Object.FindObjectOfType<HunterTrailNetwork>();
        if (net == null) { Debug.LogWarning("HunterTrailNetwork в сцене нет."); return; }
        Undo.RecordObject(net, "Reroll hunter trails");
        net.seedSalt++;
        net.Rebuild();
        EditorUtility.SetDirty(net);
        SceneView.RepaintAll();
    }
}
