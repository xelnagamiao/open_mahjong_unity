using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

/// <summary>
/// 虹雀牌的网络代码、整数牌 ID 与牌面资源之间的映射。
/// 向标准麻将牌设计统一：2D 手牌（固定宽度自适应高度、不裁切不拉伸）与 3D 桌牌（Contain 等比居中）
/// 共用同一套源图；内置默认共用 hand 图集（272x389），外部/自定义包共用单套散装 PNG。
/// </summary>
public static class HongqueTileVisual {
    public const int BaseId = 1000;
    public const int ColourCount = 15;
    public const int NumberCount = 9;
    public const float TableVerticalScale = 1.1f;

    private static readonly string[] ColourCodes = {
        "AX", "AY", "BX", "BY", "CX", "CY", "DX",
        "DY", "EX", "EY", "FX", "FY", "GX", "GY", "HX"
    };
    public static event Action OnPackChanged;
    private static readonly Dictionary<int, Texture2D> OverrideTextureCache = new Dictionary<int, Texture2D>();
    private static readonly Dictionary<int, Sprite> SpriteCache = new Dictionary<int, Sprite>();
    private static readonly HashSet<int> GeneratedHandIds = new HashSet<int>();
    private static Dictionary<int, byte[]> customPngs;
    private static string overrideDirectory;
    private static bool selectedPackInitialized;
    private static bool texturesPreloaded;

    public static string OverrideDirectory => overrideDirectory;

    /// <summary>设置单套虹雀牌面的外部目录覆盖（如用于预览/自定义包）；传 null 恢复内置默认。</summary>
    public static void SetOverrideDirectory(string directory) {
        string normalized = string.IsNullOrWhiteSpace(directory) ? null : Path.GetFullPath(directory);
        if (string.Equals(overrideDirectory, normalized, StringComparison.OrdinalIgnoreCase)) return;
        ClearRuntimeCache(releaseBuiltinAtlas: false);
        overrideDirectory = normalized;
        selectedPackInitialized = true;
        OnPackChanged?.Invoke();
    }

    /// <summary>应用已下载/导入的虹雀自定义单套 PNG 字节表；传 null 恢复内置默认。</summary>
    public static void SetCustomPngs(Dictionary<int, byte[]> pngs) {
        ClearRuntimeCache(releaseBuiltinAtlas: false);
        customPngs = pngs != null && pngs.Count > 0 ? new Dictionary<int, byte[]>(pngs) : null;
        selectedPackInitialized = true;
        OnPackChanged?.Invoke();
    }

    private static void EnsureSelectedPackLoaded() {
        if (selectedPackInitialized) return;
        selectedPackInitialized = true;
        if (!string.IsNullOrEmpty(overrideDirectory) || customPngs != null) return;
        customPngs = HongqueTilePackLibrary.TryLoadSelectedSync();
    }

    public static bool IsHongqueId(int tileId) {
        int value = tileId - BaseId;
        int colour = value / 10;
        int number = value % 10;
        return colour >= 0 && colour < ColourCount && number >= 1 && number <= NumberCount;
    }

    public static int FromCode(string code) {
        if (string.IsNullOrEmpty(code) || code.Length != 3) return 0;
        int colour = Array.IndexOf(ColourCodes, code.Substring(0, 2).ToUpperInvariant());
        if (colour < 0 || code[2] < '1' || code[2] > '9') return 0;
        return BaseId + colour * 10 + (code[2] - '0');
    }

    public static string ToCode(int tileId) {
        if (!IsHongqueId(tileId)) return null;
        int value = tileId - BaseId;
        return ColourCodes[value / 10] + (value % 10);
    }

    /// <summary>无色牌（HX1~HX9）回退贴图路径。</summary>
    public static string TableResourcePath(int tileId) {
        string code = ToCode(tileId);
        return code == null ? null : TilePackIds.HongqueTableRoot + "/" + code;
    }

    /// <summary>
    /// 返回内置共享图集的 Sprite（用于 Tile3D 的 usesUnifiedArtwork 路径，与标准麻将牌一致）。
    /// 当存在外部覆盖贴图或是无色牌动态合成图时返回 null，改走独立 Texture2D Contain 路径。
    /// </summary>
    public static Sprite LoadSharedTableSprite(int tileId) {
        if (!IsHongqueId(tileId) || tileId >= 1141) return null;
        if (TryLoadOverrideTexture(tileId) != null) return null;
        return BuiltinTileSprites.Hand("hongque", ToCode(tileId));
    }

    /// <summary>加载 3D 桌牌贴图（优先外部单套覆盖，否则复用内置共享手牌图集，无色牌回退默认贴图）。</summary>
    public static Texture2D LoadTableTexture(int tileId) {
        if (!IsHongqueId(tileId)) return null;
        Texture2D custom = TryLoadOverrideTexture(tileId);
        if (custom != null) return custom;
        if (tileId < 1141) {
            Sprite shared = BuiltinTileSprites.Hand("hongque", ToCode(tileId));
            if (shared != null && shared.texture != null) return shared.texture;
        }
        string path = TableResourcePath(tileId);
        Texture2D fallback = path == null ? null : Resources.Load<Texture2D>(path);
        if (fallback != null) {
            fallback.filterMode = FilterMode.Trilinear;
            fallback.mipMapBias = 0f;
        }
        return fallback;
    }

