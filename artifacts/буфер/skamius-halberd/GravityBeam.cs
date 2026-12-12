using System.Collections;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Гравилуч (формула ← ↑ ←: цель / контроль / узко). Стреляет по ЛКМ, когда формула в руке.
/// Заряды: 5, восстанавливаются по одному. Клик — одиночный выстрел (1 заряд).
/// Держать ЛКМ — копить: каждые chargeStepSeconds +1 заряд (до 5 или сколько есть), отпустить — выстрел.
/// Урон дробящий (DamageKind.Blunt), пробитие низкое: basePenetration + 1 за каждый заряд сверх первого.
/// Импульс: одиночный двигает среднего врага (~90 кг) назад, каждый заряд толкает сильнее.
/// Луч не мгновенный (как гаусс): захват цели lockTime, затем удержание с пульсами урона и финальным толчком.
/// Управляет SpellController (ввод), может вызываться и из ИИ: BeginCharge / Release / FireNow.
/// </summary>
public class GravityBeam : MonoBehaviour
{
    [Header("Заряды")]
    public int maxCharges = 5;
    [Tooltip("Секунд на восстановление одного заряда (не идёт, пока копим или стреляем).")]
    public float chargeRegenSeconds = 3.5f;
    [Tooltip("Сколько держать ЛКМ на каждый следующий заряд.")]
    public float chargeStepSeconds = 0.35f;
    [Tooltip("Набрал максимум — выстрел сам через столько секунд, даже если ЛКМ ещё зажата.")]
    public float autoFireAfterFull = 0.6f;

    [Header("Мана")]
    [Tooltip("Мана за заряд = вложенная в формулу мана × доля (15 × 0.2 = 3).")]
    public float manaPerChargeFraction = 0.2f;
    public float minManaPerCharge = 2f;

    [Header("Луч")]
    public float range = 24f;
    [Tooltip("Толщина луча при поиске цели (SphereCast).")]
    public float hitRadius = 0.35f;
    public float originHeight = 1.35f;
    public float originForward = 0.45f;
    public float originSide = 0.25f;
    [Tooltip("Слои, которые луч видит (враги и препятствия).")]
    public LayerMask rayMask = Physics.DefaultRaycastLayers;

    [Header("Урон (гравитация, дробящий)")]
    public float baseDamage = 12f;
    public float damagePerExtraCharge = 3f;
    [Tooltip("+урон за единицу маны, вложенной в формулу.")]
    public float damagePerInvestedMana = 0.1f;
    [Tooltip("Пробитие одиночного (низкое: 0.5 против baseResistance 1 у волка = «скользнуло»).")]
    public float basePenetration = 0.5f;
    [Tooltip("+пробитие за каждый заряд сверх первого.")]
    public float penetrationPerExtraCharge = 1f;
    public float baseStagger = 4f;
    public float staggerPerExtraCharge = 1.5f;

    [Header("Импульс (отброс)")]
    [Tooltip("Отброс одиночного по среднему врагу (м), сверх обычной отдачи ApplyKnockback.")]
    public float baseShove = 1.4f;
    [Tooltip("+метров отброса за каждый заряд сверх первого.")]
    public float shovePerExtraCharge = 0.9f;
    [Tooltip("Масса «среднего» врага. Тяжелее — отлетает меньше, легче — дальше.")]
    public float referenceMass = 90f;
    public float shoveDuration = 0.3f;

    [Header("Удержание и пульсация (гаусс)")]
    [Tooltip("Захват цели: тонкий мерцающий луч до первого пульса.")]
    public float lockTime = 0.12f;
    public float holdBase = 0.3f;
    public float holdPerCharge = 0.06f;
    [Tooltip("Пульсов урона = pulsesBase + число зарядов.")]
    public int pulsesBase = 2;
    [Tooltip("Доля отброса в последнем (самом сильном) пульсе.")]
    [Range(0f, 1f)] public float finalBurstShare = 0.7f;

