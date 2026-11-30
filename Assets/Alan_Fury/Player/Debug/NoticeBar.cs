using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// ОТЛАДКА. Вертикальная шкала обнаружения (Notice01) над врагом.
/// Пустая часть — тёмно-серая, заполнение снизу вверх, цвет жёлтый → красный по мере роста Notice01.
/// При IsLocked заполнение чисто красное, фон с красным оттенком.
/// Вешается автоматически (NoticeBarSpawner) на все объекты с NpcPerception / WerewolfPerception,
/// пересканирует сцену раз в секунду (подгружаемые локации, спавн врагов).
/// F9 — вкл/выкл всех шкал сразу (общий флаг NoticeBar.Visible).
/// Ничего в существующих скриптах не меняет — только читает Notice01 / IsLocked.
/// </summary>
[DisallowMultipleComponent]
public class NoticeBar : MonoBehaviour
{
    // ---------- Общие настройки (для всех шкал) ----------
    /// <summary>Общий флаг видимости всех шкал (переключается F9).</summary>
    public static bool Visible = true;
    /// <summary>Показывать только в редакторе и Development Build.</summary>
    public static bool OnlyInDevBuilds = true;
    /// <summary>Клавиша общего вкл/выкл. None — без клавиши.</summary>
    public static KeyCode ToggleKey = KeyCode.F9;
    /// <summary>Если false — спавнер не вешает шкалы автоматически.</summary>
    public static bool AutoAttach = true;

    public static bool AllowedInThisBuild => !OnlyInDevBuilds || Application.isEditor || Debug.isDebugBuild;

    [Header("Вкл/выкл")]
    [Tooltip("Показывать шкалу именно этого врага (общий флаг F9 — NoticeBar.Visible).")]
    public bool showBar = true;

    [Header("Позиция и вид")]
    [Tooltip("Высота над корнем врага (м). Если 0 — из CharacterController, без него +2 м.")]
    public float headHeight = 0f;
    [Tooltip("Насколько выше головы (м), если высота взята из CharacterController.")]
    public float aboveHead = 0.5f;
    [Tooltip("Ширина шкалы (м).")]
    public float barWidth = 0.18f;
    [Tooltip("Высота шкалы (м).")]
    public float barHeight = 1.1f;
    public Color backColor = new Color(0.15f, 0.15f, 0.15f, 0.85f);
    public Color lockedBackColor = new Color(0.35f, 0.08f, 0.08f, 0.9f);
    public Color lowColor = new Color(1f, 0.9f, 0.1f, 1f);   // жёлтый
    public Color highColor = new Color(1f, 0.1f, 0.05f, 1f); // красный
    [Tooltip("Sorting Order фона; заполнение рисуется на +1.")]
    public int sortingOrder = 500;

    NpcPerception _npc;
    WerewolfPerception _wolf;
    CharacterController _cc;
    Transform _rootTf;
    SpriteRenderer _back, _fill;
    Transform _fillTf;
    Camera _cam;

    static Sprite s_sprite;

    void Awake()
    {
        if (!AllowedInThisBuild)
        {
            enabled = false;
            return;
        }

        _npc = GetComponent<NpcPerception>();
        if (_npc == null) _npc = GetComponentInParent<NpcPerception>();
        _wolf = GetComponent<WerewolfPerception>();
        if (_wolf == null) _wolf = GetComponentInParent<WerewolfPerception>();
        _cc = GetComponentInParent<CharacterController>();

        Sprite sp = GetSprite();

        var root = new GameObject("NoticeBar");
        _rootTf = root.transform;

        var back = new GameObject("Back");
        back.transform.SetParent(_rootTf, false);
        _back = back.AddComponent<SpriteRenderer>();
        _back.sprite = sp;

        var fill = new GameObject("Fill");
        _fillTf = fill.transform;
        _fillTf.SetParent(_rootTf, false);
        _fill = fill.AddComponent<SpriteRenderer>();
        _fill.sprite = sp;

        root.SetActive(false);
    }

    void OnDisable()
    {
        if (_rootTf != null) _rootTf.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (_rootTf != null) Destroy(_rootTf.gameObject);
    }

