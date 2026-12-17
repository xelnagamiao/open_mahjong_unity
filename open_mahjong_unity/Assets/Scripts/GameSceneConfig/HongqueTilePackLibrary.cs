using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using TMPro;
using UnityEngine;

/// <summary>
/// 虹雀自定义单套牌面包存储、导入与切换管理。
/// 与标准麻将 TilePackLibrary 平行隔离，支持下载/导入多套虹雀单图包（AX1.png~GY9.png，可选 HX1~HX9.png）。
/// </summary>
public static class HongqueTilePackLibrary {
    public static event Action Changed;
    public const string DefaultPackId = "";
    const string CatalogKey = "HongqueTilePackLibraryV1";
    const string SelectedKey = "HongqueTilePackSelectedV1";

    [Serializable] public sealed class Entry {
        public string id;
        public string fileName;
        public string name;
        public string DisplayName => !string.IsNullOrEmpty(name) ? name
            : string.IsNullOrEmpty(fileName) ? "自定义虹雀" : Path.GetFileNameWithoutExtension(fileName);
    }
    [Serializable] sealed class Catalog { public List<Entry> entries = new List<Entry>(); }

    public sealed class ImportResult {
        public readonly Dictionary<int, byte[]> Pngs = new Dictionary<int, byte[]>();
        public readonly List<string> Warnings = new List<string>();
        public string Error;
        public bool Success => string.IsNullOrEmpty(Error) && Pngs.Count > 0;
    }

    public static bool IsCustomPack(string id) =>
        !string.IsNullOrEmpty(id) && id.StartsWith("hq-", StringComparison.Ordinal)
        && id.Length == 35 && Guid.TryParseExact(id.Substring(3), "N", out _);

    public static string SelectedPackId {
        get {
            string id = PlayerPrefs.GetString(SelectedKey, DefaultPackId);
            return IsCustomPack(id) && GetEntries().Exists(e => e.id == id) ? id : DefaultPackId;
        }
    }

    public static string SelectedDisplayName {
        get {
            string id = SelectedPackId;
            return string.IsNullOrEmpty(id) ? "虹雀麻将牌(标准)" : DisplayName(id);
        }
    }

    public static List<Entry> GetEntries() {
        Catalog catalog = null;
        try { catalog = JsonUtility.FromJson<Catalog>(PlayerPrefs.GetString(CatalogKey, "")); }
        catch (Exception e) { Debug.LogWarning("读取虹雀牌组目录失败：" + e.Message); }
        var entries = catalog?.entries ?? new List<Entry>();
        entries.RemoveAll(e => e == null || !IsCustomPack(e.id));
        return entries;
    }

    public static string DisplayName(string id) =>
        GetEntries().Find(e => e.id == id)?.DisplayName ?? "虹雀麻将牌(标准)";

    public static bool Rename(string id, string name, out string error) {
        error = null;
        if (!HandSurfaceLibrary.TryName(name, out name)) { error = "请输入 1–24 个字的名称，不可换行"; return false; }
        var entries = GetEntries();
        var entry = entries.Find(e => e.id == id);
        if (entry == null) { error = "自定义虹雀牌面不存在"; return false; }
        entry.name = name;
        try {
            PlayerPrefs.SetString(CatalogKey, JsonUtility.ToJson(new Catalog { entries = entries }));
            PlayerPrefs.Save();
            Changed?.Invoke();
            return true;
        } catch (Exception e) {
            error = "保存名称失败：" + e.Message;
            return false;
        }
    }

    static readonly Dictionary<string, Sprite> ThumbnailCache = new Dictionary<string, Sprite>(StringComparer.Ordinal);

