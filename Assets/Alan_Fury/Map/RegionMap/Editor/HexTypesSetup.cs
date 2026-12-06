#if UNITY_EDITOR
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Alan Fury → Create Hex Types.
/// Создаёт HexTypes.asset (в папке Resources — карта находит его сама, без ссылки в сцене)
/// и папку Prefabs с гексом каждого типа. На гексе HexContent со списками объектов.
/// Деревья — схематичные ёлки (ствол-цилиндр + крона из трёх конусов, меш сохраняется .asset).
/// Если HexTypes.asset нет, он создаётся сам один раз после загрузки редактора.
/// </summary>
[InitializeOnLoad]
public static class HexTypesSetup
{
    const string Root = "Assets/Alan_Fury/Map/HexTypes";
    public const string AssetPath = Root + "/Resources/HexTypes.asset";
    // Материал карты (hexMaterial в RegionMap.unity, шейдер ProPixelizer) — шаблон для материалов ёлок и домов.
    const string TemplateMatPath = "Assets/Alan_Fury/Materials/AKER/AKER1.mat";
    const string AutoKey = "AlanFury.HexTypes.AutoChecked";

    static HexTypesSetup()
    {
        EditorApplication.delayCall += AutoCreateIfMissing;
    }

    static void AutoCreateIfMissing()
    {
        if (SessionState.GetBool(AutoKey, false)) return;
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (EditorApplication.isCompiling || EditorApplication.isUpdating)
        {
            EditorApplication.delayCall += AutoCreateIfMissing;
            return;
        }
        SessionState.SetBool(AutoKey, true);
        if (AssetDatabase.LoadAssetAtPath<HexTypes>(AssetPath) != null) return;
        try
        {
            Build(false);
            Debug.Log("HexTypes: файла не было — создан автоматически: " + AssetPath);
        }
        catch (System.Exception e)
        {
            Debug.LogException(e);
        }
    }

    [MenuItem("Alan Fury/Create Hex Types")]
    public static void Create()
    {
        Build(true);
    }

