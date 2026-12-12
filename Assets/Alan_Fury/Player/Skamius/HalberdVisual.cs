using UnityEngine;

/// <summary>
/// Процедурная модель алебарды для Скамиуса (пока нет своего меша).
/// Строит древко + топор + пику + крюк из примитивов, прячет модель меча и (если щита нет) модель щита.
/// В бою (IsArmed) алебарда в правой руке и смотрит по линии клинка HumanoidCombat.BladeLineDir;
/// убрана — висит наискосок за спиной. Коллайдеров нет — только картинка, урон считает WeaponHitbox.
/// SkamiusBrain добавляет компонент сам, если в руке WeaponData типа Halberd.
/// </summary>
[DisallowMultipleComponent]
public class HalberdVisual : MonoBehaviour
{
    [Header("Ссылки (пусто = найти на объекте)")]
    public HumanoidCombat combat;
    public PlayerLoadout loadout;
    public WeaponVisual weaponVisual;
    public Animator animator;

    [Header("Что прятать")]
    [Tooltip("Спрятать модель меча из WeaponVisual (combatSword / sheathedSword).")]
    public bool hideSwordModel = true;
    [Tooltip("Если в PlayerLoadout нет щита — спрятать модель щита из WeaponVisual.")]
    public bool hideShieldIfNoShield = true;

    [Header("Размеры (м)")]
    public float poleLength = 2.4f;
    [Tooltip("Хват: расстояние от пятки древка до кисти.")]
    public float gripFromButt = 0.75f;
    public float poleThickness = 0.05f;

    [Header("Поза")]
    [Tooltip("Наклон острия вверх в боевой стойке (градусы).")]
    public float drawnPitch = 16f;
    [Tooltip("Плавность поворота в руке (0 = мгновенно).")]
    public float drawnFollowSharpness = 30f;
    [Tooltip("Смещение центра древка за спиной (локально к телу: x вправо, y вверх, z вперёд).")]
    public Vector3 backOffset = new Vector3(0f, 0.1f, -0.24f);
    [Tooltip("Наклон за спиной (градусы от вертикали).")]
    public float backTilt = 28f;

    [Header("Цвета")]
    public Color shaftColor = new Color(0.30f, 0.19f, 0.10f, 1f);
    public Color steelColor = new Color(0.66f, 0.68f, 0.72f, 1f);

    Transform _root;
    Transform _hand;
    Transform _chest;
    Quaternion _drawnRot = Quaternion.identity;
    bool _drawnRotInit;

    public Transform Model => _root;

    void Awake()
    {
        if (combat == null) combat = GetComponent<HumanoidCombat>();
        if (loadout == null) loadout = GetComponent<PlayerLoadout>();
        if (weaponVisual == null) weaponVisual = GetComponentInChildren<WeaponVisual>(true);
        if (animator == null) animator = GetComponentInChildren<Animator>();
    }

    void Start()
    {
        ResolveBones();
        TakeOverVisuals();
        Build();
        LateUpdate();
    }

    void OnDisable()
    {
        if (_root != null) _root.gameObject.SetActive(false);
    }

    void OnEnable()
    {
        if (_root != null) _root.gameObject.SetActive(true);
    }

    void ResolveBones()
    {
        if (animator != null && animator.isHuman)
        {
            _hand = animator.GetBoneTransform(HumanBodyBones.RightHand);
            _chest = animator.GetBoneTransform(HumanBodyBones.UpperChest);
            if (_chest == null) _chest = animator.GetBoneTransform(HumanBodyBones.Chest);
            if (_chest == null) _chest = animator.GetBoneTransform(HumanBodyBones.Spine);
        }
    }

    // Меч / щит из WeaponVisual больше не переключаются — их место заняла алебарда.
    void TakeOverVisuals()
    {
        if (weaponVisual == null) return;
        if (hideSwordModel)
        {
            if (weaponVisual.combatSword != null) weaponVisual.combatSword.SetActive(false);
            if (weaponVisual.sheathedSword != null) weaponVisual.sheathedSword.SetActive(false);
            weaponVisual.combatSword = null;
            weaponVisual.sheathedSword = null;
        }
        bool noShield = loadout == null || loadout.leftHandWeapon == null
            || loadout.leftHandWeapon.type != WeaponData.WeaponType.Shield;
        if (hideShieldIfNoShield && noShield)
        {
            if (weaponVisual.combatShield != null) weaponVisual.combatShield.SetActive(false);
            if (weaponVisual.sheathedShield != null) weaponVisual.sheathedShield.SetActive(false);
            weaponVisual.combatShield = null;
            weaponVisual.sheathedShield = null;
        }
    }