    [Header("Вид")]
    public Color coreColor = new Color(0.92f, 0.85f, 1f, 1f);
    public Color glowColor = new Color(0.50f, 0.25f, 0.95f, 0.55f);
    public float coreWidth = 0.07f;
    public float glowWidth = 0.38f;
    public int beamPoints = 18;
    public bool logShots = false;

    public int MaxCharges => Mathf.Max(1, maxCharges);
    public int Charges => Mathf.Clamp(Mathf.FloorToInt(_charges + 0.0001f), 0, MaxCharges);
    public float ChargeRefill01 => Charges >= MaxCharges ? 1f : _charges - Mathf.Floor(_charges);
    public bool IsCharging { get; private set; }
    public int ChargeLevel { get; private set; }
    public bool IsFiring { get; private set; }
    public bool IsBusy => IsCharging || IsFiring;
    /// <summary>Куда смотрит луч (последний прицел / направление на цель) — чтобы ИИ повернул тело.</summary>
    public Vector3 LastAimDirection => _lastAimDir;

    /// <summary>Выстрел ушёл (число зарядов).</summary>
    public System.Action<int> onFired;

    float _charges;
    float _invested = 15f;
    float _chargeStart;
    float _fullSince = -1f;
    Vector3 _lastAimDir;

    PlayerResources _res;
    HumanoidLocomotion _loco;
    Camera _cam;

    Transform _fx;
    LineRenderer _core, _glow;
    Light _impactLight, _orbLight;
    Transform _impactBall, _orb;
    Material _coreMat, _glowMat, _ballMat;
    readonly Vector3[] _pts = new Vector3[64];
    static readonly RaycastHit[] _hits = new RaycastHit[32];

    void Awake()
    {
        _res = GetComponent<PlayerResources>();
        _loco = GetComponent<HumanoidLocomotion>();
        _charges = MaxCharges;
        _lastAimDir = transform.forward;
    }

    void Update()
    {
        if (_res != null && _res.IsDead)
        {
            if (IsCharging) CancelCharge();
            return;
        }
        if (!IsBusy && _charges < MaxCharges)
            _charges = Mathf.Min(MaxCharges, _charges + Time.deltaTime / Mathf.Max(0.1f, chargeRegenSeconds));

        if (IsCharging) TickCharge();
    }

    // ===================== Управление =====================

    float ManaPerCharge(float invested) => Mathf.Max(minManaPerCharge, invested * manaPerChargeFraction);

    bool CanPay(int level, float invested)
    {
        if (level > Charges) return false;
        return _res == null || _res.HasMana(ManaPerCharge(invested) * level);
    }

    /// <summary>ЛКМ нажата: начать копить (сразу 1 заряд).</summary>
    public bool BeginCharge(float invested)
    {
        if (IsBusy) return false;
        _invested = Mathf.Max(0f, invested);
        if (Charges < 1)
        {
            GameMessages.SubtitleOnce("gravbeam-empty", "Гравилуч: нет зарядов", 3f);
            return false;
        }
        if (!CanPay(1, _invested))
        {
            GameMessages.SubtitleOnce("gravbeam-mana", "Гравилуч: не хватает маны", 3f);
            return false;
        }
        IsCharging = true;
        ChargeLevel = 1;
        _chargeStart = Time.time;
        _fullSince = -1f;
        EnsureFx();
        return true;
    }

    void TickCharge()
    {
        AimDirection(); // обновить _lastAimDir, пока копим (ИИ поворачивается по нему)
        int want = 1 + Mathf.FloorToInt((Time.time - _chargeStart) / Mathf.Max(0.05f, chargeStepSeconds));
        int cap = Mathf.Min(MaxCharges, Charges);
        want = Mathf.Clamp(want, 1, Mathf.Max(1, cap));
        while (ChargeLevel < want && CanPay(ChargeLevel + 1, _invested))
        {
            ChargeLevel++;
            DamagePopup.Spawn(OrbPos() + Vector3.up * 0.5f, ChargeLevel, glowColor, " заряд");
        }
        bool full = ChargeLevel >= cap || !CanPay(ChargeLevel + 1, _invested);
        if (full)
        {
            if (_fullSince < 0f) _fullSince = Time.time;
            else if (Time.time - _fullSince >= autoFireAfterFull) { Release(); return; }
        }
        else _fullSince = -1f;

        UpdateOrb(true);
    }

