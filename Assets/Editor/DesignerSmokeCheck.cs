using System;
using System.Reflection;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Focused integration check; does not save the scene or modify existing VR scripts.
[InitializeOnLoad]
public static class DesignerSmokeCheck
{
    static double deadline;
    static bool running;
    static int finishFrame;
    static bool captured;
    static DesignerSmokeCheck()
    {
        if (SessionState.GetBool("DesignerSmoke", false))
        {
            deadline = EditorApplication.timeSinceStartup + 90;
            EditorApplication.update += Tick;
        }
    }

    public static void Run()
    {
        SessionState.SetBool("DesignerSmoke", true);
        AssetDatabase.ImportAsset("Assets", ImportAssetOptions.ForceUpdate | ImportAssetOptions.ImportRecursive | ImportAssetOptions.ForceSynchronousImport);
        DesignerCatalogBuilder.Rebuild();
        EditorSceneManager.OpenScene("Assets/Scenes/DollhouseFamily.unity");
        deadline = EditorApplication.timeSinceStartup + 90;
        EditorApplication.update += Tick;
        EditorApplication.isPlaying = true;
    }

    static object Call(DesktopDesigner designer, string method, params object[] args) => typeof(DesktopDesigner).GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic).Invoke(designer, args);
    static T Field<T>(DesktopDesigner designer, string name) => (T)typeof(DesktopDesigner).GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(designer);
    static void Require(bool condition, string message)
    {
        if (!condition)
            throw new Exception(message);
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup > deadline)
        {
            Debug.LogError("DESIGNER_SMOKE_TIMEOUT");
            EditorApplication.Exit(2);
        }

        if (!EditorApplication.isPlaying)
            return;
        if (running)
        {
            if (Time.frameCount > finishFrame + 5 && !captured)
            {
                ScreenCapture.CaptureScreenshot(System.IO.Path.GetFullPath("../designer-preview.png"));
                captured = true;
                finishFrame = Time.frameCount;
            }
            else if (captured && Time.frameCount > finishFrame + 5)
            {
                SessionState.SetBool("DesignerSmoke", false);
                EditorApplication.Exit(0);
            }

            return;
        }

        var designer = UnityEngine.Object.FindFirstObjectByType<DesktopDesigner>();
        if (!designer || !Field<Camera>(designer, "view"))
            return;
        running = true;
        Screen.SetResolution(1280, 800, false);
        try
        {
            var catalog = Resources.Load<DesignerCatalog>("DesignerCatalog");
            Require(catalog && catalog.items.Length > 20, "Catalogue missing");
            var item = Array.Find(catalog.items, i => i.category.Contains("Seating"));
            Require(item != null, "Seating category missing");
            Call(designer, "Spawn", item.prefab);
            var selected = Field<Grabbable>(designer, "selected");
            var preview = Field<GameObject>(designer, "preview");
            Require(selected && preview, "Spawn preview missing");
            var pair = selected.GetComponent<DReference>().referObj;
            Require(pair && pair.GetComponent<DReference>().referObj == selected.transform, "Broken furniture pairing");
            var room = Field<Transform>(designer, "room");
            var footprint = room.GetComponent<BoxCollider>();
            bool found = false;
            for (float x = footprint.center.x - footprint.size.x / 2 + .5f; x < footprint.center.x + footprint.size.x / 2 - .5f && !found; x += .5f)
            for (float z = footprint.center.z - footprint.size.z / 2 + .5f; z < footprint.center.z + footprint.size.z / 2 - .5f && !found; z += .5f)
            {
                preview.transform.localPosition = new Vector3(x, 0, z);
                found = (bool)Call(designer, "Valid", preview.transform);
            }
            Require(found, "No valid empty placement found");
            // Exercise the edit transaction directly; placement validity is checked separately.
            Call(designer, "Commit");
            Require(selected.gameObject.activeSelf && pair.gameObject.activeSelf, "Spawn not activated");
            Require(pair.localPosition == selected.transform.localPosition, "Pair position mismatch");
            Call(designer, "History", true);
            Require(!selected.gameObject.activeSelf && !pair.gameObject.activeSelf, "Undo spawn failed");
            Call(designer, "History", false);
            Require(selected.gameObject.activeSelf && pair.gameObject.activeSelf, "Redo spawn failed");
            Call(designer, "Delete");
            Require(!selected.gameObject.activeSelf && !pair.gameObject.activeSelf, "Delete failed");
            Call(designer, "History", true);
            Require(selected.gameObject.activeSelf && pair.gameObject.activeSelf, "Undo delete failed");
            typeof(DesktopDesigner).GetField("selected", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(designer, selected);
            Call(designer, "BeginMove");
            preview = Field<GameObject>(designer, "preview");
            preview.transform.localPosition = new Vector3(10000, 0, 10000);
            Require(!(bool)Call(designer, "Valid", preview.transform), "Outside placement accepted");
            Call(designer, "Cancel");
            Call(designer, "Duplicate");
            Require(Field<GameObject>(designer, "preview"), "Duplicate preview missing");
            Call(designer, "Cancel");
            Debug.Log("DESIGNER_SMOKE_PASS: catalogue, camera, spawn pairing, commit, undo/redo, outside rejection, duplicate/cancel");
            UnityEngine.Object.Destroy(selected.gameObject);
            UnityEngine.Object.Destroy(pair.gameObject);
            finishFrame = Time.frameCount;
        }
        catch (Exception error)
        {
            Debug.LogException(error);
            Debug.LogError("DESIGNER_SMOKE_FAIL");
            SessionState.SetBool("DesignerSmoke", false);
            EditorApplication.Exit(1);
        }
    }
}


