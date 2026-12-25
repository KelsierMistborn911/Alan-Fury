using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// Отряд скелетов (лучники и/или копейщики) при рыцаре.
/// Высокоуровневые приказы: форма строя, цель, залп, атака.
/// Слоты без поиска пути. Звуковые команды.
/// Смерть рыцаря — Disband.
/// </summary>
public class SkeletonSquad : MonoBehaviour
{
    public enum Form { Column, Rank }

    [Header("Состав")]
    public GameObject archerPrefab;
    public int archerCount = 20;
    public Transform[] existingArchers;
    public GameObject spearmanPrefab;
    public int spearmanCount = 20;
    public Transform[] existingSpearmen;

    [Header("Маршрут / якорь")]
    public Transform[] orderPoints;
    public int marchGait = 1;
    public float waypointArrive = 2.4f;

    [Header("Строй")]
    public int columnFiles = 4;
    public float fileSpacing = 1.6f;
    public float rankSpacing = 1.7f;
    public float slotArrive = 0.8f;
    public float reformAngle = 30f;
    public float escortSide = 2.4f;
    public float escortBack = 0.8f;

    [Header("Залп")]
    public float volleyDraw = 0.75f;
    public float volleyReload = 2.4f;
    public float volleyStagger = 0.04f;
    public float engageRange = 28f;
    public float loseRange = 42f;

    [Header("Звук команд")]
    public AudioClip orderMarch;
    public AudioClip orderBattle;
    public AudioClip orderTarget;
    public AudioClip orderVolley;
    public AudioClip orderAttack;
    public float voiceVolume = 0.85f;
    public float voiceRange = 48f;

    [Header("Спавн без префаба")]
    public float dummyHeight = 1.8f;
    public float dummyRadius = 0.28f;
    public Color dummyColor = new Color(0.82f, 0.8f, 0.72f, 1f);
    public Color spearColor = new Color(0.65f, 0.62f, 0.55f, 1f);

    public SkeletonBrain Knight { get; private set; }
    public Form CurrentForm { get; private set; } = Form.Column;
    public bool Broken { get; private set; }
    public bool FormationReady { get; private set; }
    public Vector3 Head { get; private set; }
    public Vector3 Forward { get; private set; } = Vector3.forward;
    public Vector3 EscortPoint { get; private set; }
    public Transform Threat { get; private set; }

    readonly List<SkeletonArcherBrain> _archers = new List<SkeletonArcherBrain>(24);
    readonly List<SkeletonSpearmanBrain> _spearmen = new List<SkeletonSpearmanBrain>(24);
    readonly List<Vector3> _route = new List<Vector3>(16);
    readonly List<Vector3> _slots = new List<Vector3>(48);
    int _routeIndex;
    float _volleyPhaseUntil;
    float _volleyReadyTime;
    bool _volleyMode;
    bool _attackMode;
    enum VolleyPhase { Idle, Drawing, Recover }
    VolleyPhase _volley;
    Pathfinder _pathfinder;
    Transform _hold;
    AudioSource _voice;

