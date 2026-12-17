using System;
using System.Collections.Generic;
using UnityEngine;

/// <summary>
/// 解析 2D/3D 牌面：虹雀始终官方图；标准麻将可选官方 / 预装 Resources / 自定义 zip。
/// 手牌花纹原样叠在牌面背景上，不做裁切或逐像素合成。
/// </summary>
public static class TileFaceResolver {
    public static event Action OnPackChanged;

    private static readonly Dictionary<int, Sprite> CustomHandSprites = new Dictionary<int, Sprite>();
    private static readonly Dictionary<int, Texture2D> CustomHandTextures = new Dictionary<int, Texture2D>();
    private static readonly Dictionary<int, Texture2D> CustomTableTextures = new Dictionary<int, Texture2D>();
    private static readonly Dictionary<int, Sprite> CustomTableSprites = new Dictionary<int, Sprite>();
    private static Sprite handBackgroundSprite;
    private static Texture2D handBackgroundTexture;
    private static Texture2D defaultHandBackgroundTexture;
    private static Sprite tableBackgroundSprite;
    private static Texture2D tableBackgroundTexture;
    private static Sprite customHandBackSprite;
    private static Texture2D customHandBackTexture;
    private static bool diskLoaded;
    private static bool webGlLoadStarted;
    private static bool ownsRuntimeTextures;
    private static int loadVersion;
    private static int notifyVersion;
    private static Sprite flatTableBackground;

    public static bool HasCustomStandardPack =>
        ConfigManager.Instance != null
        && TilePackIds.IsLayeredPack(ConfigManager.Instance.StandardTilePackId)
        && (CustomHandSprites.Count + CustomTableTextures.Count > 0
            || TilePackIds.IsBuiltinLayeredPack(ConfigManager.Instance.StandardTilePackId));

    public static IReadOnlyDictionary<int, Sprite> CustomHandPreview => CustomHandSprites;
    public static bool HasCustomArtwork(int tileId, bool table) => table
        ? CustomTableTextures.ContainsKey(WashizuTile.Face(tileId)) : CustomHandSprites.ContainsKey(WashizuTile.Face(tileId));

    // 标准手牌统一自动叠底，不依赖旧 UseHandFaceBackground 存档。
    public static bool UsesLayeredHandFaces => true;

    public static bool UsesCustomStandardFaces =>
        ConfigManager.Instance != null && TilePackIds.IsLayeredPack(ConfigManager.Instance.StandardTilePackId);

    public static void EnsureLoaded() {
#if UNITY_WEBGL && !UNITY_EDITOR
        if (!CardBackManager.AppearanceVisible) return;
#endif
        if (ConfigManager.Instance == null) {
            return;
        }
        string packId = ConfigManager.Instance.StandardTilePackId;
        if (packId == TilePackIds.PackOfficial || TilePackIds.IsBuiltinLayeredPack(packId)) {
            return;
        }
        if (TilePackIds.IsCustomPack(packId)) {
            LoadCustomPack();
        }
    }

    public static void SelectPack(string packId) {
        packId = TilePackIds.NormalizePackId(packId);
        loadVersion++;
        if (ConfigManager.Instance != null) {
            ConfigManager.Instance.StoreStandardTilePackId(packId);
        }
        diskLoaded = false;
        webGlLoadStarted = false;
        DestroyCustomTextures();
        int beforeNotify = notifyVersion;
        if (TilePackIds.IsCustomPack(packId)) {
            EnsureLoaded();
        }
        if (notifyVersion == beforeNotify) NotifyChanged();
    }

    public static void ApplyImported(TilePackImporter.Result imported, bool persist, bool enableFlag) {
        if (imported == null || !imported.Success) {
            return;
        }
        if (persist) {
            TilePackStorage.SaveImported(imported);
        }
        TilePackLayoutConfig.Register(TilePackIds.PackCustom, imported.LayoutConfig);
        ReplaceCustomTextures(imported.Pngs);
        if (enableFlag && ConfigManager.Instance != null) {
            ConfigManager.Instance.StoreStandardTilePackId(TilePackIds.PackCustom);
        }
        NotifyChanged();
    }

