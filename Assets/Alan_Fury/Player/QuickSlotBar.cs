using System;
using UnityEngine;

/// <summary>Какое действие висит в слоте заклинаний.</summary>
public enum QuickSpellKind
{
    None = 0,
    HealBeam = 1,    // лечение Акера + включение «луча» для Скамиуса
    Shield = 2,      // щит (пока: достать / убрать щит в руке)
    LightPillar = 3, // столб света в точке под курсором
    BlindFlash = 4   // вспышка вокруг Акера
}

[Serializable]
public class QuickSpell
{
    public string title = "—";
    public QuickSpellKind kind = QuickSpellKind.None;
    [Tooltip("Мана за каст (0 — бесплатно).")]
    public float manaCost = 15f;
    [Tooltip("Перезарядка слота, секунды.")]
    public float cooldown = 0.6f;
    public Color tint = new Color(0.55f, 0.8f, 1f, 1f);
}

/// <summary>
/// Развязка с лучом Скамиуса. Q1 в панели заклинаний переключает Active.
/// Скамиус (SkamiusBrain / луч) может подписаться на OnBeamToggled
/// или принять SendMessage("OnBeamSlot", bool) — без обязательного получателя.
/// </summary>
public static class SkamiusBeamLink
{
    public static bool Active { get; private set; }
    public static event Action<bool> OnBeamToggled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Active = false;
        OnBeamToggled = null;
    }

    public static void Set(bool on)
    {
        if (Active == on) return;
        Active = on;
        OnBeamToggled?.Invoke(on);
        var brains = UnityEngine.Object.FindObjectsOfType<SkamiusBrain>();
        for (int i = 0; i < brains.Length; i++)
            brains[i].gameObject.SendMessage("OnBeamSlot", on, SendMessageOptions.DontRequireReceiver);
    }
}

/// <summary>
/// Две строки быстрых слотов внизу экрана (OnGUI, как SpellHud / InvestitureHud).
/// Нижняя — пояс (4 клетки, расходники из сумки), по умолчанию в фокусе.
/// Верхняя — заклинания (чуть выше и «позади», слева тусклая Q). Q переключает строки.
/// В режиме заклинаний цифры 1–4 запускают слоты Q1–Q4 и НЕ доходят до меча/щита/фокуса
/// (см. CapturesDigits). Вешать на игрока.
/// </summary>
[DefaultExecutionOrder(-100)]
public class QuickSlotBar : MonoBehaviour
{
    public static QuickSlotBar Instance { get; private set; }

    /// <summary>(индекс слота 0..3, что за заклинание).</summary>
    public static event Action<int, QuickSpellKind> OnSpellSlotActivated;
    /// <summary>true — активна строка заклинаний.</summary>
    public static event Action<bool> OnRowChanged;

    public static bool SpellRowActive => Instance != null && Instance.enabled && Instance._spellRow;

    /// <summary>Цифры 1–4 сейчас принадлежат панели заклинаний (в т.ч. в кадре, где слот только что сработал).</summary>
    public static bool CapturesDigits =>
        Instance != null && Instance.enabled && (Instance._spellRow || Instance._digitFrame == Time.frameCount);

    /// <summary>Клавиша занята панелью (Q) — боёвка не должна её использовать.</summary>
    public static bool ClaimsKey(KeyCode k) =>
        Instance != null && Instance.enabled && Instance.visible && k != KeyCode.None && k == Instance.toggleKey;

    [Header("Ввод")]
    public KeyCode toggleKey = KeyCode.Q;
    [Tooltip("Клавиши пояса (1–4 заняты мечом/щитом/голосом/фокусом, поэтому Z X V B).")]
    public KeyCode[] beltKeys = { KeyCode.Z, KeyCode.X, KeyCode.V, KeyCode.B };
    [Tooltip("После каста вернуться на пояс (цифры снова двигают меч/щит).")]
    public bool autoReturnToBelt = true;
    [Tooltip("Секунд бездействия в строке заклинаний до возврата на пояс. 0 = не возвращать.")]
    public float idleReturnSeconds = 6f;

    [Header("Вид")]
    public bool visible = true;
    public float slotSize = 58f;
    public float gap = 8f;
    public float bottomMargin = 26f;
    [Tooltip("Масштабировать по высоте экрана (1080 = 1).")]
    public bool scaleWithScreen = true;
    public float focusSpeed = 9f;
    [Tooltip("Шрифт для буквы Q. Пусто — системный каллиграфический (Gabriola / Palatino / Georgia).")]
    public Font magicFont;

