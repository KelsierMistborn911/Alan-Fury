# -*- coding: utf-8 -*-
from pathlib import Path

pack_path = Path(r"C:\Users\XPC\Alan Fury\Assets\Alan_Fury\VRAGI\Fury\Pack\WerewolfPackManager.cs")
den_path = Path(r"C:\Users\XPC\Alan Fury\Assets\Alan_Fury\Map\WolfDenPoint.cs")


def load(path: Path):
    raw = path.read_bytes()
    bom = raw.startswith(b"\xef\xbb\xbf")
    return raw.decode("utf-8-sig"), bom


def save(path: Path, text: str, bom: bool):
    data = text.encode("utf-8")
    if bom:
        data = b"\xef\xbb\xbf" + data
    path.write_bytes(data)


def must_replace(text: str, old: str, new: str, label: str) -> str:
    count = text.count(old)
    if count != 1:
        raise SystemExit(f"{label}: expected 1 occurrence, found {count}")
    return text.replace(old, new, 1)


text, bom = load(pack_path)

text = must_replace(
    text,
    """    [Tooltip("Как часто патрульные виртуальные волки сдвигаются по точкам маршрута (сек).")]
    public float virtualAdvanceInterval = 2f;
""",
    """    [Tooltip("Как часто патрульные виртуальные волки сдвигаются по точкам маршрута (сек).")]
    public float virtualAdvanceInterval = 2f;
    [Tooltip("Шанс после полного круга патруля перейти на соседний внешний гекс.")]
    [Range(0f, 1f)] public float virtualHexHopChance = 0.5f;
""",
    "virtualHexHopChance",
)

text = must_replace(
    text,
    """    private readonly List<VirtualWolf> _virtualWolves = new List<VirtualWolf>();
    private int _nextVirtualId;
    private float _nextVirtualAdvance;
""",
    """    private readonly List<VirtualWolf> _virtualWolves = new List<VirtualWolf>();
    private int _nextVirtualId;
    private float _nextVirtualAdvance;
    private readonly List<Transform> _restingPool = new List<Transform>();
    private int _restingFallback;
    private bool _skipVirtualRegister;
""",
    "resting fields",
)

text = must_replace(
    text,
    """        if (wolf != null && !_wolves.Contains(wolf)) _wolves.Add(wolf);
        if (wolf != null && wolf.Transform != null && wolf.Transform.GetComponent<WolfDuty>() == null)
            wolf.Transform.gameObject.AddComponent<WolfDuty>();
        if (wolf != null) EnsureVirtual(wolf.Transform);
""",
    """        if (wolf != null && !_wolves.Contains(wolf)) _wolves.Add(wolf);
        if (wolf != null && wolf.Transform != null && wolf.Transform.GetComponent<WolfDuty>() == null)
            wolf.Transform.gameObject.AddComponent<WolfDuty>();
        if (wolf != null && !_skipVirtualRegister && !IsRestingBody(wolf.Transform))
            EnsureVirtual(wolf.Transform);
""",
    "Register skip resting",
)

text = must_replace(
    text,
    """        SyncVirtualWolves();
        var stream = FindObjectOfType<LocationStream>();
        for (int i = 0; i < _virtualWolves.Count; i++)
            ApplyPresenceMode(_virtualWolves[i], stream);
    }
""",
    """        SyncVirtualWolves();
        var stream = FindObjectOfType<LocationStream>();
        CollapseDistantResting(stream);
        ExpandRestingNearDen(stream);
        for (int i = 0; i < _virtualWolves.Count; i++)
            ApplyPresenceMode(_virtualWolves[i], stream);
    }
""",
    "TickPresence resting",
)

text = must_replace(
    text,
    """    void AdvanceOne(Transform t)
    {
        if (t == null) return;
        var record = FindVirtual(t);
""",
    """    void AdvanceOne(Transform t)
    {
        if (t == null || IsRestingBody(t)) return;
        var record = FindVirtual(t);
""",
    "AdvanceOne skip resting",
)

