# -*- coding: utf-8 -*-
from pathlib import Path
import sys

pack_path = Path(r"C:\Users\XPC\Alan Fury\Assets\Alan_Fury\VRAGI\Fury\Pack\WerewolfPackManager.cs")
stream_path = Path(r"C:\Users\XPC\Alan Fury\Assets\Alan_Fury\Map\LocationStream.cs")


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

old_occ = "    public enum Occupation { Free, Patrol, Hunter, Retinue }\n"
new_occ = """    public enum Occupation { Free, Patrol, Hunter, Retinue }

    public enum PresenceMode { Live, Abstract, Virtual }

    /// <summary>Волк как данные: может жить без GameObject и идти по точкам патруля.</summary>
    [System.Serializable]
    public class VirtualWolf
    {
        public int id;
        public Occupation occupation;
        public int hexIndex;
        public int pointIndex;
        public Vector3 virtualPosition;
        public int status;
        public bool isMaterialized;
        public Transform transform;
        public PresenceMode mode;
    }
"""
text = must_replace(text, old_occ, new_occ, "VirtualWolf type")

old_pres = """    [Tooltip("Как часто граница зоны пересчитывается (сек). Между проверками круг не двигается.")]
    public float presenceInterval = 6f;
"""
new_pres = """    [Tooltip("Как часто граница зоны пересчитывается (сек). Между проверками круг не двигается.")]
    public float presenceInterval = 6f;
    [Tooltip("Как часто патрульные виртуальные волки сдвигаются по точкам маршрута (сек).")]
    public float virtualAdvanceInterval = 2f;
"""
text = must_replace(text, old_pres, new_pres, "virtualAdvanceInterval")

old_fields = """    private readonly System.Collections.Generic.Dictionary<Transform, Occupation> _job = new System.Collections.Generic.Dictionary<Transform, Occupation>();
    private readonly System.Collections.Generic.Dictionary<Transform, int> _patrolHex = new System.Collections.Generic.Dictionary<Transform, int>();
"""
new_fields = """    private readonly System.Collections.Generic.Dictionary<Transform, Occupation> _job = new System.Collections.Generic.Dictionary<Transform, Occupation>();
    private readonly System.Collections.Generic.Dictionary<Transform, int> _patrolHex = new System.Collections.Generic.Dictionary<Transform, int>();
    private readonly List<VirtualWolf> _virtualWolves = new List<VirtualWolf>();
    private int _nextVirtualId;
    private float _nextVirtualAdvance;
"""
text = must_replace(text, old_fields, new_fields, "virtual fields")

old_reg = """        if (wolf != null && !_wolves.Contains(wolf)) _wolves.Add(wolf);
        if (wolf != null && wolf.Transform != null && wolf.Transform.GetComponent<WolfDuty>() == null)
            wolf.Transform.gameObject.AddComponent<WolfDuty>();
    }
"""
new_reg = """        if (wolf != null && !_wolves.Contains(wolf)) _wolves.Add(wolf);
        if (wolf != null && wolf.Transform != null && wolf.Transform.GetComponent<WolfDuty>() == null)
            wolf.Transform.gameObject.AddComponent<WolfDuty>();
        if (wolf != null) EnsureVirtual(wolf.Transform);
    }
"""
text = must_replace(text, old_reg, new_reg, "Register")

old_unreg = """        int slot = _attackSlots.IndexOf(wolf);
        if (slot >= 0) _attackSlots[slot] = null;
    }
"""
new_unreg = """        int slot = _attackSlots.IndexOf(wolf);
        if (slot >= 0) _attackSlots[slot] = null;
        if (wolf != null) ForgetVirtual(wolf.Transform);
    }
"""
text = must_replace(text, old_unreg, new_unreg, "Unregister")