    [Header("Пояс")]
    [Tooltip("Предметы пояса (из сумки). Пустые слоты добиваются расходниками автоматически.")]
    public ItemData[] beltItems = new ItemData[4];
    public bool autoFillBelt = true;

    [Header("Заклинания (Q1–Q4)")]
    public QuickSpell[] spells = DefaultSpells();
    [Tooltip("Q1: при включении луча ещё и лечить Акера.")]
    public bool healOnBeamOn = true;

    PlayerResources resources;
    Inventory inventory;
    SpellController caster;
    SpellComposer composer;
    HumanoidCombat combat;

    bool _spellRow;
    float _focus;
    float _lastAct;
    int _digitFrame = -1;
    float _nextRefresh;
    readonly float[] _cdEnd = new float[4];
    readonly float[] _cdLen = new float[4];
    readonly float[] _flashAt = new float[4];
    readonly bool[] _autoFilled = new bool[4];
    readonly Sprite[] _beltSprite = new Sprite[4];
    readonly int[] _beltCount = new int[4];
    readonly string[] _beltCountText = new string[4];
    readonly string[] _beltKeyText = new string[4];
    readonly string[] _spellKeyText = { "1", "2", "3", "4" };
    readonly string[] _costText = new string[4];
    string _toast;
    float _toastUntil;

    Texture2D _white;
    GUIStyle _small, _title, _count, _toastStyle, _qStyle, _hint;
    Font _osFont;
    bool _osFontTried;

    static QuickSpell[] DefaultSpells()
    {
        return new[]
        {
            new QuickSpell { title = "Лечение\nЛуч", kind = QuickSpellKind.HealBeam, manaCost = 15f, cooldown = 1.0f, tint = new Color(0.40f, 1.00f, 0.55f) },
            new QuickSpell { title = "Щит", kind = QuickSpellKind.Shield, manaCost = 0f, cooldown = 0.4f, tint = new Color(0.55f, 0.75f, 1.00f) },
            new QuickSpell { title = "Столб\nсвета", kind = QuickSpellKind.LightPillar, manaCost = 20f, cooldown = 1.5f, tint = new Color(1.00f, 0.85f, 0.45f) },
            new QuickSpell { title = "Вспышка", kind = QuickSpellKind.BlindFlash, manaCost = 15f, cooldown = 2.0f, tint = new Color(1.00f, 0.97f, 0.75f) }
        };
    }

