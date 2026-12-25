using UnityEngine;

/// <summary>
/// Горение от плевка. Тикает урон раз в 0.5 с. Повторное попадание обновляет время.
/// </summary>
public class GhostBurn : MonoBehaviour
{
    float _dps;
    float _until;
    float _nextTick;

    public static void Apply(Transform target, float dps, float duration)
    {
        if (target == null || dps <= 0f || duration <= 0f) return;
        Transform host = target;
        var dmg = target.GetComponentInParent<IDamageable>();
        if (dmg is Component c && c != null) host = c.transform;

        var burn = host.GetComponent<GhostBurn>();
        if (burn == null) burn = host.gameObject.AddComponent<GhostBurn>();
        burn._dps = Mathf.Max(burn._dps, dps);
        burn._until = Mathf.Max(burn._until, Time.time + duration);
        if (burn._nextTick <= 0f) burn._nextTick = Time.time + 0.5f;
    }

    void Update()
    {
        if (Time.time >= _until)
        {
            Destroy(this);
            return;
        }
        if (Time.time < _nextTick) return;
        _nextTick = Time.time + 0.5f;

        var dmg = GetComponent<IDamageable>();
        if (dmg != null)
            dmg.TakeDamage(_dps * 0.5f, transform.position);
    }
}