text = must_replace(
    text,
    """            if (_wolves[i] != null && _wolves[i].IsAlive && _wolves[i].Transform != null)
                alive.Add(_wolves[i]);
""",
    """            if (_wolves[i] != null && _wolves[i].IsAlive && _wolves[i].Transform != null
                && !IsRestingBody(_wolves[i].Transform))
                alive.Add(_wolves[i]);
""",
    "AssignOccupations skip resting",
)

text = must_replace(
    text,
    """        if (alphaTransform != null)
            EnsureVirtual(alphaTransform);
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == null) continue;
            EnsureVirtual(w.Transform);
        }
""",
    """        if (alphaTransform != null)
            EnsureVirtual(alphaTransform);
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == null || IsRestingBody(w.Transform)) continue;
            EnsureVirtual(w.Transform);
        }
""",
    "SyncVirtualWolves skip resting",
)

text = must_replace(
    text,
    """    void ForgetVirtual(Transform t)
    {
        if (t == null) return;
        for (int i = _virtualWolves.Count - 1; i >= 0; i--)
        {
            if (_virtualWolves[i] != null && _virtualWolves[i].transform == t)
                _virtualWolves.RemoveAt(i);
        }
    }
""",
    """    void ForgetVirtual(Transform t)
    {
        if (t == null) return;
        for (int i = _virtualWolves.Count - 1; i >= 0; i--)
        {
            if (_virtualWolves[i] != null && _virtualWolves[i].transform == t)
                _virtualWolves.RemoveAt(i);
        }
        if (RemoveRestingBody(t))
            SetRestingCount(GetRestingCount() - 1);
    }
""",
    "ForgetVirtual resting pool",
)