    static void Build(bool interactive)
    {
        Ensure("Assets/Alan_Fury");
        Ensure("Assets/Alan_Fury/Map");
        Ensure(Root);
        Ensure(Root + "/Prefabs");
        Ensure(Root + "/Prefabs/Fir");
        Ensure(Root + "/Prefabs/Props");
        Ensure(Root + "/Materials");
        Ensure(Root + "/Resources");

        // Материалы — отдельными .mat (материалы «в памяти» в префаб не сохраняются).
        var trunkMat = MakeMat(Root + "/Materials/FirTrunk.mat", new Color(0.35f, 0.24f, 0.14f));
        var darkMat = MakeMat(Root + "/Materials/FirNeedlesDark.mat", new Color(0.12f, 0.26f, 0.14f));
        var forestMat = MakeMat(Root + "/Materials/FirNeedles.mat", new Color(0.18f, 0.36f, 0.17f));
        var groveMat = MakeMat(Root + "/Materials/FirNeedlesLight.mat", new Color(0.3f, 0.5f, 0.22f));
        var wallMat = MakeMat(Root + "/Materials/HouseWall.mat", new Color(0.72f, 0.58f, 0.4f));
        var roofMat = MakeMat(Root + "/Materials/HouseRoof.mat", new Color(0.45f, 0.22f, 0.16f));
        // Наполнение: кусты, камни, бурелом. Общие материалы с GPU Instancing, общие примитивные меши Unity.
        var bushMat = MakeMat(Root + "/Materials/Bush.mat", new Color(0.10f, 0.30f, 0.12f), true);
        var rockMat = MakeMat(Root + "/Materials/Rock.mat", new Color(0.46f, 0.47f, 0.50f), true);
        var logMat = MakeMat(Root + "/Materials/Windfall.mat", new Color(0.33f, 0.22f, 0.13f), true);

        // Крона ёлки: один меш на все ёлки, сохраняется .asset рядом с префабами.
        var crown = SaveMesh(Root + "/Prefabs/Fir/FirCrown.asset", FirCrownMesh());

        var firDark = MakeFir(Root + "/Prefabs/Fir/Fir_Dark.prefab", 0.8f, crown, darkMat, trunkMat);
        var firForest = MakeFir(Root + "/Prefabs/Fir/Fir_Forest.prefab", 0.68f, crown, forestMat, trunkMat);
        var firGrove = MakeFir(Root + "/Prefabs/Fir/Fir_Grove.prefab", 0.55f, crown, groveMat, trunkMat);
        var house = MakeHouse(Root + "/Prefabs/Settlement/House.prefab", wallMat, roofMat);
        // Один рендерер на объект. Ниже ёлок (0.55–0.8): куст ≈0.2, камень ≈0.1, бревно лежит.
        var bush = MakeProp(Root + "/Prefabs/Props/Bush.prefab", "Bush", PrimitiveType.Sphere,
            new Vector3(0.30f, 0.20f, 0.30f), new Vector3(0f, 0.07f, 0f), Vector3.zero, bushMat);
        var rockRound = MakeProp(Root + "/Prefabs/Props/Rock_Round.prefab", "Rock_Round", PrimitiveType.Sphere,
            new Vector3(0.17f, 0.11f, 0.15f), new Vector3(0f, 0.035f, 0f), Vector3.zero, rockMat);
        var rockBlock = MakeProp(Root + "/Prefabs/Props/Rock_Block.prefab", "Rock_Block", PrimitiveType.Cube,
            new Vector3(0.15f, 0.10f, 0.12f), new Vector3(0f, 0.04f, 0f), new Vector3(0f, 25f, 4f), rockMat);
        // Цилиндр Unity высотой 2: scale.y 0.17 → длина 0.34. Лежит на боку (поворот по Z), HexContent крутит по Y.
        var windfall = MakeProp(Root + "/Prefabs/Props/Windfall.prefab", "Windfall", PrimitiveType.Cylinder,
            new Vector3(0.055f, 0.17f, 0.055f), new Vector3(0f, 0.03f, 0f), new Vector3(0f, 0f, 90f), logMat);

        // Количество ёлок на гекс: чаща / тёмный лес ≈10, лес 4–6, роща 1–3.
        // Кусты 6–10 (чаща, темный лес, пуща), 2–4 (лес), 0–1 (роща). Камни: чаща/пуща 1–3, болото 2–4, лес и темный лес 0–1.
        // Бурелом 1–2: только чаща и темный лес. Новые слоты стоят ПОСЛЕ ёлок — раскладка ёлок (Random по сиду гекса) не меняется.
        // Поляна, храм, погост — без записи в типах → на гексе ничего. Болото: только камни, вид и высота гекса не меняются.
        // Разброс — до 0.68 радиуса гекса (семёрка малых призм), отступ от дороги и маркера — в RegionHexMap.
        var thicket = MakeHex("Thicket", "чаща", 0.12f, new[]
        {
            Place("ёлки", firDark, null, 9, 11, 0.85f, 1.15f, 0.04f, 0.68f),
            Place("кусты", bush, null, 6, 10, 0.8f, 1.25f, 0.04f, 0.7f),
            Place("камни", rockRound, null, 1, 2, 0.8f, 1.3f, 0.04f, 0.7f),
            Place("камни", rockBlock, null, 0, 1, 0.8f, 1.3f, 0.04f, 0.7f),
            Place("бурелом", windfall, null, 1, 2, 0.85f, 1.2f, 0.1f, 0.7f)
        });
        var darkForest = MakeHex("DarkForest", "темный лес", 0.12f, new[]
        {
            Place("ёлки", firDark, null, 9, 11, 0.85f, 1.15f, 0.04f, 0.68f),
            Place("кусты", bush, null, 6, 10, 0.8f, 1.25f, 0.04f, 0.7f),
            Place("бурелом", windfall, null, 1, 2, 0.85f, 1.2f, 0.1f, 0.7f),
            Place("камни", rockRound, null, 0, 1, 0.8f, 1.3f, 0.04f, 0.7f)
        });
        // Воющая пуща — единственный гекс «темного леса» (тип гекса = название места). Центр с маркером свободен.
        var howling = MakeHex("Howling", "Воющая пуща", 0.12f, new[]
        {
            Place("ёлки", firDark, null, 9, 11, 0.85f, 1.15f, 0.2f, 0.68f),
            Place("кусты", bush, null, 6, 10, 0.8f, 1.25f, 0.2f, 0.7f),
            Place("камни", rockRound, null, 1, 2, 0.8f, 1.3f, 0.2f, 0.7f),
            Place("камни", rockBlock, null, 0, 1, 0.8f, 1.3f, 0.2f, 0.7f)
        });
        var forest = MakeHex("Forest", "лес", 0.14f, new[]
        {
            Place("ёлки", firForest, null, 4, 6, 0.85f, 1.15f, 0.05f, 0.65f),
            Place("трава", null, null, 6, 12, 0.7f, 1.1f, 0f, 1f, flat: true),
            Place("кусты", bush, null, 2, 4, 0.8f, 1.25f, 0.05f, 0.68f),
            Place("камни", rockRound, null, 0, 1, 0.8f, 1.3f, 0.05f, 0.68f)
        });
        var grove = MakeHex("Grove", "роща", 0.18f, new[]
        {
            Place("ёлки", firGrove, null, 1, 3, 0.85f, 1.1f, 0.08f, 0.62f),
            Place("трава", null, null, 4, 8, 0.7f, 1f, 0f, 1f, flat: true),
            Place("кусты", bush, null, 0, 1, 0.8f, 1.2f, 0.08f, 0.65f)
        });
        var town = MakeHex("Settlement", "населенный пункт", 0.12f, new[]
        {
            Place("дома", house, null, 5, 7, 0.9f, 1.15f, 0.12f, 0.72f),
            Place("лужа", null, null, 1, 2, 0.8f, 1.2f, 0.15f, 0.8f, flat: true)
        });

        // Болото: раньше записи не было (на гексе только маркер). Теперь только камни; призмы и высоту рисует RegionHexMap как раньше.
        var swamp = MakeHex("Swamp", "болото", 0.14f, new[]
        {
            Place("камни", rockRound, null, 1, 2, 0.8f, 1.3f, 0.15f, 0.75f),
            Place("камни", rockBlock, null, 1, 2, 0.8f, 1.3f, 0.15f, 0.75f)
        });

        var asset = AssetDatabase.LoadAssetAtPath<HexTypes>(AssetPath);
        if (asset == null)
        {
            asset = ScriptableObject.CreateInstance<HexTypes>();
            AssetDatabase.CreateAsset(asset, AssetPath);
        }
        asset.types = new List<HexTypeEntry>
        {
            Entry("чаща", thicket),
            Entry("темный лес", darkForest),
            Entry("Воющая пуща", howling),
            Entry("лес", forest),
            Entry("роща", grove),
            Entry("населенный пункт", town),
            Entry("болото", swamp)
        };
        EditorUtility.SetDirty(asset);
        AssetDatabase.SaveAssets();
        AssetDatabase.Refresh();

        if (!interactive) return;

        // Только по команде меню: ссылка в открытой сцене (не обязательна — карта найдёт файл в Resources).
        var map = Object.FindObjectOfType<RegionHexMap>();
        if (map != null)
        {
            map.hexTypesAsset = asset;
            EditorUtility.SetDirty(map);
        }
        EditorUtility.FocusProjectWindow();
        Selection.activeObject = asset;
        Debug.Log("HexTypes: " + AssetPath + " + Prefabs/Fir, Props, Thicket, DarkForest, Howling, Forest, Grove, Settlement, Swamp");
    }