    public int AliveCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _archers.Count; i++)
                if (Live(_archers[i])) n++;
            for (int i = 0; i < _spearmen.Count; i++)
                if (LiveSpear(_spearmen[i])) n++;
            return n;
        }
    }

    public bool HasArchers => ArcherCount > 0 && !Broken;
    public bool HasSpearmen => SpearmanCount > 0 && !Broken;
    public int ArcherCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _archers.Count; i++)
                if (Live(_archers[i])) n++;
            return n;
        }
    }
    public int SpearmanCount
    {
        get
        {
            int n = 0;
            for (int i = 0; i < _spearmen.Count; i++)
                if (LiveSpear(_spearmen[i])) n++;
            return n;
        }
    }

    public void Bind(SkeletonBrain knight)
    {
        Knight = knight;
        if (orderPoints == null || orderPoints.Length == 0)
        {
            if (knight != null && knight.waypoints != null && knight.waypoints.Length > 0)
                orderPoints = knight.waypoints;
        }
        BuildRouteFromPoints();
        if (_archers.Count == 0 && _spearmen.Count == 0)
            SpawnOrCollect();
        Head = transform.position;
        Forward = flatten(transform.forward);
        RefreshSlots();
    }

    void Awake()
    {
        _pathfinder = FindObjectOfType<Pathfinder>();
        _voice = GetComponent<AudioSource>();
        if (_voice == null) _voice = gameObject.AddComponent<AudioSource>();
        _voice.spatialBlend = 1f;
        _voice.minDistance = 6f;
        _voice.maxDistance = voiceRange;
        _voice.volume = voiceVolume;
    }

    void Start()
    {
        if (Knight == null)
        {
            Knight = GetComponent<SkeletonBrain>();
            if (Knight != null) Bind(Knight);
        }
    }

    void Update()
    {
        if (Broken) return;
        Prune();
        if (_archers.Count == 0 && _spearmen.Count == 0) return;

        if (Threat != null && !Alive(Threat))
            Threat = null;

        AdvanceRoute();
        RefreshSlots();
        PushSlots();
        FormationReady = AllInSlots();
        TickVolley();
        TickAttackMode();
    }

    // Высокоуровневые приказы (стратегия)
    public void OrderMarching()
    {
        if (Broken) return;
        bool changed = CurrentForm != Form.Column || _attackMode || _volleyMode || Threat != null;
        if (_route.Count == 0) BuildRouteFromPoints();
        CurrentForm = Form.Column;
        _attackMode = false;
        _volleyMode = false;
        Threat = null;
        CancelVolley();
        for (int i = 0; i < _spearmen.Count; i++)
            if (LiveSpear(_spearmen[i])) _spearmen[i].OrderHold();
        if (changed)
            PlayVoice(orderMarch, "Леденящий душу вой. Команда на незнакомом языке.");
    }

    public void OrderBattle()
    {
        if (Broken) return;
        bool changed = CurrentForm != Form.Rank;
        CurrentForm = Form.Rank;
        if (Threat != null)
        {
            Vector3 to = Threat.position - RankOrigin();
            to.y = 0f;
            if (to.sqrMagnitude > 0.01f)
                Forward = to.normalized;
        }
        if (changed)
            PlayVoice(orderBattle, "Резкий клич. Команда на незнакомом языке.");
    }

    public void DesignateTarget(Transform target)
    {
        if (Broken) return;
        Transform next = Alive(target) ? target : null;
        bool changed = next != null && next != Threat;
        Threat = next;
        if (Threat != null && CurrentForm == Form.Rank)
        {
            Vector3 to = Threat.position - RankOrigin();
            to.y = 0f;
            if (to.sqrMagnitude > 0.01f)
                Forward = to.normalized;
        }
        if (changed)
            PlayVoice(orderTarget, "Низкий рык. Команда на незнакомом языке.");
    }

    public void OrderVolleyMode(bool on)
    {
        if (Broken) return;
        bool changed = on && !_volleyMode;
        _volleyMode = on;
        if (changed) PlayVoice(orderVolley, "Короткий свист. Команда на незнакомом языке.");
        else if (!on) CancelVolley();
    }

    public void OrderAttackMode(bool on)
    {
        if (Broken) return;
        bool changed = on && !_attackMode;
        _attackMode = on;
        if (changed) PlayVoice(orderAttack, "Гулкий вой. Команда на незнакомом языке.");
        else if (!on)
        {
            for (int i = 0; i < _spearmen.Count; i++)
                if (LiveSpear(_spearmen[i])) _spearmen[i].OrderHold();
        }
    }

    public void IssueMarch(IList<Vector3> points)
    {
        if (Broken) return;
        _route.Clear();
        if (points != null)
        {
            for (int i = 0; i < points.Count; i++)
                _route.Add(Snap(points[i]));
        }
        _routeIndex = 0;
        CurrentForm = Form.Column;
        CancelVolley();
        if (_route.Count > 0)
        {
            Head = _route[0];
            Forward = flatten(Head - transform.position);
        }
    }

    public void MarchAssignedRoute()
    {
        if (Broken) return;
        if (_route.Count == 0) BuildRouteFromPoints();
        CurrentForm = Form.Column;
        CancelVolley();
    }

    public void FormRankToward(Transform target)
    {
        if (Broken || target == null) return;
        Threat = target;
        Vector3 to = target.position - RankOrigin();
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return;
        Forward = to.normalized;
        CurrentForm = Form.Rank;
        CancelVolley();
    }

    public float RankAngleTo(Transform target)
    {
        if (target == null) return 180f;
        Vector3 to = target.position - RankOrigin();
        to.y = 0f;
        if (to.sqrMagnitude < 0.01f) return 0f;
        return Vector3.Angle(Forward, to);
    }

    public bool NeedsReform(Transform target)
    {
        if (CurrentForm != Form.Rank) return true;
        return RankAngleTo(target) > reformAngle;
    }

    public bool CanVolley =>
        !Broken
        && CurrentForm == Form.Rank
        && FormationReady
        && _volley == VolleyPhase.Idle
        && Time.time >= _volleyReadyTime;

    public void OrderVolley(Transform target)
    {
        if (!CanVolley || target == null) return;
        Threat = target;
        _volley = VolleyPhase.Drawing;
        _volleyPhaseUntil = Time.time + volleyDraw;
        for (int i = 0; i < _archers.Count; i++)
        {
            if (!Live(_archers[i])) continue;
            _archers[i].OrderDraw();
        }
    }

    public Vector3 GetEscortPoint()
    {
        Vector3 right = Vector3.Cross(Vector3.up, Forward);
        EscortPoint = Head + right * escortSide - Forward * escortBack;
        return Snap(EscortPoint);
    }

    public void Disband()
    {
        Broken = true;
        CancelVolley();
        _volleyMode = false;
        _attackMode = false;
        for (int i = 0; i < _archers.Count; i++)
        {
            if (!Live(_archers[i])) continue;
            _archers[i].BreakRanks();
        }
        for (int i = 0; i < _spearmen.Count; i++)
        {
            if (!LiveSpear(_spearmen[i])) continue;
            _spearmen[i].BreakRanks();
        }
        _archers.Clear();
        _spearmen.Clear();
        Threat = null;
    }

    public void Forget(SkeletonArcherBrain archer)
    {
        _archers.Remove(archer);
    }

    public void ForgetSpearman(SkeletonSpearmanBrain spear)
    {
        _spearmen.Remove(spear);
    }

    public static void ApplyEnemyLayer(GameObject go)
    {
        if (go == null) return;
        int layer = LayerMask.NameToLayer("Fury");
        if (layer < 0) layer = LayerMask.NameToLayer("Enemy");
        if (layer < 0) layer = LayerMask.NameToLayer("Werewolf");
        if (layer < 0) return;
        SetLayer(go.transform, layer);
    }

    static void SetLayer(Transform t, int layer)
    {
        t.gameObject.layer = layer;
        for (int i = 0; i < t.childCount; i++)
            SetLayer(t.GetChild(i), layer);
    }

    void SpawnOrCollect()
    {
        if (existingArchers != null)
        {
            for (int i = 0; i < existingArchers.Length; i++)
            {
                if (existingArchers[i] == null) continue;
                var a = existingArchers[i].GetComponent<SkeletonArcherBrain>();
                if (a != null) AddArcher(a);
            }
        }
        if (existingSpearmen != null)
        {
            for (int i = 0; i < existingSpearmen.Length; i++)
            {
                if (existingSpearmen[i] == null) continue;
                var s = existingSpearmen[i].GetComponent<SkeletonSpearmanBrain>();
                if (s != null) AddSpearman(s);
            }
        }

        var foundA = GetComponentsInChildren<SkeletonArcherBrain>(true);
        for (int i = 0; i < foundA.Length; i++)
            AddArcher(foundA[i]);
        var foundS = GetComponentsInChildren<SkeletonSpearmanBrain>(true);
        for (int i = 0; i < foundS.Length; i++)
            AddSpearman(foundS[i]);

        if (_hold == null)
        {
            var go = new GameObject(name + "_Units");
            go.transform.position = transform.position;
            _hold = go.transform;
        }

        int needA = Mathf.Max(0, archerCount - _archers.Count);
        for (int i = 0; i < needA; i++)
        {
            var a = SpawnArcher(i);
            if (a != null) AddArcher(a);
        }

        int needS = Mathf.Max(0, spearmanCount - _spearmen.Count);
        for (int i = 0; i < needS; i++)
        {
            var s = SpawnSpearman(i);
            if (s != null) AddSpearman(s);
        }
    }

    SkeletonArcherBrain SpawnArcher(int index)
    {
        Vector3 pos = transform.position - transform.forward * (1.6f + index * 0.35f);
        pos += transform.right * ((index % 2 == 0) ? -0.8f : 0.8f);
        pos = Snap(pos);

        GameObject go;
        if (archerPrefab != null)
            go = Instantiate(archerPrefab, pos, transform.rotation);
        else
            go = BuildDummy(pos, "SkeletonArcher", dummyColor, true);

        go.name = "SkeletonArcher_" + index;
        go.transform.SetParent(_hold, true);
        var brain = go.GetComponent<SkeletonArcherBrain>();
        if (brain == null) brain = go.AddComponent<SkeletonArcherBrain>();
        if (go.GetComponent<NpcRanged>() == null) go.AddComponent<NpcRanged>();
        ApplyEnemyLayer(go);
        return brain;
    }

    SkeletonSpearmanBrain SpawnSpearman(int index)
    {
        Vector3 pos = transform.position - transform.forward * (1.6f + index * 0.35f);
        pos += transform.right * ((index % 2 == 0) ? -1.4f : 1.4f);
        pos = Snap(pos);

        GameObject go;
        if (spearmanPrefab != null)
            go = Instantiate(spearmanPrefab, pos, transform.rotation);
        else
            go = BuildDummy(pos, "SkeletonSpearman", spearColor, false);

        go.name = "SkeletonSpearman_" + index;
        go.transform.SetParent(_hold, true);
        var brain = go.GetComponent<SkeletonSpearmanBrain>();
        if (brain == null) brain = go.AddComponent<SkeletonSpearmanBrain>();
        ApplyEnemyLayer(go);
        return brain;
    }

    GameObject BuildDummy(Vector3 pos, string kind, Color color, bool ranged)
    {
        var go = new GameObject(kind);
        go.transform.position = pos;
        go.transform.rotation = transform.rotation;

        var cc = go.AddComponent<CharacterController>();
        cc.height = dummyHeight;
        cc.radius = dummyRadius;
        cc.center = new Vector3(0f, dummyHeight * 0.5f, 0f);

        go.AddComponent<HumanoidLocomotion>();
        go.AddComponent<HumanoidCombat>();
        go.AddComponent<PlayerResources>();
        go.AddComponent<PlayerLoadout>();
        go.AddComponent<NpcPerception>();
        if (ranged) go.AddComponent<NpcRanged>();
        if (ranged) go.AddComponent<SkeletonArcherBrain>();
        else go.AddComponent<SkeletonSpearmanBrain>();

        var vis = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        vis.name = "Body";
        Object.Destroy(vis.GetComponent<Collider>());
        vis.transform.SetParent(go.transform, false);
        vis.transform.localPosition = new Vector3(0f, dummyHeight * 0.5f, 0f);
        vis.transform.localScale = new Vector3(dummyRadius * 2f, dummyHeight * 0.5f, dummyRadius * 2f);
        var mr = vis.GetComponent<MeshRenderer>();
        Shader sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        if (sh != null)
        {
            var mat = new Material(sh);
            if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
            if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
            mr.material = mat;
        }

        var cap = go.GetComponent<CapsuleCollider>();
        if (cap == null) cap = go.AddComponent<CapsuleCollider>();
        cap.height = dummyHeight;
        cap.radius = dummyRadius;
        cap.center = new Vector3(0f, dummyHeight * 0.5f, 0f);
        cap.isTrigger = true;

        ApplyEnemyLayer(go);
        return go;
    }

    void AddArcher(SkeletonArcherBrain a)
    {
        if (a == null || _archers.Contains(a)) return;
        if (a.transform == transform) return;
        _archers.Add(a);
        a.BindSquad(this, _archers.Count - 1);
        a.arriveDistance = slotArrive;
        a.marchGait = marchGait;
    }

    void AddSpearman(SkeletonSpearmanBrain s)
    {
        if (s == null || _spearmen.Contains(s)) return;
        if (s.transform == transform) return;
        _spearmen.Add(s);
        s.BindSquad(this, _archers.Count + _spearmen.Count - 1);
        s.arriveDistance = slotArrive;
        s.marchGait = marchGait;
    }

    void Prune()
    {
        for (int i = _archers.Count - 1; i >= 0; i--)
        {
            if (!Live(_archers[i]))
                _archers.RemoveAt(i);
        }
        for (int i = 0; i < _archers.Count; i++)
            _archers[i].SlotIndex = i;

        for (int i = _spearmen.Count - 1; i >= 0; i--)
        {
            if (!LiveSpear(_spearmen[i]))
                _spearmen.RemoveAt(i);
        }
        for (int i = 0; i < _spearmen.Count; i++)
            _spearmen[i].SlotIndex = _archers.Count + i;
    }

    void BuildRouteFromPoints()
    {
        _route.Clear();
        if (orderPoints != null)
        {
            for (int i = 0; i < orderPoints.Length; i++)
            {
                if (orderPoints[i] == null) continue;
                _route.Add(Snap(orderPoints[i].position, road: true));
            }
        }
        _routeIndex = 0;
        if (_route.Count == 0)
            _route.Add(Snap(transform.position + transform.forward * 6f, road: true));
    }

    void AdvanceRoute()
    {
        if (CurrentForm != Form.Column || _route.Count == 0) return;
        Vector3 dest = _route[Mathf.Clamp(_routeIndex, 0, _route.Count - 1)];
        if (Flat(Head, dest) <= waypointArrive || FrontNear(dest))
        {
            _routeIndex++;
            if (_routeIndex >= _route.Count)
                _routeIndex = 0;
        }
        Head = _route[Mathf.Clamp(_routeIndex, 0, _route.Count - 1)];
        Vector3 prev = _routeIndex > 0 ? _route[_routeIndex - 1] : transform.position;
        Vector3 tang = Head - prev;
        tang.y = 0f;
        if (tang.sqrMagnitude > 0.05f)
            Forward = tang.normalized;
    }

    void RefreshSlots()
    {
        if (CurrentForm == Form.Rank)
            Head = RankOrigin();

        int total = _archers.Count + _spearmen.Count;
        int files = CurrentForm == Form.Rank
            ? Mathf.Max(1, AliveCount)
            : Mathf.Max(1, columnFiles);
        while (_slots.Count < total) _slots.Add(Vector3.zero);
        if (_slots.Count > total) _slots.RemoveRange(total, _slots.Count - total);

        Vector3 right = Vector3.Cross(Vector3.up, Forward);
        for (int i = 0; i < total; i++)
        {
            int file = i % files;
            int row = i / files;
            float x = (file - (files - 1) * 0.5f) * fileSpacing;
            float z = -row * rankSpacing;
            Vector3 p = Head + right * x + Forward * z;
            _slots[i] = Snap(p, road: CurrentForm == Form.Column);
        }

        EscortPoint = Snap(Head + right * escortSide - Forward * escortBack, road: CurrentForm == Form.Column);
    }

    Vector3 RankOrigin()
    {
        if (CurrentForm == Form.Rank && Threat != null)
        {
            Vector3 c = Centroid();
            Vector3 to = Threat.position - c;
            to.y = 0f;
            if (to.sqrMagnitude > 0.01f)
            {
                float stand = Mathf.Clamp(to.magnitude - 12f, 4f, 16f);
                return Snap(Threat.position - to.normalized * stand, road: false);
            }
            return c;
        }
        if (_route.Count > 0)
            return _route[Mathf.Clamp(_routeIndex, 0, _route.Count - 1)];
        return transform.position + Forward * 2f;
    }

    Vector3 Centroid()
    {
        Vector3 s = Vector3.zero;
        int n = 0;
        for (int i = 0; i < _archers.Count; i++)
        {
            if (!Live(_archers[i])) continue;
            s += _archers[i].transform.position;
            n++;
        }
        for (int i = 0; i < _spearmen.Count; i++)
        {
            if (!LiveSpear(_spearmen[i])) continue;
            s += _spearmen[i].transform.position;
            n++;
        }
        if (n == 0) return transform.position;
        s /= n;
        s.y = transform.position.y;
        return s;
    }

    void PushSlots()
    {
        int ai = 0;
        for (int i = 0; i < _archers.Count; i++)
        {
            if (!Live(_archers[i])) continue;
            Vector3 face = Forward;
            if (CurrentForm == Form.Rank && Threat != null)
            {
                Vector3 to = Threat.position - _archers[i].transform.position;
                to.y = 0f;
                if (to.sqrMagnitude > 0.01f) face = to.normalized;
            }
            _archers[i].SetSlot(_slots[ai], face, marchGait);
            ai++;
        }
        for (int i = 0; i < _spearmen.Count; i++)
        {
            if (!LiveSpear(_spearmen[i])) continue;
            Vector3 face = Forward;
            if (CurrentForm == Form.Rank && Threat != null)
            {
                Vector3 to = Threat.position - _spearmen[i].transform.position;
                to.y = 0f;
                if (to.sqrMagnitude > 0.01f) face = to.normalized;
            }
            _spearmen[i].SetSlot(_slots[ai], face, marchGait);
            ai++;
        }
    }

    bool AllInSlots()
    {
        int need = 0, ok = 0;
        for (int i = 0; i < _archers.Count; i++)
        {
            if (!Live(_archers[i])) continue;
            need++;
            if (_archers[i].InSlot) ok++;
        }
        for (int i = 0; i < _spearmen.Count; i++)
        {
            if (!LiveSpear(_spearmen[i])) continue;
            if (_spearmen[i].CurrentMode == SkeletonSpearmanBrain.Mode.Attack) continue;
            need++;
            if (_spearmen[i].InSlot) ok++;
        }
        return need > 0 && ok >= need;
    }

    bool FrontNear(Vector3 dest)
    {
        int files = Mathf.Max(1, columnFiles);
        int check = Mathf.Min(files, _archers.Count);
        int near = 0, live = 0;
        for (int i = 0; i < check; i++)
        {
            if (!Live(_archers[i])) continue;
            live++;
            if (Flat(_archers[i].transform.position, dest) <= waypointArrive)
                near++;
        }
        return live > 0 && near >= live;
    }

    void TickVolley()
    {
        if (_volley == VolleyPhase.Drawing)
        {
            if (Time.time >= _volleyPhaseUntil)
            {
                for (int i = 0; i < _archers.Count; i++)
                {
                    if (!Live(_archers[i])) continue;
                    _archers[i].OrderFire(Threat);
                }
                _volley = VolleyPhase.Recover;
                _volleyPhaseUntil = Time.time + volleyReload;
                _volleyReadyTime = Time.time + volleyReload;
            }
            return;
        }

        if (_volley == VolleyPhase.Recover && Time.time >= _volleyPhaseUntil)
            _volley = VolleyPhase.Idle;

        // Авто-залп пока действует приказ
        if (_volleyMode && _volley == VolleyPhase.Idle && Time.time >= _volleyReadyTime
            && CurrentForm == Form.Rank && FormationReady && Threat != null)
        {
            _volley = VolleyPhase.Drawing;
            _volleyPhaseUntil = Time.time + volleyDraw;
            for (int i = 0; i < _archers.Count; i++)
            {
                if (!Live(_archers[i])) continue;
                _archers[i].OrderDraw();
            }
        }
    }

    void TickAttackMode()
    {
        if (!_attackMode || Threat == null) return;
        for (int i = 0; i < _spearmen.Count; i++)
        {
            if (!LiveSpear(_spearmen[i])) continue;
            _spearmen[i].OrderAttack(Threat);
        }
    }

    void PlayVoice(AudioClip clip, string subtitle)
    {
        if (clip != null && _voice != null)
            _voice.PlayOneShot(clip, voiceVolume);
        if (!string.IsNullOrEmpty(subtitle))
            SubtitleSystem.Show(subtitle);
    }

    void CancelVolley()
    {
        if (_volley == VolleyPhase.Drawing)
        {
            for (int i = 0; i < _archers.Count; i++)
            {
                if (!Live(_archers[i])) continue;
                _archers[i].OrderCancelVolley();
            }
        }
        _volley = VolleyPhase.Idle;
    }

    Vector3 Snap(Vector3 p)
    {
        return Snap(p, road: CurrentForm == Form.Column);
    }

    Vector3 Snap(Vector3 p, bool road)
    {
        if (_pathfinder == null || !_pathfinder.IsReady) return p;
        if (road) return _pathfinder.NearestRoadWorld(p, out _);
        return _pathfinder.NearestWalkableWorld(p, out _);
    }

    static bool Live(SkeletonArcherBrain a)
    {
        return a != null && a.isActiveAndEnabled
            && (a.resources == null || a.resources.IsAlive);
    }

    static bool LiveSpear(SkeletonSpearmanBrain s)
    {
        return s != null && s.isActiveAndEnabled
            && (s.resources == null || s.resources.IsAlive);
    }

    static bool Alive(Transform t)
    {
        if (t == null || !t.gameObject.activeInHierarchy) return false;
        var dmg = t.GetComponentInParent<IDamageable>();
        return dmg == null || dmg.IsAlive;
    }

    static Vector3 flatten(Vector3 v)
    {
        v.y = 0f;
        return v.sqrMagnitude > 0.01f ? v.normalized : Vector3.forward;
    }

    static float Flat(Vector3 a, Vector3 b)
    {
        float dx = a.x - b.x, dz = a.z - b.z;
        return Mathf.Sqrt(dx * dx + dz * dz);
    }

    void OnDrawGizmosSelected()
    {
        Gizmos.color = new Color(0.9f, 0.75f, 0.2f, 0.8f);
        if (orderPoints != null)
        {
            Vector3 prev = transform.position;
            for (int i = 0; i < orderPoints.Length; i++)
            {
                if (orderPoints[i] == null) continue;
                Gizmos.DrawLine(prev, orderPoints[i].position);
                Gizmos.DrawWireSphere(orderPoints[i].position, 0.35f);
                prev = orderPoints[i].position;
            }
        }
        Gizmos.color = new Color(0.3f, 0.8f, 1f, 0.7f);
        Gizmos.DrawWireSphere(Head, 0.4f);
        Gizmos.DrawLine(Head, Head + Forward * 2f);
        Gizmos.color = new Color(0.2f, 1f, 0.4f, 0.6f);
        for (int i = 0; i < _slots.Count; i++)
            Gizmos.DrawWireCube(_slots[i] + Vector3.up * 0.05f, new Vector3(0.5f, 0.1f, 0.5f));
    }
}
