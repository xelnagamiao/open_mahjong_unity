#if UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using OmUpdate;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.Compilation;
using UnityEditor.SceneManagement;
using UnityEngine;

// Runs in the independent Android build copy only. No SDK is installed into
// the source project, and normal Windows/WebGL build profiles stay untouched.
public static class AndroidContentBuild {
    // AssetBundle scene processors receive a null BuildReport. Keep their
    // release behavior identical to BuildPlayer without affecting Play Mode.
    public static bool BuildingContentBundles { get; private set; }
    public static bool BuildingBootstrapPlayer { get; private set; }
    static string Arg(string name) {
        var args = Environment.GetCommandLineArgs(); int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
    static string Work => Path.GetFullPath(Arg("-omWork") ?? throw new BuildFailedException("Missing -omWork"));
    static string Output => Path.GetFullPath(Arg("-omOutput") ?? throw new BuildFailedException("Missing -omOutput"));
    static bool Validation => Environment.GetCommandLineArgs().Contains("-omValidation");
    static string BundleCache => Path.Combine(Work, Validation ? "validation-bundle-cache" : "bundle-cache", ConfigManager.base_version.ToString(), "bundles");
    static Type Sdk(string name) => AppDomain.CurrentDomain.GetAssemblies().Select(a => a.GetType(name)).FirstOrDefault(t => t != null)
        ?? throw new BuildFailedException("HybridCLR SDK is not installed in the independent build copy: " + name);
    static object Invoke(string type, string method, params object[] args) {
        var methods = Sdk(type).GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == method && m.GetParameters().Length == args.Length);
        foreach (var m in methods) {
            if (m.GetParameters().Select((p, i) => args[i] == null || p.ParameterType.IsInstanceOfType(args[i])).All(v => v)) return m.Invoke(null, args);
        }
        throw new MissingMethodException(type, method);
    }
    static object Settings {
        get { var t = Sdk("HybridCLR.Settings.HybridCLRSettings"); return t.GetProperty("instance", BindingFlags.Public | BindingFlags.Static | BindingFlags.FlattenHierarchy).GetValue(null); }
    }
    static void Configure() {
        string project = Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        if (!project.Replace('\\', '/').Contains("/.om_workspace/")) throw new BuildFailedException("Android content builds require an isolated .om_workspace project.");
        if (EditorUserBuildSettings.activeBuildTarget != BuildTarget.Android) throw new BuildFailedException("Android must be the active build target.");
        if (Validation) {
            PlayerSettings.SetApplicationIdentifier(NamedBuildTarget.Android, "cn.salasasa.local.contentupdate");
            PlayerSettings.companyName = "OMU Local Validation";
            PlayerSettings.productName = "Android Content Update Validation";
            PlayerSettings.Android.targetArchitectures = AndroidArchitecture.X86_64;
            PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
        }
        var settings = Settings;
        settings.GetType().GetField("enable").SetValue(settings, true);
        var assemblies = CompilationPipeline.GetAssemblies(AssembliesType.Player)
            .Where(a => a.sourceFiles.Any(f => f.Replace('\\', '/').StartsWith("Assets/", StringComparison.Ordinal)
                    || f.Replace('\\', '/').StartsWith(Application.dataPath.Replace('\\', '/') + "/", StringComparison.OrdinalIgnoreCase))
                && !a.name.StartsWith("OmUpdate.", StringComparison.Ordinal))
            .Select(a => a.name).Distinct().OrderBy(s => s).ToArray();
        if (!assemblies.Contains("Assembly-CSharp")) throw new BuildFailedException("Game assemblies were not discovered; refusing an empty hot-update package.");
        Debug.Log("[AndroidContent] hot-update assemblies: " + string.Join(", ", assemblies));
        settings.GetType().GetField("hotUpdateAssemblies").SetValue(settings, assemblies);
        Sdk("HybridCLR.Settings.HybridCLRSettings").GetMethod("Save").Invoke(null, null);
        if (PlayerSettings.GetScriptingBackend(NamedBuildTarget.Android) != ScriptingImplementation.IL2CPP)
            PlayerSettings.SetScriptingBackend(NamedBuildTarget.Android, ScriptingImplementation.IL2CPP);
        if (PlayerSettings.GetApiCompatibilityLevel(NamedBuildTarget.Android) != ApiCompatibilityLevel.NET_Unity_4_8)
            PlayerSettings.SetApiCompatibilityLevel(NamedBuildTarget.Android, ApiCompatibilityLevel.NET_Unity_4_8);
        // Game scenes/components arrive from content bundles. The fixed APK
        // must retain native engine types that its bootstrap scene never uses.
        PlayerSettings.stripEngineCode = false;
        var installerType = Sdk("HybridCLR.Installer.InstallerController");
        var installer = Activator.CreateInstance(installerType);
        if (!(bool)installerType.GetMethod("HasInstalledHybridCLR").Invoke(installer, null)
            || !Equals(installerType.GetProperty("InstalledLibil2cppVersion").GetValue(installer), installerType.GetProperty("PackageVersion").GetValue(installer))) {
            // Respect the repository's read-only README rule even inside ignored
            // build copies: archive preparation and copies explicitly exclude them.
            var util = Sdk("HybridCLR.SettingsUtil");
            string local = (string)util.GetProperty("LocalUnityDataDir").GetValue(null);
            string il2cpp = (string)util.GetProperty("LocalIl2CppDir").GetValue(null);
            if (Directory.Exists(local)) {
                string archive = Path.GetFullPath(Path.Combine(Work, "native-archives", Guid.NewGuid().ToString("N")));
                if (!Path.GetFullPath(local).StartsWith(Work + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                    || !archive.StartsWith(Work + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) throw new BuildFailedException("Unexpected native cache location.");
                Directory.CreateDirectory(Path.GetDirectoryName(archive)); Directory.Move(local, archive);
            }
            CopyTree(Path.Combine(EditorApplication.applicationContentsPath, "MonoBleedingEdge"), Path.Combine(local, "MonoBleedingEdge"));
            CopyTree(Path.Combine(EditorApplication.applicationContentsPath, "il2cpp"), il2cpp, "libil2cpp");
            CopyTree(Path.Combine(Work, "NativeRuntimeSource", "libil2cpp"), Path.Combine(il2cpp, "libil2cpp"));
            installerType.GetMethod("WriteLocalVersion", BindingFlags.Public | BindingFlags.Instance).Invoke(installer, null);
            if (!(bool)installerType.GetMethod("HasInstalledHybridCLR").Invoke(installer, null)) throw new BuildFailedException("HybridCLR native runtime installation did not complete.");
        }
    }
    static void CopyTree(string source, string destination, string skipRootDirectory = null) {
        Directory.CreateDirectory(destination);
        foreach (var file in Directory.GetFiles(source)) {
            if (Path.GetFileName(file).StartsWith("README", StringComparison.OrdinalIgnoreCase)) continue;
            File.Copy(file, Path.Combine(destination, Path.GetFileName(file)), true);
        }
        foreach (var dir in Directory.GetDirectories(source))
            if (Path.GetFileName(dir) != skipRootDirectory) CopyTree(dir, Path.Combine(destination, Path.GetFileName(dir)));
    }
    [Serializable] sealed class Baseline {
        public int baseVersion; public string fingerprint; public string bridgeHash;
        public string[] metadata; public string publicKey;
    }
    static string HashText(string text) { using (var sha = SHA256.Create()) return ContentManifest.Hex(sha.ComputeHash(Encoding.UTF8.GetBytes(text))); }
    static string NativeFingerprint() {
        var files = Directory.GetFiles("Assets/AndroidUpdate", "*", SearchOption.AllDirectories)
            .Concat(Directory.Exists("Assets/Plugins/Android") ? Directory.GetFiles("Assets/Plugins/Android", "*", SearchOption.AllDirectories) : Array.Empty<string>())
            .Where(f => !f.EndsWith(".meta", StringComparison.OrdinalIgnoreCase)
                && !f.Replace('\\', '/').EndsWith("/AndroidBootstrap.unity", StringComparison.Ordinal)
                && !Path.GetFileName(f).StartsWith("README", StringComparison.OrdinalIgnoreCase))
            .Concat(new[] { "Packages/packages-lock.json" }).OrderBy(f => f, StringComparer.Ordinal);
        return HashText(Application.unityVersion + "\n" + PlayerSettings.Android.targetArchitectures + "\n"
            + PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android) + "\n"
            + PlayerSettings.Android.minSdkVersion + ":" + PlayerSettings.Android.targetSdkVersion + ":"
            + PlayerSettings.stripEngineCode + ":" + PlayerSettings.GetManagedStrippingLevel(NamedBuildTarget.Android) + "\n"
            + string.Join(",", PlayerSettings.GetGraphicsAPIs(BuildTarget.Android).Select(a => a.ToString())) + "\n"
            + string.Join("\n", files.Select(f => f.Replace('\\', '/') + ":" + ContentManifest.HashFile(f))));
    }
    static void FrameworkPreservation(string baseRoot, bool create) {
        foreach (string field in new[] { "outputLinkFile", "outputAOTGenericReferenceFile" }) {
            string relative = (string)Settings.GetType().GetField(field).GetValue(Settings);
            string live = ContentStore.SafePath(Application.dataPath, relative.Replace('\\', '/'));
            if (Path.GetFileName(live).StartsWith("README", StringComparison.OrdinalIgnoreCase)) throw new BuildFailedException("Invalid generated framework file.");
            string archive = Path.Combine(baseRoot, "preservation", field);
            string from = create ? live : archive, to = create ? archive : live;
            if (!File.Exists(from)) throw new BuildFailedException("Framework preservation file is missing: " + from);
            Directory.CreateDirectory(Path.GetDirectoryName(to));
            File.Copy(from, to, true);
            if (File.Exists(from + ".meta")) File.Copy(from + ".meta", to + ".meta", true);
        }
        if (!create) AssetDatabase.Refresh();
    }
    static string BridgeHash() {
        string[] files = Directory.GetFiles("Library/HybridCLR", "*", SearchOption.AllDirectories)
            .Where(f => f.Replace('\\', '/').Contains("/hybridclr/generated/") && (f.EndsWith(".cpp") || f.EndsWith(".h") || f.EndsWith(".inc")))
            .OrderBy(f => Path.GetFileName(f), StringComparer.Ordinal).ToArray();
        if (files.Length == 0) throw new BuildFailedException("HybridCLR method bridges were not generated.");
        return HashText(string.Join("\n", files.Select(f => Path.GetFileName(f) + ":" + ContentManifest.HashFile(f))));
    }
    public static void BuildApk() => Run(true);
    public static void BuildContent() => Run(false);
    [Serializable] sealed class UnpublishedApkReceipt {
        public string status, candidateApk, candidateSha256, publishedSha256;
        public int releaseVersion, baseVersion, versionCode, publishedCode, publishedReleaseVersion, publishedBaseVersion;
    }
    static int AllocateApkCode(int lastCode) {
        string receiptPath = Arg("-omUnpublishedApkReceipt");
        // A manually raised Player Settings code is already the requested next code.
        if (receiptPath == null) return Math.Max(checked(lastCode + 1), PlayerSettings.Android.bundleVersionCode);
        var repo = new DirectoryInfo(Work);
        while (repo != null && !File.Exists(Path.Combine(repo.FullName, "other/UnityBatchBuild/outputs.json"))) repo = repo.Parent;
        if (repo == null || Validation) throw new BuildFailedException("Unpublished APK replacement requires a private release build.");
        string privateRoot = Path.GetFullPath(Path.Combine(repo.FullName, ".om_workspace")) + Path.DirectorySeparatorChar;
        bool IsPrivate(string path) => !string.IsNullOrEmpty(path) && Path.GetFullPath(path).StartsWith(privateRoot, StringComparison.OrdinalIgnoreCase);
        if (!IsPrivate(receiptPath) || !IsPrivate(Output)) throw new BuildFailedException("Replacement receipt and output must be private.");
        var r = JsonUtility.FromJson<UnpublishedApkReceipt>(File.ReadAllText(receiptPath));
        string livePath = Arg("-omPublishedApk");
        if (r == null || r.status != "verified-unpublished" || !IsPrivate(r.candidateApk) || string.IsNullOrEmpty(livePath) || IsPrivate(livePath) ||
            Path.GetFullPath(Path.GetDirectoryName(r.candidateApk)).Equals(Path.GetFullPath(Output), StringComparison.OrdinalIgnoreCase) ||
            r.baseVersion != ConfigManager.base_version || r.releaseVersion != ConfigManager.releaseVersion ||
            r.versionCode != lastCode || r.versionCode != PlayerSettings.Android.bundleVersionCode || r.publishedCode <= 0 || r.versionCode != checked(r.publishedCode + 1)) {
            throw new BuildFailedException("APK replacement receipt does not identify the current unpublished version-code reservation.");
        }
        string package = PlayerSettings.GetApplicationIdentifier(NamedBuildTarget.Android);
        AndroidUpdateManifest Check(string path, string hash, int code) {
            var m = JsonUtility.FromJson<AndroidUpdateManifest>(File.ReadAllText(Path.Combine(Path.GetDirectoryName(path), "android-update.json")));
            if (m == null || m.schemaVersion != 1 || m.packageName != package || m.file != Path.GetFileName(path) || m.versionCode != code ||
                m.sizeBytes != new FileInfo(path).Length || m.sha256 != hash || ContentManifest.HashFile(path) != hash) {
                throw new BuildFailedException("APK replacement proof does not match the APK and its manifest.");
            }
            return m;
        }
        var previous = Check(livePath, r.publishedSha256, r.publishedCode);
        var priorCandidate = Check(r.candidateApk, r.candidateSha256, r.versionCode);
        bool baselineVerified = previous.baseVersion == r.baseVersion;
        if (!baselineVerified && previous.baseVersion > 0 && previous.baseVersion == r.publishedBaseVersion && previous.releaseVersion == r.publishedReleaseVersion &&
            (long)previous.baseVersion + 1 == r.baseVersion && (long)previous.releaseVersion + 1 == r.releaseVersion) {
            var saved = JsonUtility.FromJson<Baseline>(File.ReadAllText(Path.Combine(Work, "baselines", r.baseVersion.ToString(), "baseline.json")));
            using (var archive = ZipFile.OpenRead(r.candidateApk)) {
                var entry = archive.GetEntry("assets/OmUpdate/boot.json");
                if (entry != null && entry.Length > 0 && entry.Length <= 65536) using (var reader = new StreamReader(entry.Open())) {
                    var boot = JsonUtility.FromJson<BootSettings>(reader.ReadToEnd());
                    baselineVerified = saved != null && saved.baseVersion == r.baseVersion && saved.fingerprint == NativeFingerprint() && !string.IsNullOrEmpty(saved.publicKey) &&
                        boot != null && boot.baseVersion == r.baseVersion && boot.releaseVersion == r.releaseVersion && boot.baseline == saved.fingerprint && boot.publicKey == saved.publicKey;
                }
            }
        }
        if (priorCandidate.releaseVersion != r.releaseVersion || priorCandidate.baseVersion != r.baseVersion ||
            previous.releaseVersion >= r.releaseVersion || !baselineVerified || r.candidateSha256 == r.publishedSha256) {
            throw new BuildFailedException("Only the newest private candidate for a release not yet published may reuse its code.");
        }
        return lastCode;
    }
    const string BootScene = "Assets/AndroidUpdate/AndroidBootstrap.unity";
    static void PrepareBootstrapScene() {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
        new GameObject("AndroidContentBoot").AddComponent<ContentBoot>();
        EditorSceneManager.SaveScene(scene, BootScene);
        // The AOT export needs the framework and generated linker references;
        // game scenes are built into the content bundles, outside the APK.
        EditorBuildSettings.scenes = new[] { new EditorBuildSettingsScene(BootScene, true) };
    }
    static void Run(bool apk) {
        try {
            Configure();
            // Both content-only updates and full APKs pack the game before building the shell.
            HandTileAtlasBuild.ValidateSharedPacks();
            string baseRoot = Path.Combine(Work, Validation ? "validation-baselines" : "baselines", ConfigManager.base_version.ToString());
            Directory.CreateDirectory(baseRoot);
            string baselineFile = Path.Combine(baseRoot, "baseline.json");
            Baseline previous = File.Exists(baselineFile) ? JsonUtility.FromJson<Baseline>(File.ReadAllText(baselineFile)) : null;
            if (!apk && previous == null) throw new BuildFailedException("No published framework baseline. Build Android APK first.");
            string native = NativeFingerprint();
            if (previous != null && previous.fingerprint != native) throw new BuildFailedException("Android framework changed. Increment base_version and build a new APK.");
            // A completed AOT export can survive a later packaging failure.
            // This checkpoint never authorizes a content-only publication.
            string checkpointFile = Path.Combine(baseRoot, "aot-ready.json");
            Baseline reusable = previous ?? (File.Exists(checkpointFile) ? JsonUtility.FromJson<Baseline>(File.ReadAllText(checkpointFile)) : null);
            if (reusable != null && reusable.fingerprint != native) reusable = null;
            bool freshFramework = reusable == null;
            if (apk) PrepareBootstrapScene();
            if (freshFramework) Invoke("HybridCLR.Commands.PrebuildCommand", "GenerateAll");
            else Invoke("HybridCLR.Commands.CompileDllCommand", "CompileDll", BuildTarget.Android, false);
            // Both content-only and subsequent APK builds reuse the framework's
            // AOT baseline, avoiding another clean player export for the same base.
            if (!freshFramework) {
                string archived = Path.Combine(baseRoot, "metadata");
                string expected = "Library/HybridCLR/AssembliesPostIl2CppStrip/Android";
                Directory.CreateDirectory(expected);
                foreach (var file in Directory.GetFiles(archived, "*.dll")) File.Copy(file, Path.Combine(expected, Path.GetFileName(file)), true);
                Invoke("HybridCLR.Commands.Il2CppDefGeneratorCommand", "GenerateIl2CppDef");
                Invoke("HybridCLR.Commands.MethodBridgeGeneratorCommand", "GenerateMethodBridgeAndReversePInvokeWrapper", BuildTarget.Android);
            }
            string bridge = BridgeHash();
            if (previous != null && bridge != previous.bridgeHash) throw new BuildFailedException("Native method bridges changed. Increment base_version and build an APK before publishing this content.");
            // A fresh source mirror removes SDK-generated assets. Keep the same
            // linker preservation when rebuilding an APK for an existing base.
            if (freshFramework || apk) FrameworkPreservation(baseRoot, freshFramework);
            string metadataSource = freshFramework ? "Library/HybridCLR/AssembliesPostIl2CppStrip/Android" : Path.Combine(baseRoot, "metadata");
            if (!Directory.Exists(metadataSource)) throw new BuildFailedException("AOT metadata is missing: " + metadataSource);
            var metadata = Directory.GetFiles(metadataSource, "*.dll").Select(Path.GetFileName).OrderBy(n => n).ToArray();
            if (metadata.Length == 0) throw new BuildFailedException("No AOT metadata was generated.");
            if (freshFramework) {
                Directory.CreateDirectory(Path.Combine(baseRoot, "metadata"));
                foreach (string name in metadata) File.Copy(Path.Combine(metadataSource, name), Path.Combine(baseRoot, "metadata", name), true);
            }
            string keyFile = Path.Combine(baseRoot, "signing-private.xml");
            if (!File.Exists(keyFile) && reusable != null) throw new BuildFailedException("Signing key is missing. Restore the original private key for this base_version.");
            using (var rsa = new RSACryptoServiceProvider(3072)) {
                rsa.PersistKeyInCsp = false;
                if (File.Exists(keyFile)) rsa.FromXmlString(File.ReadAllText(keyFile));
                else File.WriteAllText(keyFile, rsa.ToXmlString(true));
                string publicKey = rsa.ToXmlString(false);
                if (reusable != null && reusable.publicKey != publicKey) throw new BuildFailedException("Framework signing key does not match.");
                var baseline = new Baseline { baseVersion = ConfigManager.base_version, fingerprint = native, bridgeHash = bridge, metadata = metadata, publicKey = publicKey };
                if (previous == null) ContentStore.AtomicWrite(checkpointFile, JsonUtility.ToJson(baseline, true));
                string staging = Path.Combine(Work, "staging", Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(staging);
                ContentIndex index = Pack(staging, metadataSource, metadata, native);
                // Reject new AOT API references absent from the archived framework.
                CheckAotReferences(staging, baseRoot, freshFramework);
                string indexJsonPath = SealContentIndex(staging, index, out string indexSha256, out long indexSizeBytes, out long unpackedBytes);
                string publication = Path.Combine(Output, "hotupdate", ConfigManager.base_version.ToString(), ConfigManager.releaseVersion.ToString());
                string objectsDir = Path.Combine(Output, "hotupdate", "objects");
                Directory.CreateDirectory(publication);
                Directory.CreateDirectory(objectsDir);
                string indexFileName = "content-index-" + indexSha256 + ".json";
                var manifest = new ContentManifest {
                    schemaVersion = 2,
                    baseVersion = ConfigManager.base_version,
                    releaseVersion = ConfigManager.releaseVersion,
                    baseline = native,
                    indexFile = indexFileName,
                    indexSizeBytes = indexSizeBytes,
                    indexSha256 = indexSha256,
                    unpackedBytes = unpackedBytes,
                    fileCount = index.files.Length,
                };
                manifest.signature = Convert.ToBase64String(rsa.SignData(Encoding.UTF8.GetBytes(manifest.SignedText()), "SHA256"));
                string manifestFile = Path.Combine(publication, "content-update.json");
                if (File.Exists(manifestFile)) {
                    var old = JsonUtility.FromJson<ContentManifest>(File.ReadAllText(manifestFile));
                    if (old.indexSha256 != indexSha256) throw new BuildFailedException("This base/release version already has different content. Increment releaseVersion; published versions are immutable.");
                }
                PublishObjects(staging, index, objectsDir);
                string publishedIndexPath = Path.Combine(publication, indexFileName);
                CopyAtomic(indexJsonPath, publishedIndexPath);
                ContentStore.AtomicWrite(manifestFile, JsonUtility.ToJson(manifest, true));
                string seedZip = null;
                if (apk) {
                    seedZip = Path.Combine(staging, "../embedded-seed-" + Guid.NewGuid().ToString("N") + ".zip");
                    using (var archive = ZipFile.Open(seedZip, ZipArchiveMode.Create)) {
                        foreach (string file in Directory.GetFiles(staging, "*", SearchOption.AllDirectories).OrderBy(f => f, StringComparer.Ordinal)) {
                            var entry = archive.CreateEntry(file.Substring(staging.Length + 1).Replace('\\', '/'), System.IO.Compression.CompressionLevel.Optimal);
                            entry.LastWriteTime = new DateTimeOffset(1980, 1, 1, 0, 0, 0, TimeSpan.Zero);
                            using (var source = File.OpenRead(file)) using (var output = entry.Open()) source.CopyTo(output);
                        }
                    }
                    string seedHash = ContentManifest.HashFile(seedZip);
                    long seedSize = new FileInfo(seedZip).Length;
                    string embedded = "Assets/StreamingAssets/OmUpdate";
                    Directory.CreateDirectory(embedded);
                    foreach (string old in Directory.GetFiles(embedded, "*.zip")) {
                        string archive = Path.Combine(Work, "native-asset-staging-archives", Guid.NewGuid().ToString("N"));
                        Directory.CreateDirectory(archive);
                        File.Move(old, Path.Combine(archive, Path.GetFileName(old)));
                        if (File.Exists(old + ".meta")) File.Move(old + ".meta", Path.Combine(archive, Path.GetFileName(old) + ".meta"));
                    }
                    File.Copy(seedZip, Path.Combine(embedded, "embedded-seed.zip"), true);
                    File.Copy(manifestFile, Path.Combine(embedded, "content-update.json"), true);
                    File.WriteAllText(Path.Combine(embedded, "boot.json"), JsonUtility.ToJson(new BootSettings {
                        baseVersion = ConfigManager.base_version, releaseVersion = ConfigManager.releaseVersion, baseline = native,
                        publicKey = publicKey, api = (Validation ? "http://127.0.0.1:58680" : ConfigManager.webApiUrl.TrimEnd('/')) + "/api/client-updates/android", website = ConfigManager.mobileDownloadUrl,
                    }, true));
                    AssetDatabase.Refresh();
                    string apkCodeFile = Path.Combine(Work, Validation ? "validation-apk-version-code.txt" : "apk-version-code.txt");
                    int lastCode = File.Exists(apkCodeFile) ? int.Parse(File.ReadAllText(apkCodeFile)) : 0;
                    int nextCode = AllocateApkCode(lastCode);
                    PlayerSettings.Android.bundleVersionCode = nextCode;
                    ResetAndroidAssetStaging();
                    BuildReport report;
                    BuildingBootstrapPlayer = true;
                    try {
                        using (new BootstrapRenderPipelineScope())
                        using (new BundledGameBuild.ShellResourcesScope()) report = BuildPipeline.BuildPlayer(new BuildPlayerOptions { scenes = new[] { BootScene }, target = BuildTarget.Android,
                            assetBundleManifestPath = Path.Combine(BundleCache, "bundles.manifest"),
                            locationPathName = Path.Combine(Output, "open_mahjong_unity.apk"), options = BuildOptions.None });
                    } finally { BuildingBootstrapPlayer = false; }
                    if (report.summary.result != BuildResult.Succeeded) throw new BuildFailedException("Android APK build failed.");
                    ValidateApkLayout(Path.Combine(Output, "open_mahjong_unity.apk"), manifest, seedHash, seedSize);
                    ContentStore.AtomicWrite(apkCodeFile, nextCode.ToString());
                    ContentStore.AtomicWrite(baselineFile, JsonUtility.ToJson(baseline, true));
                }
                File.WriteAllText(Path.Combine(Output, "android-content-build-result.json"), JsonUtility.ToJson(new BuildResultInfo {
                    success = true, apk = apk, baseVersion = manifest.baseVersion, releaseVersion = manifest.releaseVersion,
                    manifest = manifestFile, sha256 = indexSha256, sizeBytes = unpackedBytes, fileCount = manifest.fileCount,
                }, true));
                Directory.Delete(staging, true);
                if (seedZip != null && File.Exists(seedZip)) File.Delete(seedZip);
                Debug.Log("ANDROID_CONTENT_BUILD_SUCCEEDED " + manifestFile);
            }
        } catch (Exception e) { Debug.LogException(e); throw; }
    }
    [Serializable] sealed class BuildResultInfo { public bool success, apk; public int baseVersion, releaseVersion, fileCount; public string manifest, sha256; public long sizeBytes; }
    // Global URP assets deserialize before ContentBoot can load the hot game
    // assembly. Keep their game-defined renderer features out of the shell.
    sealed class BootstrapRenderPipelineScope : IDisposable {
        readonly UnityEngine.Rendering.RenderPipelineAsset pipeline;
        readonly UnityEngine.Rendering.RenderPipelineAsset[] qualityPipelines;
        readonly int quality;
        UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset bootstrapPipeline;
        UnityEngine.Rendering.Universal.UniversalRendererData bootstrapRenderer;
        string temporaryFolder;
        bool restored;
        public BootstrapRenderPipelineScope() {
            pipeline = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
            quality = QualitySettings.GetQualityLevel();
            qualityPipelines = Enumerable.Range(0, QualitySettings.names.Length)
                .Select(QualitySettings.GetRenderPipelineAssetAt).ToArray();
            try {
                if (!Path.GetFullPath(".").Replace('\\', '/').Contains("/.om_workspace/"))
                    throw new BuildFailedException("Bootstrap render pipeline isolation requires an independent build copy.");
                var original = pipeline as UnityEngine.Rendering.Universal.UniversalRenderPipelineAsset;
                if (original == null) throw new BuildFailedException("The game URP asset is unavailable for bootstrap isolation.");
                string folderName = "OmBootstrapRenderPipeline_" + Guid.NewGuid().ToString("N");
                if (string.IsNullOrEmpty(AssetDatabase.CreateFolder("Assets", folderName)))
                    throw new BuildFailedException("Cannot create temporary bootstrap render pipeline folder.");
                temporaryFolder = "Assets/" + folderName;
                // Preserve URP/global-settings compatibility, but never clone
                // the game renderer or its hot-update feature sub-assets.
                bootstrapRenderer = ScriptableObject.CreateInstance<UnityEngine.Rendering.Universal.UniversalRendererData>();
                bootstrapRenderer.name = "Android Bootstrap Renderer";
                if (bootstrapRenderer.rendererFeatures.Count != 0)
                    throw new BuildFailedException("The fresh bootstrap renderer unexpectedly contains renderer features.");
                AssetDatabase.CreateAsset(bootstrapRenderer, temporaryFolder + "/Renderer.asset");
                bootstrapPipeline = UnityEngine.Object.Instantiate(original);
                bootstrapPipeline.name = "Android Bootstrap Pipeline";
                using (var serialized = new SerializedObject(bootstrapPipeline)) {
                    var renderers = serialized.FindProperty("m_RendererDataList");
                    var defaultRenderer = serialized.FindProperty("m_DefaultRendererIndex");
                    if (renderers == null || defaultRenderer == null)
                        throw new BuildFailedException("Unsupported URP renderer data layout.");
                    renderers.arraySize = 1;
                    renderers.GetArrayElementAtIndex(0).objectReferenceValue = bootstrapRenderer;
                    defaultRenderer.intValue = 0;
                    var legacyRenderer = serialized.FindProperty("m_RendererData");
                    if (legacyRenderer != null) legacyRenderer.objectReferenceValue = null;
                    serialized.ApplyModifiedPropertiesWithoutUndo();
                }
                AssetDatabase.CreateAsset(bootstrapPipeline, temporaryFolder + "/Pipeline.asset");
                AssetDatabase.SaveAssets();
                UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline = bootstrapPipeline;
                for (int i = 0; i < qualityPipelines.Length; ++i) {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = bootstrapPipeline;
                }
                QualitySettings.SetQualityLevel(quality, false);
                // AssetBundle shader processing can leave this singleton
                // caching the original game pipeline across the Player build.
                UnityEditor.Rendering.CoreBuildData.instance.Dispose();
            } catch { Dispose(); throw; }
        }
        public void Dispose() {
            if (restored) return;
            try {
                UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline = pipeline;
                for (int i = 0; i < qualityPipelines.Length; ++i) {
                    QualitySettings.SetQualityLevel(i, false);
                    QualitySettings.renderPipeline = qualityPipelines[i];
                }
                restored = true;
            } finally { QualitySettings.SetQualityLevel(quality, false); }
            UnityEditor.Rendering.CoreBuildData.instance.Dispose();
            if (temporaryFolder != null) {
                if (!AssetDatabase.DeleteAsset(temporaryFolder))
                    throw new BuildFailedException("Cannot remove temporary bootstrap render pipeline folder: " + temporaryFolder);
                temporaryFolder = null;
            }
            if (bootstrapPipeline != null && !AssetDatabase.Contains(bootstrapPipeline)) UnityEngine.Object.DestroyImmediate(bootstrapPipeline);
            if (bootstrapRenderer != null && !AssetDatabase.Contains(bootstrapRenderer)) UnityEngine.Object.DestroyImmediate(bootstrapRenderer);
            AssetDatabase.SaveAssets();
        }
    }
    [Serializable] sealed class ScriptingAssemblyRegistry { public string[] names; public int[] types; }
    static void ValidateApkLayout(string apk, ContentManifest expected, string expectedSeedSha256, long expectedSeedSize) {
        var currentPlayerFiles = new HashSet<string>(Directory.GetFiles("Library/PlayerDataCache/Android/Data", "*", SearchOption.AllDirectories)
            .Select(Path.GetFileName), StringComparer.Ordinal);
        using (var archive = ZipFile.OpenRead(apk)) {
            // HybridCLR patches this registry after Unity exports Player data.
            // Replaying asset copies can overwrite that patch while leaving a
            // valid APK whose hot-update scene scripts cannot deserialize.
            var registries = archive.Entries.Where(e => e.FullName == "assets/bin/Data/ScriptingAssemblies.json").ToArray();
            if (registries.Length != 1) throw new BuildFailedException("APK scripting assembly registry is missing or duplicated.");
            ScriptingAssemblyRegistry registry;
            try {
                using (var reader = new StreamReader(registries[0].Open()))
                    registry = JsonUtility.FromJson<ScriptingAssemblyRegistry>(reader.ReadToEnd());
            } catch (Exception error) { throw new BuildFailedException("APK scripting assembly registry is invalid: " + error.Message); }
            if (registry == null || registry.names == null || registry.types == null || registry.names.Length != registry.types.Length
                || registry.names.Any(string.IsNullOrEmpty) || registry.names.Distinct(StringComparer.Ordinal).Count() != registry.names.Length)
                throw new BuildFailedException("APK scripting assembly registry has invalid names/types pairs.");
            foreach (string assembly in (string[])Settings.GetType().GetField("hotUpdateAssemblies").GetValue(Settings)) {
                string name = assembly + ".dll";
                int at = Array.IndexOf(registry.names, name);
                if (at < 0 || registry.types[at] != 16)
                    throw new BuildFailedException("APK scripting assembly registry is missing the HybridCLR user assembly registration (type 16): " + name);
            }
            var payloads = archive.Entries.Where(e => e.FullName.StartsWith("assets/OmUpdate/", StringComparison.Ordinal) && e.FullName.EndsWith(".zip", StringComparison.Ordinal)).ToArray();
            if (payloads.Length != 1 || payloads[0].FullName != "assets/OmUpdate/embedded-seed.zip" || payloads[0].Length != expectedSeedSize)
                throw new BuildFailedException("APK contains missing or stale embedded seed content. Refusing to publish Android update metadata.");
            using (var sha = SHA256.Create()) using (var stream = payloads[0].Open())
                if (ContentManifest.Hex(sha.ComputeHash(stream)) != expectedSeedSha256) throw new BuildFailedException("APK embedded seed hash mismatch.");
            var embeddedManifest = archive.GetEntry("assets/OmUpdate/content-update.json");
            if (embeddedManifest == null) throw new BuildFailedException("APK is missing embedded content-update.json.");
            using (var reader = new StreamReader(embeddedManifest.Open())) {
                var parsed = JsonUtility.FromJson<ContentManifest>(reader.ReadToEnd());
                if (parsed == null || parsed.indexSha256 != expected.indexSha256 || parsed.schemaVersion != 2)
                    throw new BuildFailedException("APK embedded content-update.json does not match the published manifest.");
            }
            foreach (var entry in archive.Entries.Where(e => e.FullName.StartsWith("assets/bin/Data/", StringComparison.Ordinal))) {
                string name = Path.GetFileName(entry.FullName);
                int split = name.LastIndexOf(".split", StringComparison.Ordinal);
                if (split >= 0 && int.TryParse(name.Substring(split + 6), out _)) name = name.Substring(0, split);
                string guid = name.EndsWith(".resource", StringComparison.Ordinal) ? name.Substring(0, name.Length - 9) : name;
                if (guid.Length == 32 && guid.All(c => (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')) && !currentPlayerFiles.Contains(name))
                    throw new BuildFailedException("APK contains stale Player data from an earlier build: " + entry.FullName);
            }
        }
    }
    static void ResetAndroidAssetStaging() {
        // Incremental Gradle export can retain removed GUID files and previous
        // StreamingAssets ZIPs. Keep native compiler caches; reset only assets.
        string project = Path.GetFullPath(".").TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string assets = Path.GetFullPath("Library/Bee/Android/Prj/IL2CPP/Gradle/unityLibrary/src/main/assets");
        string archive = Path.GetFullPath(Path.Combine(Work, "native-asset-staging-archives", Guid.NewGuid().ToString("N"), "assets"));
        if (!project.Replace('\\', '/').Contains("/.om_workspace/")
            || !assets.StartsWith(project + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
            || !archive.StartsWith(Work.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
            throw new BuildFailedException("Unexpected Android asset staging path.");
        if (!Directory.Exists(assets)) return;
        if (Directory.GetFiles(assets, "*", SearchOption.AllDirectories).Any(p => Path.GetFileName(p).StartsWith("README", StringComparison.OrdinalIgnoreCase)))
            throw new BuildFailedException("Protected README found in generated Android staging.");
        Directory.CreateDirectory(Path.GetDirectoryName(archive));
        Directory.Move(assets, archive);
    }
    static string ResourceBundleName(string assetPath, string key, Type assetType) {
        if (assetType == typeof(Font) || assetType == typeof(TMPro.TMP_FontAsset)
            || assetPath.IndexOf("/TextMesh Pro/Resources/", StringComparison.OrdinalIgnoreCase) >= 0
            || key.StartsWith("font/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Localization/MixedFonts/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Localization/FontSources/", StringComparison.OrdinalIgnoreCase))
            return "res_fonts";
        if (key.StartsWith("Localization/", StringComparison.OrdinalIgnoreCase))
            return "res_localization";
        if (assetPath.IndexOf("/TaiseiCharacters/", StringComparison.OrdinalIgnoreCase) >= 0)
            return "res_characters";
        if (key.StartsWith("image/Board/", StringComparison.OrdinalIgnoreCase))
            return "res_image_board";
        if (key.StartsWith("image/UI/", StringComparison.OrdinalIgnoreCase))
            return "res_image_ui";
        if (key.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            return "res_image_misc";
        if (key.StartsWith("ActionButtons/", StringComparison.OrdinalIgnoreCase))
            return "res_actionbuttons";
        if (key.StartsWith("CreateRoomPanels/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("SettingsPages/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("UI/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Currency/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("TableActionEffects/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Icon/", StringComparison.OrdinalIgnoreCase))
            return "res_ui_panels";
        if (assetType == typeof(AudioClip) || key.StartsWith("Sound/", StringComparison.OrdinalIgnoreCase))
            return "res_sound";
        if (key.StartsWith("CardPackSources/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Qingque13/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Duocai/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Malaysia/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Vietnamese/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Washizu/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Hongque/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Countdown/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("TableDice/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("3D/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Effects/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Materials/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Shaders/", StringComparison.OrdinalIgnoreCase)
            || key.StartsWith("Animation/", StringComparison.OrdinalIgnoreCase))
            return "res_rules";
        return "res_misc";
    }
    static readonly string[] BundleOrder = {
        "res_fonts", "res_localization", "res_characters", "res_image_board", "res_image_ui",
        "res_image_misc", "res_actionbuttons", "res_ui_panels", "res_sound", "res_rules", "res_misc",
    };
    static ContentIndex Pack(string staging, string metadataSource, string[] metadata, string baseline) {
        var builds = new List<AssetBundleBuild>();
        var resources = new List<ResourceEntry>();
        var groupedAssets = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        foreach (string group in BundleOrder) groupedAssets[group] = new List<string>();
        foreach (string path in AssetDatabase.GetAllAssetPaths().Where(p => p.StartsWith("Assets/", StringComparison.Ordinal) && !AssetDatabase.IsValidFolder(p)).OrderBy(p => p, StringComparer.Ordinal)) {
            if (DevelopmentExpressionBuild.ExcludedFromRelease(path)) continue;
            int at = path.LastIndexOf("/Resources/", StringComparison.Ordinal);
            if (at < 0 || path.Contains("/Editor/") || path.EndsWith(".cs") || path.EndsWith(".asmdef") || path.EndsWith(".asmref")) continue;
            string key = path.Substring(at + 11); key = key.Substring(0, key.Length - Path.GetExtension(key).Length);
            var assetType = AssetDatabase.GetMainAssetTypeAtPath(path);
            if (assetType == null || assetType.Namespace?.StartsWith("UnityEditor", StringComparison.Ordinal) == true) continue;
            var importer = AssetImporter.GetAtPath(path) as TextureImporter;
            string group = ResourceBundleName(path, key, assetType);
            groupedAssets[group].Add(path);
            resources.Add(new ResourceEntry { key = key, asset = path, bundle = "bundles/" + group,
                type = assetType.AssemblyQualifiedName, sprites = importer != null && importer.textureType == TextureImporterType.Sprite });
        }
        var gamePipeline = UnityEngine.Rendering.GraphicsSettings.defaultRenderPipeline;
        string gamePipelinePath = AssetDatabase.GetAssetPath(gamePipeline);
        if (gamePipeline == null || string.IsNullOrEmpty(gamePipelinePath))
            throw new BuildFailedException("The game render pipeline is unavailable for Android content.");
        const string pipelineKey = "OmUpdate/GameRenderPipeline";
        if (resources.Any(r => r.key.Equals(pipelineKey, StringComparison.OrdinalIgnoreCase)))
            throw new BuildFailedException("Reserved Android content resource key is already in use: " + pipelineKey);
        groupedAssets["res_misc"].Add(gamePipelinePath);
        resources.Add(new ResourceEntry { key = pipelineKey, asset = gamePipelinePath,
            bundle = "bundles/res_misc", type = gamePipeline.GetType().AssemblyQualifiedName });
        foreach (string group in BundleOrder) {
            var assets = groupedAssets[group].Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToArray();
            if (assets.Length > 0) builds.Add(new AssetBundleBuild { assetBundleName = group, assetNames = assets });
        }
        builds.Add(new AssetBundleBuild { assetBundleName = "scenes", assetNames = new[] { "Assets/Scenes/MainScene.unity" } });
        // Extract implicit dependencies referenced by two or more bundles into
        // a single shared bundle so assets are never duplicated across bundles.
        var explicitAssets = new HashSet<string>(builds.SelectMany(b => b.assetNames), StringComparer.Ordinal);
        var dependencyCounts = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var build in builds) {
            var deps = new HashSet<string>(AssetDatabase.GetDependencies(build.assetNames, true), StringComparer.Ordinal);
            foreach (string dep in deps) {
                if (explicitAssets.Contains(dep)) continue;
                dependencyCounts[dep] = dependencyCounts.TryGetValue(dep, out int c) ? c + 1 : 1;
            }
        }
        var shared = dependencyCounts.Where(pair => pair.Value >= 2).Select(pair => pair.Key)
            .Where(p => p.StartsWith("Assets/", StringComparison.Ordinal)
                && !AssetDatabase.IsValidFolder(p) && !p.Contains("/Editor/")
                && !new[] { ".cs", ".dll", ".asmdef", ".asmref" }.Contains(Path.GetExtension(p).ToLowerInvariant()))
            .Where(p => { var type = AssetDatabase.GetMainAssetTypeAtPath(p);
                return type != null && type != typeof(DefaultAsset) && type.Namespace?.StartsWith("UnityEditor", StringComparison.Ordinal) != true; })
            .Distinct(StringComparer.Ordinal).OrderBy(p => p, StringComparer.Ordinal).ToArray();
        if (shared.Length > 0) builds.Insert(0, new AssetBundleBuild { assetBundleName = "shared", assetNames = shared });
        Debug.Log("[AndroidContent] Bundle plan (" + builds.Count + "): "
            + string.Join(", ", builds.Select(b => b.assetBundleName + "(" + b.assetNames.Length + ")")));
        // Match the ordinary Player build's TMP preprocessor: discard only the
        // dynamic glyph caches whose own clear-on-build flag is enabled.
        new TMPro.TMP_PreBuildProcessor().OnPreprocessBuild(null);
        AssetDatabase.SaveAssets();
        // Keep Unity's own dependency/type-tree cache between runs.
        string bundleCache = BundleCache;
        Directory.CreateDirectory(bundleCache);
        BuildingContentBundles = true;
        // The FBX's imported material does not use COLOR, but the runtime tile
        // material does (red=face, green=back, blue=edge). Bundle-local shader
        // analysis cannot see that material switch and strips this channel.
        bool stripMeshChannels = PlayerSettings.stripUnusedMeshComponents;
        try {
            PlayerSettings.stripUnusedMeshComponents = false;
            if (BuildPipeline.BuildAssetBundles(bundleCache, builds.ToArray(), BuildAssetBundleOptions.ChunkBasedCompression, BuildTarget.Android) == null)
                throw new BuildFailedException("Android content AssetBundle build failed.");
        } finally {
            PlayerSettings.stripUnusedMeshComponents = stripMeshChannels;
            BuildingContentBundles = false;
        }
        string bundleDir = Path.Combine(staging, "bundles"); Directory.CreateDirectory(bundleDir);
        foreach (var build in builds) File.Copy(Path.Combine(bundleCache, build.assetBundleName), Path.Combine(bundleDir, build.assetBundleName), true);
        Directory.CreateDirectory(Path.Combine(staging, "code")); Directory.CreateDirectory(Path.Combine(staging, "metadata"));
        var names = (string[])Settings.GetType().GetField("hotUpdateAssemblies").GetValue(Settings);
        string dllRoot = "Library/HybridCLR/HotUpdateDlls/Android";
        var ordered = SortAssemblies(names, dllRoot);
        foreach (var name in ordered) File.Copy(Path.Combine(dllRoot, name), Path.Combine(staging, "code", name), true);
        foreach (var name in metadata) File.Copy(Path.Combine(metadataSource, name), Path.Combine(staging, "metadata", name), true);
        return new ContentIndex { baseVersion = ConfigManager.base_version, releaseVersion = ConfigManager.releaseVersion, baseline = baseline,
            scene = "Assets/Scenes/MainScene.unity", assemblies = ordered, metadata = metadata,
            bundles = builds.Select(b => "bundles/" + b.assetBundleName).ToArray(), resources = resources.ToArray(),
            initializers = CollectInitializers(ordered, dllRoot) };
    }
    static string SealContentIndex(string staging, ContentIndex index, out string indexSha256, out long indexSizeBytes, out long unpackedBytes) {
        // Store short filenames after native dependency verification. Android's
        // loader uses the identity inside each DLL and reads paths from the index.
        index.assemblies = ShortenAssemblyFilenames(Path.Combine(staging, "code"), index.assemblies);
        index.metadata = ShortenAssemblyFilenames(Path.Combine(staging, "metadata"), index.metadata);
        index.files = Directory.GetFiles(staging, "*", SearchOption.AllDirectories).Select(f => new ContentFile {
            path = f.Substring(staging.Length + 1).Replace('\\', '/'), size = new FileInfo(f).Length, sha256 = ContentManifest.HashFile(f),
        }).OrderBy(f => f.path, StringComparer.Ordinal).ToArray();
        unpackedBytes = index.files.Sum(f => f.size);
        string indexPath = Path.Combine(staging, "content-index.json");
        string json = JsonUtility.ToJson(index, true);
        File.WriteAllText(indexPath, json, new UTF8Encoding(false));
        indexSizeBytes = new FileInfo(indexPath).Length;
        indexSha256 = ContentManifest.HashFile(indexPath);
        Debug.Log("[AndroidContent] Sealed index files=" + index.files.Length + " unpackedBytes=" + unpackedBytes
            + " indexBytes=" + indexSizeBytes + " indexSha256=" + indexSha256);
        return indexPath;
    }
    static void PublishObjects(string staging, ContentIndex index, string objectsDir) {
        int written = 0, reused = 0;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var file in index.files) {
            if (!seen.Add(file.sha256)) continue;
            string source = ContentStore.SafePath(staging, file.path);
            string target = Path.Combine(objectsDir, file.sha256);
            if (File.Exists(target) && new FileInfo(target).Length == file.size) {
                reused++;
                continue;
            }
            CopyAtomic(source, target);
            written++;
        }
        Debug.Log("[AndroidContent] Published objects written=" + written + " reused=" + reused + " total=" + seen.Count);
    }
    static void CopyAtomic(string source, string destination) {
        Directory.CreateDirectory(Path.GetDirectoryName(destination));
        string temp = destination + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try {
            File.Copy(source, temp, true);
            ContentStore.AtomicMove(temp, destination);
        } catch {
            if (File.Exists(temp)) File.Delete(temp);
            throw;
        }
    }
    static string[] ShortenAssemblyFilenames(string directory, string[] names) {
        var reserved = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var shortNames = new string[names.Length];
        int number = 0;
        for (int i = 0; i < names.Length; i++) {
            string filename;
            do {
                filename = "a" + (number++).ToString("D2", System.Globalization.CultureInfo.InvariantCulture) + ".dll";
            } while (!reserved.Add(filename));
            File.Move(Path.Combine(directory, names[i]), Path.Combine(directory, filename));
            shortNames[i] = filename;
        }
        return shortNames;
    }
    static ContentInitializer[] CollectInitializers(string[] assemblies, string root) {
        var result = new List<ContentInitializer>();
        using (var resolver = new Mono.Cecil.DefaultAssemblyResolver()) {
        resolver.AddSearchDirectory(root);
        resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(RuntimeInitializeOnLoadMethodAttribute).Assembly.Location));
        foreach (string assembly in assemblies) {
            using (var module = Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(root, assembly), new Mono.Cecil.ReaderParameters { AssemblyResolver = resolver })) {
                foreach (var type in module.MainModule.GetTypes()) foreach (var method in type.Methods) {
                    var attribute = method.CustomAttributes.FirstOrDefault(a => a.AttributeType.FullName == typeof(RuntimeInitializeOnLoadMethodAttribute).FullName);
                    if (attribute == null) continue;
                    int phase = attribute.ConstructorArguments.Count == 0 ? (int)RuntimeInitializeLoadType.AfterSceneLoad
                        : Convert.ToInt32(attribute.ConstructorArguments[0].Value);
                    if (!method.IsStatic || method.HasParameters || method.HasGenericParameters || type.HasGenericParameters
                        || !Enum.IsDefined(typeof(RuntimeInitializeLoadType), phase))
                        throw new BuildFailedException("Invalid runtime initializer: " + method.FullName);
                    result.Add(new ContentInitializer { assembly = Path.GetFileNameWithoutExtension(assembly),
                        type = type.FullName.Replace('/', '+'), method = method.Name, phase = phase });
                }
            }
        }
        }
        return result.OrderBy(i => i.type == "OmAndroidContentFonts" ? 0 : 1).ToArray();
    }
    static string[] SortAssemblies(string[] names, string root) {
        var result = new List<string>(); var visiting = new HashSet<string>(); var visited = new HashSet<string>();
        Action<string> visit = null;
        visit = name => {
            if (visited.Contains(name)) return;
            if (!visiting.Add(name)) throw new BuildFailedException("Circular hot-update assembly dependency: " + name);
            // Reflection-only inspection avoids loading the game into the Editor's current domain.
            using (var module = Mono.Cecil.AssemblyDefinition.ReadAssembly(Path.Combine(root, name + ".dll")))
                foreach (var dependency in module.MainModule.AssemblyReferences.Where(r => names.Contains(r.Name)).OrderBy(r => r.Name)) visit(dependency.Name);
            visiting.Remove(name); visited.Add(name); result.Add(name + ".dll");
        };
        foreach (string name in names) visit(name);
        return result.ToArray();
    }
    static void CheckAotReferences(string staging, string baselineRoot, bool create) {
        var signatures = new SortedSet<string>(StringComparer.Ordinal);
        string metadata = Path.GetFullPath(Path.Combine(staging, "metadata"));
        var hotNames = Directory.GetFiles(Path.Combine(staging, "code"), "*.dll").Select(Path.GetFileNameWithoutExtension).ToHashSet();
        using (var resolver = new Mono.Cecil.DefaultAssemblyResolver()) {
        foreach (string directory in resolver.GetSearchDirectories()) resolver.RemoveSearchDirectory(directory);
        resolver.AddSearchDirectory(metadata);
        resolver.AddSearchDirectory(Path.Combine(staging, "code"));
        foreach (var dll in Directory.GetFiles(Path.Combine(staging, "code"), "*.dll")) {
            using (var module = Mono.Cecil.AssemblyDefinition.ReadAssembly(dll, new Mono.Cecil.ReaderParameters { AssemblyResolver = resolver })) {
                foreach (var member in module.MainModule.GetMemberReferences()) {
                    // CLR array Get/Set/Address/.ctor are runtime pseudo-methods;
                    // they have no MethodDefinition in a stripped AOT assembly.
                    if (member.DeclaringType is Mono.Cecil.ArrayType) continue;
                    var scope = member.DeclaringType.Scope as Mono.Cecil.AssemblyNameReference;
                    if (scope == null || hotNames.Contains(scope.Name)) continue;
                    Mono.Cecil.MemberReference resolved;
                    try {
                        resolved = member is Mono.Cecil.MethodReference method ? (Mono.Cecil.MemberReference)method.Resolve()
                            : member is Mono.Cecil.FieldReference field ? field.Resolve() : null;
                    } catch (Exception e) { throw new BuildFailedException("AOT dependency is unavailable in the archived framework: " + member.FullName + "\n" + e.Message); }
                    // Cecil searches base types even for constructors. The CLR
                    // requires the constructor on the exact type being constructed.
                    bool inheritedConstructor = member is Mono.Cecil.MethodReference constructor
                        && (constructor.Name == ".ctor" || constructor.Name == ".cctor")
                        && resolved?.DeclaringType.FullName != constructor.DeclaringType.GetElementType().FullName;
                    string definingFile = resolved?.Module.FileName;
                    if (inheritedConstructor || string.IsNullOrEmpty(definingFile)
                        || !string.Equals(Path.GetDirectoryName(Path.GetFullPath(definingFile)), metadata, StringComparison.OrdinalIgnoreCase))
                        throw new BuildFailedException("AOT dependency was stripped from the archived framework. Use an available API or rebuild the Android framework: " + member.FullName);
                    // Compare resolved generic definitions, so List<NewRule>.Add
                    // does not falsely count as a new native API for every rule.
                    signatures.Add(scope.Name + "::" + resolved.FullName);
                }
            }
        }
        }
        string filename = Path.Combine(baselineRoot, "aot-references.txt");
        if (create) File.WriteAllLines(filename, signatures);
    }
}
#endif