    void Awake()
    {
        Instance = this;
        resources = GetComponent<PlayerResources>();
        inventory = GetComponent<Inventory>();
        caster = GetComponent<SpellController>();
        composer = GetComponent<SpellComposer>();
        combat = GetComponent<HumanoidCombat>();
        if (spells == null || spells.Length != 4) spells = DefaultSpells();
        if (beltItems == null || beltItems.Length != 4) beltItems = new ItemData[4];
        if (beltKeys == null || beltKeys.Length != 4) beltKeys = new[] { KeyCode.Z, KeyCode.X, KeyCode.V, KeyCode.B };
        RebuildLabels();
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    void OnValidate()
    {
        if (beltKeys != null && beltKeys.Length == 4 && spells != null && spells.Length == 4)
            RebuildLabels();
    }

    void RebuildLabels()
    {
        for (int i = 0; i < 4; i++)
        {
            _beltKeyText[i] = beltKeys != null && i < beltKeys.Length && beltKeys[i] != KeyCode.None ? beltKeys[i].ToString() : "";
            _costText[i] = spells != null && i < spells.Length && spells[i].manaCost > 0f
                ? Mathf.RoundToInt(spells[i].manaCost).ToString() : "";
        }
    }

    // ==================== Ввод ====================

    void Update()
    {
        if (resources == null) resources = GetComponent<PlayerResources>();
        if (caster == null) caster = GetComponent<SpellController>();
        if (composer == null) composer = GetComponent<SpellComposer>();
        if (inventory == null) inventory = GetComponent<Inventory>();
        if (combat == null) combat = GetComponent<HumanoidCombat>();

        _focus = Mathf.MoveTowards(_focus, _spellRow ? 1f : 0f, Time.unscaledDeltaTime * Mathf.Max(0.1f, focusSpeed));

        if (Time.unscaledTime >= _nextRefresh)
        {
            _nextRefresh = Time.unscaledTime + 0.4f;
            RefreshBelt();
        }

        if (resources != null && resources.IsDead) { SetRow(false); return; }
        if (CommandWheel.IsOpen) return;
        if (_spellRow && composer != null && composer.IsComposing) { SetRow(false); return; }

        if (toggleKey != KeyCode.None && Input.GetKeyDown(toggleKey))
        {
            if (composer == null || !composer.IsComposing)
                SetRow(!_spellRow);
        }

        if (_spellRow)
        {
            if (idleReturnSeconds > 0f && Time.unscaledTime - _lastAct > idleReturnSeconds)
            {
                SetRow(false);
                return;
            }
            for (int i = 0; i < 4; i++)
            {
                if (Input.GetKeyDown(KeyCode.Alpha1 + i) || Input.GetKeyDown(KeyCode.Keypad1 + i))
                {
                    _digitFrame = Time.frameCount;
                    _lastAct = Time.unscaledTime;
                    ActivateSpell(i);
                    break;
                }
            }
        }
        else
        {
            for (int i = 0; i < 4; i++)
                if (beltKeys[i] != KeyCode.None && Input.GetKeyDown(beltKeys[i]))
                    UseBelt(i);
        }
    }

    void SetRow(bool spellRow)
    {
        if (_spellRow == spellRow) return;
        _spellRow = spellRow;
        _lastAct = Time.unscaledTime;
        OnRowChanged?.Invoke(spellRow);
    }

    // ==================== Заклинания ====================

    void ActivateSpell(int i)
    {
        var sp = spells[i];
        if (sp == null || sp.kind == QuickSpellKind.None) { Toast("Q" + (i + 1) + ": пусто"); return; }
        if (Time.time < _cdEnd[i]) return;

        if (!PerformSpell(i, sp)) return;

        _cdEnd[i] = Time.time + sp.cooldown;
        _cdLen[i] = sp.cooldown;
        _flashAt[i] = Time.unscaledTime;
        OnSpellSlotActivated?.Invoke(i, sp.kind);
        if (autoReturnToBelt) SetRow(false);
    }

    bool PerformSpell(int i, QuickSpell sp)
    {
        string q = "Q" + (i + 1) + " · ";
        switch (sp.kind)
        {
            case QuickSpellKind.HealBeam:
            {
                bool on = !SkamiusBeamLink.Active;
                SkamiusBeamLink.Set(on);
                string msg = q + "Луч Скамиуса: " + (on ? "ВКЛ" : "ВЫКЛ");
                if (on && healOnBeamOn && caster != null)
                {
                    if (caster.CastQuick(SpellId.SelfHealBurst, sp.manaCost)) msg += " · лечение";
                    else msg += " · мало маны для лечения";
                }
                Toast(msg);
                return true;
            }
            case QuickSpellKind.Shield:
            {
                if (combat == null) { Toast(q + "Щит: нет боевого модуля"); return false; }
                combat.ToggleShield();
                Toast(q + "Щит");
                return true;
            }
            case QuickSpellKind.LightPillar:
            case QuickSpellKind.BlindFlash:
            {
                var id = sp.kind == QuickSpellKind.LightPillar ? SpellId.LightPillar : SpellId.BlindFlash;
                if (caster == null) { Toast(q + "нет SpellController"); return false; }
                if (!caster.CastQuick(id, sp.manaCost))
                {
                    Toast(q + "не хватает маны (" + Mathf.RoundToInt(sp.manaCost) + ")");
                    return false;
                }
                Toast(q + sp.title.Replace("\n", " "));
                return true;
            }
        }
        return false;
    }

    // ==================== Пояс ====================

    void UseBelt(int i)
    {
        var it = beltItems[i];
        if (it == null || inventory == null) { Toast("Пояс " + (i + 1) + ": пусто"); return; }
        int idx = -1;
        var slots = inventory.Slots;
        for (int s = 0; s < slots.Count; s++)
            if (!slots[s].IsEmpty && slots[s].item == it) { idx = s; break; }
        if (idx < 0) { Toast(it.itemName + ": нет в сумке"); return; }
        if (inventory.Use(idx)) Toast(it.itemName);
        else Toast(it.itemName + ": нельзя применить");
        RefreshBelt();
    }

    void RefreshBelt()
    {
        if (inventory == null)
        {
            for (int i = 0; i < 4; i++) { _beltSprite[i] = null; _beltCount[i] = 0; _beltCountText[i] = ""; }
            return;
        }

        for (int i = 0; i < 4; i++)
        {
            var it = beltItems[i];
            if (it != null && autoFillBelt && _autoFilled[i] && inventory.CountOf(it) <= 0)
            {
                beltItems[i] = null;
                _autoFilled[i] = false;
            }
        }

        if (autoFillBelt)
        {
            var slots = inventory.Slots;
            for (int i = 0; i < 4; i++)
            {
                if (beltItems[i] != null) continue;
                for (int s = 0; s < slots.Count; s++)
                {
                    var sl = slots[s];
                    if (sl.IsEmpty || !sl.item.CanUse) continue;
                    bool taken = false;
                    for (int j = 0; j < 4; j++) if (beltItems[j] == sl.item) { taken = true; break; }
                    if (taken) continue;
                    beltItems[i] = sl.item;
                    _autoFilled[i] = true;
                    break;
                }
            }
        }

        for (int i = 0; i < 4; i++)
        {
            var it = beltItems[i];
            if (it == null) { _beltSprite[i] = null; _beltCount[i] = 0; _beltCountText[i] = ""; continue; }
            _beltSprite[i] = it.ResolvedIcon;
            int c = inventory.CountOf(it);
            if (c != _beltCount[i] || string.IsNullOrEmpty(_beltCountText[i]))
            {
                _beltCount[i] = c;
                _beltCountText[i] = "x" + c;
            }
        }
    }

    // ==================== Рисование ====================

    void Toast(string msg)
    {
        _toast = msg;
        _toastUntil = Time.unscaledTime + 2.2f;
        Debug.Log("[QuickSlotBar] " + msg);
    }

    void OnGUI()
    {
        if (!visible) return;
        if (Event.current.type != EventType.Repaint) return;
        if (resources != null && resources.IsDead) return;
        EnsureStyles();

        float sc = scaleWithScreen ? Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.6f) : 1f;
        float S = slotSize * sc;
        float G = gap * sc;
        float cx = Screen.width * 0.5f;
        float f = _focus;

        float beltScale = Mathf.Lerp(1f, 0.84f, f);
        float beltAlpha = Mathf.Lerp(1f, 0.62f, f);
        float spellScale = Mathf.Lerp(0.84f, 1f, f);
        float spellAlpha = Mathf.Lerp(0.62f, 1f, f);

        float beltBottom = Screen.height - bottomMargin * sc;
        float spellBottom = beltBottom - S * 0.72f - Mathf.Lerp(0f, S * 0.06f, f);

        if (f < 0.5f)
        {
            DrawSpellRow(cx, spellBottom, S, G, sc, spellScale, spellAlpha, f);
            DrawBeltRow(cx, beltBottom, S, G, sc, beltScale, beltAlpha, f);
        }
        else
        {
            DrawBeltRow(cx, beltBottom, S, G, sc, beltScale, beltAlpha, f);
            DrawSpellRow(cx, spellBottom, S, G, sc, spellScale, spellAlpha, f);
        }

        DrawToast(cx, spellBottom - S * spellScale - 26f * sc, sc);
    }

