#if UNITY_EDITOR
using System;
using System.IO;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

public static class SeatLifecyclePlayerBuild {
    public static void Run() {
        var target = EditorUserBuildSettings.activeBuildTarget;
        string output = Environment.GetEnvironmentVariable("OM_SEAT_QA_OUTPUT");
        if (string.IsNullOrEmpty(output) || !Path.IsPathRooted(output)) throw new ArgumentException("OM_SEAT_QA_OUTPUT");
        var group = target == BuildTarget.Android ? NamedBuildTarget.Android : NamedBuildTarget.WebGL;
        var oldId = PlayerSettings.GetApplicationIdentifier(group);
        bool oldKey = PlayerSettings.Android.useCustomKeystore;
        var oldHttp = PlayerSettings.insecureHttpOption;
        var compression = PlayerSettings.WebGL.compressionFormat;
        bool appBundle = EditorUserBuildSettings.buildAppBundle;
        try {
            if (target == BuildTarget.Android) {
                PlayerSettings.SetApplicationIdentifier(group, "org.openmahjong.qa.seatlifecycle");
                PlayerSettings.Android.useCustomKeystore = false;
                EditorUserBuildSettings.buildAppBundle = false;
                PlayerSettings.insecureHttpOption = InsecureHttpOption.AlwaysAllowed;
            } else if (target == BuildTarget.WebGL) {
                PlayerSettings.WebGL.compressionFormat = WebGLCompressionFormat.Disabled;
            } else throw new ArgumentException("Select Android or WebGL");
            var r = BuildPipeline.BuildPlayer(new BuildPlayerOptions {
                target = target, scenes = new[] { "Assets/Scenes/MainScene.unity" },
                locationPathName = output, extraScriptingDefines = new[] { "OM_SEAT_LIFECYCLE_QA" }
            });
            if (r.summary.result != BuildResult.Succeeded) throw new BuildFailedException(r.summary.result.ToString());
        } finally {
            if (target == BuildTarget.Android) {
                PlayerSettings.SetApplicationIdentifier(group, oldId);
                PlayerSettings.Android.useCustomKeystore = oldKey;
                PlayerSettings.insecureHttpOption = oldHttp;
                EditorUserBuildSettings.buildAppBundle = appBundle;
            } else PlayerSettings.WebGL.compressionFormat = compression;
        }
    }
}
#endif
