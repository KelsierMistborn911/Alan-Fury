using UnityEngine;

/// <summary>Команды напарнику (Skamius). Free — старое свободное следование 5–10 м.</summary>
public enum CompanionCommand { Free, Follow, Wait, Behind, Retreat, HowAreYou, Scout }

/// <summary>
/// Колесо команд напарнику. Зажать O — колесо по центру экрана, мышью выбрать сектор,
/// отпустить O — команда уходит всем SkamiusBrain на сцене. Esc / ПКМ — отмена.
/// В стелсе (Акер крадётся) команда тихая: жест, без субтитра «вслух», Skamius отвечает молча
/// и сам идёт крадучись.
///
/// Вешать на игрока (Player.prefab). Чужие сетевые копии игрока колесо не открывают.
/// Пока колесо открыто — CommandWheel.IsOpen = true (другие скрипты ввода могут это читать).
/// </summary>
[DefaultExecutionOrder(-60)]
public class CommandWheel : MonoBehaviour
{
    [Header("Ввод")]
    public KeyCode openKey = KeyCode.O;
    public KeyCode cancelKey = KeyCode.Escape;
    [Tooltip("Мёртвая зона мыши от точки, где открыли колесо, px (внутри — ничего не выбрано).")]
    public float deadZonePixels = 30f;

    [Header("Вид")]
    public float radiusPixels = 150f;
    public Vector2 itemSize = new Vector2(150f, 34f);
    public int fontSize = 16;

    [Header("Ссылки (пусто — найдёт на этом объекте)")]
    public HumanoidLocomotion locomotion;

    /// <summary>Колесо открыто у локального игрока.</summary>
    public static bool IsOpen { get; private set; }

    /// <summary>Порядок по часовой, первый — сверху.</summary>
    public static readonly CompanionCommand[] Commands =
    {
        CompanionCommand.Follow, CompanionCommand.Wait, CompanionCommand.Behind,
        CompanionCommand.Retreat, CompanionCommand.HowAreYou, CompanionCommand.Scout
    };

    public static string Label(CompanionCommand c)
    {
        switch (c)
        {
            case CompanionCommand.Follow: return "Следуй за мной";
            case CompanionCommand.Wait: return "Жди здесь";
            case CompanionCommand.Behind: return "За мной";
            case CompanionCommand.Retreat: return "Отступи";
            case CompanionCommand.HowAreYou: return "Как дела";
            case CompanionCommand.Scout: return "Разведка";
            default: return "Свободно";
        }
    }

    bool _open;
    Vector2 _openMouse;
    int _selected = -1;
    NetworkPlayer _net;
    GUIStyle _item, _itemSel, _center;

    void Awake()
    {
        if (locomotion == null) locomotion = GetComponent<HumanoidLocomotion>();
        _net = GetComponent<NetworkPlayer>();
    }

    void OnDisable()
    {
        if (_open) Close();
    }

    bool IsLocal => _net == null || !_net.IsSpawned || _net.IsOwner;

    /// <summary>Акер крадётся — команды тихие.</summary>
    public bool IsQuiet => locomotion != null && locomotion.IsSneaking;

    void Update()
    {
        if (!IsLocal) { if (_open) Close(); return; }

        if (!_open)
        {
            if (Input.GetKeyDown(openKey)) Open();
            return;
        }

        if (Input.GetKeyDown(cancelKey) || Input.GetMouseButtonDown(1)) { Close(); return; }

        Vector2 d = (Vector2)Input.mousePosition - _openMouse;
        _selected = d.magnitude < deadZonePixels ? -1 : SectorOf(d);

        if (Input.GetKeyUp(openKey) || !Input.GetKey(openKey))
        {
            int sel = _selected;
            Close();
            if (sel >= 0) Issue(Commands[sel]);
        }
    }

    void Open()
    {
        _open = true;
        IsOpen = true;
        _openMouse = Input.mousePosition;
        _selected = -1;
    }

    void Close()
    {
        _open = false;
        IsOpen = false;
        _selected = -1;
    }

    // Input.mousePosition: y вверх. Сектор 0 — сверху, дальше по часовой.
    static int SectorOf(Vector2 d)
    {
        int n = Commands.Length;
        float ang = Mathf.Atan2(d.x, d.y) * Mathf.Rad2Deg; // 0 = вверх, + по часовой
        if (ang < 0f) ang += 360f;
        float step = 360f / n;
        return Mathf.FloorToInt((ang + step * 0.5f) / step) % n;
    }

    /// <summary>Отдать команду всем напарникам (можно звать из других скриптов).</summary>
    public void Issue(CompanionCommand cmd)
    {
        bool quiet = IsQuiet;
        int got = SkamiusBrain.IssueToAll(cmd, quiet, transform);
        string label = Label(cmd);
        if (got == 0)
        {
            GameMessages.Log("Скамиуса рядом нет — «" + label + "» некому.");
            return;
        }
        if (quiet) GameMessages.Log("(жестом) " + label);
        else GameMessages.Subtitle("Акер: «" + label + "!»");
    }

    void OnGUI()
    {
        if (!_open) return;
        EnsureStyles();

        Vector2 c = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
        int n = Commands.Length;
        Color prev = GUI.color;

        GUI.color = new Color(0f, 0f, 0f, 0.35f);
        float bg = radiusPixels * 2f + itemSize.x;
        GUI.Box(new Rect(c.x - bg * 0.5f, c.y - bg * 0.5f, bg, bg), GUIContent.none);
        GUI.color = prev;

        for (int i = 0; i < n; i++)
        {
            float a = i * (360f / n) * Mathf.Deg2Rad;
            // GUI: y вниз — сверху значит минус
            Vector2 p = c + new Vector2(Mathf.Sin(a), -Mathf.Cos(a)) * radiusPixels;
            Rect r = new Rect(p.x - itemSize.x * 0.5f, p.y - itemSize.y * 0.5f, itemSize.x, itemSize.y);
            bool sel = i == _selected;
            GUI.color = sel ? new Color(1f, 0.85f, 0.4f, 1f) : new Color(1f, 1f, 1f, 0.85f);
            GUI.Box(r, Label(Commands[i]), sel ? _itemSel : _item);
        }

        GUI.color = prev;
        string mid = IsQuiet ? "Тихо (жестом)" : "Команда Скамиусу";
        GUI.Label(new Rect(c.x - 110f, c.y - 14f, 220f, 28f), mid, _center);
    }

    void EnsureStyles()
    {
        if (_item != null) return;
        _item = new GUIStyle(GUI.skin.box) { fontSize = fontSize, alignment = TextAnchor.MiddleCenter };
        _item.normal.textColor = Color.white;
        _itemSel = new GUIStyle(_item) { fontStyle = FontStyle.Bold };
        _itemSel.normal.textColor = new Color(1f, 0.9f, 0.5f);
        _center = new GUIStyle(GUI.skin.label) { fontSize = fontSize - 2, alignment = TextAnchor.MiddleCenter };
        _center.normal.textColor = new Color(1f, 1f, 1f, 0.8f);
    }
}