    static HexTypeEntry Entry(string kind, GameObject prefab)
    {
        // Призмы гекса рисует RegionHexMap (малые гексы), у префабов своей призмы нет.
        return new HexTypeEntry { kind = kind, hexPrefab = prefab, hideBase = false };
    }

    static HexPlace Place(string label, GameObject prefab, Sprite sprite,
        int min, int max, float minS, float maxS, float minR, float maxR, bool flat = true)
    {
        return new HexPlace
        {
            label = label,
            prefab = prefab,
            sprite = sprite,
            flat = flat,
            minCount = min,
            maxCount = max,
            minScale = minS,
            maxScale = maxS,
            minRadius = minR,
            maxRadius = maxR
        };
    }

    static GameObject MakeHex(string folder, string kind, float minSpacing, HexPlace[] places)
    {
        string dir = Root + "/Prefabs/" + folder;
        Ensure(dir);
        var root = new GameObject("Hex_" + folder);
        var content = root.AddComponent<HexContent>();
        content.kind = kind;
        content.minSpacing = minSpacing;
        content.places = new List<HexPlace>(places);

        string path = dir + "/Hex_" + folder + ".prefab";
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Простой объект на один рендерер: примитив Unity (общий меш), общий материал, без коллайдера.</summary>
    static GameObject MakeProp(string path, string name, PrimitiveType shape, Vector3 scale, Vector3 localPos, Vector3 euler, Material mat)
    {
        Ensure(Path.GetDirectoryName(path).Replace('\\', '/'));
        var root = new GameObject(name);
        var prim = GameObject.CreatePrimitive(shape);
        prim.name = "Mesh";
        prim.transform.SetParent(root.transform, false);
        prim.transform.localScale = scale;
        prim.transform.localPosition = localPos;
        prim.transform.localEulerAngles = euler;
        prim.GetComponent<MeshRenderer>().sharedMaterial = mat;
        Object.DestroyImmediate(prim.GetComponent<Collider>());
        var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Ёлка высотой height: ствол (цилиндр) + крона (меш из трёх конусов, высота 1 → масштаб).</summary>
    static GameObject MakeFir(string path, float height, Mesh crownMesh, Material needles, Material trunkMat)
    {
        Ensure(Path.GetDirectoryName(path).Replace('\\', '/'));
        var root = new GameObject("Fir");

        float trunkH = height * 0.22f;
        var trunk = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
        trunk.name = "Trunk";
        trunk.transform.SetParent(root.transform, false);
        // Цилиндр Unity высотой 2 → scale.y = половина высоты.
        trunk.transform.localScale = new Vector3(height * 0.09f, trunkH * 0.5f, height * 0.09f);
        trunk.transform.localPosition = new Vector3(0f, trunkH * 0.5f, 0f);
        trunk.GetComponent<MeshRenderer>().sharedMaterial = trunkMat;
        Object.DestroyImmediate(trunk.GetComponent<Collider>());

        float crownBase = trunkH * 0.6f;
        float crownH = height - crownBase;
        var crown = new GameObject("Crown");
        crown.transform.SetParent(root.transform, false);
        crown.transform.localPosition = new Vector3(0f, crownBase, 0f);
        crown.transform.localScale = Vector3.one * crownH;
        crown.AddComponent<MeshFilter>().sharedMesh = crownMesh;
        crown.AddComponent<MeshRenderer>().sharedMaterial = needles;

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Крона: три восьмигранных конуса друг над другом, высота 1, плоские грани (схематично).</summary>
    static Mesh FirCrownMesh()
    {
        const int sides = 8;
        // base y, apex y, radius
        float[,] tiers =
        {
            { 0.00f, 0.55f, 0.36f },
            { 0.28f, 0.80f, 0.28f },
            { 0.52f, 1.00f, 0.19f }
        };
        var verts = new List<Vector3>();
        var tris = new List<int>();
        for (int t = 0; t < tiers.GetLength(0); t++)
        {
            float by = tiers[t, 0], ay = tiers[t, 1], rad = tiers[t, 2];
            var apex = new Vector3(0f, ay, 0f);
            var center = new Vector3(0f, by, 0f);
            for (int i = 0; i < sides; i++)
            {
                float a0 = i * Mathf.PI * 2f / sides;
                float a1 = (i + 1) * Mathf.PI * 2f / sides;
                var p0 = new Vector3(Mathf.Cos(a0) * rad, by, Mathf.Sin(a0) * rad);
                var p1 = new Vector3(Mathf.Cos(a1) * rad, by, Mathf.Sin(a1) * rad);
                // Бок (наружу): apex, p1, p0
                int v = verts.Count;
                verts.Add(apex); verts.Add(p1); verts.Add(p0);
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
                // Низ яруса (вниз): center, p0, p1
                v = verts.Count;
                verts.Add(center); verts.Add(p0); verts.Add(p1);
                tris.Add(v); tris.Add(v + 1); tris.Add(v + 2);
            }
        }
        var mesh = new Mesh { name = "FirCrown" };
        mesh.SetVertices(verts);
        mesh.SetTriangles(tris, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        return mesh;
    }

    static Mesh SaveMesh(string path, Mesh mesh)
    {
        Ensure(Path.GetDirectoryName(path).Replace('\\', '/'));
        var existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
        if (existing != null)
        {
            existing.Clear();
            existing.name = mesh.name;
            existing.vertices = mesh.vertices;
            existing.triangles = mesh.triangles;
            existing.normals = mesh.normals;
            existing.RecalculateBounds();
            Object.DestroyImmediate(mesh);
            EditorUtility.SetDirty(existing);
            return existing;
        }
        AssetDatabase.CreateAsset(mesh, path);
        return mesh;
    }

    static GameObject MakeHouse(string path, Material wallMat, Material roofMat)
    {
        Ensure(Path.GetDirectoryName(path).Replace('\\', '/'));
        var root = new GameObject("House");
        var body = GameObject.CreatePrimitive(PrimitiveType.Cube);
        body.name = "Body";
        body.transform.SetParent(root.transform, false);
        body.transform.localScale = new Vector3(0.28f, 0.22f, 0.28f);
        body.transform.localPosition = new Vector3(0f, 0.11f, 0f);
        body.GetComponent<MeshRenderer>().sharedMaterial = wallMat;
        Object.DestroyImmediate(body.GetComponent<Collider>());

        var roof = GameObject.CreatePrimitive(PrimitiveType.Cube);
        roof.name = "Roof";
        roof.transform.SetParent(root.transform, false);
        roof.transform.localScale = new Vector3(0.34f, 0.1f, 0.34f);
        roof.transform.localPosition = new Vector3(0f, 0.27f, 0f);
        roof.GetComponent<MeshRenderer>().sharedMaterial = roofMat;
        Object.DestroyImmediate(roof.GetComponent<Collider>());

        var prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
        Object.DestroyImmediate(root);
        return prefab;
    }

    /// <summary>Материал-ассет: копия материала карты (ProPixelizer), иначе URP/Lit, иначе Standard.</summary>
    static Material MakeMat(string path, Color color, bool instancing = false)
    {
        var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
        bool isNew = mat == null;
        if (isNew)
        {
            var template = AssetDatabase.LoadAssetAtPath<Material>(TemplateMatPath);
            if (template != null)
                mat = new Material(template);
            else
            {
                var shader = Shader.Find("Universal Render Pipeline/Lit");
                if (shader == null) shader = Shader.Find("Standard");
                mat = new Material(shader);
            }
        }
        if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", color);
        if (mat.HasProperty("_Color")) mat.SetColor("_Color", color);
        // Свой ID обводки ProPixelizer — контур ёлок/домов отделяется от гекса.
        if (mat.HasProperty("_ID")) mat.SetFloat("_ID", 2f);
        if (instancing) mat.enableInstancing = true; // только для новых материалов (кусты, камни, бурелом)
        if (isNew) AssetDatabase.CreateAsset(mat, path);
        else EditorUtility.SetDirty(mat);
        return mat;
    }

    static void Ensure(string path)
    {
        if (string.IsNullOrEmpty(path) || AssetDatabase.IsValidFolder(path)) return;
        string parent = Path.GetDirectoryName(path).Replace('\\', '/');
        string name = Path.GetFileName(path);
        if (!AssetDatabase.IsValidFolder(parent)) Ensure(parent);
        AssetDatabase.CreateFolder(parent, name);
    }
}
#endif