    /// <summary>ЛКМ отпущена: выстрел накопленными зарядами (клик = 1).</summary>
    public void Release()
    {
        if (!IsCharging) return;
        int level = ChargeLevel;
        IsCharging = false;
        ChargeLevel = 0;
        UpdateOrb(false);
        FireNow(level, _invested);
    }

    /// <summary>Отмена накопления без расхода (ПКМ, смерть, убрал формулу).</summary>
    public void CancelCharge()
    {
        if (!IsCharging) return;
        IsCharging = false;
        ChargeLevel = 0;
        UpdateOrb(false);
    }

    /// <summary>Выстрел сразу N зарядами (голос / ИИ). Направление — курсор мыши, иначе вперёд.</summary>
    public bool FireNow(int charges, float invested)
    {
        return FireNow(charges, invested, AimDirection());
    }

    public bool FireNow(int charges, float invested, Vector3 dir)
    {
        if (IsFiring) return false;
        int level = Mathf.Clamp(charges, 1, MaxCharges);
        level = Mathf.Min(level, Charges);
        if (level < 1)
        {
            GameMessages.SubtitleOnce("gravbeam-empty", "Гравилуч: нет зарядов", 3f);
            return false;
        }
        while (level > 1 && !CanPay(level, invested)) level--;
        if (!CanPay(level, invested))
        {
            GameMessages.SubtitleOnce("gravbeam-mana", "Гравилуч: не хватает маны", 3f);
            return false;
        }
        if (_res != null) _res.SpendMana(ManaPerCharge(invested) * level);
        _charges = Mathf.Max(0f, _charges - level);
        if (dir.sqrMagnitude < 0.0001f) dir = transform.forward;
        _lastAimDir = dir.normalized;
        EnsureFx();
        StartCoroutine(FireRoutine(level, invested, dir.normalized));
        onFired?.Invoke(level);
        return true;
    }

    // ===================== Прицел =====================

    public Vector3 Origin()
    {
        return transform.position + Vector3.up * originHeight
            + transform.forward * originForward + transform.right * originSide;
    }

    Vector3 OrbPos() => Origin();