    public static void ClearCustomPack() {
        SelectPack(TilePackIds.PackOfficial);
    }

    public static void ApplyLibraryPack(string id, TilePackImporter.Result imported) {
        if (!TilePackIds.IsCustomPack(id) || imported == null || !imported.Success) return;
        loadVersion++;
        ConfigManager.Instance?.StoreStandardTilePackId(id);
        diskLoaded = webGlLoadStarted = true;
        TilePackLayoutConfig.Register(id, imported.LayoutConfig);
        ReplaceCustomTextures(imported.Pngs);
        NotifyChanged();
    }

    public static void SetUseHandFaceBackground(bool enabled) {
        if (ConfigManager.Instance != null) {
            ConfigManager.Instance.SetUseHandFaceBackground(enabled);
        }
        NotifyChanged();
    }

    public static Sprite LoadSprite(int tileId, bool applyWhiteDragonFaceSetting = true) {
        if (RuleRegistry.Current?.RuleId == "malaysia" && MalaysiaTileVisual.Contains(tileId)) return MalaysiaTileVisual.Sprite(tileId);
        if(DuocaiTileVisual.IsCurrent(tileId))return DuocaiTileVisual.Sprite(tileId);
        if(VietnameseTileVisual.IsCurrentRuleTile(tileId))return VietnameseTileVisual.Sprite(tileId);
        if (SingaporeTileVisual.IsAnimal(tileId)) return SingaporeTileVisual.Sprite(tileId);
        if (MalaysiaTileVisual.Contains(tileId)) return MalaysiaTileVisual.Sprite(tileId);
        EnsureLoaded();
        if (HongqueTileVisual.IsHongqueId(tileId)) {
            return HongqueTileVisual.LoadSprite(tileId);
        }
        if (tileId == ConfigManager.HandBackImageId) {
            return LoadCustomHandBackSprite() ?? IosResourceCache.Load<Sprite>(TilePackIds.DefaultHandBackResource);
        }
        // 旧编号 1 是横向牌体底图，不属于标准牌面包。
        if (tileId == 1) return IosResourceCache.Load<Sprite>(TilePackIds.HandHorizontalBgResource);

        int faceId = ResolveFaceId(tileId, applyWhiteDragonFaceSetting);
        string packId = CurrentPackId();
        if (TilePackIds.IsBuiltinPack(packId)) {
            Sprite builtin = BuiltinTileSprites.Shared(packId, faceId) ?? BuiltinTileSprites.Hand(packId, faceId);
            if (builtin != null) {
                return builtin;
            }
        }
        else if (TilePackIds.IsCustomPack(packId)
            && CustomHandSprites.TryGetValue(faceId, out Sprite custom) && custom != null) {
            return custom;
        }

        return BuiltinTileSprites.Hand(TilePackIds.PackOfficial, faceId);
    }

    /// <summary>The shared atlas sprite actually used by this tile, including the official missing-face fallback.</summary>
    public static Sprite LoadSharedTableSprite(int tileId) {
        if (!DuocaiTileVisual.IsCurrent(tileId) && HongqueTileVisual.IsHongqueId(tileId)) {
            return HongqueTileVisual.LoadSharedTableSprite(tileId);
        }
        if (FixedFacePack.TryResolve(tileId, out _, out _)) return null;
        EnsureLoaded();
        int faceId = ResolveFaceId(tileId, applyWhiteDragonFaceSetting: true);
        string packId = CurrentPackId();
        if (TilePackIds.IsCustomPack(packId) && CustomTableTextures.ContainsKey(faceId)) return null;
        if (!TilePackIds.IsBuiltinPack(packId)) packId = TilePackIds.PackOfficial;
        return BuiltinTileSprites.Shared(packId, faceId) ?? BuiltinTileSprites.Shared(TilePackIds.PackOfficial, faceId);
    }

