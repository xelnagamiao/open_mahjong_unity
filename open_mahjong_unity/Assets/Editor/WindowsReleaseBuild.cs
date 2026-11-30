#if UNITY_EDITOR
using System;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>
/// Windows 正式版（Mono + 极简 0 号启动场景）构建工具。
/// 平时在 Editor 中仍可直接打开 MainScene 运行调试，互不干扰。
/// </summary>
public static class WindowsReleaseBuild
{
    public const string BootScenePath = "Assets/Scenes/WindowsBootstrap.unity";
    public const string MainScenePath = "Assets/Scenes/MainScene.unity";

    [MenuItem("Build/Windows/Create or Refresh Boot Scene")]
    public static void EnsureBootSceneAndSettings()
    {
        EnsureBootScene();
        ConfigureEditorBuildSettings();
        ConfigureWindowsMonoSettings();
        AssetDatabase.SaveAssets();
        Debug.Log("[WindowsReleaseBuild] Boot scene and Windows Mono settings updated.");
    }

    [MenuItem("Build/Windows/Build Release (Mono)")]
    public static void BuildMenu()
    {
        string output = Path.GetFullPath(Path.Combine("..", ".om_workspace", "windows-release", "Windows", "open_mahjong_unity.exe"));
        BuildToPath(output);
    }

    public static void Build()
    {
        string output = GetArg("-omOutput");
        if (string.IsNullOrWhiteSpace(output))
        {
            output = Path.GetFullPath(Path.Combine("..", ".om_workspace", "windows-release", "Windows", "open_mahjong_unity.exe"));
        }
        BuildToPath(Path.GetFullPath(output));
    }

    public static void BakeAndBuild()
    {
        var mainScene = EditorSceneManager.OpenScene(MainScenePath, OpenSceneMode.Single);
        MainSceneUiBaker.BakeActiveScene();
        if (!EditorSceneManager.SaveScene(mainScene, MainScenePath))
            throw new BuildFailedException("Failed to save baked " + MainScenePath);
        Build();
    }

    private static void BuildToPath(string exePath)
    {
        EnsureBootScene();
        ConfigureEditorBuildSettings();
        ConfigureWindowsMonoSettings();
        AssetDatabase.SaveAssets();

        string dir = Path.GetDirectoryName(exePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var options = new BuildPlayerOptions
        {
            scenes = new[] { BootScenePath, MainScenePath },
            locationPathName = exePath,
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.None
        };

        BuildReport report = BuildPipeline.BuildPlayer(options);
        if (report.summary.result != BuildResult.Succeeded)
        {
            throw new BuildFailedException($"Windows Mono build failed: {report.summary.result} ({report.summary.totalErrors} errors)");
        }

        Debug.Log($"[WindowsReleaseBuild] Succeeded: {exePath} ({report.summary.totalSize / (1024f * 1024f):F1} MB, {report.summary.totalTime.TotalSeconds:F1}s)");
    }

    private static void EnsureBootScene()
    {
        var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);

        var cameraObj = new GameObject("Main Camera", typeof(Camera));
        cameraObj.tag = "MainCamera";
        var cam = cameraObj.GetComponent<Camera>();
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = new Color(0.04f, 0.08f, 0.10f, 1f);
        cam.orthographic = true;
        cam.cullingMask = 0;

        new GameObject("WindowsBootstrap", typeof(WindowsBootstrapController));

        string dir = Path.GetDirectoryName(BootScenePath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);

        if (!EditorSceneManager.SaveScene(scene, BootScenePath))
            throw new BuildFailedException("Failed to save " + BootScenePath);
    }

    private static void ConfigureEditorBuildSettings()
    {
        var scenes = EditorBuildSettings.scenes
            .Where(s => !string.Equals(s.path, BootScenePath, StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(s.path, MainScenePath, StringComparison.OrdinalIgnoreCase))
            .ToList();

        scenes.Insert(0, new EditorBuildSettingsScene(MainScenePath, true));
        scenes.Insert(0, new EditorBuildSettingsScene(BootScenePath, true));
        EditorBuildSettings.scenes = scenes.ToArray();
    }

    private static void ConfigureWindowsMonoSettings()
    {
        var standalone = NamedBuildTarget.Standalone;
        if (PlayerSettings.GetScriptingBackend(standalone) != ScriptingImplementation.Mono2x)
            PlayerSettings.SetScriptingBackend(standalone, ScriptingImplementation.Mono2x);

        // Preserve the managed assemblies and metadata expected by Mono mod loaders.
        if (PlayerSettings.GetManagedStrippingLevel(standalone) != ManagedStrippingLevel.Disabled)
            PlayerSettings.SetManagedStrippingLevel(standalone, ManagedStrippingLevel.Disabled);
    }

    private static string GetArg(string name)
    {
        string[] args = Environment.GetCommandLineArgs();
        int idx = Array.IndexOf(args, name);
        return idx >= 0 && idx + 1 < args.Length ? args[idx + 1] : null;
    }
}
#endif