old_alpha = """        alphaTransform = go.transform;
        SyncRanks();
        if (go.GetComponent<WolfDuty>() == null)
            go.AddComponent<WolfDuty>();
        Debug.Log($"WerewolfPackManager: альфа появился в логове {pos}");
"""
new_alpha = """        alphaTransform = go.transform;
        SyncRanks();
        if (go.GetComponent<WolfDuty>() == null)
            go.AddComponent<WolfDuty>();
        EnsureVirtual(go.transform);
        Debug.Log($"WerewolfPackManager: альфа появился в логове {pos}");
"""
text = must_replace(text, old_alpha, new_alpha, "SpawnAlphaAt")

old_pack = """            // Волк сам зарегистрируется в Awake. Контроллер включится в зоне игрока.
        }

        _phase = PackPhase.Patrol;
"""
new_pack = """            // Волк сам зарегистрируется в Awake. Контроллер включится в зоне игрока.
        }

        SyncVirtualWolves();
        _phase = PackPhase.Patrol;
"""
text = must_replace(text, old_pack, new_pack, "SpawnPack sync")

old_upd = """        TickOccupation();
        TickPresence();
        TickAbstract();
"""
new_upd = """        TickOccupation();
        TickPresence();
        TickAbstract();
        TickVirtualAdvance();
"""
text = must_replace(text, old_upd, new_upd, "Update TickVirtualAdvance")

old_pres_fn = """    void TickPresence()
    {
        if (player == null) return;
        if (_zoneSet && Time.time < _nextPresence) return;
        _nextPresence = Time.time + presenceInterval;
        _zoneCenter = player.position;
        _zoneSet = true;
        var stream = FindObjectOfType<LocationStream>();

        ConsiderPresence(alphaTransform, stream);
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == null) continue;
            if (w.Transform == alphaTransform) continue;
            ConsiderPresence(w.Transform, stream);
        }
    }

    void ConsiderPresence(Transform t, LocationStream stream)
    {
        if (t == null) return;
        var duty = t.GetComponent<WolfDuty>();
        if (duty == null) duty = t.gameObject.AddComponent<WolfDuty>();
        bool inside = false;
        if (stream != null)
            inside = stream.IsTerrainPrinted(t.position, _zoneCenter) && stream.HasBuiltChunk(t.position);
        else
            inside = (t.position - _zoneCenter).sqrMagnitude <= presenceRadius * presenceRadius;
        if (duty.live != inside) duty.SetLive(inside);
    }
"""
new_pres_fn = """    void TickPresence()
    {
        if (player == null) return;
        if (_zoneSet && Time.time < _nextPresence) return;
        _nextPresence = Time.time + presenceInterval;
        _zoneCenter = player.position;
        _zoneSet = true;
        SyncVirtualWolves();
        var stream = FindObjectOfType<LocationStream>();
        for (int i = 0; i < _virtualWolves.Count; i++)
            ApplyPresenceMode(_virtualWolves[i], stream);
    }
"""
text = must_replace(text, old_pres_fn, new_pres_fn, "TickPresence")

old_adv1 = """    void AdvanceOne(Transform t)
    {
        if (t == null) return;
        var duty = t.GetComponent<WolfDuty>();
        if (duty == null || duty.live) return;
        duty.AdvanceAbstract();
    }
"""
new_adv1 = """    void AdvanceOne(Transform t)
    {
        if (t == null) return;
        var record = FindVirtual(t);
        if (record != null && record.mode == PresenceMode.Virtual) return;
        var duty = t.GetComponent<WolfDuty>();
        if (duty == null || duty.live) return;
        duty.AdvanceAbstract();
        if (record != null)
            record.virtualPosition = t.position;
    }
"""
text = must_replace(text, old_adv1, new_adv1, "AdvanceOne")

old_ret = """            if (IsAlphaTransform(t)) continue;
            if (_job.ContainsKey(t)) continue;
            _job[t] = Occupation.Retinue;
            retinueHave++;
"""
new_ret = """            if (IsAlphaTransform(t)) continue;
            if (_job.ContainsKey(t)) continue;
            _job[t] = Occupation.Retinue;
            BindOccupation(t, Occupation.Retinue, 0);
            retinueHave++;
"""
text = must_replace(text, old_ret, new_ret, "AssignOccupations retinue")