    void DrawBeltRow(float cx, float bottom, float S, float G, float sc, float scale, float alpha, float f)
    {
        float s = S * scale, g = G * scale;
        float w = 4f * s + 3f * g;
        float x0 = cx - w * 0.5f;
        float y = bottom - s;
        bool active = !_spellRow;
        for (int i = 0; i < 4; i++)
        {
            var r = new Rect(x0 + i * (s + g), y, s, s);
            DrawFrame(r, alpha, new Color(0.80f, 0.66f, 0.38f), active, new Color(0.10f, 0.08f, 0.06f));
            var it = beltItems[i];
            if (it != null)
            {
                var spr = _beltSprite[i];
                if (spr != null && spr.texture != null)
                {
                    var tr = spr.textureRect;
                    var tex = spr.texture;
                    var uv = new Rect(tr.x / tex.width, tr.y / tex.height, tr.width / tex.width, tr.height / tex.height);
                    var ir = new Rect(r.x + s * 0.12f, r.y + s * 0.12f, s * 0.76f, s * 0.76f);
                    GUI.color = new Color(1f, 1f, 1f, alpha * (_beltCount[i] > 0 ? 1f : 0.35f));
                    GUI.DrawTextureWithTexCoords(ir, tex, uv);
                    GUI.color = Color.white;
                }
                else
                {
                    Label(new Rect(r.x + 2, r.y + s * 0.30f, s - 4, s * 0.4f), it.itemName, _title, new Color(0.95f, 0.9f, 0.8f, alpha), TextAnchor.MiddleCenter);
                }
                if (_beltCount[i] > 0 || !string.IsNullOrEmpty(_beltCountText[i]))
                    Label(new Rect(r.x, r.yMax - s * 0.30f, s - 4, s * 0.28f), _beltCountText[i], _count, new Color(1f, 1f, 1f, alpha), TextAnchor.LowerRight);
            }
            else
            {
                Fill(new Rect(r.x + s * 0.40f, r.y + s * 0.47f, s * 0.20f, 2f), new Color(1f, 1f, 1f, 0.12f * alpha));
            }
            Label(new Rect(r.x + 4, r.y + 2, s * 0.6f, s * 0.3f), _beltKeyText[i], _small, new Color(0.95f, 0.88f, 0.7f, alpha * 0.9f), TextAnchor.UpperLeft);
        }
    }

