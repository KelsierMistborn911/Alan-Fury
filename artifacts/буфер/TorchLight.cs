using UnityEngine;

/// <summary>
/// Живой свет факела: два слоя PerlinNoise по яркости, отдельный шум по радиусу,
/// мелкое дрожание позиции (тени «гуляют»), пульс пламени. Создаётся TorchHand.
/// </summary>
[DisallowMultipleComponent]
[RequireComponent(typeof(Light))]
public class TorchLight : MonoBehaviour
{
    [Header("Свет")]
    public Color color = new Color(1f, 0.6f, 0.25f);
    public float baseIntensity = 80f;
    public float baseRange = 250f;
    public LightShadows shadows = LightShadows.None;

    [Header("Дрожание")]
    [Tooltip("Размах яркости, доля от baseIntensity.")]
    [Range(0f, 1f)] public float intensityFlicker = 0.3f;
    [Tooltip("Размах радиуса, доля от baseRange.")]
    [Range(0f, 0.5f)] public float rangeFlicker = 0.08f;
    [Tooltip("Медленное «дыхание» огня, Гц.")]
    public float slowSpeed = 1.6f;
    [Tooltip("Быстрая дрожь, Гц.")]
    public float fastSpeed = 9f;
    [Range(0f, 1f)] public float fastWeight = 0.35f;
    [Tooltip("Смещение источника, м.")]
    public float jitter = 0.03f;
    public float jitterSpeed = 6f;
    [Tooltip("Разгорание после взятия в руку, с.")]
    public float igniteTime = 0.3f;

    [Header("Пламя")]
    public Transform flame;
    public Material flameMaterial;
    [ColorUsage(false, true)]
    public Color flameEmission = new Color(1f, 0.55f, 0.2f);
    public float flameEmissionMult = 3f;

    /// <summary>Текущий шум −1..1.</summary>
    public float Noise { get; private set; }

    static readonly int EmissionId = Shader.PropertyToID("_EmissionColor");

    Light _light;
    Vector3 _basePos;
    Vector3 _flameScale = Vector3.one;
    float _seed;
    float _ignite;

    void Awake()
    {
        _light = GetComponent<Light>();
        _light.type = LightType.Point;
        _light.color = color;
        _light.shadows = shadows;
        _light.range = baseRange;
        _light.intensity = 0f;
        _basePos = transform.localPosition;
        _seed = Random.value * 1000f;
    }

    public void SetFlame(Transform flameTransform, Material material)
    {
        flame = flameTransform;
        flameMaterial = material;
        if (flame != null) _flameScale = flame.localScale;
    }

    void OnEnable()
    {
        _ignite = 0f;
        if (_light != null) _light.enabled = true;
    }

    void OnDisable()
    {
        if (_light != null) _light.enabled = false;
        transform.localPosition = _basePos;
    }

    void Update()
    {
        float t = Time.time;
        _ignite = igniteTime > 0f
            ? Mathf.MoveTowards(_ignite, 1f, Time.deltaTime / igniteTime)
            : 1f;

        float slow = Signed(0f, t * slowSpeed);
        float fast = Signed(17.3f, t * fastSpeed);
        float n = Mathf.Lerp(slow, fast, fastWeight);
        Noise = n;
        float rn = Signed(41.7f, t * slowSpeed * 1.3f);

        _light.color = color;
        _light.shadows = shadows;
        _light.intensity = Mathf.Max(0f, baseIntensity * (1f + n * intensityFlicker)) * _ignite;
        _light.range = Mathf.Max(0.1f, baseRange * (1f + rn * rangeFlicker)) * Mathf.Lerp(0.6f, 1f, _ignite);

        if (jitter > 0f)
        {
            float jt = t * jitterSpeed;
            var j = new Vector3(Signed(53.1f, jt), Signed(71.9f, jt) * 0.6f, Signed(97.3f, jt));
            transform.localPosition = _basePos + j * jitter;
        }

        if (flame != null)
        {
            float k = Mathf.Lerp(0.3f, 1f, _ignite);
            float wide = 1f - n * 0.05f;
            flame.localScale = new Vector3(
                _flameScale.x * wide * k,
                _flameScale.y * (1f + n * 0.18f) * k,
                _flameScale.z * wide * k);
        }

        if (flameMaterial != null)
        {
            float e = flameEmissionMult * Mathf.Max(0.2f, 1f + n * intensityFlicker) * _ignite;
            flameMaterial.SetColor(EmissionId, flameEmission * e);
        }
    }

    float Signed(float offset, float time)
    {
        return Mathf.PerlinNoise(_seed + offset, time) * 2f - 1f;
    }
}