    /// <summary>Курсор мыши → точка в мире → направление от руки. Земля поднимается на уровень груди.</summary>
    public Vector3 AimDirection()
    {
        if (_cam == null) _cam = Camera.main;
        Vector3 origin = Origin();
        if (_cam == null) return FlatForward();
        Ray ray = _cam.ScreenPointToRay(Input.mousePosition);
        int n = Physics.RaycastNonAlloc(ray, _hits, 200f, rayMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        Vector3 point = Vector3.zero;
        bool found = false, onEnemy = false;
        for (int i = 0; i < n; i++)
        {
            var h = _hits[i];
            if (h.collider == null || IsSelfOrAlly(h.collider.transform)) continue;
            if (h.distance >= best) continue;
            best = h.distance;
            var dmg = h.collider.GetComponentInParent<IDamageable>();
            onEnemy = dmg != null;
            point = onEnemy ? h.collider.bounds.center : h.point + Vector3.up * 1.0f;
            found = true;
        }
        if (!found)
        {
            var plane = new Plane(Vector3.up, new Vector3(0f, transform.position.y, 0f));
            if (!plane.Raycast(ray, out float d)) return FlatForward();
            point = ray.GetPoint(d) + Vector3.up * 1.0f;
        }
        Vector3 dir = point - origin;
        if (!onEnemy) dir.y = Mathf.Clamp(dir.y, -0.25f * dir.magnitude, 0.25f * dir.magnitude);
        if (dir.sqrMagnitude < 0.01f) return FlatForward();
        _lastAimDir = dir.normalized;
        return _lastAimDir;
    }

    Vector3 FlatForward()
    {
        Vector3 f = transform.forward; f.y = 0f;
        return f.sqrMagnitude > 0.001f ? f.normalized : Vector3.forward;
    }

    bool IsSelfOrAlly(Transform t)
    {
        if (t == null) return true;
        if (t == transform || t.IsChildOf(transform)) return true;
        if (t.GetComponentInParent<SkamiusBrain>() != null) return true;
        var reg = PlayerRegistry.Instance;
        if (reg != null)
        {
            var list = reg.Players;
            for (int i = 0; i < list.Count; i++)
                if (list[i] != null && (t == list[i] || t.IsChildOf(list[i]))) return true;
        }
        return false;
    }

    /// <summary>Первый враг или препятствие по лучу. Союзников (Акер, Скамиус) луч проходит насквозь.</summary>
    bool Trace(Vector3 origin, Vector3 dir, out Vector3 end, out IDamageable target, out Transform targetT)
    {
        end = origin + dir * range;
        target = null;
        targetT = null;
        int n = Physics.SphereCastNonAlloc(origin, hitRadius, dir, _hits, range, rayMask, QueryTriggerInteraction.Ignore);
        float best = float.MaxValue;
        for (int i = 0; i < n; i++)
        {
            var h = _hits[i];
            if (h.collider == null || IsSelfOrAlly(h.collider.transform)) continue;
            float dist = h.distance;
            if (dist >= best) continue;
            var dmg = h.collider.GetComponentInParent<IDamageable>();
            if (dmg != null && !dmg.IsAlive) continue;
            best = dist;
            target = dmg;
            targetT = dmg != null ? (dmg as Component)?.transform : null;
            end = dist <= 0.0001f ? h.collider.ClosestPoint(origin) : h.point;
            if (dmg != null) end = h.collider.bounds.center;
        }
        return target != null;
    }

    // ===================== Выстрел =====================

    IEnumerator FireRoutine(int level, float invested, Vector3 dir)
    {
        IsFiring = true;
        int extra = level - 1;
        float dmgTotal = baseDamage + damagePerExtraCharge * extra + damagePerInvestedMana * invested;
        float pen = basePenetration + penetrationPerExtraCharge * extra;
        float stagger = baseStagger + staggerPerExtraCharge * extra;
        float shove = baseShove + shovePerExtraCharge * extra;
        int pulses = Mathf.Max(1, pulsesBase + level);
        float hold = holdBase + holdPerCharge * level;
        float intensity = 1f + 0.18f * extra;

        if (_loco != null) _loco.SnapRotationToTarget(transform.position + new Vector3(dir.x, 0f, dir.z));

        Trace(Origin(), dir, out Vector3 end, out IDamageable target, out Transform targetT);
        if (logShots)
            Debug.Log($"[GravityBeam] заряды={level} урон={dmgTotal:F1} пробитие={pen:F2} отброс={shove:F1}м цель={(targetT != null ? targetT.name : "нет")}", this);

        // --- захват: тонкий мерцающий луч ---
        float t0 = Time.time;
        while (Time.time - t0 < lockTime)
        {
            Vector3 o = Origin();
            if (targetT != null && target != null && target.IsAlive) end = Center(targetT);
            float k = (Time.time - t0) / Mathf.Max(0.01f, lockTime);
            DrawBeam(o, end, 0.25f + 0.25f * Mathf.PerlinNoise(Time.time * 40f, 0f), 0.3f * k, intensity, 0f);
            yield return null;
        }

        // --- удержание и пульсы ---
        float interval = hold / pulses;
        float pulseShove = shove * (1f - finalBurstShare) / pulses;
        float start = Time.time;
        int done = 0;
        while (done < pulses)
        {
            float elapsed = Time.time - start;
            Vector3 o = Origin();
            if (targetT != null && target != null && target.IsAlive)
            {
                end = Center(targetT);
                Vector3 to = end - o;
                if (to.magnitude > range + 2f) { target = null; targetT = null; }
                else
                {
                    _lastAimDir = to.normalized;
                    if (_loco != null) _loco.SnapRotationToTarget(transform.position + new Vector3(to.x, 0f, to.z));
                }
            }
            else if (target == null)
            {
                // цель потеряна / не было — луч идёт по направлению и может задеть того, кто влез
                Vector3 d = (end - o).sqrMagnitude > 0.01f ? (end - o).normalized : dir;
                Trace(o, d, out end, out target, out targetT);
            }

            while (done < pulses && elapsed >= interval * done)
            {
                bool last = done == pulses - 1;
                if (target != null && target.IsAlive)
                {
                    float push = pulseShove + (last ? shove * finalBurstShare : 0f);
                    Pulse(target, targetT, o, end, dmgTotal / pulses, pen, last ? stagger : 0.5f, push, level, last);
                }
                PulseFlash(end, last ? 1.6f * intensity : intensity);
                done++;
            }

            float phase = (elapsed % Mathf.Max(0.01f, interval)) / Mathf.Max(0.01f, interval);
            float spike = Mathf.Exp(-phase * 7f); // резкий пик в момент пульса, затем спад — «гаусс»
            DrawBeam(o, end, 0.55f + 0.75f * spike, 1f, intensity, spike);
            yield return null;
        }

        // --- угасание ---
        float f0 = Time.time;
        while (Time.time - f0 < 0.12f)
        {
            float k = 1f - (Time.time - f0) / 0.12f;
            DrawBeam(Origin(), end, 0.6f * k, k, intensity, 0f);
            yield return null;
        }
        HideBeam();
        IsFiring = false;
    }

    static Vector3 Center(Transform t)
    {
        var col = t.GetComponentInChildren<Collider>();
        return col != null ? col.bounds.center : t.position + Vector3.up * 0.9f;
    }

    void Pulse(IDamageable target, Transform targetT, Vector3 origin, Vector3 end, float damage,
               float pen, float stagger, float shoveMeters, int level, bool last)
    {
        Vector3 dir = end - origin;
        dir.y = 0f;
        dir = dir.sqrMagnitude > 0.0001f ? dir.normalized : FlatForward();

        var hit = new HitInfo
        {
            rawDamage = damage,
            finalDamage = damage,
            stagger = stagger,
            sourcePosition = transform.position,
            hitDirection = dir,
            zone = BodyZone.Torso,
            penetration = PenetrationResult.Shallow,
            stage = WoundStage.Wound,
            intent = HitIntent.Neutral,
            kind = DamageKind.Blunt,
            isHeavy = last && level >= 3,
            isInfight = false,
            band = CombatRange.Special,
            stepBoost = false,
            chargePercent = Mathf.Clamp01(level / (float)MaxCharges),
            penetrationScore = Mathf.Max(0.01f, pen),
            weaponPenetration = pen
        };
        target.TakeHit(hit);

        if (last)
            target.ApplyKnockback(dir * hit.KnockbackImpulse); // обычная отдача / сбивка как от дробящего удара

        if (targetT != null && shoveMeters > 0.01f)
        {
            float mass = MassOf(targetT);
            float k = Mathf.Clamp(referenceMass / Mathf.Max(20f, mass), 0.35f, 1.6f);
            GravityShove.Push(targetT, dir, shoveMeters * k, last ? shoveDuration : shoveDuration * 0.5f);
        }
    }

    static float MassOf(Transform t)
    {
        var wolf = t.GetComponentInParent<WerewolfStats>();
        if (wolf != null) return wolf.mass;
        var pr = t.GetComponentInParent<PlayerResources>();
        if (pr != null) return pr.mass;
        var rb = t.GetComponentInParent<Rigidbody>();
        if (rb != null) return rb.mass;
        return 90f;
    }

    // ===================== Визуал =====================

    void EnsureFx()
    {
        if (_fx != null) return;
        var go = new GameObject("GravityBeamFX");
        _fx = go.transform;
        _fx.SetParent(transform, false);

        _glowMat = MakeMat(glowColor);
        _coreMat = MakeMat(coreColor);
        _ballMat = MakeMat(glowColor);
        _glow = MakeLine("Glow", _glowMat);
        _core = MakeLine("Core", _coreMat);

        _impactBall = MakeBall("Impact");
        _impactLight = _impactBall.gameObject.AddComponent<Light>();
        _impactLight.type = LightType.Point;
        _impactLight.color = glowColor;
        _impactLight.range = 6f;
        _impactLight.shadows = LightShadows.None;
        _impactBall.gameObject.SetActive(false);

        _orb = MakeBall("ChargeOrb");
        _orbLight = _orb.gameObject.AddComponent<Light>();
        _orbLight.type = LightType.Point;
        _orbLight.color = glowColor;
        _orbLight.range = 3f;
        _orbLight.shadows = LightShadows.None;
        _orb.gameObject.SetActive(false);
    }

    LineRenderer MakeLine(string name, Material mat)
    {
        var go = new GameObject(name);
        go.transform.SetParent(_fx, false);
        var lr = go.AddComponent<LineRenderer>();
        lr.useWorldSpace = true;
        lr.positionCount = 2;
        lr.numCapVertices = 4;
        lr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        lr.receiveShadows = false;
        lr.sharedMaterial = mat;
        lr.enabled = false;
        return lr;
    }

    Transform MakeBall(string name)
    {
        var b = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        b.name = name;
        var col = b.GetComponent<Collider>();
        if (col != null) Destroy(col);
        b.transform.SetParent(_fx, false);
        var r = b.GetComponent<MeshRenderer>();
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        r.receiveShadows = false;
        if (_ballMat != null) r.sharedMaterial = _ballMat;
        return b.transform;
    }

    static Material MakeMat(Color c)
    {
        var sh = Shader.Find("Universal Render Pipeline/Particles/Unlit");
        if (sh == null) sh = Shader.Find("Sprites/Default");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) sh = Shader.Find("Unlit/Color");
        if (sh == null) return null;
        var m = new Material(sh);
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Color")) m.SetColor("_Color", c);
        m.renderQueue = 3100;
        return m;
    }

