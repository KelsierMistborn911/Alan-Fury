using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Сообщения из игры на экране. Работает сам: сцену править не нужно.
///
///   Субтитры (по центру внизу)  — короткие события на 2–3 с, потом гаснут. Не больше 2 строк.
///   Лог урона (слева внизу)     — последние 5 строк, старые бледнеют и уходят.
///
/// Вызов из любого скрипта (статика, ничего искать не надо):
///   GameMessages.Subtitle("Вас заметили");
///   GameMessages.SubtitleOnce("tired", "Вы устали", 6f);          // не чаще раза в 6 с
///   GameMessages.Log("Кровотечение", GameMessages.LogKind.Bleed);
///   GameMessages.Hit("Волк 1", 12f, "рана на ноге");              // «Волк 1: -12 (рана на ноге)»
///   GameMessages.PlayerHurt(8f, "щит");                          // «Вы: -8 (щит)»
///   GameMessages.WolfHit(stats, 12f, hitInfo);                   // сам считает номер волка и зону
///
/// Рисуется через OnGUI (как остальные HUD проекта: SpellHud, InvestitureHud), без Canvas и EventSystem.
/// Шрифт: Press Start 2P (OFL), лежит в UI/Resources/GameMessages/. Нет шрифта — берётся стандартный.
/// Если нужно подвинуть/поменять размеры — добавь компонент GameMessagesView на любой объект сцены
/// (тогда он используется вместо автоматического).
/// </summary>
public static class GameMessages
{
    public enum LogKind { Info, Hit, Hurt, Bleed }

    public class Line
    {
        public string text;
        public LogKind kind;
        public float born;
        public float life;
        public int count = 1;
    }

    // ——— настройки по умолчанию (можно менять из кода) ———
    public static bool Enabled = true;
    public static float SubtitleSeconds = 2.5f;
    public static float LogSeconds = 8f;
    public const int MaxSubtitleLines = 2;
    public const int MaxLogLines = 5;

    internal static readonly List<Line> Subtitles = new List<Line>();
    internal static readonly List<Line> LogLines = new List<Line>();
    static readonly Dictionary<string, float> _lastShown = new Dictionary<string, float>();
    static readonly Dictionary<int, int> _wolfNumbers = new Dictionary<int, int>();
    static int _nextWolf = 1;

    static float Now => Time.unscaledTime;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
    static void ResetStatics()
    {
        Subtitles.Clear();
        LogLines.Clear();
        _lastShown.Clear();
        _wolfNumbers.Clear();
        _nextWolf = 1;
        Enabled = true;
    }

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Bootstrap() => EnsureView();

    static void EnsureView()
    {
        if (!Application.isPlaying) return;
        if (Object.FindObjectOfType<GameMessagesView>() != null) return;
        var go = new GameObject("GameMessages");
        Object.DontDestroyOnLoad(go);
        go.AddComponent<GameMessagesView>();
    }

    // ——— Субтитры ———

    /// <summary>Короткое событие по центру внизу. seconds &lt;= 0 — по умолчанию (2.5 с).</summary>
    public static void Subtitle(string text, float seconds = 0f)
    {
        if (!Enabled || string.IsNullOrEmpty(text)) return;
        EnsureView();
        text = Fix(text);
        // Та же строка уже на экране — только продлеваем.
        for (int i = 0; i < Subtitles.Count; i++)
            if (Subtitles[i].text == text)
            {
                Subtitles[i].born = Now;
                return;
            }
        Subtitles.Add(new Line { text = text, born = Now, life = seconds > 0f ? seconds : SubtitleSeconds });
        while (Subtitles.Count > MaxSubtitleLines) Subtitles.RemoveAt(0);
    }

    /// <summary>Субтитр не чаще раза в cooldown секунд по ключу (чтобы не спамить каждый кадр).</summary>
    public static void SubtitleOnce(string key, string text, float cooldown = 8f, float seconds = 0f)
    {
        if (!Enabled) return;
        if (_lastShown.TryGetValue(key, out float t) && Now - t < cooldown) return;
        _lastShown[key] = Now;
        Subtitle(text, seconds);
    }