    void Build()
    {
        if (_root != null) return;
        var go = new GameObject("Halberd (procedural)");
        _root = go.transform;
        _root.SetParent(transform, false);

        Material wood = MakeMat(shaftColor, 0.15f);
        Material steel = MakeMat(steelColor, 0.75f);
        float L = Mathf.Max(0.5f, poleLength);
        float t = Mathf.Max(0.01f, poleThickness);

        // Ось модели: +Y — от пятки к острию, +Z — лезвие топора.
        Part(PrimitiveType.Cylinder, "Shaft", new Vector3(0f, L * 0.5f, 0f), new Vector3(t, L * 0.5f, t), Quaternion.identity, wood);
        Part(PrimitiveType.Cube, "AxeBlade", new Vector3(0f, L - 0.30f, 0.17f), new Vector3(0.025f, 0.36f, 0.30f), Quaternion.identity, steel);
        Part(PrimitiveType.Cube, "AxeEdge", new Vector3(0f, L - 0.30f, 0.33f), new Vector3(0.02f, 0.46f, 0.06f), Quaternion.identity, steel);
        Part(PrimitiveType.Cube, "Spike", new Vector3(0f, L + 0.16f, 0f), new Vector3(0.05f, 0.34f, 0.05f), Quaternion.Euler(0f, 45f, 0f), steel);
        Part(PrimitiveType.Cube, "Hook", new Vector3(0f, L - 0.26f, -0.11f), new Vector3(0.025f, 0.08f, 0.18f), Quaternion.Euler(-25f, 0f, 0f), steel);
        Part(PrimitiveType.Cube, "Socket", new Vector3(0f, L - 0.30f, 0f), new Vector3(t * 1.6f, 0.42f, t * 1.6f), Quaternion.identity, steel);
        Part(PrimitiveType.Cube, "ButtCap", new Vector3(0f, 0.04f, 0f), new Vector3(t * 1.4f, 0.08f, t * 1.4f), Quaternion.identity, steel);
    }

    void Part(PrimitiveType type, string name, Vector3 pos, Vector3 scale, Quaternion rot, Material mat)
    {
        var p = GameObject.CreatePrimitive(type);
        p.name = name;
        var col = p.GetComponent<Collider>();
        if (col != null) Destroy(col);
        p.transform.SetParent(_root, false);
        p.transform.localPosition = pos;
        p.transform.localRotation = rot;
        p.transform.localScale = scale;
        var r = p.GetComponent<MeshRenderer>();
        if (r != null && mat != null) r.sharedMaterial = mat;
    }

    static Material MakeMat(Color c, float metallic)
    {
        var sh = Shader.Find("Universal Render Pipeline/Lit");
        if (sh == null) sh = Shader.Find("Standard");
        if (sh == null) sh = Shader.Find("Universal Render Pipeline/Unlit");
        if (sh == null) return null;
        var m = new Material(sh);
        m.color = c;
        if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", c);
        if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", metallic);
        if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", metallic * 0.6f);
        return m;
    }

    void LateUpdate()
    {
        if (_root == null) return;
        bool drawn = combat != null ? combat.IsArmed : true;
        float L = Mathf.Max(0.5f, poleLength);

        if (drawn)
        {
            Vector3 flat = combat != null ? combat.BladeLineDir : transform.forward;
            flat.y = 0f;
            if (flat.sqrMagnitude < 0.0001f) flat = transform.forward;
            flat.Normalize();
            Vector3 side = Vector3.Cross(Vector3.up, flat);
            Vector3 tipDir = Quaternion.AngleAxis(-drawnPitch, side) * flat;
            Quaternion want = Quaternion.LookRotation(tipDir, Vector3.up) * Quaternion.Euler(90f, 0f, 0f);
            if (!_drawnRotInit || drawnFollowSharpness <= 0f) { _drawnRot = want; _drawnRotInit = true; }
            else _drawnRot = Quaternion.Slerp(_drawnRot, want, 1f - Mathf.Exp(-drawnFollowSharpness * Time.deltaTime));

            Vector3 grip = _hand != null
                ? _hand.position
                : transform.position + Vector3.up * 1.1f + transform.right * 0.25f + transform.forward * 0.3f;
            Vector3 axis = _drawnRot * Vector3.up;
            _root.SetPositionAndRotation(grip - axis * gripFromButt, _drawnRot);
        }
        else
        {
            _drawnRotInit = false;
            Vector3 center = (_chest != null ? _chest.position : transform.position + Vector3.up * 1.3f)
                + transform.rotation * backOffset;
            Vector3 dir = Quaternion.AngleAxis(backTilt, transform.forward) * Vector3.up;
            Quaternion rot = Quaternion.LookRotation(dir, transform.forward) * Quaternion.Euler(90f, 0f, 0f);
            _root.SetPositionAndRotation(center - dir * (L * 0.5f), rot);
        }
    }

    void OnDestroy()
    {
        if (_root != null) Destroy(_root.gameObject);
    }
}
