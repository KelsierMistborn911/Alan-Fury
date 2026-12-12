using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Координатор блоков союзников (напарники Акера, пока — Skamius).
///
/// Раз в tickInterval смотрит, кто из врагов сейчас замахивается (WerewolfCombat.IsWindingUp,
/// враждебный HumanoidCombat.IsWindingUp), и раздаёт атаки союзникам:
///  - атака, которая летит в самого союзника, — его;
///  - атака по Акеру — тому союзнику в строю, в чьём секторе (сторона строя вокруг Акера) стоит враг;
///  - одну атаку берёт только один союзник, один союзник держит только одну атаку.
/// Союзник спрашивает GetAssignment(this) и, если что-то есть, — поворачивается и ставит блок.
///
/// Вешать на сцену не обязательно: Instance создаст «AllyBlockCoordinator (auto)», если его нет.
/// Список врагов пересматривается раз в rescanInterval (без FindObjectsOfType каждый кадр).
/// </summary>
[DefaultExecutionOrder(-60)]
public class AllyBlockCoordinator : MonoBehaviour
{
    [Header("Частота")]
    [Tooltip("Как часто раздавать атаки, с.")]
    public float tickInterval = 0.1f;
    [Tooltip("Как часто пересматривать список врагов на сцене, с.")]
    public float rescanInterval = 1.5f;

    [Header("Кого считать угрозой")]
    [Tooltip("Враг замахивается не дальше этого от союзника или Акера, м.")]
    public float considerRadius = 7f;
    [Tooltip("Атака «в меня»: враг смотрит на союзника в пределах этого угла (± градусов).")]
    public float aimConeHalfAngle = 40f;
    [Tooltip("Сектор союзника вокруг Акера (± градусов от направления Акер→союзник).")]
    public float sectorHalfAngle = 100f;
    [Tooltip("Держать блок ещё столько секунд после конца замаха (удар долетает).")]
    public float holdAfterWindup = 0.55f;
    [Tooltip("Союзник успевает закрыть Акера, только если до врага не дальше этого, м.")]
    public float guardReach = 5.5f;

    public class Ally
    {
        public Transform transform;
        public bool guardsPlayer;      // в строю — закрывает сектор Акера
        public Transform aker;
        public Transform assigned;     // выданная атака (враг)
        public Vector3 assignedFrom;   // откуда бьёт
    }

    class Attacker
    {
        public Transform t;
        public WerewolfCombat wolf;
        public HumanoidCombat human;
        public float lastWindup = -999f;
        public bool IsTelegraphing
        {
            get
            {
                if (wolf != null) return wolf.isActiveAndEnabled && wolf.IsWindingUp;
                if (human != null) return human.isActiveAndEnabled && (human.IsWindingUp || human.IsAttacking);
                return false;
            }
        }
        public bool IsBusy
        {
            get
            {
                if (wolf != null) return wolf.IsBusy && !wolf.IsShocked && !wolf.IsClinging;
                if (human != null) return human.IsInAttackPipeline;
                return false;
            }
        }
    }

    static AllyBlockCoordinator _instance;
    static bool _quitting;

    /// <summary>Координатор сцены. Нет — создаётся сам (только в Play).</summary>
    public static AllyBlockCoordinator Instance
    {
        get
        {
            if (_instance != null) return _instance;
            if (_quitting || !Application.isPlaying) return null;
            _instance = FindObjectOfType<AllyBlockCoordinator>();
            if (_instance == null)
            {
                var go = new GameObject("AllyBlockCoordinator (auto)");
                _instance = go.AddComponent<AllyBlockCoordinator>();
            }
            return _instance;
        }
    }

    readonly List<Ally> _allies = new List<Ally>(4);
    readonly List<Attacker> _attackers = new List<Attacker>(16);
    readonly Dictionary<Transform, int> _sideOwner = new Dictionary<Transform, int>(4);
    float _nextTick;
    float _nextRescan;

    void Awake()
    {
        if (_instance != null && _instance != this)
        {
            Destroy(this);
            return;
        }
        _instance = this;
    }

    void OnDestroy()
    {
        if (_instance == this) _instance = null;
    }

    void OnApplicationQuit() => _quitting = true;

    // ============ API союзника ============

    public Ally Register(Transform ally)
    {
        for (int i = 0; i < _allies.Count; i++)
            if (_allies[i].transform == ally) return _allies[i];
        var a = new Ally { transform = ally };
        _allies.Add(a);
        return a;
    }

    public void Unregister(Transform ally)
    {
        for (int i = _allies.Count - 1; i >= 0; i--)
            if (_allies[i].transform == ally) _allies.RemoveAt(i);
        _sideOwner.Remove(ally);
    }

    /// <summary>Выданная союзнику атака (враг) или null.</summary>
    public Transform GetAssignment(Transform ally, out Vector3 from)
    {
        for (int i = 0; i < _allies.Count; i++)
        {
            Ally a = _allies[i];
            if (a.transform != ally) continue;
            from = a.assignedFrom;
            return a.assigned;
        }
        from = Vector3.zero;
        return null;
    }

