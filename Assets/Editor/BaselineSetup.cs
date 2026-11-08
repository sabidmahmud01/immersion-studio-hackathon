using System;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEditor.XR.Management;
using UnityEditor.XR.Management.Metadata;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.XR.Management;
using UnityEngine.XR.OpenXR;
using UnityEngine.XR.OpenXR.Features.Interactions;

public static class BaselineSetup
{
    [MenuItem("Team/Open baseline room")]
    public static void OpenRoom()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/BaselineRoom.unity");
        var room = scene.GetRootGameObjects().First(r => r.name == "Room1");
        Selection.activeGameObject = room;
        var view = EditorWindow.GetWindow<SceneView>();
        var bounds = room.GetComponent<BoxCollider>().bounds;
        view.LookAt(bounds.center, Quaternion.Euler(60, 0, 0), Mathf.Max(bounds.size.x, bounds.size.z) * .85f);
        view.Repaint();
    }
    [MenuItem("Team/Configure PC Quest baseline")]
    public static void Configure()
    {
        Directory.CreateDirectory("Assets/XR");
        AssetDatabase.Refresh();
        const string path = "Assets/XR/XRGeneralSettingsPerBuildTarget.asset";
        var settings = AssetDatabase.LoadAssetAtPath<XRGeneralSettingsPerBuildTarget>(path);
        if (!settings)
        {
            settings = ScriptableObject.CreateInstance<XRGeneralSettingsPerBuildTarget>();
            AssetDatabase.CreateAsset(settings, path);
        }
        EditorBuildSettings.AddConfigObject(XRGeneralSettings.k_SettingsKey, settings, true);
        if (!settings.HasManagerSettingsForBuildTarget(BuildTargetGroup.Standalone))
            settings.CreateDefaultManagerSettingsForBuildTarget(BuildTargetGroup.Standalone);
        var general = settings.SettingsForBuildTarget(BuildTargetGroup.Standalone);
        general.InitManagerOnStart = true;
        if (!XRPackageMetadataStore.AssignLoader(general.Manager, "UnityEngine.XR.OpenXR.OpenXRLoader", BuildTargetGroup.Standalone))
            throw new Exception("OpenXR loader assignment failed");
        UnityEditor.XR.OpenXR.Features.FeatureHelpers.RefreshFeatures(BuildTargetGroup.Standalone);
        var openxr = OpenXRSettings.GetSettingsForBuildTargetGroup(BuildTargetGroup.Standalone);
        if (openxr == null) throw new Exception("OpenXR settings unavailable");
        var touch = openxr.GetFeature<OculusTouchControllerProfile>();
        if (touch == null) throw new Exception("Oculus Touch profile unavailable");
        touch.enabled = true;
        EditorUtility.SetDirty(touch);
        EditorUtility.SetDirty(openxr);
        EditorUtility.SetDirty(general);
        EditorUtility.SetDirty(general.Manager);
        EditorUtility.SetDirty(settings);
        PlayerSettings.SetUseDefaultGraphicsAPIs(BuildTarget.StandaloneWindows64, false);
        PlayerSettings.SetGraphicsAPIs(BuildTarget.StandaloneWindows64, new[] { GraphicsDeviceType.Direct3D11 });
        PlayerSettings.companyName = "Immersion Studio Team";
        PlayerSettings.productName = "Room Baseline";
        PlayerSettings.SetScriptingBackend(UnityEditor.Build.NamedBuildTarget.Standalone, ScriptingImplementation.Mono2x);
        AssetDatabase.SaveAssets();
        Inspect();
    }

    public static void Inspect()
    {
        var scene = EditorSceneManager.OpenScene("Assets/Scenes/BaselineRoom.unity");
        var report = new StringBuilder();
        int missing = 0;
        foreach (var root in scene.GetRootGameObjects())
        foreach (var t in root.GetComponentsInChildren<Transform>(true))
        {
            var n = GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject);
            missing += n;
            if (n > 0) report.AppendLine("MISSING SCRIPT: " + Hierarchy(t));
            foreach (var mb in t.GetComponents<MonoBehaviour>().Where(x => x))
            {
                report.AppendLine(Hierarchy(t) + " : " + mb.GetType().FullName);
                var so = new SerializedObject(mb);
                var it = so.GetIterator();
                while (it.NextVisible(true))
                    if (it.propertyType == SerializedPropertyType.ObjectReference)
                        report.AppendLine("  " + it.propertyPath + " = " + (it.objectReferenceValue ? it.objectReferenceValue.name : "NULL"));
            }
        }
        report.Insert(0, "Missing scripts: " + missing + "\n");
        File.WriteAllText("../baseline-scene-inspection.txt", report.ToString());
        EditorSceneManager.SaveScene(scene);
        Debug.Log("BASELINE_INSPECTION missing scripts=" + missing);
    }
    static string Hierarchy(Transform t) => t.parent ? Hierarchy(t.parent) + "/" + t.name : t.name;
}