    public static Texture2D LoadTableTexture(int tileId) {
        if (RuleRegistry.Current?.RuleId == "malaysia" && MalaysiaTileVisual.Contains(tileId)) return MalaysiaTileVisual.Texture(tileId);
        if(DuocaiTileVisual.IsCurrent(tileId))return DuocaiTileVisual.Texture(tileId);
        if(VietnameseTileVisual.IsCurrentRuleTile(tileId))return VietnameseTileVisual.Texture(tileId);
        if (SingaporeTileVisual.IsAnimal(tileId)) return SingaporeTileVisual.Texture(tileId);
        if (MalaysiaTileVisual.Contains(tileId)) return MalaysiaTileVisual.Texture(tileId);
        EnsureLoaded();
        if (HongqueTileVisual.IsHongqueId(tileId)) {
            return HongqueTileVisual.LoadTableTexture(tileId);
        }
        int faceId = ResolveFaceId(tileId, applyWhiteDragonFaceSetting: true);
        string packId = CurrentPackId();
        if (TilePackIds.IsBuiltinPack(packId)) {
            Sprite shared = BuiltinTileSprites.Shared(packId, faceId);
            if (shared != null) return shared.texture;
        }
        if (!UsesCustomStandardFaces) return null;
        if (TilePackIds.IsBuiltinLayeredPack(packId)) {
            Texture2D builtin = IosResourceCache.Load<Texture2D>(TilePackIds.BuiltinTableResource(packId, faceId));
            if (builtin != null) {
                return builtin;
            }
        }
        if (TilePackIds.IsCustomPack(packId)
            && CustomTableTextures.TryGetValue(faceId, out Texture2D table) && table != null) {
            return table;
        }
        return BuiltinTileSprites.Shared(TilePackIds.PackOfficial, faceId)?.texture;
    }

    /// <summary>按实际图案来源返回排版尺度；缺图回退与直接使用官方保持一致。</summary>
    public static float TableImageScaleFor(int tileId, bool applyWhiteDragonFaceSetting = true, bool usePackDefaults = true) {
        if(DuocaiTileVisual.IsCurrent(tileId))return DuocaiTiles.Joker(tileId)?1f:TableImageScaleFor(tileId%1000,applyWhiteDragonFaceSetting,usePackDefaults);
        if(VietnameseTileVisual.IsCurrentRuleTile(tileId))return 1f;
        if (SingaporeTileVisual.IsAnimal(tileId)) return 1f;
        if (MalaysiaTileVisual.Contains(tileId)) return 1f;
        EnsureLoaded();
        if (HongqueTileVisual.IsHongqueId(tileId)) return 1f;
        int faceId = ResolveFaceId(tileId, applyWhiteDragonFaceSetting);
        string packId = CurrentPackId();
        if (usePackDefaults && TilePackLayoutConfig.HasTileDefaults(packId, faceId, true)) return 1f;
        if (TilePackIds.IsBuiltinPack(packId) && BuiltinTileSprites.Shared(packId, faceId) != null)
            return packId == TilePackIds.PackOfficial ? TileTextureLayout.SnowTableImageScale : TileTextureLayout.TableImageScale;
        if (TilePackIds.IsCustomPack(packId)
            && CustomTableTextures.TryGetValue(faceId, out Texture2D uploaded) && uploaded != null) {
            // Uploaded PNGs have no implicit inset or PNG-metadata scale. Their
            // visible pack/per-tile settings (initialized from .cfg) are the only adjustments.
            return 1f;
        }
        if (TilePackIds.IsBuiltinLayeredPack(packId)
            && IosResourceCache.Load<Texture2D>(TilePackIds.BuiltinTableResource(packId, faceId)) != null) {
            return packId == TilePackIds.PackFluffy && faceId >= 51 && faceId <= 58
                ? TileTextureLayout.SnowTableImageScale : TileTextureLayout.TableImageScale;
        }
        return TileTextureLayout.SnowTableImageScale;
    }

    /// <summary>按实际有图的来源判断；用于区分用户上传和官方缺图回退。</summary>
    public static bool IsUploadedTableFace(int tileId, bool applyWhiteDragonFaceSetting = true) {
        EnsureLoaded();
        if (HongqueTileVisual.IsHongqueId(tileId) || !TilePackIds.IsCustomPack(CurrentPackId())) return false;
        int faceId = ResolveFaceId(tileId, applyWhiteDragonFaceSetting);
        return CustomTableTextures.TryGetValue(faceId, out Texture2D texture) && texture != null;
    }