    void DrawBeam(Vector3 a, Vector3 b, float width01, float alpha, float intensity, float spike)
    {
        if (_core == null || _glow == null) return;
        int n = Mathf.Clamp(beamPoints, 2, _pts.Length);
        Vector3 ab = b - a;
        float len = ab.magnitude;
        Vector3 fwd = len > 0.001f ? ab / len : transform.forward;
        Vector3 side = Vector3.Cross(Vector3.up, fwd);
        if (side.sqrMagnitude < 0.001f) side = transform.right;
        side.Normalize();
        Vector3 up = Vector3.Cross(fwd, side);
        float tt = Time.time;
        for (int i = 0; i < n; i++)
        {
            float u = i / (float)(n - 1);
            float env = Mathf.Sin(u * Mathf.PI); // концы на месте, середина «дрожит» — искажение гравитацией
            float wob = 0.05f * intensity * (0.4f + spike) * env;
            Vector3 off = side * (Mathf.Sin(u * 22f - tt * 38f) * wob) + up * (Mathf.Cos(u * 17f - tt * 31f) * wob);
            _pts[i] = a + ab * u + off;
        }
        _core.positionCount = n;
        _glow.positionCount = n;
        for (int i = 0; i < n; i++) { _core.SetPosition(i, _pts[i]); _glow.SetPosition(i, _pts[i]); }

        float cw = coreWidth * intensity * Mathf.Max(0.05f, width01);
        float gw = glowWidth * intensity * Mathf.Max(0.05f, width01) * (0.85f + 0.3f * Mathf.Sin(tt * 55f));
        _core.startWidth = cw * 1.2f; _core.endWidth = cw * 0.8f;
        _glow.startWidth = gw * 0.7f; _glow.endWidth = gw;
        Color cc = coreColor; cc.a = Mathf.Clamp01(alpha);
        Color gc = glowColor; gc.a = Mathf.Clamp01(glowColor.a * alpha * (0.6f + 0.6f * spike));
        _core.startColor = cc; _core.endColor = cc;
        _glow.startColor = gc; _glow.endColor = gc;
        _core.enabled = true;
        _glow.enabled = true;

        if (_impactBall != null)
        {
            _impactBall.gameObject.SetActive(alpha > 0.05f);
            _impactBall.position = b;
            float s = (0.25f + 0.45f * spike) * intensity * Mathf.Max(0.2f, alpha);
            _impactBall.localScale = Vector3.one * s;
            if (_impactLight != null) _impactLight.intensity = (1.2f + 4f * spike) * intensity * alpha;
        }
    }