old_pat = """            if (!PlaceOnPatrol(t, patrolHave)) continue;
            _job[t] = Occupation.Patrol;
            _patrolHex[t] = patrolHave;
            patrolHave++;
"""
new_pat = """            if (!PlaceOnPatrol(t, patrolHave)) continue;
            _job[t] = Occupation.Patrol;
            _patrolHex[t] = patrolHave;
            BindOccupation(t, Occupation.Patrol, patrolHave);
            patrolHave++;
"""
text = must_replace(text, old_pat, new_pat, "AssignOccupations patrol")

old_hunt = """            if (_job.ContainsKey(t)) continue;
            _job[t] = Occupation.Hunter;
        }
    }
"""
new_hunt = """            if (_job.ContainsKey(t)) continue;
            _job[t] = Occupation.Hunter;
            BindOccupation(t, Occupation.Hunter, 0);
        }
    }
"""
text = must_replace(text, old_hunt, new_hunt, "AssignOccupations hunter")

old_place = """    bool PlaceOnPatrol(Transform t, int slot)
    {
        if (t == null) return false;
        int hex = slot % OuterHexCount;
        var p = PatrolPoint(hex, 0);
        var stream = FindObjectOfType<LocationStream>();
        if (stream != null)
        {
            if (!stream.HasBuiltChunk(p))
                return false;
            p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;
        }
        else
        {
            Debug.LogWarning("WerewolfPackManager: нет LocationStream, патрульная точка без высоты земли.");
            p.y = t.position.y;
        }
        var cc = t.GetComponent<CharacterController>();
        if (cc != null) cc.enabled = false;
        t.position = p;
        var duty = t.GetComponent<WolfDuty>();
        if (duty != null) duty.BeginPatrol(hex);
        return true;
    }
"""
new_place = """    bool PlaceOnPatrol(Transform t, int slot)
    {
        if (t == null) return false;
        int hex = slot % OuterHexCount;
        var p = PatrolPoint(hex, 0);
        var stream = FindObjectOfType<LocationStream>();
        bool chunkReady = stream == null || stream.HasBuiltChunk(p);
        if (stream != null && chunkReady)
            p.y = stream.HeightAtWorld(p.x, p.z) + 1.2f;
        else if (stream == null)
        {
            Debug.LogWarning("WerewolfPackManager: нет LocationStream, патрульная точка без высоты земли.");
            p.y = t.position.y;
        }

        var record = EnsureVirtual(t);
        record.occupation = Occupation.Patrol;
        record.hexIndex = hex;
        record.pointIndex = 0;
        record.virtualPosition = p;
        record.transform = t;

        if (chunkReady)
        {
            var cc = t.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            if (t.gameObject.activeInHierarchy)
                t.position = p;
            record.isMaterialized = t.gameObject.activeInHierarchy;
            record.virtualPosition = p;
        }

        var duty = t.GetComponent<WolfDuty>();
        if (duty != null) duty.BeginPatrol(hex);
        return true;
    }

    void SyncVirtualWolves()
    {
        if (alphaTransform != null)
            EnsureVirtual(alphaTransform);
        for (int i = 0; i < _wolves.Count; i++)
        {
            var w = _wolves[i];
            if (w == null || w.Transform == null) continue;
            EnsureVirtual(w.Transform);
        }
    }

    VirtualWolf EnsureVirtual(Transform t)
    {
        if (t == null) return null;
        var existing = FindVirtual(t);
        if (existing != null) return existing;
        var record = new VirtualWolf
        {
            id = ++_nextVirtualId,
            occupation = Occupation.Free,
            hexIndex = 0,
            pointIndex = 0,
            virtualPosition = t.position,
            status = 0,
            isMaterialized = t.gameObject.activeInHierarchy,
            transform = t,
            mode = PresenceMode.Live
        };
        if (_job.TryGetValue(t, out var job))
            record.occupation = job;
        if (_patrolHex.TryGetValue(t, out var hex))
            record.hexIndex = hex;
        _virtualWolves.Add(record);
        return record;
    }

    VirtualWolf FindVirtual(Transform t)
    {
        if (t == null) return null;
        for (int i = 0; i < _virtualWolves.Count; i++)
        {
            var record = _virtualWolves[i];
            if (record != null && record.transform == t)
                return record;
        }
        return null;
    }

    void ForgetVirtual(Transform t)
    {
        if (t == null) return;
        for (int i = _virtualWolves.Count - 1; i >= 0; i--)
        {
            if (_virtualWolves[i] != null && _virtualWolves[i].transform == t)
                _virtualWolves.RemoveAt(i);
        }
    }

    void BindOccupation(Transform t, Occupation job, int hex)
    {
        var record = EnsureVirtual(t);
        if (record == null) return;
        record.occupation = job;
        if (job == Occupation.Patrol)
            record.hexIndex = hex % OuterHexCount;
    }

    int HexRing(Vector3 world, LocationStream stream)
    {
        if (stream == null)
        {
            float d = Vector3.Distance(world, _zoneCenter);
            if (d <= presenceRadius) return 0;
            if (d <= presenceRadius * 2f) return 2;
            return 3;
        }
        Vector2Int hex = stream.WorldToHex(world);
        int dq = hex.x - stream.CurrentHexQ;
        int dr = hex.y - stream.CurrentHexR;
        return (Mathf.Abs(dq) + Mathf.Abs(dr) + Mathf.Abs(dq + dr)) / 2;
    }

    static PresenceMode ModeForRing(int ring)
    {
        if (ring <= 1) return PresenceMode.Live;
        if (ring == 2) return PresenceMode.Abstract;
        return PresenceMode.Virtual;
    }

    void ApplyPresenceMode(VirtualWolf record, LocationStream stream)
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

    void TickVirtualAdvance()
    {
        if (Time.time < _nextVirtualAdvance) return;
        _nextVirtualAdvance = Time.time + Mathf.Max(0.2f, virtualAdvanceInterval);
        AdvanceVirtual();
    }

    public void AdvanceVirtual()
    {
        for (int i = 0; i < _virtualWolves.Count; i++)
        {
            var record = _virtualWolves[i];
            if (record == null || record.occupation != Occupation.Patrol) continue;
            record.pointIndex = NextPatrolPoint(record.pointIndex);
            Vector3 p = PatrolPoint(record.hexIndex, record.pointIndex);
            if (record.isMaterialized && record.transform != null)
                p.y = record.transform.position.y;
            else
                p.y = record.virtualPosition.y;
            record.virtualPosition = p;
        }
    }
"""
text = must_replace(text, old_place, new_place, "PlaceOnPatrol+virtual helpers")