    public static void LoadThumbnail(string id, Action<Sprite> onLoaded) {
        if (!IsCustomPack(id)) { onLoaded?.Invoke(null); return; }
        if (ThumbnailCache.TryGetValue(id, out var cached) && cached != null) {
            onLoaded?.Invoke(cached);
            return;
        }
        Load(id, imported => {
            byte[] bytes = null;
            if (!imported.Pngs.TryGetValue(HongqueTileVisual.BaseId + 1, out bytes)) {
                bytes = imported.Pngs.Values.FirstOrDefault();
            }
            if (bytes == null) { onLoaded?.Invoke(null); return; }
            var tex = new Texture2D(2, 2, TextureFormat.RGBA32, false) {
                name = "HongqueThumb_" + id,
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            if (!ImageConversion.LoadImage(tex, bytes, false)) {
                UnityEngine.Object.Destroy(tex);
                onLoaded?.Invoke(null);
                return;
            }
            tex.Apply(false, true);
            var sprite = Sprite.Create(tex, new Rect(0, 0, tex.width, tex.height), new Vector2(.5f, .5f), 100f, 0, SpriteMeshType.FullRect);
            ThumbnailCache[id] = sprite;
            onLoaded?.Invoke(sprite);
        }, _ => onLoaded?.Invoke(null));
    }

    public static ImportResult Import(byte[] zipBytes) {
        var result = new ImportResult();
        if (zipBytes == null || zipBytes.Length == 0) { result.Error = "压缩包为空"; return result; }
        if (zipBytes.Length > TilePackImporter.MaxUncompressedBytes) { result.Error = "压缩包过大（超过 128MB）"; return result; }

        Texture2D probe = null;
        try {
            using (var stream = new MemoryStream(zipBytes, false))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read, true)) {
                long total = 0;
                foreach (var entry in archive.Entries) {
                    if (string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith("/")) continue;
                    total += entry.Length;
                    if (total > TilePackImporter.MaxUncompressedBytes) { result.Error = "解压后超过 128MB"; return result; }
                }
                foreach (var entry in archive.Entries) {
                    if (entry == null || string.IsNullOrEmpty(entry.Name) || entry.FullName.EndsWith("/")) continue;
                    string full = entry.FullName.Replace('\\', '/').TrimStart('/');
                    if (full.StartsWith("__MACOSX/", StringComparison.OrdinalIgnoreCase)) continue;
                    foreach (string part in full.Split('/')) {
                        if (part.Equals("hand", StringComparison.OrdinalIgnoreCase)
                            || part.Equals("table", StringComparison.OrdinalIgnoreCase)
                            || part == "手牌牌面" || part.Equals("3d牌面", StringComparison.OrdinalIgnoreCase)) {
                            result.Error = "虹雀牌面包需使用一套单图 PNG（按 AX1.png～GY9.png 命名）";
                            return result;
                        }
                    }
                    string fileName = Path.GetFileName(full);
                    if (fileName.Equals("manifest.json", StringComparison.OrdinalIgnoreCase)
                        || fileName.Equals("preview.png", StringComparison.OrdinalIgnoreCase)
                        || fileName.EndsWith(".cfg", StringComparison.OrdinalIgnoreCase)) continue;
                    if (!fileName.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) continue;
                    if (entry.Length > TilePackImporter.MaxPngBytes) {
                        result.Warnings.Add("单张超过 4MB 已跳过: " + fileName);
                        continue;
                    }
                    string code = Path.GetFileNameWithoutExtension(fileName).ToUpperInvariant();
                    int tileId = HongqueTileVisual.FromCode(code);
                    if (tileId == 0) continue;
                    if (result.Pngs.ContainsKey(tileId)) {
                        result.Error = "虹雀牌面代号重复: " + code;
                        return result;
                    }
                    byte[] bytes;
                    using (var s = entry.Open())
                    using (var ms = new MemoryStream((int)Math.Min(entry.Length, TilePackImporter.MaxPngBytes))) {
                        s.CopyTo(ms);
                        bytes = ms.ToArray();
                    }
                    if (!IsValidPng(bytes, ref probe)) {
                        result.Warnings.Add("无效或超大 PNG 已跳过: " + fileName);
                        continue;
                    }
                    result.Pngs[tileId] = bytes;
                }
            }
        } catch (InvalidDataException) {
            result.Error = "不是有效的 zip 文件";
            return result;
        } catch (Exception e) {
            result.Error = "解压失败: " + e.Message;
            return result;
        } finally {
            if (probe != null) {
                if (Application.isPlaying) UnityEngine.Object.Destroy(probe);
                else UnityEngine.Object.DestroyImmediate(probe);
            }
        }