text = must_replace(
    text,
    """    void ApplyPresenceMode(VirtualWolf record, LocationStream stream)
    {
        if (record == null) return;
        if (record.isMaterialized && record.transform != null)
            record.virtualPosition = record.transform.position;

        PresenceMode want = ModeForRing(HexRing(record.virtualPosition, stream));
        record.mode = want;

        if (want == PresenceMode.Virtual)
        {
            if (record.transform != null && record.transform.gameObject.activeSelf)
            {
                record.virtualPosition = record.transform.position;
                record.transform.gameObject.SetActive(false);
            }
            record.isMaterialized = false;
            return;
        }

        if (record.transform == null) return;

        if (!record.transform.gameObject.activeSelf)
        {
            record.transform.gameObject.SetActive(true);
            Vector3 p = record.virtualPosition;
            if (stream != null && stream.HasBuiltChunk(p))
                p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;
            var cc = record.transform.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            record.transform.position = p;
            record.virtualPosition = p;
        }
        record.isMaterialized = true;

        var duty = record.transform.GetComponent<WolfDuty>();
        if (duty == null) duty = record.transform.gameObject.AddComponent<WolfDuty>();
        duty.SetLive(want == PresenceMode.Live);
    }
""",
    """    void ApplyPresenceMode(VirtualWolf record, LocationStream stream)
    {
        if (record == null) return;
        if (record.isMaterialized && record.transform != null)
            record.virtualPosition = record.transform.position;

        PresenceMode want = ModeForRing(HexRing(record.virtualPosition, stream));
        bool hadBody = record.isMaterialized && record.transform != null && record.transform.gameObject.activeSelf;
        record.mode = want;

        if (want == PresenceMode.Virtual)
        {
            DematerializeRecord(record);
            return;
        }

        if (!hadBody)
            MaterializeRecord(record, stream);

        if (record.transform == null) return;
        record.isMaterialized = true;
        var duty = record.transform.GetComponent<WolfDuty>();
        if (duty == null) duty = record.transform.gameObject.AddComponent<WolfDuty>();
        duty.SetLive(want == PresenceMode.Live);
    }

    void DematerializeRecord(VirtualWolf record)
    {
        if (record.transform != null && record.transform.gameObject.activeSelf)
        {
            record.virtualPosition = record.transform.position;
            record.transform.gameObject.SetActive(false);
        }
        record.isMaterialized = false;
    }

    void MaterializeRecord(VirtualWolf record, LocationStream stream)
    {
        Vector3 p = record.virtualPosition;
        if (stream != null && stream.HasBuiltChunk(p))
            p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;

        if (record.transform == null)
        {
            if (wolfPrefab == null) return;
            _skipVirtualRegister = true;
            var go = Instantiate(wolfPrefab, p, Quaternion.identity);
            _skipVirtualRegister = false;
            var cc = go.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            go.transform.position = p;
            if (go.GetComponent<WolfDuty>() == null)
                go.AddComponent<WolfDuty>();
            record.transform = go.transform;
        }
        else if (!record.transform.gameObject.activeSelf)
        {
            record.transform.gameObject.SetActive(true);
            var cc = record.transform.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            record.transform.position = p;
        }

        record.virtualPosition = record.transform.position;
        record.isMaterialized = true;
        SetOccupation(record.transform, record.occupation, record.hexIndex);
        if (record.occupation == Occupation.Patrol)
        {
            var duty = record.transform.GetComponent<WolfDuty>();
            if (duty != null) duty.BeginPatrol(record.hexIndex);
        }
    }

    public void SetOccupation(Transform t, Occupation job, int hex)
    {
        if (t == null) return;
        _job[t] = job;
        if (job == Occupation.Patrol)
            _patrolHex[t] = Mathf.Abs(hex) % OuterHexCount;
        else
            _patrolHex.Remove(t);
        BindOccupation(t, job, hex);
    }

    int GetRestingCount()
    {
        if (den != null) return Mathf.Max(0, den.restingCount);
        return Mathf.Max(0, _restingFallback);
    }

    void SetRestingCount(int n)
    {
        n = Mathf.Max(0, n);
        _restingFallback = n;
        if (den == null) den = FindObjectOfType<WolfDenPoint>();
        if (den != null) den.restingCount = n;
    }

    bool IsRestingBody(Transform t)
    {
        if (t == null) return false;
        for (int i = 0; i < _restingPool.Count; i++)
            if (_restingPool[i] == t) return true;
        return false;
    }

    bool RemoveRestingBody(Transform t)
    {
        if (t == null) return false;
        for (int i = _restingPool.Count - 1; i >= 0; i--)
        {
            if (_restingPool[i] != t) continue;
            _restingPool.RemoveAt(i);
            return true;
        }
        return false;
    }

    void CollapseDistantResting(LocationStream stream)
    {
        for (int i = _virtualWolves.Count - 1; i >= 0; i--)
        {
            var record = _virtualWolves[i];
            if (record == null) continue;
            if (record.occupation != Occupation.Free && record.occupation != Occupation.Retinue)
                continue;
            if (record.transform != null && IsAlphaTransform(record.transform))
                continue;
            if (record.isMaterialized && record.transform != null)
                record.virtualPosition = record.transform.position;
            if (HexRing(record.virtualPosition, stream) < 3) continue;
            CollapseIntoDen(record);
        }
    }

    void CollapseIntoDen(VirtualWolf record)
    {
        if (record.transform != null)
        {
            if (record.transform.gameObject.activeSelf)
                record.transform.gameObject.SetActive(false);
            if (!IsRestingBody(record.transform))
                _restingPool.Add(record.transform);
            _job.Remove(record.transform);
            _patrolHex.Remove(record.transform);
        }
        _virtualWolves.Remove(record);
        SetRestingCount(GetRestingCount() + 1);
    }

    void ExpandRestingNearDen(LocationStream stream)
    {
        Vector3 denPos = DenPoint();
        if (HexRing(denPos, stream) >= 3) return;
        int need = GetRestingCount();
        for (int n = 0; n < need; n++)
        {
            if (!MaterializeOneResting(stream, denPos))
                break;
        }
    }

    bool MaterializeOneResting(LocationStream stream, Vector3 denPos)
    {
        Vector3 p = denPos + Random.insideUnitSphere * 8f;
        p.y = denPos.y;
        if (stream != null && stream.HasBuiltChunk(p))
            p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;

        Transform t = null;
        if (_restingPool.Count > 0)
        {
            t = _restingPool[_restingPool.Count - 1];
            _restingPool.RemoveAt(_restingPool.Count - 1);
            if (t == null) return true;
            t.gameObject.SetActive(true);
            var cc = t.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            t.position = p;
        }
        else if (wolfPrefab != null)
        {
            _skipVirtualRegister = true;
            var go = Instantiate(wolfPrefab, p, Quaternion.identity);
            _skipVirtualRegister = false;
            var cc = go.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            if (go.GetComponent<WolfDuty>() == null)
                go.AddComponent<WolfDuty>();
            t = go.transform;
        }
        else
            return false;

        var record = EnsureVirtual(t);
        record.occupation = Occupation.Free;
        record.hexIndex = 0;
        record.pointIndex = 0;
        record.virtualPosition = p;
        record.transform = t;
        record.isMaterialized = true;
        record.mode = ModeForRing(HexRing(p, stream));
        SetOccupation(t, Occupation.Free, 0);
        var duty = t.GetComponent<WolfDuty>();
        if (duty == null) duty = t.gameObject.AddComponent<WolfDuty>();
        duty.SetLive(record.mode == PresenceMode.Live);
        SetRestingCount(GetRestingCount() - 1);
        return true;
    }
""",
    "ApplyPresenceMode materialize",
)

