#if UNITY_EDITOR || DEVELOPMENT_BUILD
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using OmUpdate;
using UnityEngine;

public static class OmUpdateIncrementalValidation {
    public static string Run(string directory = null) {
        directory = directory ?? Path.Combine(Application.temporaryCachePath, "om-update-incremental-validation-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);
        var checks = new List<string>();
        void Check(bool ok, string name) { if (!ok) throw new Exception("Failed: " + name); checks.Add(name); }
        try {
            string baseline = new string('b', 64);
            using (var rsa = new RSACryptoServiceProvider(2048)) {
                string publicKey = rsa.ToXmlString(false);
                var store = new ContentStore(Path.Combine(directory, "store"));

                byte[] sharedFont = Encoding.UTF8.GetBytes("UnityFS-shared-fonts-v1-unchanged");
                byte[] uiV1 = Encoding.UTF8.GetBytes("UnityFS-ui-v1");
                byte[] codeV1 = Encoding.UTF8.GetBytes("MZ-assembly-v1");
                byte[] metaV1 = Encoding.UTF8.GetBytes("MZ-aot-meta-v1");

                ContentFile MakeFile(string p, byte[] data) => new ContentFile {
                    path = p, size = data.Length, sha256 = ContentManifest.HashBytes(data)
                };

                var indexV1 = new ContentIndex {
                    baseVersion = 4, releaseVersion = 41, baseline = baseline,
                    assemblies = new[] { "a00.dll" }, metadata = new[] { "a00.dll" },
                    bundles = new[] { "bundles/res_fonts", "bundles/res_ui_panels" },
                    scene = "Assets/Scenes/MainScene.unity",
                    files = new[] {
                        MakeFile("bundles/res_fonts", sharedFont),
                        MakeFile("bundles/res_ui_panels", uiV1),
                        MakeFile("code/a00.dll", codeV1),
                        MakeFile("metadata/a00.dll", metaV1),
                    }
                };
                string indexV1Json = JsonUtility.ToJson(indexV1, true);
                byte[] indexV1Bytes = Encoding.UTF8.GetBytes(indexV1Json);
                string indexV1Hash = ContentManifest.HashBytes(indexV1Bytes);
                var manifestV1 = new ContentManifest {
                    schemaVersion = 2, baseVersion = 4, releaseVersion = 41, baseline = baseline,
                    indexFile = "content-index-" + indexV1Hash + ".json",
                    indexSizeBytes = indexV1Bytes.Length, indexSha256 = indexV1Hash,
                    unpackedBytes = indexV1.files.Sum(f => f.size), fileCount = indexV1.files.Length,
                };
                manifestV1.signature = Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(manifestV1.SignedText()), "SHA256"));
                manifestV1.Validate(4, baseline, publicKey);
                Check(true, "v2 manifest RSA signature accepted");

                manifestV1.fileCount += 1;
                bool rejectedTamper = false;
                try { manifestV1.Validate(4, baseline, publicKey); } catch (InvalidDataException) { rejectedTamper = true; }
                manifestV1.fileCount -= 1;
                Check(rejectedTamper, "tampered v2 manifest rejected");

                // 1. Seed extraction populates CAS object pool and activates v1.
                string seedZip = Path.Combine(directory, "embedded-seed.zip");
                using (var zip = ZipFile.Open(seedZip, ZipArchiveMode.Create)) {
                    void AddEntry(string name, byte[] bytes) {
                        var e = zip.CreateEntry(name);
                        using (var s = e.Open()) s.Write(bytes, 0, bytes.Length);
                    }
                    AddEntry("content-index.json", indexV1Bytes);
                    AddEntry("bundles/res_fonts", sharedFont);
                    AddEntry("bundles/res_ui_panels", uiV1);
                    AddEntry("code/a00.dll", codeV1);
                    AddEntry("metadata/a00.dll", metaV1);
                }
                var extracted = store.ExtractSeed(seedZip, manifestV1, JsonUtility.FromJson<ContentIndex>);
                store.VerifyIndex(extracted, true);
                store.Activate(manifestV1.indexSha256);
                store.Confirm();
                Check(store.Current == manifestV1.indexSha256, "seed extracted and activated in CAS store");

                // 2. Build v2 where only code and ui changed; fonts and metadata stay identical.
                byte[] uiV2 = Encoding.UTF8.GetBytes("UnityFS-ui-v2-updated");
                byte[] codeV2 = Encoding.UTF8.GetBytes("MZ-assembly-v2-hotfix");
                var indexV2 = new ContentIndex {
                    baseVersion = 4, releaseVersion = 42, baseline = baseline,
                    assemblies = new[] { "a00.dll" }, metadata = new[] { "a00.dll" },
                    bundles = new[] { "bundles/res_fonts", "bundles/res_ui_panels" },
                    scene = "Assets/Scenes/MainScene.unity",
                    files = new[] {
                        MakeFile("bundles/res_fonts", sharedFont),
                        MakeFile("bundles/res_ui_panels", uiV2),
                        MakeFile("code/a00.dll", codeV2),
                        MakeFile("metadata/a00.dll", metaV1),
                    }
                };
                var missing = store.MissingObjects(indexV2);
                Check(missing.Length == 2, "only 2 changed objects reported missing");
                Check(missing.All(m => m.path == "bundles/res_ui_panels" || m.path == "code/a00.dll"),
                    "unchanged fonts and metadata reused from object pool");

                // 3. Reject corrupted object import, then import valid delta objects.
                string corruptFile = Path.Combine(directory, "corrupt.part");
                File.WriteAllBytes(corruptFile, Encoding.UTF8.GetBytes("bad-bytes-123"));
                bool rejectedCorrupt = false;
                try { store.ImportObject(corruptFile, missing[0].sha256, missing[0].size, false); } catch (InvalidDataException) { rejectedCorrupt = true; }
                Check(rejectedCorrupt, "corrupted delta object rejected");

                string uiV2Part = Path.Combine(directory, "uiV2.part");
                string codeV2Part = Path.Combine(directory, "codeV2.part");
                File.WriteAllBytes(uiV2Part, uiV2);
                File.WriteAllBytes(codeV2Part, codeV2);
                store.ImportObject(uiV2Part, ContentManifest.HashBytes(uiV2), uiV2.Length, true);
                store.ImportObject(codeV2Part, ContentManifest.HashBytes(codeV2), codeV2.Length, true);
                Check(store.MissingObjects(indexV2).Length == 0, "delta objects imported cleanly");

                string indexV2Json = JsonUtility.ToJson(indexV2, true);
                byte[] indexV2Bytes = Encoding.UTF8.GetBytes(indexV2Json);
                string indexV2Hash = ContentManifest.HashBytes(indexV2Bytes);
                var manifestV2 = new ContentManifest {
                    schemaVersion = 2, baseVersion = 4, releaseVersion = 42, baseline = baseline,
                    indexFile = "content-index-" + indexV2Hash + ".json",
                    indexSizeBytes = indexV2Bytes.Length, indexSha256 = indexV2Hash,
                    unpackedBytes = indexV2.files.Sum(f => f.size), fileCount = indexV2.files.Length,
                };
                manifestV2.signature = Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(manifestV2.SignedText()), "SHA256"));
                string indexV2File = Path.Combine(directory, "indexV2.json");
                File.WriteAllBytes(indexV2File, indexV2Bytes);
                store.ImportIndex(indexV2File, manifestV2);
                store.VerifyIndex(indexV2, true);