    void PulseFlash(Vector3 at, float strength)
    {
        if (_impactBall == null) return;
        _impactBall.position = at;
        _impactBall.localScale = Vector3.one * 0.8f * strength;
        if (_impactLight != null) _impactLight.intensity = 6f * strength;
    }

    void HideBeam()
    {
        if (_core != null) _core.enabled = false;
        if (_glow != null) _glow.enabled = false;
        if (_impactBall != null) _impactBall.gameObject.SetActive(false);
    }

    void UpdateOrb(bool on)
    {
        if (_orb == null) return;
        _orb.gameObject.SetActive(on);
        if (!on) return;
        float lvl = Mathf.Max(1, ChargeLevel);
        float beat = 1f + 0.15f * Mathf.Sin(Time.time * (8f + lvl * 3f));
        _orb.position = OrbPos();
        _orb.localScale = Vector3.one * (0.10f + 0.05f * lvl) * beat;
        if (_orbLight != null) _orbLight.intensity = (0.8f + 0.6f * lvl) * beat;
    }

    void OnDisable()
    {
        IsCharging = false;
        IsFiring = false;
        ChargeLevel = 0;
        HideBeam();
        if (_orb != null) _orb.gameObject.SetActive(false);
    }
}

/// <summary>
/// Толчок гравилуча: двигает тело назад через CharacterController (люди, скелеты, волки),
/// иначе Rigidbody или transform. Скорость падает линейно до нуля за duration — пройдёт ровно distance.
/// </summary>
public class GravityShove : MonoBehaviour
{
    struct PushEntry
    {
        public Vector3 dir;
        public float v0;
        public float duration;
        public float t;
    }