    private static Texture2D TryLoadOverrideTexture(int tileId) {
        EnsureSelectedPackLoaded();
        bool hasDir = !string.IsNullOrEmpty(overrideDirectory);
        bool hasMemory = customPngs != null;
        if (!hasDir && !hasMemory) return null;
        if (OverrideTextureCache.TryGetValue(tileId, out Texture2D cached)) return cached;
        string code = ToCode(tileId);
        if (code == null) return null;
        byte[] bytes = null;
        if (hasDir) {
            string file = Path.Combine(overrideDirectory, code + ".png");
            if (File.Exists(file)) bytes = File.ReadAllBytes(file);
        }
        if (bytes == null && hasMemory) {
            customPngs.TryGetValue(tileId, out bytes);
        }
        if (bytes == null) {
            OverrideTextureCache[tileId] = null;
            return null;
        }
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true) {
            name = "HongqueOverride_" + code,
            filterMode = FilterMode.Trilinear,
            mipMapBias = 0f,
            wrapMode = TextureWrapMode.Clamp,
        };
        if (!ImageConversion.LoadImage(texture, bytes, false)) {
            UnityEngine.Object.Destroy(texture);
            OverrideTextureCache[tileId] = null;
            return null;
        }
        texture.Apply(true, true);
        OverrideTextureCache[tileId] = texture;
        return texture;
    }

    /// <summary>开局一次性预热全部虹雀牌面，实战只查字典。</summary>
    public static void PreloadAllTextures() => ReplayFrameLoader.Finish(PrepareHandSprites());

    internal static System.Collections.IEnumerable PrepareHandSprites() {
        if (texturesPreloaded) yield break;
        foreach (int tileId in TilePackIds.HongqueFaceIds) {
            LoadSprite(tileId);
            yield return null;
        }
        texturesPreloaded = true;
    }

    public static Sprite LoadSprite(int tileId) => LoadSprite(tileId, true);

    // 2D 手牌严格保持完整原图比例（绝不裁切、不拉伸），由 TileFaceFit.ApplyFixedWidth 按固定宽度自适应高度。
    internal static Sprite LoadSprite(int tileId, bool cacheForGame) {
        if (!IsHongqueId(tileId)) return null;
        if (SpriteCache.TryGetValue(tileId, out Sprite cached) && cached != null) return cached;
        Sprite sprite = null;
        Texture2D custom = TryLoadOverrideTexture(tileId);
        if (custom != null) {
            sprite = Sprite.Create(custom, new Rect(0f, 0f, custom.width, custom.height),
                new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        } else if (tileId >= 1141) {
            sprite = CreateColourlessHand(tileId);
        } else {
            sprite = BuiltinTileSprites.Hand("hongque", ToCode(tileId));
        }
        if (sprite != null && cacheForGame) {
            SpriteCache[tileId] = sprite;
            if (custom == null && tileId >= 1141 && sprite.texture != null) GeneratedHandIds.Add(tileId);
        }
        return sprite;
    }

    private static Sprite CreateColourlessHand(int tileId) {
        var source = Resources.Load<Texture2D>(TableResourcePath(tileId));
        var reference = BuiltinTileSprites.Hand("hongque", "AX1");
        var shader = Resources.Load<Shader>("Hongque/ColourlessHand");
        if (source == null || reference == null || shader == null) return null;
        int width = (int)reference.rect.width, height = (int)reference.rect.height;
        var material = new Material(shader) { hideFlags = HideFlags.HideAndDontSave };
        material.SetVector("_CanvasSize", new Vector4(width, height, 0, 0));
        var target = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32);
        var previous = RenderTexture.active;
        try {
            Graphics.Blit(source, target, material);
            RenderTexture.active = target;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) {
                name = ToCode(tileId) + "Hand", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp
            };
            texture.ReadPixels(new Rect(0, 0, width, height), 0, 0);
            texture.Apply(false, true);
            return Sprite.Create(texture, new Rect(0, 0, width, height), new Vector2(.5f, .5f),
                reference.pixelsPerUnit, 0, SpriteMeshType.FullRect);
        } finally {
            RenderTexture.active = previous;
            RenderTexture.ReleaseTemporary(target);
            UnityEngine.Object.Destroy(material);
        }
    }

    /// <summary>释放已结束虹雀牌谱独占的缓存。挂起牌谱不会调用此方法。</summary>
    internal static void ReleaseGameCache() => ClearRuntimeCache(releaseBuiltinAtlas: true);

    private static void ClearRuntimeCache(bool releaseBuiltinAtlas) {
        foreach (int tileId in GeneratedHandIds) {
            if (SpriteCache.TryGetValue(tileId, out Sprite sprite) && sprite != null) {
                Texture2D texture = sprite.texture;
                UnityEngine.Object.Destroy(sprite);
                if (texture != null) UnityEngine.Object.Destroy(texture);
            }
            SpriteCache.Remove(tileId);
        }
        foreach (var pair in OverrideTextureCache) {
            if (SpriteCache.TryGetValue(pair.Key, out Sprite sprite) && sprite != null) {
                UnityEngine.Object.Destroy(sprite);
            }
            if (pair.Value != null) UnityEngine.Object.Destroy(pair.Value);
        }
        OverrideTextureCache.Clear();
        GeneratedHandIds.Clear();
        SpriteCache.Clear();
        texturesPreloaded = false;
        if (releaseBuiltinAtlas) BuiltinTileSprites.ReleaseHongqueHandCache();
    }
}
