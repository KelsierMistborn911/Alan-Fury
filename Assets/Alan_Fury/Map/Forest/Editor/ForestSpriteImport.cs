#if UNITY_EDITOR
using System;
using UnityEditor;
using UnityEngine;

/// <summary>
/// Настройки импорта лесных спрайтов (Assets/Alan_Fury/Map/Forest/Resources/ForestSprites/*.png):
/// пиксель-арт — Point, без сжатия, без mip, альфа = прозрачность, опора снизу по центру
/// (PNG обрезаны по альфе, нижняя непрозрачная строка = низ растения), 100 px на юнит.
/// Размер растения в мире задаёт SpriteVegetationPlacer (targetHeight), а не pixelsPerUnit.
/// Плюс меню Alan Fury → Forest Sprites.
/// </summary>
public class ForestSpriteImport : AssetPostprocessor
{
    public const string Folder = "Assets/Alan_Fury/Map/Forest/Resources/ForestSprites";

    private static bool InScope(string path)
    {
        return path != null
            && path.StartsWith(Folder + "/", StringComparison.OrdinalIgnoreCase)
            && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    }

    private void OnPreprocessTexture()
    {
        if (!InScope(assetPath)) return;
        Apply((TextureImporter)assetImporter);
    }

    private static bool NeedsFix(TextureImporter ti)
    {
        if (ti.textureType != TextureImporterType.Sprite) return true;
        if (ti.spriteImportMode != SpriteImportMode.Single) return true;
        if (!Mathf.Approximately(ti.spritePixelsPerUnit, 100f)) return true;
        if (ti.filterMode != FilterMode.Point) return true;
        if (ti.mipmapEnabled) return true;
        if (!ti.alphaIsTransparency) return true;
        if (ti.textureCompression != TextureImporterCompression.Uncompressed) return true;
        if (ti.npotScale != TextureImporterNPOTScale.None) return true;
        if (ti.wrapMode != TextureWrapMode.Clamp) return true;
        var s = new TextureImporterSettings();
        ti.ReadTextureSettings(s);
        if (s.spriteAlignment != (int)SpriteAlignment.BottomCenter) return true;
        if (s.spriteMeshType != SpriteMeshType.FullRect) return true;
        return false;
    }

    private static void Apply(TextureImporter ti)
    {
        ti.textureType = TextureImporterType.Sprite;
        ti.spriteImportMode = SpriteImportMode.Single;
        ti.spritePixelsPerUnit = 100f;
        ti.mipmapEnabled = false;
        ti.filterMode = FilterMode.Point;
        ti.wrapMode = TextureWrapMode.Clamp;
        ti.alphaSource = TextureImporterAlphaSource.FromInput;
        ti.alphaIsTransparency = true;
        ti.textureCompression = TextureImporterCompression.Uncompressed;
        ti.npotScale = TextureImporterNPOTScale.None;
        ti.isReadable = false;
        ti.sRGBTexture = true;

        var s = new TextureImporterSettings();
        ti.ReadTextureSettings(s);
        s.spriteAlignment = (int)SpriteAlignment.BottomCenter;
        s.spritePivot = new Vector2(0.5f, 0f);
        s.spriteMeshType = SpriteMeshType.FullRect;
        s.spriteExtrude = 0;
        ti.SetTextureSettings(s);
    }

    // PNG и скрипт могут прийти в одном обновлении: постпроцессор ещё не загружен, картинки импортировались по умолчанию.
    // После компиляции проходим по папке и переимпортируем то, что настроено неверно.
    [InitializeOnLoadMethod]
    private static void FixExisting()
    {
        EditorApplication.delayCall += () =>
        {
            if (!AssetDatabase.IsValidFolder(Folder)) return;
            var guids = AssetDatabase.FindAssets("t:Texture", new[] { Folder });
            for (int i = 0; i < guids.Length; i++)
            {
                string path = AssetDatabase.GUIDToAssetPath(guids[i]);
                if (!InScope(path)) continue;
                var ti = AssetImporter.GetAtPath(path) as TextureImporter;
                if (ti == null || !NeedsFix(ti)) continue;
                Apply(ti);
                ti.SaveAndReimport();
            }
        };
    }

    private const string MenuToggle = "Alan Fury/Forest Sprites/Auto-spawn test sprites";

    [MenuItem(MenuToggle)]
    private static void ToggleAutoSpawn()
    {
        bool on = PlayerPrefs.GetInt(SpriteVegetationPlacer.AutoSpawnPref, 1) != 0;
        PlayerPrefs.SetInt(SpriteVegetationPlacer.AutoSpawnPref, on ? 0 : 1);
        PlayerPrefs.Save();
        Debug.Log("Forest Sprites: auto-spawn " + (on ? "OFF" : "ON") + " (действует со следующего запуска сцены)");
    }

    [MenuItem(MenuToggle, true)]
    private static bool ToggleAutoSpawnValidate()
    {
        Menu.SetChecked(MenuToggle, PlayerPrefs.GetInt(SpriteVegetationPlacer.AutoSpawnPref, 1) != 0);
        return true;
    }

    [MenuItem("Alan Fury/Forest Sprites/Reimport sprites")]
    private static void ReimportAll()
    {
        AssetDatabase.ImportAsset(Folder, ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceUpdate);
    }
}
#endif