    // ——— Лог урона ———

    /// <summary>Строка в лог слева внизу.</summary>
    public static void Log(string text, LogKind kind = LogKind.Info)
    {
        if (!Enabled || string.IsNullOrEmpty(text)) return;
        EnsureView();
        text = Fix(text);
        // Подряд одинаковая строка — «x2», «x3», а не новая.
        if (LogLines.Count > 0)
        {
            var last = LogLines[LogLines.Count - 1];
            if (last.kind == kind && last.text == text && Now - last.born < 4f)
            {
                last.count++;
                last.born = Now;
                return;
            }
        }
        LogLines.Add(new Line { text = text, kind = kind, born = Now, life = LogSeconds });
        while (LogLines.Count > MaxLogLines) LogLines.RemoveAt(0);
    }

    /// <summary>«Имя: -12 (заметка)». Урон по врагу.</summary>
    public static void Hit(string who, float amount, string note = null)
        => Log(DamageText(who, amount, note), LogKind.Hit);

    /// <summary>«Вы: -8 (заметка)». Урон по игроку.</summary>
    public static void PlayerHurt(float amount, string note = null)
        => Log(DamageText("Вы", amount, note), LogKind.Hurt);

    /// <summary>Урон по волку: сам даёт имя («Волк 3», «Альфа») и зону/ступень раны, если есть HitInfo.</summary>
    public static void WolfHit(Component wolf, float amount, HitInfo hit = default)
    {
        string note = hit.finalDamage > 0f ? WoundNote(hit.zone, hit.stage) : null;
        Hit(WolfName(wolf), amount, note);
    }

    public static string WolfName(Component wolf)
    {
        if (wolf == null) return "Волк";
        var pack = WerewolfPackManager.Instance;
        if (pack != null && pack.IsAlphaTransform(wolf.transform)) return "Альфа";
        int id = wolf.gameObject.GetInstanceID();
        if (!_wolfNumbers.TryGetValue(id, out int n)) { n = _nextWolf++; _wolfNumbers[id] = n; }
        return "Волк " + n;
    }

    /// <summary>«рана на ноге», «царапина на голове»… по зоне и ступени.</summary>
    public static string WoundNote(BodyZone zone, WoundStage stage)
    {
        string what;
        switch (stage)
        {
            case WoundStage.Scratch: what = "царапина"; break;
            case WoundStage.Wound: what = "рана"; break;
            case WoundStage.Serious: what = "тяжёлая рана"; break;
            default: what = "критическая рана"; break;
        }
        string where;
        switch (zone)
        {
            case BodyZone.Head: where = "на голове"; break;
            case BodyZone.LeftArm: where = "на левой лапе"; break;
            case BodyZone.RightArm: where = "на правой лапе"; break;
            case BodyZone.LeftLeg:
            case BodyZone.RightLeg: where = "на ноге"; break;
            default: where = "на теле"; break;
        }
        return what + " " + where;
    }

    static string DamageText(string who, float amount, string note)
    {
        string s = who + ": -" + Mathf.RoundToInt(Mathf.Abs(amount));
        if (!string.IsNullOrEmpty(note)) s += " (" + note + ")";
        return s;
    }

    /// <summary>Брифинг при появлении в локации: «Вы в Воющей пуще».
    /// sessionStart=true — сверху ещё строка «Начало сессии».</summary>
    public static void ArriveAt(string placeName, bool sessionStart = false)
    {
        if (sessionStart)
            SubtitleOnce("spawn-session", "Начало сессии", 120f, 3.5f);
        SubtitleOnce("spawn", PlaceLine(placeName), 60f, 3.5f);
    }

