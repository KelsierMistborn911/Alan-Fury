using UnityEngine;

/// <summary>
/// Липкий плевок призрака. Урон + замедление + горение.
/// Не бьёт хозяина. Самоуничтожается по времени или по попаданию.
/// </summary>
public class GhostSpit : MonoBehaviour
{
    float _damage;
    float _lifetime;
    float _slowMult;
    float _slowDur;
    float _burnDps;
    float _burnDur;
    Transform _owner;
    float _age;

    public static GhostSpit Fire(Vector3 origin, Vector3 dir, float speed, float damage,
                                 float lifetime, Transform owner,
                                 float slowMult, float slowDur, float burnDps, float burnDur)
    {
        var go = GameObject.CreatePrimitive(PrimitiveType.Capsule);
        go.name = "GhostSpit";
        go.transform.position = origin;
        go.transform.localScale = new Vector3(0.18f, 0.28f, 0.18f);
        if (dir.sqrMagnitude > 0.0001f)
            go.transform.rotation = Quaternion.LookRotation(dir.normalized, Vector3.up);

        var col = go.GetComponent<Collider>();
        col.isTrigger = true;

        var rb = go.GetComponent<Rigidbody>();
        if (rb == null) rb = go.AddComponent<Rigidbody>();
        rb.useGravity = false;
        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
        rb.velocity = dir.sqrMagnitude > 0.0001f ? dir.normalized * speed : Vector3.zero;

        var spit = go.AddComponent<GhostSpit>();
        spit._damage = damage;
        spit._lifetime = lifetime;
        spit._slowMult = slowMult;
        spit._slowDur = slowDur;
        spit._burnDps = burnDps;
        spit._burnDur = burnDur;
        spit._owner = owner;
        return spit;
    }

    void Update()
    {
        _age += Time.deltaTime;
        if (_age >= _lifetime) Destroy(gameObject);
    }

    void OnTriggerEnter(Collider other)
    {
        if (other == null) return;
        if (IsOwner(other.transform)) return;

        var dmg = other.GetComponentInParent<IDamageable>();
        if (dmg == null) return;

        dmg.TakeDamage(_damage, transform.position);

        var loco = other.GetComponentInParent<HumanoidLocomotion>();
        if (loco != null && _slowMult < 1f && _slowDur > 0f)
            loco.ApplySlow(_slowMult, _slowDur);

        if (_burnDps > 0f && _burnDur > 0f)
            GhostBurn.Apply(other.transform, _burnDps, _burnDur);

        Destroy(gameObject);
    }

    bool IsOwner(Transform t)
    {
        if (_owner == null || t == null) return false;
        return t == _owner || t.IsChildOf(_owner) || _owner.IsChildOf(t);
    }
}