text = must_replace(
    text,
    """            if (record == null || record.occupation != Occupation.Patrol) continue;
            record.pointIndex = NextPatrolPoint(record.pointIndex);
            Vector3 p = PatrolPoint(record.hexIndex, record.pointIndex);
            if (record.isMaterialized && record.transform != null)
                p.y = record.transform.position.y;
            else
                p.y = record.virtualPosition.y;
            record.virtualPosition = p;
""",
    """            if (record == null || record.occupation != Occupation.Patrol) continue;
            int prevPoint = record.pointIndex;
            record.pointIndex = NextPatrolPoint(record.pointIndex);
            bool finishedLoop = record.pointIndex == 0 && prevPoint != 0;
            if (finishedLoop && Random.value < virtualHexHopChance)
            {
                int dir = Random.value < 0.5f ? -1 : 1;
                record.hexIndex = NeighborHex(record.hexIndex, dir);
                record.pointIndex = 0;
                if (record.transform != null)
                    _patrolHex[record.transform] = record.hexIndex;
            }
            Vector3 p = PatrolPoint(record.hexIndex, record.pointIndex);
            if (record.isMaterialized && record.transform != null)
                p.y = record.transform.position.y;
            else
                p.y = record.virtualPosition.y;
            record.virtualPosition = p;
""",
    "AdvanceVirtual hex hop",
)

save(pack_path, text, bom)

den, dbom = load(den_path)
old_den = "    public int seed = 0;\n"
new_den = """    public int seed = 0;

    [Tooltip("Сколько отдыхающих волков схлопнуто в логово, пока игрок далеко.")]
    public int restingCount;
"""
if den.count(old_den) != 1:
    old_den_cr = "    public int seed = 0;\r\n"
    new_den_cr = "    public int seed = 0;\r\n\r\n    [Tooltip(\"Сколько отдыхающих волков схлопнуто в логово, пока игрок далеко.\")]\r\n    public int restingCount;\r\n"
    if den.count(old_den_cr) == 1:
        den = den.replace(old_den_cr, new_den_cr, 1)
    else:
        raise SystemExit(f"WolfDenPoint seed field: {den.count(old_den)} / crlf {den.count(old_den_cr)}")
else:
    den = den.replace(old_den, new_den, 1)
save(den_path, den, dbom)
print("patched ok")