    /// <summary>Название места (KindAt / PointName) → фраза в нужном падеже.</summary>
    public static string PlaceLine(string name)
    {
        if (string.IsNullOrEmpty(name)) return "Вы на месте";
        switch (name)
        {
            case "Воющая пуща": return "Вы в Воющей пуще";
            case "населенный пункт": return "Вы в деревне";
            case "старый храм": return "Вы у старого храма";
            case "погост": return "Вы у погоста";
            case "болото": return "Вы на болоте";
            case "роща": return "Вы в роще";
            case "чаща": return "Вы в чаще";
            case "темный лес": return "Вы в темном лесу";
            case "поляна": return "Вы на поляне";
            case "лес": return "Вы в лесу";
            default: return "Вы здесь: " + name;
        }
    }

    public static void Clear()
    {
        Subtitles.Clear();
        LogLines.Clear();
    }

    /// <summary>Шрифт Press Start 2P не знает знаков «−» и «…»: заменяем на обычные.</summary>
    internal static string Fix(string s) => s.Replace('\u2212', '-').Replace('\u2013', '-').Replace("\u2026", "...");
}

/// <summary>Рисует субтитры и лог. Создаётся сам (GameMessages.Bootstrap); можно положить на сцену вручную.</summary>
public class GameMessagesView : MonoBehaviour
{
    [Header("Шрифт (пусто — Resources/GameMessages/PressStart2P-Regular)")]
    public Font font;

    [Header("Субтитры (низ, по центру)")]
    [Tooltip("Размер шрифта. 0 — сам от высоты экрана (24 при 1080p; у Press Start 2P чётко при кратном 8).")]
    public int subtitleFontSize = 0;
    [Tooltip("Отступ от нижнего края экрана (доля высоты).")]
    [Range(0f, 0.3f)] public float subtitleBottom = 0.08f;
    [Range(0f, 1f)] public float subtitleBgAlpha = 0.82f;
    [Tooltip("Сколько секунд в конце субтитр гаснет.")]
    public float subtitleFade = 0.6f;

    [Header("Лог урона (низ, слева)")]
    [Tooltip("Размер шрифта. 0 — сам (16 при 1080p).")]
    public int logFontSize = 0;
    [Tooltip("Отступ от левого и нижнего края (пиксели).")]
    public Vector2 logMargin = new Vector2(16f, 16f);
    [Range(0f, 1f)] public float logBgAlpha = 0.35f;
    [Tooltip("Сколько секунд в конце строка лога гаснет.")]
    public float logFade = 2f;

    GUIStyle _sub, _log;
    int _subSize, _logSize;
    Font _loaded;
    bool _triedLoad;

    void Awake()
    {
        if (font == null && !_triedLoad)
        {
            _triedLoad = true;
            _loaded = Resources.Load<Font>("GameMessages/PressStart2P-Regular");
        }
    }

    void Update()
    {
        Prune(GameMessages.Subtitles);
        Prune(GameMessages.LogLines);
    }

    static void Prune(List<GameMessages.Line> list)
    {
        float now = Time.unscaledTime;
        for (int i = list.Count - 1; i >= 0; i--)
            if (now - list[i].born > list[i].life) list.RemoveAt(i);
    }

    void BuildStyles()
    {
        int h = Screen.height;
        int sub = subtitleFontSize > 0 ? subtitleFontSize : Mathf.Clamp(Mathf.RoundToInt(h / 45f / 8f) * 8, 16, 40);
        int lg = logFontSize > 0 ? logFontSize : (sub >= 24 ? 16 : 12);
        if (_sub != null && sub == _subSize && lg == _logSize) return;
        _subSize = sub; _logSize = lg;
        var f = font != null ? font : _loaded;
        _sub = Make(f, sub, TextAnchor.MiddleCenter);
        _log = Make(f, lg, TextAnchor.MiddleLeft);
    }

    static GUIStyle Make(Font f, int size, TextAnchor anchor)
    {
        var s = new GUIStyle();
        s.font = f;
        s.fontSize = size;
        s.alignment = anchor;
        s.wordWrap = false;
        s.clipping = TextClipping.Overflow;
        s.normal.textColor = Color.white;
        return s;
    }

