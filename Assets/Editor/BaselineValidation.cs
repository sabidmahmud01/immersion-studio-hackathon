using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;

[InitializeOnLoad]
public static class BaselineValidation
{
    public const string ScenePath = "Assets/Scenes/BaselineRoom.unity";
    public static void BuildWindows()
    {
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        var report = BuildPipeline.BuildPlayer(new BuildPlayerOptions
        {
            scenes = new[] { ScenePath },
            locationPathName = "Builds/Windows/RoomBaseline.exe",
            target = BuildTarget.StandaloneWindows64,
            options = BuildOptions.Development
        });
        if (report.summary.result != UnityEditor.Build.Reporting.BuildResult.Succeeded)
            throw new Exception("Windows build failed: " + report.summary.result);
        Debug.Log("BASELINE_WINDOWS_BUILD_PASS bytes=" + report.summary.totalSize);
    }
    static double start;
    static int errors;
    static int editorSearchErrors;
    static bool exercised;
    static BaselineValidation()
    {
        if (SessionState.GetBool("BaselineSmoke", false))
        {
            start = EditorApplication.timeSinceStartup;
            Application.logMessageReceived += Log;
            EditorApplication.update += Tick;
        }
    }
    public static void Run()
    {
        EditorSceneManager.OpenScene(ScenePath);
        var roots = SceneManager.GetActiveScene().GetRootGameObjects();
        int missing = roots.Sum(r => r.GetComponentsInChildren<Transform>(true).Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)));
        int emptyMeshes = roots.Sum(r => r.GetComponentsInChildren<MeshFilter>(true).Count(m => !m.sharedMesh));
        if (missing > 0 || emptyMeshes > 0) throw new Exception("Scene invalid: missing scripts="+missing+", empty meshes="+emptyMeshes);
        foreach (var g in roots.SelectMany(r => r.GetComponentsInChildren<Grabbable>(true)))
        {
            var so = new SerializedObject(g);
            foreach (var field in new[] { "mySelf", "indicator", "regularMaterial", "warningMaterial" })
                if (!so.FindProperty(field).objectReferenceValue) throw new Exception(g.name+" missing "+field);
            if (!g.isCamera && g.transform.parent.name != "WareHouse" && !g.isOut && !g.GetComponent<DReference>().referObj) throw new Exception(g.name+" missing pair");
        }
        Debug.Log("BASELINE_STATIC_PASS");
        SessionState.SetBool("BaselineSmoke", true);
        EditorApplication.EnterPlaymode();
    }
    static void Log(string text, string trace, LogType type)
    {
        // Unity 6.6's batch-mode search index can throw during editor startup.
        // Report it separately; never suppress game or XR exceptions.
        if (trace.Contains("UnityEditor.Search.SearchDatabase")) { editorSearchErrors++; return; }
        if (type == LogType.Exception || type == LogType.Assert || type == LogType.Error) errors++;
    }
    static void Tick()
    {
        if (!EditorApplication.isPlaying) return;
        if (!exercised && EditorApplication.timeSinceStartup - start > 3)
        {
            exercised = true;
            try
            {
                var wim = UnityEngine.Object.FindFirstObjectByType<WIMController>();
                var hand = UnityEngine.Object.FindFirstObjectByType<RegularGrabber>();
                var g = wim.currRoom.GetComponentsInChildren<Grabbable>().First(x => !x.isCamera);
                var original = g.transform.localPosition;
                var pair = g.GetComponent<DReference>().referObj;
                g.SetCurrentGrabber(hand);
                g.UpdatePosAngNor(g.transform.position + wim.currRoom.transform.right * .01f);
                if (Vector3.Distance(g.transform.localPosition, pair.localPosition) > .001f) throw new Exception("Pair failed to follow movement");
                g.SetCurrentGrabber(null);
                g.transform.localPosition = original;
                g.GetComponent<DReference>().UpdateRefObject();
                g.SetCurrentGrabber(hand);
                g.UpdatePosAngNor(g.transform.position + wim.currRoom.transform.right * .01f);
                g.EnterNewRoom(wim.currRoom.transform);
                g.SetCurrentGrabber(null);
                if (Vector3.Distance(g.transform.localPosition, original) > .001f || Vector3.Distance(pair.localPosition, original) > .001f)
                    throw new Exception("Invalid placement did not restore both furniture copies");
                // Regression: an empty miniature must return no target, not throw.
                var method = typeof(RegularGrabber).GetMethod("bubbleCursorFindTarget", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
                var empty = new GameObject("Empty room test");
                if (method.Invoke(hand, new object[] { empty.transform }) != null) throw new Exception("Empty room selected furniture");
                UnityEngine.Object.Destroy(empty);
                Debug.Log("BASELINE_MOVE_PAIR_RELEASE_PASS");
            }
            catch (Exception e) { Debug.LogException(e); }
        }
        if (EditorApplication.timeSinceStartup - start < 10) return;
        SessionState.SetBool("BaselineSmoke", false);
        EditorApplication.update -= Tick;
        File.WriteAllText("../baseline-validation.txt", "Startup, move/pair/release, invalid placement rollback and empty-room smoke test. Project errors: " + errors + "\nUnity editor search exceptions: " + editorSearchErrors + "\nHeadset hardware not tested.\n");
        Debug.Log("BASELINE_SMOKE_ERRORS=" + errors);
        EditorApplication.Exit(errors == 0 ? 0 : 1);
    }
}