    void DrawSpellRow(float cx, float bottom, float S, float G, float sc, float scale, float alpha, float f)
    {
        float s = S * scale, g = G * scale;
        float w = 4f * s + 3f * g;
        float x0 = cx - w * 0.5f;
        float y = bottom - s;
        bool active = _spellRow;
        var cold = new Color(0.50f, 0.72f, 1.00f);

        DrawQ(new Rect(x0 - 54f * sc, y, 50f * sc, s), alpha, f, sc);

        for (int i = 0; i < 4; i++)
        {
            var sp = spells[i];
            var r = new Rect(x0 + i * (s + g), y, s, s);
            bool empty = sp == null || sp.kind == QuickSpellKind.None;
            bool beamOn = !empty && sp.kind == QuickSpellKind.HealBeam && SkamiusBeamLink.Active;
            Color border = beamOn ? new Color(0.45f, 1f, 0.6f) : cold;
            DrawFrame(r, alpha, border, active || beamOn, new Color(0.05f, 0.07f, 0.11f));

            if (!empty)
            {
                var t = sp.tint;
                Fill(new Rect(r.x + 3, r.y + 3, s - 6, s - 6), new Color(t.r, t.g, t.b, 0.16f * alpha));
                Label(new Rect(r.x + 2, r.y + s * 0.22f, s - 4, s * 0.56f), sp.title, _title, new Color(t.r, t.g, t.b, alpha), TextAnchor.MiddleCenter);
                if (_costText[i].Length > 0)
                {
                    bool poor = resources != null && resources.CurrentMana < sp.manaCost;
                    Label(new Rect(r.x, r.yMax - s * 0.28f, s - 4, s * 0.26f), _costText[i], _count,
                        poor ? new Color(1f, 0.4f, 0.4f, alpha) : new Color(0.55f, 0.8f, 1f, alpha), TextAnchor.LowerRight);
                }
                if (beamOn)
                    Label(new Rect(r.x + 3, r.yMax - s * 0.28f, s * 0.6f, s * 0.26f), "ЛУЧ", _count, new Color(0.5f, 1f, 0.65f, alpha), TextAnchor.LowerLeft);

                float cdLeft = _cdEnd[i] - Time.time;
                if (cdLeft > 0f && _cdLen[i] > 0f)
                {
                    float frac = Mathf.Clamp01(cdLeft / _cdLen[i]);
                    Fill(new Rect(r.x + 2, r.y + 2, s - 4, (s - 4) * frac), new Color(0f, 0f, 0f, 0.55f * alpha));
                }
                float fl = 1f - (Time.unscaledTime - _flashAt[i]) / 0.35f;
                if (fl > 0f)
                    Fill(r, new Color(1f, 1f, 1f, 0.45f * fl * alpha));
            }
            else
            {
                Fill(new Rect(r.x + s * 0.40f, r.y + s * 0.47f, s * 0.20f, 2f), new Color(1f, 1f, 1f, 0.12f * alpha));
            }
            Label(new Rect(r.x + 4, r.y + 2, s * 0.6f, s * 0.3f), _spellKeyText[i], _small, new Color(0.75f, 0.88f, 1f, alpha * (active ? 1f : 0.8f)), TextAnchor.UpperLeft);
        }

        if (active && f > 0.6f)
            Label(new Rect(x0, y - 18f * sc, w, 16f * sc), "1–4 — заклинание    Q — назад", _hint,
                new Color(0.75f, 0.88f, 1f, 0.75f * f), TextAnchor.MiddleCenter);
    }

