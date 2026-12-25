using System;
using UnityEngine;

/// <summary>
/// Точка цепочки следа (scent track). Одна точка = одна видимая метка TrackMark.
///
/// Источник истины — закодированный payload (<see cref="code"/> + координаты клетки/гекса),
/// а не готовые строки. Текст для игрока/NPC получается только при чтении:
/// <see cref="Decode"/> / <see cref="BuildInspectText"/>.
///
/// Раскладка code (uint, 32 бита):
///   биты 0..2   — TrackKind.Source
///   биты 3..5   — TrackKind.Interaction
///   биты 6..13  — strength (0..255 → 0..1)
///   биты 14..21 — facing, угол в плоскости XZ (0..255 → 0..360°)
///   бит  22     — hasCell (клетка MapGrid записана)
///   бит  23     — hasHex (гекс LocationStream записан)
///   бит  24     — breakBefore (разрыв цепочки перед этой точкой)
/// </summary>
[Serializable]
public class TrackPoint
{
    // ---------- payload ----------

    /// <summary>Закодированная информация точки (см. раскладку в summary).</summary>
    public uint code;

    /// <summary>Время появления (Time.time).</summary>
    public float spawnedAt;

    /// <summary>Позиция метки в мире (визуал ставится сюда).</summary>
    public Vector3 worldPos;

    /// <summary>Клетка MapGrid (cx, cz) в момент спавна.</summary>
    public int cellX;
    public int cellZ;

    /// <summary>Гекс LocationStream (axial q, r) в момент спавна.</summary>
    public int hexQ;
    public int hexR;

    // ---------- принадлежность цепочке ----------

    /// <summary>GetInstanceID() существа с TrailSpawner — ключ цепочки.</summary>
    public int ownerId;

    /// <summary>Порядковый номер точки в цепочке (растёт к голове).</summary>
    public int seq;

    const int SourceShift = 0, SourceBits = 3;
    const int InterShift = 3, InterBits = 3;
    const int StrShift = 6, StrBits = 8;
    const int FaceShift = 14, FaceBits = 8;
    const int HasCellBit = 22;
    const int HasHexBit = 23;
    const int BreakBit = 24;

    public TrackPoint()
    {
        spawnedAt = Time.time;
    }

    public TrackPoint(
        TrackKind.Source source,
        TrackKind.Interaction interaction,
        float strength,
        Vector3 worldPos,
        Vector3 facing,
        bool hasCell,
        int cellX,
        int cellZ)
    {
        this.worldPos = worldPos;
        this.cellX = cellX;
        this.cellZ = cellZ;
        code = Encode(source, interaction, strength, facing, hasCell, false, false);
        spawnedAt = Time.time;
    }

    // ---------- кодирование ----------

    public static uint Encode(
        TrackKind.Source source,
        TrackKind.Interaction interaction,
        float strength,
        Vector3 facing,
        bool hasCell,
        bool hasHex,
        bool breakBefore)
    {
        uint c = 0;
        c |= ((uint)source & Mask(SourceBits)) << SourceShift;
        c |= ((uint)interaction & Mask(InterBits)) << InterShift;
        c |= ((uint)Mathf.RoundToInt(Mathf.Clamp01(strength) * 255f) & Mask(StrBits)) << StrShift;
        c |= (EncodeFacing(facing) & Mask(FaceBits)) << FaceShift;
        if (hasCell) c |= 1u << HasCellBit;
        if (hasHex) c |= 1u << HasHexBit;
        if (breakBefore) c |= 1u << BreakBit;
        return c;
    }

    static uint Mask(int bits) => (1u << bits) - 1u;

    static uint Field(uint c, int shift, int bits) => (c >> shift) & Mask(bits);

    static uint EncodeFacing(Vector3 f)
    {
        f.y = 0f;
        if (f.sqrMagnitude < 0.0001f) return 0u;
        float deg = Mathf.Atan2(f.x, f.z) * Mathf.Rad2Deg; // 0 = +Z
        if (deg < 0f) deg += 360f;
        return (uint)(Mathf.RoundToInt(deg / 360f * 256f) & 255);
    }

    void SetFlag(int bit, bool on)
    {
        if (on) code |= 1u << bit;
        else code &= ~(1u << bit);
    }

    // ---------- декодированные поля (только чтение) ----------

    public TrackKind.Source source => (TrackKind.Source)Field(code, SourceShift, SourceBits);

    public TrackKind.Interaction interaction => (TrackKind.Interaction)Field(code, InterShift, InterBits);

    public float strength => Field(code, StrShift, StrBits) / 255f;

    public Vector3 facing
    {
        get
        {
            float deg = Field(code, FaceShift, FaceBits) / 256f * 360f;
            float rad = deg * Mathf.Deg2Rad;
            return new Vector3(Mathf.Sin(rad), 0f, Mathf.Cos(rad));
        }
    }

    public bool hasCell => ((code >> HasCellBit) & 1u) != 0;

    public bool hasHex
    {
        get => ((code >> HasHexBit) & 1u) != 0;
    }

    /// <summary>Перед этой точкой цепочка рвалась (существо выходило из зоны / телепорт).</summary>
    public bool breakBefore
    {
        get => ((code >> BreakBit) & 1u) != 0;
    }