    readonly List<PushEntry> _pushes = new List<PushEntry>(4);
    CharacterController _cc;
    Rigidbody _rb;

    public static void Push(Transform target, Vector3 dir, float distance, float duration)
    {
        if (target == null || distance <= 0.001f) return;
        dir.y = 0f;
        if (dir.sqrMagnitude < 0.0001f) return;
        var s = target.GetComponent<GravityShove>();
        if (s == null) s = target.gameObject.AddComponent<GravityShove>();
        s.Add(dir.normalized, distance, Mathf.Max(0.05f, duration));
    }

    void Awake()
    {
        _cc = GetComponent<CharacterController>();
        _rb = GetComponent<Rigidbody>();
    }

    void Add(Vector3 dir, float distance, float duration)
    {
        _pushes.Add(new PushEntry { dir = dir, v0 = 2f * distance / duration, duration = duration, t = 0f });
        enabled = true;
    }

    void Update()
    {
        float dt = Time.deltaTime;
        Vector3 step = Vector3.zero;
        for (int i = _pushes.Count - 1; i >= 0; i--)
        {
            var p = _pushes[i];
            float t1 = Mathf.Min(p.duration, p.t + dt);
            // путь за кадр = интеграл v0*(1 - t/T) dt
            float s = p.v0 * ((t1 - p.t) - (t1 * t1 - p.t * p.t) / (2f * p.duration));
            step += p.dir * s;
            p.t = t1;
            if (p.t >= p.duration) _pushes.RemoveAt(i);
            else _pushes[i] = p;
        }
        if (step.sqrMagnitude > 0f)
        {
            if (_cc != null && _cc.enabled && _cc.gameObject.activeInHierarchy) _cc.Move(step);
            else if (_rb != null && !_rb.isKinematic) _rb.MovePosition(_rb.position + step);
            else transform.position += step;
        }
        if (_pushes.Count == 0) enabled = false;
    }
}
