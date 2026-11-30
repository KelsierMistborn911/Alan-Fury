using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Окно статуса стай в игре (меню разработчика).
/// F12 — открыть/закрыть. Перетаскиваемое OnGUI.
/// Стаи разделены отступом. У каждой — фаза и раскрывающийся список волков.
/// Под волком: занятость, роль, Live/Abstract, гекс, дистанция, жив.
/// </summary>
public class PackStatusWindow : MonoBehaviour
{
    public KeyCode toggleKey = KeyCode.F12;
    public bool show = false;

    Rect _window = new Rect(20f, 40f, 420f, 520f);
    Vector2 _scroll;
    readonly Dictionary<int, bool> _open = new Dictionary<int, bool>();

    void Update()
    {
        if (Input.GetKeyDown(toggleKey))
            show = !show;
    }

    void OnGUI()
    {
        if (!show) return;
        _window = GUILayout.Window(GetInstanceID(), _window, DrawWindow, "Статус стай (F12)");
    }

    void DrawWindow(int id)
    {
        var packs = FindObjectsOfType<WerewolfPackManager>();
        if (packs == null || packs.Length == 0)
        {
            GUILayout.Label("Нет стай на сцене.");
            GUI.DragWindow();
            return;
        }

        _scroll = GUILayout.BeginScrollView(_scroll);

        for (int p = 0; p < packs.Length; p++)
        {
            var pack = packs[p];
            if (pack == null) continue;

            GUILayout.Space(8f);
            GUILayout.Label($"Стая {p + 1}  ·  фаза: {pack.Phase}", GUI.skin.box);

            var wolves = pack.Wolves;
            if (wolves == null || wolves.Count == 0)
            {
                GUILayout.Label("  (нет волков)");
                continue;
            }

            for (int i = 0; i < wolves.Count; i++)
            {
                var agent = wolves[i];
                if (agent == null || agent.Transform == null) continue;

                int idKey = agent.Transform.GetInstanceID();
                if (!_open.ContainsKey(idKey)) _open[idKey] = false;

                string name = agent.Transform.name;
                string header = $"{name}  ·  {(agent.IsAlive ? "жив" : "мёртв")}";
                _open[idKey] = GUILayout.Toggle(_open[idKey], header, "Button");

                if (!_open[idKey]) continue;

                DrawWolf(pack, agent);
            }
        }

        GUILayout.EndScrollView();
        GUI.DragWindow();
    }

    void DrawWolf(WerewolfPackManager pack, WerewolfPackManager.IPackAgent agent)
    {
        GUILayout.BeginVertical(GUI.skin.box);

        pack.GetOccupation(agent.Transform, out var job, out int hex);
        GUILayout.Label($"Занятость: {job}");

        var brain = agent.Transform.GetComponent<WerewolfAttackBrain>();
        string role = brain != null ? brain.CurrentRole.ToString() : "—";
        GUILayout.Label($"Роль: {role}");

        var duty = agent.Transform.GetComponent<WolfDuty>();
        string mode = duty != null ? (duty.live ? "Live" : "Abstract") : "—";
        GUILayout.Label($"Режим: {mode}");

        if (job == WerewolfPackManager.Occupation.Patrol)
            GUILayout.Label($"Гекс патруля: {hex}");

        Transform player = pack.player;
        if (player == null && PlayerRegistry.Instance != null)
            player = PlayerRegistry.Instance.GetNearest(agent.Transform.position);
        if (player != null)
        {
            float dist = Vector3.Distance(agent.Transform.position, player.position);
            GUILayout.Label($"До игрока: {dist:0.0} м");
        }
        else
            GUILayout.Label("До игрока: —");

        GUILayout.Label(agent.IsAlive ? "Статус: жив" : "Статус: мёртв");

        GUILayout.EndVertical();
    }
}