    public void SetHex(int q, int r)
    {
        hexQ = q;
        hexR = r;
        SetFlag(HasHexBit, true);
    }

    public void SetBreakBefore(bool on)
    {
        SetFlag(BreakBit, on);
    }

    /// <summary>Возраст точки в секундах (реальное время сессии).</summary>
    public float AgeSeconds => Mathf.Max(0f, Time.time - spawnedAt);

    /// <summary>Доля прожитого времени 0..1 относительно lifetime (0 — свежая).</summary>
    public float AgeFraction(float lifetimeSeconds)
    {
        if (lifetimeSeconds <= 0.01f) return 0f;
        return Mathf.Clamp01(AgeSeconds / lifetimeSeconds);
    }

    // ---------- чтение (игрок / NPC) ----------

    /// <summary>Результат расшифровки точки.</summary>
    public struct Reading
    {
        public TrackKind.Source source;
        public TrackKind.Interaction interaction;
        public float strength;
        public Vector3 facing;
        public float ageSeconds;
        public bool hasCell;
        public int cellX, cellZ;
        public bool hasHex;
        public int hexQ, hexR;
        public int ownerId;
        public int seq;
    }

    public Reading Decode()
    {
        Reading r;
        r.source = source;
        r.interaction = interaction;
        r.strength = strength;
        r.facing = facing;
        r.ageSeconds = AgeSeconds;
        r.hasCell = hasCell;
        r.cellX = cellX;
        r.cellZ = cellZ;
        r.hasHex = hasHex;
        r.hexQ = hexQ;
        r.hexR = hexR;
        r.ownerId = ownerId;
        r.seq = seq;
        return r;
    }

    /// <summary>
    /// Текст осмотра, расшифрованный из payload. quality 0..1 — качество чтения
    /// (сила метки + навык игрока / NPC). Русские подписи в стиле UI проекта.
    /// </summary>
    public string BuildInspectText(float quality)
    {
        quality = Mathf.Clamp01(quality);
        var r = Decode();

        string baseLine = InteractionCaption(r.interaction);
        if (quality < 0.25f)
            return baseLine;

        string animal = CoarseAnimalHint(r.source);
        if (quality < 0.45f)
            return $"{baseLine}\nПохоже на: {animal}";

        string precise = PreciseSourceHint(r.source);
        string age = AgeHint(r.ageSeconds, quality);
        if (quality < 0.7f)
            return $"{baseLine}\n{precise}\n{age}";

        // Высокое качество: до «оборотень, меньше часа»
        if (r.source == TrackKind.Source.Wolf && r.strength >= 0.55f && quality >= 0.85f)
            return $"{baseLine}\nОборотень\nМеньше часа";

        if (r.source == TrackKind.Source.Wolf && quality >= 0.7f)
            return $"{baseLine}\nКрупный волк / пёс\n{age}";

        return $"{baseLine}\n{precise}\n{age}\nСила следа: {Mathf.RoundToInt(r.strength * 100f)}%";
    }

    static string InteractionCaption(TrackKind.Interaction i)
    {
        switch (i)
        {
            case TrackKind.Interaction.Flatten: return "Примятая трава";
            case TrackKind.Interaction.Drop: return "Клок шерсти";
            case TrackKind.Interaction.Break: return "Сломанная ветка";
            default: return "След на земле";
        }
    }

    static string CoarseAnimalHint(TrackKind.Source s)
    {
        switch (s)
        {
            case TrackKind.Source.Player: return "человек";
            case TrackKind.Source.Wolf: return "пёс";
            case TrackKind.Source.Deer: return "зверь";
            default: return "неизвестно";
        }
    }

    static string PreciseSourceHint(TrackKind.Source s)
    {
        switch (s)
        {
            case TrackKind.Source.Player: return "Человек в дороге";
            case TrackKind.Source.Wolf: return "Волк или крупный пёс";
            case TrackKind.Source.Deer: return "Олень / копытное";
            default: return "Неизвестный зверь";
        }
    }

    /// <summary>
    /// Возраст по реальному времени с момента появления.
    /// Пороги считаются от lifetime цепочки (TrackRegistry.DefaultPointLifetime).
    /// Если следы живут до конца сессии (lifetime ≤0) — пороги по реальному времени: 30 с / 2 мин / 10 мин.
    /// </summary>
    static string AgeHint(float ageSec, float quality)
    {
        float frac;
        if (TrackRegistry.DefaultPointLifetime <= 0f)
        {
            // Без истечения: абсолютные пороги
            if (ageSec < 30f) frac = 0f;
            else if (ageSec < 120f) frac = 0.3f;
            else if (ageSec < 600f) frac = 0.6f;
            else frac = 1f;
        }
        else
        {
            frac = ageSec / TrackRegistry.DefaultPointLifetime;
        }

        string word;
        if (frac < 0.2f) word = "Совсем свежий";
        else if (frac < 0.5f) word = "Недавний";
        else if (frac < 0.8f) word = "Остывающий";
        else word = "Почти выветрился";

        if (quality >= 0.85f)
            return $"{word} (~{Mathf.RoundToInt(ageSec)} с)";
        return word;
    }
}
