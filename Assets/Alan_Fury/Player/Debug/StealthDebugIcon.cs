using UnityEngine;

/// <summary>
/// ОТЛАДКА. Иконка скрытности над головой игрока.
/// IsSneaking и не обнаружен → закрытый глаз; обнаружен любым ИИ → открытый глаз.
/// «Обнаружен» = NpcPerception / WerewolfPerception с IsLocked и целью == этот игрок
/// (опционально: Notice01 >= noticeThreshold).
/// Вешать на корень игрока (рядом с HumanoidLocomotion / PlayerMovement3D).
/// Ничего в существующих скриптах не меняет — только читает.
/// </summary>
[DisallowMultipleComponent]
public class StealthDebugIcon : MonoBehaviour
{
    [Header("Вкл/выкл")]
    [Tooltip("Общий выключатель отладочной иконки.")]
    public bool showIcon = true;
    [Tooltip("Клавиша быстрого вкл/выкл в игре. None — без клавиши.")]
    public KeyCode toggleKey = KeyCode.F8;
    [Tooltip("Показывать только в редакторе и Development Build.")]
    public bool onlyInDevBuilds = true;

    [Header("Спрайты (Texture Type = Sprite (2D and UI))")]
    public Sprite closedEye;   // stealth_closed.png
    public Sprite openEye;     // stealth_open.png

    [Header("Позиция и вид")]
    [Tooltip("Высота над корнем игрока (м). Если 0 — берётся из CharacterController.height.")]
    public float headHeight = 0f;
    [Tooltip("Насколько выше головы (м).")]
    public float aboveHead = 0.6f;
    [Tooltip("Размер иконки в мире (м, по ширине).")]
    public float iconSize = 0.8f;
    public Color closedColor = Color.white;
    public Color openColor = new Color(1f, 0.35f, 0.3f, 1f);
    [Tooltip("Sorting Order спрайта, чтобы рисовался поверх.")]
    public int sortingOrder = 500;

    [Header("Обнаружение")]
    [Tooltip("Также считать обнаруженным, если чья-то шкала Notice01 >= порога. 0 — только IsLocked.")]
    [Range(0f, 1f)] public float noticeThreshold = 0f;
    [Tooltip("Как часто искать NPC с восприятием (с).")]
    public float rescanInterval = 1f;
    [Tooltip("Показывать открытый глаз, даже если игрок не в стелсе, но его обнаружили.")]
    public bool showOpenWhenNotSneaking = false;

    /// <summary>Текущий результат проверки (можно читать из других отладочных скриптов).</summary>
    public bool IsDetected { get; private set; }

    HumanoidLocomotion _loco;
    CharacterController _cc;
    Transform _iconTf;
    SpriteRenderer _sr;
    Camera _cam;

    NpcPerception[] _npcs = new NpcPerception[0];
    WerewolfPerception[] _wolves = new WerewolfPerception[0];
    float _nextScan;

    void Awake()
    {
        _loco = GetComponent<HumanoidLocomotion>();
        _cc = GetComponent<CharacterController>();

        if (onlyInDevBuilds && !Application.isEditor && !Debug.isDebugBuild)
        {
            enabled = false;
            return;
        }

        var go = new GameObject("StealthDebugIcon");
        go.hideFlags = HideFlags.DontSave;
        _iconTf = go.transform;
        _sr = go.AddComponent<SpriteRenderer>();
        _sr.sortingOrder = sortingOrder;
        go.SetActive(false);
    }

    void OnDisable()
    {
        if (_iconTf != null) _iconTf.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (_iconTf != null) Destroy(_iconTf.gameObject);
    }

    void Update()
    {
        if (toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
            showIcon = !showIcon;

        if (Time.time >= _nextScan)
        {
            _nextScan = Time.time + Mathf.Max(0.1f, rescanInterval);
            _npcs = FindObjectsOfType<NpcPerception>();
            _wolves = FindObjectsOfType<WerewolfPerception>();
        }
        IsDetected = ComputeDetected();
    }

    void LateUpdate()
    {
        if (_iconTf == null) return;

        bool sneaking = _loco != null && _loco.IsSneaking;
        bool show = showIcon && (sneaking || (showOpenWhenNotSneaking && IsDetected));
        Sprite sprite = IsDetected ? openEye : closedEye;
        if (!show || sprite == null)
        {
            if (_iconTf.gameObject.activeSelf) _iconTf.gameObject.SetActive(false);
            return;
        }
        if (!_iconTf.gameObject.activeSelf) _iconTf.gameObject.SetActive(true);

        _sr.sprite = sprite;
        _sr.color = IsDetected ? openColor : closedColor;
        _sr.sortingOrder = sortingOrder;

        float h = headHeight > 0f ? headHeight
                : (_cc != null ? (_cc.center.y + _cc.height * 0.5f) * transform.lossyScale.y : 2f);
        _iconTf.position = transform.position + Vector3.up * (h + aboveHead);

        // Билборд: смотрит туда же, куда камера (работает и для орто, и для перспективы).
        if (_cam == null || !_cam.isActiveAndEnabled) _cam = Camera.main;
        if (_cam != null) _iconTf.rotation = _cam.transform.rotation;

        float w = sprite.bounds.size.x;
        float s = w > 0.0001f ? iconSize / w : 1f;
        _iconTf.localScale = new Vector3(s, s, s);
    }

    bool ComputeDetected()
    {
        Transform me = transform;
        for (int i = 0; i < _npcs.Length; i++)
        {
            var p = _npcs[i];
            if (p == null || !p.isActiveAndEnabled || !IsMe(p.player, me)) continue;
            if (p.IsLocked || (noticeThreshold > 0f && p.Notice01 >= noticeThreshold)) return true;
        }
        for (int i = 0; i < _wolves.Length; i++)
        {
            var p = _wolves[i];
            if (p == null || !p.isActiveAndEnabled || !IsMe(p.player, me)) continue;
            if (p.IsLocked || (noticeThreshold > 0f && p.Notice01 >= noticeThreshold)) return true;
        }
        return false;
    }

    static bool IsMe(Transform target, Transform me)
    {
        return target != null && (target == me || target.IsChildOf(me));
    }
}