    /// <summary>
    /// Сторона строя (-1 слева / +1 справа от Акера). Двое союзников не встают на одну сторону,
    /// пока их не больше двух. Возвращает сторону, которую можно занять.
    /// </summary>
    public int RequestSide(Transform ally, int preferred)
    {
        if (preferred == 0) preferred = 1;
        int other = -preferred;
        bool prefTaken = false, otherTaken = false;
        foreach (var kv in _sideOwner)
        {
            if (kv.Key == null || kv.Key == ally) continue;
            if (kv.Value == preferred) prefTaken = true;
            else if (kv.Value == other) otherTaken = true;
        }
        int side = prefTaken && !otherTaken ? other : preferred;
        _sideOwner[ally] = side;
        return side;
    }

    public void ReleaseSide(Transform ally) => _sideOwner.Remove(ally);

    // ============ Раздача ============

    void Update()
    {
        if (_allies.Count == 0) return;
        if (Time.time < _nextTick) return;
        _nextTick = Time.time + tickInterval;

        if (Time.time >= _nextRescan) Rescan();

        for (int i = 0; i < _allies.Count; i++) { _allies[i].assigned = null; }

        float now = Time.time;
        for (int k = 0; k < _attackers.Count; k++)
        {
            Attacker at = _attackers[k];
            if (at.t == null || !at.t.gameObject.activeInHierarchy) continue;
            if (at.IsTelegraphing) at.lastWindup = now;
            bool live = now - at.lastWindup <= holdAfterWindup + tickInterval
                        && (at.IsTelegraphing || at.IsBusy);
            if (!live) continue;
            AssignAttack(at);
        }
    }

    void AssignAttack(Attacker at)
    {
        Vector3 wp = at.t.position;
        Vector3 wf = at.t.forward; wf.y = 0f;
        if (wf.sqrMagnitude > 0.0001f) wf.Normalize();
        float aimCos = Mathf.Cos(aimConeHalfAngle * Mathf.Deg2Rad);
        float sectorCos = Mathf.Cos(sectorHalfAngle * Mathf.Deg2Rad);
        float rSq = considerRadius * considerRadius;

        Ally best = null;
        float bestScore = float.PositiveInfinity;

        for (int i = 0; i < _allies.Count; i++)
        {
            Ally a = _allies[i];
            if (a.transform == null || a.assigned != null) continue;
            Vector3 ap = a.transform.position;
            Vector3 toAlly = ap - wp; toAlly.y = 0f;
            float dSq = toAlly.sqrMagnitude;

            // 1) бьёт в меня
            if (dSq <= rSq && dSq > 0.0001f && Vector3.Dot(wf, toAlly / Mathf.Sqrt(dSq)) >= aimCos)
            {
                float score = Mathf.Sqrt(dSq) - 100f; // своя атака важнее
                if (score < bestScore) { bestScore = score; best = a; }
                continue;
            }

            // 2) бьёт в Акера — закрывает тот, в чьём секторе враг
            if (!a.guardsPlayer || a.aker == null) continue;
            Vector3 akp = a.aker.position;
            Vector3 toAker = akp - wp; toAker.y = 0f;
            float aSq = toAker.sqrMagnitude;
            if (aSq > rSq || aSq < 0.0001f) continue;
            if (Vector3.Dot(wf, toAker / Mathf.Sqrt(aSq)) < aimCos) continue;

            Vector3 sectorDir = ap - akp; sectorDir.y = 0f;
            Vector3 enemyDir = wp - akp; enemyDir.y = 0f;
            if (sectorDir.sqrMagnitude < 0.01f || enemyDir.sqrMagnitude < 0.01f) continue;
            float cos = Vector3.Dot(sectorDir.normalized, enemyDir.normalized);
            if (cos < sectorCos) continue;
            float reach = Mathf.Sqrt(dSq);
            if (reach > guardReach) continue;

            float s = reach - cos * 2f;
            if (s < bestScore) { bestScore = s; best = a; }
        }

        if (best != null)
        {
            best.assigned = at.t;
            best.assignedFrom = wp;
        }
    }

    void Rescan()
    {
        _nextRescan = Time.time + rescanInterval;

        // сохранить время замахов для тех, кто остался
        var keep = new Dictionary<Transform, float>(_attackers.Count);
        for (int i = 0; i < _attackers.Count; i++)
            if (_attackers[i].t != null) keep[_attackers[i].t] = _attackers[i].lastWindup;
        _attackers.Clear();

        WerewolfCombat[] wolves = FindObjectsOfType<WerewolfCombat>();
        for (int i = 0; i < wolves.Length; i++)
            Add(wolves[i].transform, wolves[i], null, keep);

        HumanoidCombat[] humans = FindObjectsOfType<HumanoidCombat>();
        for (int i = 0; i < humans.Length; i++)
        {
            HumanoidCombat h = humans[i];
            if (IsFriendly(h.transform)) continue;
            Add(h.transform, null, h, keep);
        }
    }

    void Add(Transform t, WerewolfCombat w, HumanoidCombat h, Dictionary<Transform, float> keep)
    {
        var at = new Attacker { t = t, wolf = w, human = h };
        if (keep.TryGetValue(t, out float lw)) at.lastWindup = lw;
        _attackers.Add(at);
    }

    bool IsFriendly(Transform t)
    {
        if (t.GetComponentInParent<SkamiusBrain>() != null) return true;
        if (t.GetComponentInParent<PlayerMovement3D>() != null) return true; // Акер и другие игроки
        for (int i = 0; i < _allies.Count; i++)
        {
            if (_allies[i].transform == t) return true;
            if (_allies[i].aker == t) return true;
        }
        return false;
    }
}