    void LateUpdate()
    {
        if (_rootTf == null) return;

        bool hasSource = (_npc != null && _npc.isActiveAndEnabled) || (_wolf != null && _wolf.isActiveAndEnabled);
        bool show = Visible && showBar && hasSource;
        if (!show)
        {
            if (_rootTf.gameObject.activeSelf) _rootTf.gameObject.SetActive(false);
            return;
        }
        if (!_rootTf.gameObject.activeSelf) _rootTf.gameObject.SetActive(true);

        float notice;
        bool locked;
        if (_npc != null && _npc.isActiveAndEnabled) { notice = _npc.Notice01; locked = _npc.IsLocked; }
        else { notice = _wolf.Notice01; locked = _wolf.IsLocked; }
        notice = Mathf.Clamp01(notice);

        // Позиция: над головой по CharacterController, иначе +2 м над корнем врага.
        Vector3 basePos;
        float h;
        if (headHeight > 0f)
        {
            basePos = transform.position;
            h = headHeight;
        }
        else if (_cc != null)
        {
            basePos = _cc.transform.position;
            h = (_cc.center.y + _cc.height * 0.5f) * _cc.transform.lossyScale.y + aboveHead;
        }
        else
        {
            basePos = transform.position;
            h = 2f;
        }
        _rootTf.position = basePos + Vector3.up * h;

        // Билборд: смотрит туда же, куда камера (орто и перспектива).
        if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        if (_cam != null) _rootTf.rotation = _cam.transform.rotation;

        // Спрайт 1x1 м с пивотом снизу: масштаб = размер в метрах.
        _rootTf.localScale = Vector3.one;
        _back.transform.localScale = new Vector3(barWidth, barHeight, 1f);
        _back.color = locked ? lockedBackColor : backColor;
        _back.sortingOrder = sortingOrder;

        // Заполнение чуть уже фона, растёт снизу вверх.
        _fillTf.localScale = new Vector3(barWidth * 0.8f, barHeight * notice, 1f);
        _fill.enabled = notice > 0.0001f;
        _fill.color = locked ? highColor : Color.Lerp(lowColor, highColor, notice);
        _fill.sortingOrder = sortingOrder + 1;
    }

    static Sprite GetSprite()
    {
        if (s_sprite != null) return s_sprite;
        var tex = new Texture2D(1, 1, TextureFormat.RGBA32, false);
        tex.SetPixel(0, 0, Color.white);
        tex.Apply();
        tex.filterMode = FilterMode.Point;
        // pixelsPerUnit = 1 → спрайт 1x1 м, пивот внизу по центру.
        s_sprite = Sprite.Create(tex, new Rect(0, 0, 1, 1), new Vector2(0.5f, 0f), 1f);
        return s_sprite;
    }

    // ---------- Автоподключение ----------

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        // На случай выключенного Domain Reload.
        Visible = true;
        s_sprite = null;
        NoticeBarSpawner.Instance = null;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap()
    {
        if (!AllowedInThisBuild || NoticeBarSpawner.Instance != null) return;
        var go = new GameObject("NoticeBarSpawner");
        go.hideFlags = HideFlags.NotEditable;
        DontDestroyOnLoad(go);
        NoticeBarSpawner.Instance = go.AddComponent<NoticeBarSpawner>();
    }
}

/// <summary>
/// ОТЛАДКА. Создаётся автоматически (NoticeBar.Bootstrap). Раз в rescanInterval секунд
/// ищет NpcPerception / WerewolfPerception и вешает NoticeBar, если его ещё нет.
/// Также обрабатывает F9 (общий флаг NoticeBar.Visible).
/// </summary>
public class NoticeBarSpawner : MonoBehaviour
{
    public static NoticeBarSpawner Instance;

    [Tooltip("Как часто искать новых врагов (с).")]
    public float rescanInterval = 1f;

    float _nextScan;

    void OnEnable()
    {
        SceneManager.sceneLoaded += OnSceneLoaded;
    }

    void OnDisable()
    {
        SceneManager.sceneLoaded -= OnSceneLoaded;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void OnSceneLoaded(Scene s, LoadSceneMode m)
    {
        _nextScan = 0f; // пересканировать в ближайшем Update
    }

    void Update()
    {
        if (NoticeBar.ToggleKey != KeyCode.None && Input.GetKeyDown(NoticeBar.ToggleKey))
            NoticeBar.Visible = !NoticeBar.Visible;

        if (!NoticeBar.AutoAttach || Time.unscaledTime < _nextScan) return;
        _nextScan = Time.unscaledTime + Mathf.Max(0.1f, rescanInterval);
        Scan();
    }

    static void Scan()
    {
        var npcs = Object.FindObjectsOfType<NpcPerception>(true);
        for (int i = 0; i < npcs.Length; i++)
        {
            var p = npcs[i];
            if (p != null && p.GetComponent<NoticeBar>() == null) p.gameObject.AddComponent<NoticeBar>();
        }
        var wolves = Object.FindObjectsOfType<WerewolfPerception>(true);
        for (int i = 0; i < wolves.Length; i++)
        {
            var p = wolves[i];
            if (p != null && p.GetComponent<NoticeBar>() == null) p.gameObject.AddComponent<NoticeBar>();
        }
    }
}
