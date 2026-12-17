using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace OmUpdate {
    // Content-addressed object store. Releases share immutable objects by SHA-256
    // and only switch lightweight manifest pointers after full verification.
    // A pending pointer survives process death and rolls back before any DLL loads.
    public sealed class ContentStore {
        public readonly string Root;
        public string ManifestsDir => Path.Combine(Root, "manifests");
        public string ObjectsDir => Path.Combine(Root, "objects");
        public string DownloadsDir => Path.Combine(Root, "downloads");

        public ContentStore(string root) {
            Root = Path.GetFullPath(root);
            Directory.CreateDirectory(Root);
            Directory.CreateDirectory(ManifestsDir);
            Directory.CreateDirectory(ObjectsDir);
            Directory.CreateDirectory(DownloadsDir);
        }

        string Pointer(string name) => Path.Combine(Root, name);
        public string Current => Read("current");
        public string Previous => Read("previous");
        public string Next => Read("next");
        public bool Pending => File.Exists(Pointer("pending"));

        string Read(string name) {
            string path = Pointer(name);
            if (!File.Exists(path)) return null;
            string id = File.ReadAllText(path).Trim();
            return ContentManifest.IsHash(id) && File.Exists(ManifestPath(id)) ? id : null;
        }

        public string ManifestPath(string id) {
            if (!ContentManifest.IsHash(id)) throw new InvalidDataException("Invalid content identifier");
            return Path.Combine(ManifestsDir, id + ".json");
        }

        public string ObjectPath(string sha256) {
            if (!ContentManifest.IsHash(sha256)) throw new InvalidDataException("Invalid object hash");
            return Path.Combine(ObjectsDir, sha256);
        }

        public string DownloadPath(string sha256) {
            if (!ContentManifest.IsHash(sha256)) throw new InvalidDataException("Invalid download hash");
            return Path.Combine(DownloadsDir, sha256 + ".part");
        }

        public static void AtomicWrite(string path, string text) {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(temp, path, null);
            else File.Move(temp, path);
        }

        public static void AtomicMove(string source, string destination) {
            Directory.CreateDirectory(Path.GetDirectoryName(destination));
            if (File.Exists(destination)) File.Replace(source, destination, null);
            else File.Move(source, destination);
        }

        public void Recover() {
            if (!Pending) return;
            var previous = Previous;
            if (previous != null) AtomicWrite(Pointer("current"), previous);
            else if (File.Exists(Pointer("current"))) File.Delete(Pointer("current"));
            File.Delete(Pointer("pending"));
        }

        public void Activate(string id) {
            if (!File.Exists(ManifestPath(id))) throw new FileNotFoundException(id);
            string current = Current;
            if (id == current) return;
            AtomicWrite(Pointer("previous"), current ?? "");
            // Write intent BEFORE current. A crash at either write is recoverable.
            AtomicWrite(Pointer("pending"), id);
            AtomicWrite(Pointer("current"), id);
        }

        public void StageNext(string id) {
            if (!File.Exists(ManifestPath(id))) throw new FileNotFoundException(id);
            AtomicWrite(Pointer("next"), id);
        }

        public string ConsumeNext() {
            string path = Pointer("next");
            if (!File.Exists(path)) return null;
            string id = File.ReadAllText(path).Trim();
            File.Delete(path);
            return ContentManifest.IsHash(id) && File.Exists(ManifestPath(id)) ? id : null;
        }

        public void Confirm() { if (Pending) File.Delete(Pointer("pending")); }

        public void UseEmbedded() {
            if (File.Exists(Pointer("current"))) File.Delete(Pointer("current"));
            if (File.Exists(Pointer("pending"))) File.Delete(Pointer("pending"));
        }

        public bool HasObject(string sha256, long expectedSize) {
            if (!ContentManifest.IsHash(sha256) || expectedSize < 0) return false;
            string path = ObjectPath(sha256);
            return File.Exists(path) && new FileInfo(path).Length == expectedSize;
        }

        public void ImportObject(string sourceFile, string expectedSha256, long expectedSize, bool moveSource = true) {
            if (!ContentManifest.IsHash(expectedSha256) || expectedSize < 0)
                throw new InvalidDataException("无效的对象元数据。");
            if (!File.Exists(sourceFile) || new FileInfo(sourceFile).Length != expectedSize)
                throw new InvalidDataException("内容对象大小不符：" + expectedSha256);
            string actual = ContentManifest.HashFile(sourceFile);
            if (!string.Equals(actual, expectedSha256, StringComparison.Ordinal))
                throw new InvalidDataException("内容对象校验值不符：" + expectedSha256);
            string target = ObjectPath(expectedSha256);
            if (File.Exists(target) && new FileInfo(target).Length == expectedSize) {
                if (moveSource && !string.Equals(Path.GetFullPath(sourceFile), Path.GetFullPath(target), StringComparison.OrdinalIgnoreCase))
                    File.Delete(sourceFile);
                return;
            }
            string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                if (moveSource) File.Move(sourceFile, staged);
                else File.Copy(sourceFile, staged, true);
                AtomicMove(staged, target);
            } catch {
                if (File.Exists(staged)) File.Delete(staged);
                throw;
            }
        }

        public void ImportIndex(string sourceFile, ContentManifest manifest) {
            if (!File.Exists(sourceFile) || new FileInfo(sourceFile).Length != manifest.indexSizeBytes
                || ContentManifest.HashFile(sourceFile) != manifest.indexSha256)
                throw new InvalidDataException("内容索引大小或校验值不符。");
            string target = ManifestPath(manifest.indexSha256);
            string staged = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try {
                File.Copy(sourceFile, staged, true);
                AtomicMove(staged, target);
            } catch {
                if (File.Exists(staged)) File.Delete(staged);
                throw;
            }
        }

        public ContentFile[] MissingObjects(ContentIndex index) {
            ValidateIndexStructure(index);
            var seen = new Dictionary<string, ContentFile>(StringComparer.Ordinal);
            var missing = new List<ContentFile>();
            foreach (var file in index.files) {
                if (seen.TryGetValue(file.sha256, out var existing)) {
                    if (existing.size != file.size) throw new InvalidDataException("内容索引对象大小冲突：" + file.path);
                    continue;
                }
                seen.Add(file.sha256, file);
                if (!HasObject(file.sha256, file.size)) missing.Add(file);
            }
            return missing.ToArray();
        }

        public ContentIndex ExtractSeed(string zip, ContentManifest manifest, Func<string, ContentIndex> parseIndex, Action<float> progress = null) {
            if (parseIndex == null) throw new ArgumentNullException(nameof(parseIndex));
            using (var archive = ZipFile.OpenRead(zip)) {
                if (archive.Entries.Count > 50001) throw new InvalidDataException("初始内容文件数量异常。");
                var indexEntry = archive.GetEntry("content-index.json");
                if (indexEntry == null || indexEntry.Length != manifest.indexSizeBytes)
                    throw new InvalidDataException("初始内容缺少有效索引。");
                byte[] indexBytes;
                using (var stream = indexEntry.Open())
                using (var memory = new MemoryStream((int)manifest.indexSizeBytes)) {
                    stream.CopyTo(memory);
                    indexBytes = memory.ToArray();
                }
                if (indexBytes.Length != manifest.indexSizeBytes || ContentManifest.HashBytes(indexBytes) != manifest.indexSha256)
                    throw new InvalidDataException("初始内容索引校验失败。");
                string indexText = Encoding.UTF8.GetString(indexBytes);
                var index = parseIndex(indexText);
                ValidateIndexStructure(index);
                if (index.releaseVersion != manifest.releaseVersion
                    || index.baseVersion != manifest.baseVersion
                    || index.baseline != manifest.baseline
                    || index.files.Length != manifest.fileCount
                    || index.files.Sum(f => f.size) != manifest.unpackedBytes)
                    throw new InvalidDataException("初始内容索引与发布清单不符。");

                var byPath = index.files.ToDictionary(f => f.path, StringComparer.Ordinal);
                long processed = 0, total = Math.Max(1, manifest.unpackedBytes);
                var buffer = new byte[131072];
                foreach (var entry in archive.Entries) {
                    if (entry.FullName.EndsWith("/", StringComparison.Ordinal) || entry.FullName == "content-index.json") continue;
                    ValidateRelativePath(entry.FullName);
                    if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000)
                        throw new InvalidDataException("内容包包含链接。");
                    if (!byPath.TryGetValue(entry.FullName, out var expected))
                        throw new InvalidDataException("初始内容包含未登记文件：" + entry.FullName);
                    if (entry.Length != expected.size)
                        throw new InvalidDataException("初始内容文件大小不符：" + entry.FullName);
                    if (HasObject(expected.sha256, expected.size)) {
                        processed += expected.size;
                        progress?.Invoke((float)processed / total);
                        continue;
                    }
                    string target = ObjectPath(expected.sha256);
                    string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                    try {
                        long written = 0;
                        using (var sha = SHA256.Create())
                        using (var source = entry.Open())
                        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write)) {
                            int count;
                            while ((count = source.Read(buffer, 0, buffer.Length)) != 0) {
                                output.Write(buffer, 0, count);
                                sha.TransformBlock(buffer, 0, count, buffer, 0);
                                written += count;
                                processed += count;
                                progress?.Invoke((float)processed / total);
                            }
                            sha.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
                            if (written != expected.size || ContentManifest.Hex(sha.Hash) != expected.sha256)
                                throw new InvalidDataException("初始内容文件损坏：" + entry.FullName);
                        }
                        AtomicMove(temp, target);
                    } catch {
                        if (File.Exists(temp)) File.Delete(temp);
                        throw;
                    }
                }
                VerifyIndex(index, false);
                AtomicWrite(ManifestPath(manifest.indexSha256), indexText);
                progress?.Invoke(1f);
                return index;
            }
        }

        public void VerifyIndex(ContentIndex index, bool hashFiles = true, Action<float> progress = null) {
            ValidateIndexStructure(index);
            var unique = new List<ContentFile>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in index.files) {
                if (seen.Add(file.sha256)) unique.Add(file);
            }
            long total = Math.Max(1, unique.Sum(f => f.size)), verified = 0;
            foreach (var file in unique) {
                string path = ObjectPath(file.sha256);
                if (!File.Exists(path) || new FileInfo(path).Length != file.size || (hashFiles && ContentManifest.HashFile(path,
                    progress == null ? (Action<long, long>)null : (read, size) => progress((float)(verified + read) / total)) != file.sha256))
                    throw new InvalidDataException("内容文件损坏：" + file.path);
                verified += file.size;
                if (!hashFiles) progress?.Invoke((float)verified / total);
            }
        }

        public void Prune(Func<string, ContentIndex> parseIndex) {
            var keepManifests = new HashSet<string>(
                new[] { Current, Previous, Next }.Where(ContentManifest.IsHash), StringComparer.Ordinal);
            var keepObjects = new HashSet<string>(StringComparer.Ordinal);
            foreach (string id in keepManifests) {
                string path = ManifestPath(id);
                if (!File.Exists(path)) continue;
                try {
                    var index = parseIndex(File.ReadAllText(path));
                    if (index?.files != null) {
                        foreach (var file in index.files) {
                            if (ContentManifest.IsHash(file.sha256)) keepObjects.Add(file.sha256);
                        }
                    }
                } catch {
                    // Preserve objects if a referenced manifest cannot be parsed.
                    return;
                }
            }
            foreach (string file in Directory.GetFiles(ManifestsDir)) {
                string name = Path.GetFileName(file);
                if (name.EndsWith(".json", StringComparison.Ordinal)
                    && ContentManifest.IsHash(name.Substring(0, name.Length - 5))
                    && !keepManifests.Contains(name.Substring(0, name.Length - 5))) {
                    File.Delete(file);
                }
            }
            foreach (string file in Directory.GetFiles(ObjectsDir)) {
                string name = Path.GetFileName(file);
                if (ContentManifest.IsHash(name) && !keepObjects.Contains(name)) File.Delete(file);
                else if (name.EndsWith(".tmp", StringComparison.Ordinal)) File.Delete(file);
            }
            foreach (string file in Directory.GetFiles(DownloadsDir)) {
                string name = Path.GetFileName(file);
                int dot = name.IndexOf('.');
                string hash = dot > 0 ? name.Substring(0, dot) : name;
                if (ContentManifest.IsHash(hash) && keepObjects.Contains(hash)) File.Delete(file);
            }
            // Clean up legacy per-release hash directories from schema v1 if any exist.
            foreach (string dir in Directory.GetDirectories(Root)) {
                string name = Path.GetFileName(dir);
                if (ContentManifest.IsHash(name)) Directory.Delete(dir, true);
            }
        }

        public static void ValidateIndexStructure(ContentIndex index) {
            if (index == null || index.files == null || index.files.Length == 0 || index.files.Length > 50000)
                throw new InvalidDataException("内容索引无效。");
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in index.files) {
                if (file == null || file.size < 0 || !ContentManifest.IsHash(file.sha256))
                    throw new InvalidDataException("内容索引条目无效。");
                ValidateRelativePath(file.path);
                if (!paths.Add(file.path)) throw new InvalidDataException("内容索引存在重复路径：" + file.path);
            }
            foreach (var required in (index.assemblies ?? Array.Empty<string>()).Select(n => "code/" + n)
                .Concat((index.metadata ?? Array.Empty<string>()).Select(n => "metadata/" + n))
                .Concat(index.bundles ?? Array.Empty<string>())) {
                if (!paths.Contains(required)) throw new InvalidDataException("内容索引缺少文件：" + required);
            }
        }

        public static void ValidateRelativePath(string relative) {
            if (string.IsNullOrEmpty(relative) || relative.Contains("\\") || relative.Contains(":")
                || relative.Split('/').Any(x => x == ".." || x == "." || x.Length == 0) || Path.IsPathRooted(relative))
                throw new InvalidDataException("非法内容路径。");
        }

        public static string SafePath(string root, string relative) {
            ValidateRelativePath(relative);
            string fullRoot = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string full = Path.GetFullPath(Path.Combine(root, relative));
            if (!full.StartsWith(fullRoot, StringComparison.Ordinal)) throw new InvalidDataException("非法内容路径。");
            return full;
        }
    }
}