        if (result.Pngs.Count == 0) {
            result.Error = "压缩包内没有可识别的虹雀 PNG 牌面（AX1.png～GY9.png）";
            return result;
        }
        int missing = 0;
        for (int colour = 0; colour < 14; colour++) {
            for (int num = 1; num <= 9; num++) {
                if (!result.Pngs.ContainsKey(HongqueTileVisual.BaseId + colour * 10 + num)) missing++;
            }
        }
        if (missing > 0) result.Warnings.Add($"缺 {missing} 张彩色牌，对局中将回退官方虹雀牌面");
        return result;
    }

    static bool IsValidPng(byte[] bytes, ref Texture2D probe) {
        if (bytes == null || bytes.Length < 33) return false;
        if (bytes[0] != 0x89 || bytes[1] != 0x50 || bytes[2] != 0x4E || bytes[3] != 0x47) return false;
        if (probe == null) probe = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        if (!ImageConversion.LoadImage(probe, bytes, false)) return false;
        return probe.width > 0 && probe.height > 0
            && probe.width <= TilePackImporter.MaxImageEdge && probe.height <= TilePackImporter.MaxImageEdge;
    }

    public static void SaveNew(byte[] zip, string fileName, ImportResult validated,
        Action<Entry> onSaved, Action<string> onError, string displayName = null) {
        if (validated == null || !validated.Success || zip == null || zip.Length == 0
            || zip.Length > TilePackImporter.MaxUncompressedBytes) {
            onError?.Invoke("虹雀牌面包无效，未保存");
            return;
        }
        if (displayName != null && !HandSurfaceLibrary.TryName(displayName, out displayName)) {
            onError?.Invoke("名称无效");
            return;
        }
        var entry = new Entry {
            id = "hq-" + Guid.NewGuid().ToString("N"),
            fileName = Path.GetFileName(fileName ?? "虹雀牌面.zip"),
            name = displayName,
        };
        Action complete = () => {
            var entries = GetEntries();
            entries.Add(entry);
            PlayerPrefs.SetString(CatalogKey, JsonUtility.ToJson(new Catalog { entries = entries }));
            PlayerPrefs.Save();
            Changed?.Invoke();
            onSaved?.Invoke(entry);
        };
#if UNITY_WEBGL && !UNITY_EDITOR
        TilePackLibraryRequest.Save(entry.id, zip, complete, onError);
#else
        try {
            string path = FilePath(entry.id);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, zip);
        } catch (Exception e) {
            onError?.Invoke("保存虹雀牌面包失败：" + e.Message);
            return;
        }
        complete();