    void DrawQ(Rect r, float alpha, float f, float sc)
    {
        float pulse = _spellRow ? 0.85f + 0.15f * Mathf.Sin(Time.unscaledTime * 3f) : 1f;
        float a = Mathf.Lerp(0.28f, 0.95f, f) * pulse;
        var glow = new Color(0.45f, 0.70f, 1f, 0.22f * a);
        var main = new Color(0.78f, 0.88f, 1f, a);
        float d = 2f * sc;
        Label(new Rect(r.x - d, r.y, r.width, r.height), "Q", _qStyle, glow, TextAnchor.MiddleCenter, false);
        Label(new Rect(r.x + d, r.y, r.width, r.height), "Q", _qStyle, glow, TextAnchor.MiddleCenter, false);
        Label(new Rect(r.x, r.y - d, r.width, r.height), "Q", _qStyle, glow, TextAnchor.MiddleCenter, false);
        Label(new Rect(r.x, r.y + d, r.width, r.height), "Q", _qStyle, glow, TextAnchor.MiddleCenter, false);
        Label(r, "Q", _qStyle, main, TextAnchor.MiddleCenter, false);
    }

    void DrawToast(float cx, float y, float sc)
    {
        if (string.IsNullOrEmpty(_toast)) return;
        float left = _toastUntil - Time.unscaledTime;
        if (left <= 0f) return;
        float a = Mathf.Clamp01(left / 0.5f);
        Label(new Rect(cx - 260f * sc, y, 520f * sc, 22f * sc), _toast, _toastStyle, new Color(1f, 0.97f, 0.85f, a), TextAnchor.MiddleCenter);
    }

    void DrawFrame(Rect r, float alpha, Color border, bool bright, Color fill)
    {
        Fill(new Rect(r.x + 2, r.y + 3, r.width, r.height), new Color(0f, 0f, 0f, 0.35f * alpha));
        Fill(r, new Color(fill.r, fill.g, fill.b, 0.86f * alpha));
        float b = bright ? 2f : 1f;
        var c = new Color(border.r, border.g, border.b, (bright ? 0.95f : 0.55f) * alpha);
        Fill(new Rect(r.x, r.y, r.width, b), c);
        Fill(new Rect(r.x, r.yMax - b, r.width, b), c);
        Fill(new Rect(r.x, r.y, b, r.height), c);
        Fill(new Rect(r.xMax - b, r.y, b, r.height), c);
    }

    void Fill(Rect r, Color c)
    {
        GUI.DrawTexture(r, _white, ScaleMode.StretchToFill, true, 0f, c, 0f, 0f);
    }

    void Label(Rect r, string text, GUIStyle st, Color c, TextAnchor anchor, bool shadow = true)
    {
        st.alignment = anchor;
        if (shadow)
        {
            st.normal.textColor = new Color(0f, 0f, 0f, c.a * 0.8f);
            GUI.Label(new Rect(r.x + 1, r.y + 1, r.width, r.height), text, st);
        }
        st.normal.textColor = c;
        GUI.Label(r, text, st);
    }

    void EnsureStyles()
    {
        if (_white == null)
        {
            _white = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            _white.SetPixel(0, 0, Color.white);
            _white.Apply();
            _white.hideFlags = HideFlags.HideAndDontSave;
        }
        if (_small != null) return;

        float sc = scaleWithScreen ? Mathf.Clamp(Screen.height / 1080f, 0.75f, 1.6f) : 1f;
        _small = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(12 * sc), fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Overflow };
        _title = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(11 * sc), fontStyle = FontStyle.Bold, wordWrap = true, clipping = TextClipping.Clip };
        _count = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(11 * sc), fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Overflow };
        _hint = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(11 * sc), wordWrap = false, clipping = TextClipping.Overflow };
        _toastStyle = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(14 * sc), fontStyle = FontStyle.Bold, wordWrap = false, clipping = TextClipping.Overflow };

        _qStyle = new GUIStyle(GUI.skin.label) { fontSize = Mathf.RoundToInt(46 * sc), fontStyle = FontStyle.BoldAndItalic, wordWrap = false, clipping = TextClipping.Overflow };
        var fnt = magicFont != null ? magicFont : GetOsMagicFont();
        if (fnt != null) _qStyle.font = fnt;
    }

    Font GetOsMagicFont()
    {
        if (_osFontTried) return _osFont;
        _osFontTried = true;
        try
        {
            _osFont = Font.CreateDynamicFontFromOSFont(
                new[] { "Gabriola", "Monotype Corsiva", "Palatino Linotype", "Book Antiqua", "Georgia", "Times New Roman" }, 46);
        }
        catch (Exception) { _osFont = null; }
        return _osFont;
    }
}