    static float Alpha(GameMessages.Line l, float fade)
    {
        float age = Time.unscaledTime - l.born;
        float left = l.life - age;
        return fade <= 0f ? 1f : Mathf.Clamp01(left / fade);
    }

    void OnGUI()
    {
        if (!GameMessages.Enabled || Event.current.type != EventType.Repaint) return;
        if (GameMessages.Subtitles.Count == 0 && GameMessages.LogLines.Count == 0) return;
        BuildStyles();
        var prevColor = GUI.color;
        var prevDepth = GUI.depth;
        GUI.depth = -1000;
        DrawSubtitles();
        DrawLog();
        GUI.color = prevColor;
        GUI.depth = prevDepth;
    }

    static void Fill(Rect r, Color c)
    {
        GUI.color = c;
        GUI.DrawTexture(r, Texture2D.whiteTexture);
    }

    void DrawSubtitles()
    {
        var list = GameMessages.Subtitles;
        if (list.Count == 0) return;
        float pad = _subSize * 0.6f;
        float lineH = _subSize + pad * 1.2f;
        float maxW = Screen.width * 0.9f;
        float y = Screen.height - Screen.height * subtitleBottom - lineH * list.Count;
        for (int i = 0; i < list.Count; i++)
        {
            var l = list[i];
            float a = Alpha(l, subtitleFade);
            string txt = Trim(_sub, l.text, maxW - pad * 2f);
            float w = _sub.CalcSize(new GUIContent(txt)).x + pad * 2f;
            var r = new Rect((Screen.width - w) * 0.5f, y + i * lineH, w, lineH - 4f);
            // тёмная плашка + тонкая светлая рамка (пиксельная)
            Fill(r, new Color(0f, 0f, 0f, subtitleBgAlpha * a));
            float b = Mathf.Max(2f, Mathf.Round(_subSize / 12f));
            var bc = new Color(1f, 1f, 1f, 0.45f * a);
            Fill(new Rect(r.x, r.y, r.width, b), bc);
            Fill(new Rect(r.x, r.yMax - b, r.width, b), bc);
            Fill(new Rect(r.x, r.y, b, r.height), bc);
            Fill(new Rect(r.xMax - b, r.y, b, r.height), bc);
            GUI.color = new Color(1f, 1f, 1f, a);
            GUI.Label(r, txt, _sub);
        }
    }

    void DrawLog()
    {
        var list = GameMessages.LogLines;
        if (list.Count == 0) return;
        float pad = _logSize * 0.4f;
        float lineH = _logSize + pad * 1.4f;
        float x = logMargin.x;
        float yBottom = Screen.height - logMargin.y;
        for (int i = list.Count - 1; i >= 0; i--)
        {
            var l = list[i];
            float a = Alpha(l, logFade);
            // чем старше строка в стопке, тем бледнее
            float rank = 1f - 0.12f * (list.Count - 1 - i);
            a *= rank;
            string txt = l.count > 1 ? l.text + " x" + l.count : l.text;
            float w = _log.CalcSize(new GUIContent(txt)).x + pad * 2f;
            var r = new Rect(x, yBottom - lineH, w, lineH - 2f);
            Fill(r, new Color(0f, 0f, 0f, logBgAlpha * a));
            GUI.color = Tint(l.kind, a);
            GUI.Label(new Rect(r.x + pad, r.y, r.width, r.height), txt, _log);
            yBottom -= lineH;
        }
    }

    static Color Tint(GameMessages.LogKind k, float a)
    {
        switch (k)
        {
            case GameMessages.LogKind.Hurt: return new Color(1f, 0.72f, 0.72f, a);
            case GameMessages.LogKind.Bleed: return new Color(1f, 0.8f, 0.55f, a);
            default: return new Color(1f, 1f, 1f, a);
        }
    }

    static string Trim(GUIStyle st, string s, float maxW)
    {
        if (st.CalcSize(new GUIContent(s)).x <= maxW) return s;
        while (s.Length > 4 && st.CalcSize(new GUIContent(s + "...")).x > maxW) s = s.Substring(0, s.Length - 1);
        return s + "...";
    }
}