#endif
    }

    public static void SelectPack(string id, Action onApplied = null, Action<string> onError = null) {
        if (string.IsNullOrEmpty(id)) {
            PlayerPrefs.SetString(SelectedKey, DefaultPackId);
            PlayerPrefs.Save();
            HongqueTileVisual.SetCustomPngs(null);
            Changed?.Invoke();
            onApplied?.Invoke();
            return;
        }
        if (!IsCustomPack(id)) { onError?.Invoke("无效虹雀牌组"); return; }
        Load(id, imported => {
            PlayerPrefs.SetString(SelectedKey, id);
            PlayerPrefs.Save();
            HongqueTileVisual.SetCustomPngs(imported.Pngs);
            Changed?.Invoke();
            onApplied?.Invoke();
        }, onError);
    }

    public static void Delete(string id, Action onDeleted = null, Action<string> onError = null) {
        if (!IsCustomPack(id)) { onError?.Invoke("虹雀牌组不存在"); return; }
        Action complete = () => {
            if (ThumbnailCache.TryGetValue(id, out var thumb) && thumb != null) {
                var tex = thumb.texture;
                UnityEngine.Object.Destroy(thumb);
                if (tex != null) UnityEngine.Object.Destroy(tex);
                ThumbnailCache.Remove(id);
            }
            var entries = GetEntries();
            entries.RemoveAll(e => e.id == id);
            PlayerPrefs.SetString(CatalogKey, JsonUtility.ToJson(new Catalog { entries = entries }));
            if (PlayerPrefs.GetString(SelectedKey, DefaultPackId) == id) {
                PlayerPrefs.SetString(SelectedKey, DefaultPackId);
                HongqueTileVisual.SetCustomPngs(null);
            }
            PlayerPrefs.Save();
            Changed?.Invoke();
            onDeleted?.Invoke();
        };
#if UNITY_WEBGL && !UNITY_EDITOR
        TilePackLibraryRequest.Delete(id, complete, onError);
#else
        try {
            string path = FilePath(id);
            if (File.Exists(path)) File.Delete(path);
        } catch (Exception e) {
            onError?.Invoke("删除虹雀牌面失败：" + e.Message);
            return;
        }
        complete();
#endif
    }

    public static void Load(string id, Action<ImportResult> onLoaded, Action<string> onError) {
        if (!IsCustomPack(id)) { onError?.Invoke("无效虹雀牌组"); return; }
        Action<byte[]> parse = bytes => {
            var imported = Import(bytes);
            if (imported.Success) onLoaded?.Invoke(imported);
            else onError?.Invoke(imported.Error);
        };
#if UNITY_WEBGL && !UNITY_EDITOR
        TilePackLibraryRequest.Load(id, parse, onError);
#else
        try { parse(File.ReadAllBytes(FilePath(id))); }
        catch (Exception e) { onError?.Invoke("读取虹雀牌面包失败：" + e.Message); }
#endif
    }

    /// <summary>同步加载当前选中的虹雀自定义牌包（桌面/移动端首次访问时自动恢复）。</summary>
    public static Dictionary<int, byte[]> TryLoadSelectedSync() {
        string id = SelectedPackId;
        if (string.IsNullOrEmpty(id)) return null;
#if UNITY_WEBGL && !UNITY_EDITOR
        Load(id, imported => HongqueTileVisual.SetCustomPngs(imported.Pngs), null);
        return null;
#else
        try {
            string path = FilePath(id);
            if (!File.Exists(path)) return null;
            var imported = Import(File.ReadAllBytes(path));
            return imported.Success ? imported.Pngs : null;
        } catch (Exception e) {
            Debug.LogWarning("自动恢复虹雀自定义牌面失败：" + e.Message);
            return null;
        }
#endif
    }

    /// <summary>弹出命名确认框导入虹雀牌包并立即应用。</summary>
    public static void ImportWithDialog(Transform owner, TMP_FontAsset font, byte[] zipBytes, string fileName) {
        var imported = Import(zipBytes);
        if (imported == null || !imported.Success) {
            SceneConfigUi.ShowTip(imported?.Error ?? "导入虹雀牌面失败");
            return;
        }
        Texture2D preview = null;
        byte[] sample = imported.Pngs.Values.FirstOrDefault();
        if (sample != null) preview = TileFaceResolver.LoadCustomFaceTexture(sample, "HongqueCustomPreview");
        HandSurfaceNameDialog.Open(owner, font, "导入虹雀牌面",
            HandSurfaceLibrary.SuggestedName(fileName, false), preview, (name, close, error) =>
            SaveNew(zipBytes, fileName, imported, entry => {
                close();
                PlayerPrefs.SetString(SelectedKey, entry.id);
                PlayerPrefs.Save();
                HongqueTileVisual.SetCustomPngs(imported.Pngs);
                Changed?.Invoke();
                string status = $"已应用虹雀牌面（{imported.Pngs.Count} 张）";
                if (imported.Warnings.Count > 0) status += "。" + imported.Warnings[0];
                SceneConfigUi.ShowTip(status);
            }, error, name));
    }

    public static string FilePath(string id) {
        if (!IsCustomPack(id)) throw new ArgumentException("Invalid Hongque pack ID");
        return Path.Combine(Application.persistentDataPath, "TilePacks", "hongque", id + ".zip");
    }
}