    public static Sprite LoadTableSprite(int tileId, bool applyWhiteDragonFaceSetting = true) {
        if (RuleRegistry.Current?.RuleId == "malaysia" && MalaysiaTileVisual.Contains(tileId)) return MalaysiaTileVisual.Sprite(tileId);
        if(DuocaiTileVisual.IsCurrent(tileId))return DuocaiTileVisual.Sprite(tileId,true);
        if(VietnameseTileVisual.IsCurrentRuleTile(tileId))return VietnameseTileVisual.Sprite(tileId);
        if (SingaporeTileVisual.IsAnimal(tileId)) return SingaporeTileVisual.Sprite(tileId);
        if (MalaysiaTileVisual.Contains(tileId)) return MalaysiaTileVisual.Sprite(tileId);
        EnsureLoaded();
        if (HongqueTileVisual.IsHongqueId(tileId)) {
            return FixedFacePack.Load(FixedFacePack.Hongque, tileId, true);
        }
        int faceId = ResolveFaceId(tileId, applyWhiteDragonFaceSetting);
        string packId = CurrentPackId();
        if (TilePackIds.IsBuiltinPack(packId)) {
            Sprite shared = BuiltinTileSprites.Shared(packId, faceId);
            if (shared != null) return shared;
        }
        if (packId == TilePackIds.PackOfficial) {
            return BuiltinTileSprites.OfficialTable(faceId);
        }
        if (TilePackIds.IsBuiltinLayeredPack(packId)) {
            Sprite builtin = IosResourceCache.Load<Sprite>(TilePackIds.BuiltinTableResource(packId, faceId));
            if (builtin != null) {
                return builtin;
            }
        }
        if (TilePackIds.IsCustomPack(packId)
            && CustomTableSprites.TryGetValue(faceId, out Sprite cached) && cached != null) {
            return cached;
        }
        if (TilePackIds.IsCustomPack(packId)
            && CustomTableTextures.TryGetValue(faceId, out Texture2D texture) && texture != null) {
            Sprite created = Sprite.Create(
                texture,
                new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect);
            CustomTableSprites[faceId] = created;
            return created;
        }
        // 缺失的桌面牌面仍回退桌面资源，不能把完整手牌牌体贴进 3D 预览。
        return BuiltinTileSprites.OfficialTable(faceId);
    }

    public static bool ShouldLayerHandFace(int tileId) {
        if(DuocaiTileVisual.IsCurrent(tileId))return true;
        if(VietnameseTileVisual.IsCurrentRuleTile(tileId))return true;
        if (SingaporeTileVisual.IsAnimal(tileId)) return true;
        tileId = DuocaiTileVisual.IsCurrent(tileId)?tileId%1000:WashizuTile.Face(tileId);
        // 缺失上传牌面也会回退到透明官方图，因此不能按“是否有上传图”跳过底图。
        return tileId != ConfigManager.HandBackImageId && tileId != 1
            && !HongqueTileVisual.IsHongqueId(tileId) && (TilePackIds.IsStandardFaceId(tileId) || MalaysiaTileVisual.Contains(tileId));
    }

    public static Sprite LoadHandBackground() {
        Texture2D texture = PeekHandBackgroundTexture();
        if (texture == null) {
            return null;
        }
        if (handBackgroundTexture != texture) {
            ReplaceHandBackgroundSprite(texture);
        }
        return handBackgroundSprite;
    }

    /// <summary>
    /// 3D 牌面预览底图只读取 table-bg；未上传时由 3D 正面纯色/默认色铺底。
    /// </summary>
    public static Sprite LoadTableBackground() {
        Texture2D texture = PeekTableBackgroundTexture();
        if (texture == null) {
            return null;
        }
        if (tableBackgroundTexture != texture) {
            ReplaceTableBackgroundSprite(texture);
        }
        return tableBackgroundSprite;
    }

    public static Texture2D PeekTableBackgroundTexture() {
        return CardBackManager.LoadSavedTableBackground();
    }