old_report = """    public void ReportHex(int hexIndex, int status, Vector3 pos)
    {
        if (hexIndex < 0 || hexIndex >= OuterHexCount) return;
        _intel[hexIndex].status = status;
        _intel[hexIndex].pos = pos;
        _intel[hexIndex].time = Time.time;
    }
"""
new_report = """    public void ReportHex(int hexIndex, int status, Vector3 pos)
    {
        if (hexIndex < 0 || hexIndex >= OuterHexCount) return;
        _intel[hexIndex].status = status;
        _intel[hexIndex].pos = pos;
        _intel[hexIndex].time = Time.time;
        for (int i = 0; i < _virtualWolves.Count; i++)
        {
            var record = _virtualWolves[i];
            if (record != null && record.occupation == Occupation.Patrol && record.hexIndex == hexIndex)
                record.status = status;
        }
    }
"""
text = must_replace(text, old_report, new_report, "ReportHex status sync")

save(pack_path, text, bom)

st, sbom = load(stream_path)
st = must_replace(
    st,
    "    Vector2Int WorldToHex(Vector3 world)\n",
    "    public Vector2Int WorldToHex(Vector3 world)\n",
    "WorldToHex public",
)
save(stream_path, st, sbom)
print("patched ok")
print(f"pack bom={bom} lines={text.count(chr(10))+1}")
print(f"stream bom={sbom}")