                // 4. Crash rollback restores v1 before Confirm.
                store.StageNext(indexV2Hash);
                string next = store.ConsumeNext();
                Check(next == indexV2Hash, "next pointer consumed");
                store.Activate(next);
                Check(store.Pending && store.Current == indexV2Hash && store.Previous == indexV1Hash, "pending activation tracks previous");
                store.Recover();
                Check(!store.Pending && store.Current == indexV1Hash, "crash recovery rolls back to previous release");

                // 5. Re-activate v2, confirm, then publish v3 and verify Prune keeps current+previous and deletes v1-only objects.
                store.Activate(indexV2Hash);
                store.Confirm();
                byte[] codeV3 = Encoding.UTF8.GetBytes("MZ-assembly-v3-latest");
                string codeV3Part = Path.Combine(directory, "codeV3.part");
                File.WriteAllBytes(codeV3Part, codeV3);
                store.ImportObject(codeV3Part, ContentManifest.HashBytes(codeV3), codeV3.Length, true);
                var indexV3 = new ContentIndex {
                    baseVersion = 4, releaseVersion = 43, baseline = baseline,
                    assemblies = new[] { "a00.dll" }, metadata = new[] { "a00.dll" },
                    bundles = new[] { "bundles/res_fonts", "bundles/res_ui_panels" },
                    scene = "Assets/Scenes/MainScene.unity",
                    files = new[] {
                        MakeFile("bundles/res_fonts", sharedFont),
                        MakeFile("bundles/res_ui_panels", uiV2),
                        MakeFile("code/a00.dll", codeV3),
                        MakeFile("metadata/a00.dll", metaV1),
                    }
                };
                byte[] indexV3Bytes = Encoding.UTF8.GetBytes(JsonUtility.ToJson(indexV3, true));
                string indexV3Hash = ContentManifest.HashBytes(indexV3Bytes);
                var manifestV3 = new ContentManifest {
                    schemaVersion = 2, baseVersion = 4, releaseVersion = 43, baseline = baseline,
                    indexFile = "content-index-" + indexV3Hash + ".json",
                    indexSizeBytes = indexV3Bytes.Length, indexSha256 = indexV3Hash,
                    unpackedBytes = indexV3.files.Sum(f => f.size), fileCount = indexV3.files.Length,
                };
                manifestV3.signature = Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(manifestV3.SignedText()), "SHA256"));
                string indexV3File = Path.Combine(directory, "indexV3.json");
                File.WriteAllBytes(indexV3File, indexV3Bytes);
                store.ImportIndex(indexV3File, manifestV3);
                store.Activate(indexV3Hash);
                store.Confirm();
                store.Prune(JsonUtility.FromJson<ContentIndex>);

                Check(!File.Exists(store.ManifestPath(indexV1Hash)), "v1 manifest pruned");
                Check(!File.Exists(store.ObjectPath(ContentManifest.HashBytes(uiV1))), "v1-only ui object pruned");
                Check(!File.Exists(store.ObjectPath(ContentManifest.HashBytes(codeV1))), "v1-only code object pruned");
                Check(File.Exists(store.ObjectPath(ContentManifest.HashBytes(sharedFont))), "shared font preserved");
                Check(File.Exists(store.ObjectPath(ContentManifest.HashBytes(codeV2))), "previous v2 code preserved for rollback");
                Check(File.Exists(store.ObjectPath(ContentManifest.HashBytes(codeV3))), "current v3 code preserved");

                // 6. DownloadFiles resumable merge check.
                string dlFile = Path.Combine(directory, "resume.part");
                var dl = new DownloadFiles(dlFile, "id-1", 10);
                File.WriteAllBytes(dl.Piece, Encoding.ASCII.GetBytes("01234"));
                Check(dl.RecordResponse(200, null, 0), "200 response accepted");
                dl.Merge();
                Check(dl.Length == 5, "first chunk merged");
                File.WriteAllBytes(dl.Piece, Encoding.ASCII.GetBytes("56789"));
                Check(dl.RecordResponse(206, "bytes 5-9/10", 5), "206 partial response accepted");
                dl.Merge();
                Check(dl.Length == 10 && File.ReadAllText(dlFile) == "0123456789", "resumed chunk merged accurately");
            }
            return JsonConvert.SerializeObject(new { passed = checks.Count, checks });
        } finally {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
#endif