    public static Sprite FlatTableBackground {
        get {
            if (flatTableBackground != null) return flatTableBackground;
            const int width = TileTextureLayout.TableRecommendedWidth / 4;
            const int height = TileTextureLayout.TableRecommendedHeight / 4;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false) { name = "FlatTablePreviewBase" };
            var pixels = new Color32[width * height];
            for (int i = 0; i < pixels.Length; i++) pixels[i] = new Color32(255,255,255,255);
            texture.SetPixels32(pixels); texture.Apply(false, true);
            flatTableBackground = Sprite.Create(texture, new Rect(0,0,width,height), new Vector2(.5f,.5f));
            return flatTableBackground;
        }
    }

    public static Color TablePreviewBaseColor => ConfigManager.Instance != null && ConfigManager.Instance.TableFaceUseSolidColor
        ? ConfigManager.Instance.EffectiveTableFaceColor : ConfigManager.DefaultTableFaceFallbackColor;

    public static Texture2D PeekHandBackgroundTexture() {
        Texture2D custom = CardBackManager.LoadSavedHandBackground();
        if (custom != null) {
            return custom;
        }
        EnsureDefaultHandBackground();
        return defaultHandBackgroundTexture;
    }

    public static Sprite PreviewHand(int tileId) {
        return LoadSprite(tileId, applyWhiteDragonFaceSetting: false);
    }

    public static Sprite PreviewTable(int tileId) {
        return LoadTableSprite(tileId, applyWhiteDragonFaceSetting: false);
    }

    public static bool HasCustomFace(int tileId) {
        return HasPackHandFace(tileId) || HasPackTableFace(tileId);
    }

    public static int CountPackFaces() {
        string packId = CurrentPackId();
        if (TilePackIds.IsCustomPack(packId)) {
            return CustomHandSprites.Count;
        }
        if (!TilePackIds.IsBuiltinLayeredPack(packId) && packId != TilePackIds.PackOfficial) {
            return 0;
        }
        int count = 0;
        for (int i = 0; i < TilePackIds.StandardFaceIds.Length; i++) {
            if (HasPackHandFace(TilePackIds.StandardFaceIds[i])) {
                count++;
            }
        }
        return count;
    }

    public static void RefreshVisibleCards() {
        RefreshVisibleHandCards();
        if (MahjongObjectPool.Instance != null) {
            MahjongObjectPool.Instance.RefreshCustomStandardFaces();
        }
    }

    private static void RefreshVisibleHandCards() {
        TileInstances<TileCard>.ForEach(card => {
            if (card.tileId >= 0) card.RefreshVisual();
        });
        TileInstances<StaticCard>.ForEach(card => {
            if (card.TileId >= 0) card.RefreshVisual();
        });
    }

    public static void NotifyHandLayoutChanged() {
        // 拖动 2D 花纹不重建背景 Sprite，也不刷新所有 3D 对象池材质。
        RefreshVisibleHandCards();
        OnPackChanged?.Invoke();
    }

    public static void NotifyTableLayoutChanged() {
        TileInstances<Tile3D>.ForEach(tile => tile.RefreshArtworkLayout());
        RefreshVisibleHandCards();
        OnPackChanged?.Invoke();
    }

    public static void NotifyHandBackgroundChanged() {
        InvalidateHandBackground();
        NotifyChanged();
    }

    private static void InvalidateHandBackground() {
        if (handBackgroundTexture != null && handBackgroundTexture != defaultHandBackgroundTexture) {
            ReplaceHandBackgroundSprite(null);
        }
    }

    public static void NotifyTableBackgroundChanged() {
        InvalidateTableBackground();
        NotifyChanged();
    }

    private static void InvalidateTableBackground() {
        if (tableBackgroundSprite != null) {
            ReplaceTableBackgroundSprite(null);
        }
    }

    public static void NotifyHandBackChanged() {
        InvalidateHandBack();
        NotifyChanged();
    }

    private static void InvalidateHandBack() {
        if (customHandBackSprite != null) {
            DestroyTransient(customHandBackSprite);
            customHandBackSprite = null;
        }
        customHandBackTexture = null;
    }

    public static Texture2D PeekDefaultHandBackTexture() {
        Sprite sprite = IosResourceCache.Load<Sprite>(TilePackIds.DefaultHandBackResource);
        if (sprite != null && sprite.texture != null) {
            return sprite.texture;
        }
        return IosResourceCache.Load<Texture2D>(TilePackIds.DefaultHandBackResource);
    }

    internal static void NotifyRestoredSurfaces() {
        InvalidateHandBackground();
        InvalidateTableBackground();
        InvalidateHandBack();
        NotifyChanged();
    }

    private static void NotifyChanged() {
        notifyVersion++;
        string pack = CurrentPackId();
        if (TilePackIds.IsCustomPack(pack)) {
            // A partial or asynchronously loading pack still needs the official missing-face fallback.
            pack = CustomHandSprites.Count < TilePackIds.StandardFaceIds.Length ? TilePackIds.PackOfficial : null;
        }
        BuiltinTileSprites.BeginStandardPackRefresh(pack);
        RefreshVisibleCards();
        OnPackChanged?.Invoke();
        BuiltinTileSprites.ReleaseUnusedStandardPacks();
    }

    private static string CurrentPackId() {
        return ConfigManager.Instance != null
            ? ConfigManager.Instance.StandardTilePackId
            : TilePackIds.PackOfficial;
    }

    private static bool HasPackHandFace(int faceId) {
        string packId = CurrentPackId();
        if (TilePackIds.IsBuiltinPack(packId)) {
            return BuiltinTileSprites.Shared(packId, faceId) != null || BuiltinTileSprites.Hand(packId, faceId) != null;
        }
        return CustomHandSprites.ContainsKey(faceId);
    }

    private static bool HasPackTableFace(int faceId) {
        string packId = CurrentPackId();
        if (TilePackIds.IsBuiltinPack(packId) && BuiltinTileSprites.Shared(packId, faceId) != null) return true;
        if (packId == TilePackIds.PackOfficial) return BuiltinTileSprites.OfficialTable(faceId) != null;
        if (TilePackIds.IsBuiltinLayeredPack(packId)) {
            return IosResourceCache.Load<Texture2D>(TilePackIds.BuiltinTableResource(packId, faceId)) != null;
        }
        return CustomTableTextures.ContainsKey(faceId);
    }

    private static void LoadCustomPack() {
        if (diskLoaded || webGlLoadStarted) return;
        diskLoaded = webGlLoadStarted = true;
        int version = loadVersion;
        string id = CurrentPackId();
        TilePackLibrary.Load(id, imported => {
            // 异步读取返回时，用户可能已切到另一套牌面。
            if (version != loadVersion || id != CurrentPackId()) return;
            TilePackLayoutConfig.Register(id, imported.LayoutConfig);
            ReplaceCustomTextures(imported.Pngs);
            NotifyChanged();
        }, error => {
            if (version == loadVersion && id == CurrentPackId()) Debug.LogWarning(error);
        });
    }

    private static int ResolveFaceId(int tileId, bool applyWhiteDragonFaceSetting) {
        tileId = DuocaiTileVisual.IsCurrent(tileId)?tileId%1000:WashizuTile.Face(tileId);
        if (applyWhiteDragonFaceSetting
            && ConfigManager.Instance != null
            && ConfigManager.Instance.UseBlankWhiteDragonFace(tileId)) {
            return ConfigManager.BlankFaceImageId;
        }
        return tileId;
    }

    private static void ReplaceCustomTextures(Dictionary<int, byte[]> pngs) {
        DestroyCustomTextures();
        ownsRuntimeTextures = true;
        foreach (var pair in pngs) {
            Texture2D texture = LoadCustomFaceTexture(pair.Value, "CustomFace_" + pair.Key);
            if (texture == null) continue;
            CustomHandTextures[pair.Key] = texture;
            CustomTableTextures[pair.Key] = texture;
            CustomHandSprites[pair.Key] = Sprite.Create(texture, new Rect(0, 0, texture.width, texture.height),
                new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
        }
    }

    private static void EnsureDefaultHandBackground() {
        if (defaultHandBackgroundTexture != null) {
            return;
        }
        defaultHandBackgroundTexture = IosResourceCache.Load<Texture2D>(TilePackIds.DefaultHandBgResource);
    }

    private static void ReplaceHandBackgroundSprite(Texture2D texture) {
        if (handBackgroundSprite != null) {
            DestroyTransient(handBackgroundSprite);
            handBackgroundSprite = null;
        }
        handBackgroundTexture = texture;
        if (texture == null) {
            return;
        }
        handBackgroundSprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            100f, 0, SpriteMeshType.FullRect);
    }

    private static void ReplaceTableBackgroundSprite(Texture2D texture) {
        if (tableBackgroundSprite != null) {
            DestroyTransient(tableBackgroundSprite);
            tableBackgroundSprite = null;
        }
        tableBackgroundTexture = texture;
        if (texture == null) {
            return;
        }
        tableBackgroundSprite = Sprite.Create(
            texture,
            new Rect(0f, 0f, texture.width, texture.height),
            new Vector2(0.5f, 0.5f),
            100f, 0, SpriteMeshType.FullRect);
    }

    private static Sprite LoadCustomHandBackSprite() {
        Texture2D texture = CardBackManager.LoadSavedHandBack();
        if (texture == null) {
            return null;
        }
        if (customHandBackTexture != texture) {
            if (customHandBackSprite != null) {
                DestroyTransient(customHandBackSprite);
                customHandBackSprite = null;
            }
            customHandBackTexture = texture;
            customHandBackSprite = Sprite.Create(
                texture,
                new Rect(0f, 0f, texture.width, texture.height),
                new Vector2(0.5f, 0.5f),
                100f, 0, SpriteMeshType.FullRect);
        }
        return customHandBackSprite;
    }

    /// <summary>Creates a display texture from the original pack PNG. The caller owns the returned texture.</summary>
    public static Texture2D LoadCustomFaceTexture(byte[] png, string name) {
        if (png == null || png.Length == 0) {
            return null;
        }
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, true);
        try {
            if (!ImageConversion.LoadImage(texture, png, false)) {
                DestroyTransient(texture);
                return null;
            }
            int longest = Mathf.Max(texture.width, texture.height);
            if (longest > TilePackIds.MaxFaceTextureEdge) {
                float scale = (float)TilePackIds.MaxFaceTextureEdge / longest;
                int width = Mathf.Max(1, Mathf.RoundToInt(texture.width * scale));
                int height = Mathf.Max(1, Mathf.RoundToInt(texture.height * scale));
                texture.filterMode = FilterMode.Trilinear;
                texture.wrapMode = TextureWrapMode.Clamp;
                SceneConfigTextureCapture.ResizeInPlace(texture, width, height);
            } else {
                texture.Apply(false, true);
            }
            texture.name = name;
            texture.filterMode = FilterMode.Trilinear;
            texture.anisoLevel = 16;
            texture.wrapMode = TextureWrapMode.Clamp;
            return texture;
        } catch (UnityException error) {
            DestroyTransient(texture);
            Debug.LogWarning($"无法加载自定义牌面 {name}：{error.Message}");
            return null;
        }
    }

    private static void DestroyCustomTextures() {
        if (!ownsRuntimeTextures) {
            CustomHandSprites.Clear();
            CustomHandTextures.Clear();
            CustomTableTextures.Clear();
            CustomTableSprites.Clear();
            return;
        }
        foreach (var pair in CustomHandSprites) {
            if (pair.Value != null) {
                DestroyTransient(pair.Value);
            }
        }
        foreach (var pair in CustomHandTextures) {
            if (pair.Value != null) {
                DestroyTransient(pair.Value);
            }
        }
        foreach (var pair in CustomTableSprites) {
            if (pair.Value != null) {
                DestroyTransient(pair.Value);
            }
        }
        foreach (var pair in CustomTableTextures) {
            if (pair.Value != null && !CustomHandTextures.ContainsValue(pair.Value)) {
                DestroyTransient(pair.Value);
            }
        }
        CustomHandSprites.Clear();
        CustomHandTextures.Clear();
        CustomTableSprites.Clear();
        CustomTableTextures.Clear();
        ownsRuntimeTextures = false;
    }
    private static void DestroyTransient(UnityEngine.Object value) {
        if (Application.isPlaying) UnityEngine.Object.Destroy(value);
        else UnityEngine.Object.DestroyImmediate(value);
    }

}
