using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

/// <summary>Bright, neutral lighting owned by the Family scene only.</summary>
public static class DollhouseFamilyLighting
{
    public const string SkyPath = "Assets/Materials/FamilyDaylightSky.mat";

    [MenuItem("Team/Dollhouse Family/Apply bright daylight")]
    public static void ApplyToOpenScene()
    {
        var scene = SceneManager.GetActiveScene();
        if (EditorApplication.isPlayingOrWillChangePlaymode || scene.path != DollhouseFamilySetup.ScenePath)
            throw new InvalidOperationException("Open DollhouseFamily in Edit Mode before applying its lighting.");
        Configure(scene);
        EditorSceneManager.MarkSceneDirty(scene);
    }

    public static void ApplySavedScene()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Use the menu for an open scene, or run this in a disposable batch-mode copy.");
        var scene = EditorSceneManager.OpenScene(DollhouseFamilySetup.ScenePath);
        Configure(scene);
        if (!EditorSceneManager.SaveScene(scene)) throw new InvalidOperationException("Could not save Family daylight.");
    }

    public static void Configure(Scene scene)
    {
        if (SceneManager.GetActiveScene() != scene || scene.path != DollhouseFamilySetup.ScenePath)
            throw new InvalidOperationException("Family must be the active scene when changing RenderSettings.");

        var sky = AssetDatabase.LoadAssetAtPath<Material>(SkyPath);
        if (!sky)
        {
            var shader = Shader.Find("Skybox/Procedural");
            if (!shader) throw new InvalidOperationException("Built-in procedural sky shader is unavailable.");
            sky = new Material(shader) { name = "Family Daylight Sky" };
            AssetDatabase.CreateAsset(sky, SkyPath);
        }
        sky.SetFloat("_SunDisk", 2);
        sky.EnableKeyword("_SUNDISK_HIGH_QUALITY");
        sky.SetFloat("_SunSize", .025f);
        sky.SetFloat("_AtmosphereThickness", .8f);
        sky.SetFloat("_Exposure", 1.2f);
        sky.SetColor("_SkyTint", new Color(.5f, .5f, .5f));
        sky.SetColor("_GroundColor", new Color(.72f, .75f, .8f));
        EditorUtility.SetDirty(sky);
        RenderSettings.skybox = sky;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Flat;
        RenderSettings.ambientLight = new Color(.78f, .8f, .84f);
        RenderSettings.ambientIntensity = 1;
        RenderSettings.reflectionIntensity = .8f;

        // These references were copied from the old baseline's baked environment, not this house.
        Lightmapping.lightingDataAsset = null;
        Lightmapping.lightingSettings = null;
        LightmapSettings.lightmaps = Array.Empty<LightmapData>();
        foreach (var renderer in DollhouseApartmentSetup.InScene<Renderer>(scene))
        {
            renderer.lightmapIndex = -1;
            renderer.realtimeLightmapIndex = -1;
        }

        var lights = DollhouseApartmentSetup.InScene<Light>(scene).ToArray();
        var key = lights.First(l => l.name == "Directional Light");
        key.color = Color.white;
        key.intensity = 1.15f;
        key.shadowStrength = .6f;
        key.shadows = LightShadows.Soft;
        key.transform.rotation = Quaternion.Euler(50, -35, 0);
        RenderSettings.sun = key;
        var fill = lights.First(l => l.name == "Apartment daylight fill");
        fill.color = new Color(.95f, .98f, 1);
        fill.intensity = .5f;
        fill.shadows = LightShadows.None;
        fill.renderMode = LightRenderMode.ForceVertex;

        var overhead = lights.FirstOrDefault(l => l.name == "Family overhead daylight");
        if (!overhead)
        {
            var source = new GameObject("Family overhead daylight");
            SceneManager.MoveGameObjectToScene(source, scene);
            overhead = source.AddComponent<Light>();
        }
        overhead.type = LightType.Directional;
        overhead.color = Color.white;
        overhead.intensity = .9f;
        overhead.shadows = LightShadows.None;
        overhead.renderMode = LightRenderMode.ForcePixel;
        overhead.transform.SetPositionAndRotation(new Vector3(0, 12, 0), Quaternion.Euler(90, 0, 0));

        AssetDatabase.SaveAssets();
        EditorSceneManager.MarkSceneDirty(scene);
        Debug.Log("FAMILY_BRIGHT_DAYLIGHT_APPLIED neutral sky, ambient fill and overhead light");
    }
}
