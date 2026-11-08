using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

/// <summary>The larger Family layout, saved independently of both earlier scenes.</summary>
public static class DollhouseFamilySetup
{
    public const string ScenePath = "Assets/Scenes/DollhouseFamily.unity";
    public static readonly string[] Layouts = { "FlatFamily", "Living", "Office" };

    [MenuItem("Team/Dollhouse Family/Open and frame")]
    public static void Open() => DollhouseApartmentSetup.OpenScene(ScenePath);

    public static void Create()
    {
        DollhouseApartmentSetup.CreateScene(ScenePath, Layouts, "Family Rooms", .03f);
        DollhouseFamilyLighting.ApplySavedScene();
    }

    public static void Validate()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Validate in a disposable batch-mode project copy.");
        var scene = EditorSceneManager.OpenScene(ScenePath);
        var wim = DollhouseApartmentSetup.InScene<WIMController>(scene).Single();
        var mini = DollhouseApartmentSetup.Rooms(wim)[0].transform;
        var full = mini.GetComponent<RReference>().referredRoom;
        foreach (var area in new[] { "Living", "Kitchen", "Bedroom", "Kids", "Office", "Bathroom", "Utility", "Hall", "Garage" })
            if (!full.Find("SM_LPI_Room_" + area)) throw new Exception("Family layout is missing " + area);
        if (!full.GetComponentsInChildren<Grabbable>(true).Any(g => g.name.StartsWith("Kids_Bed")))
            throw new Exception("Kids' furniture is not interactive.");
        if (!full.GetComponentsInChildren<Grabbable>(true).Any(g => g.name.StartsWith("Util_Workbench")))
            throw new Exception("Garage workbench is not interactive.");
        var workbench = full.GetComponentsInChildren<Grabbable>(true).Single(g => g.name.StartsWith("Util_Workbench"));
        if (!workbench.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("SM_LPI_Util_Toolbox_")))
            throw new Exception("Workbench toolbox must move with its support.");
        var ironBoard = full.GetComponentsInChildren<Grabbable>(true).Single(g => g.name.StartsWith("Util_IronBoard"));
        if (!ironBoard.GetComponentsInChildren<Transform>(true).Any(t => t.name.StartsWith("SM_LPI_Util_Iron_")))
            throw new Exception("Iron must move with its board.");
        var warehouse = (GameObject)new SerializedObject(wim).FindProperty("wareHouse").objectReferenceValue;
        var roomBox = mini.GetComponent<BoxCollider>();
        var catalogueBox = warehouse.GetComponent<BoxCollider>();
        float roomRight = mini.localPosition.x + (roomBox.center.x + roomBox.size.x * .5f) * mini.localScale.x;
        float catalogueLeft = warehouse.transform.localPosition.x +
            (catalogueBox.center.x - catalogueBox.size.x * .5f) * warehouse.transform.localScale.x;
        if (catalogueLeft - roomRight < .09f) throw new Exception("Family miniature overlaps the catalogue.");
        Debug.Log("DOLLHOUSE_FAMILY_AREAS_PASS nine areas, interactive kids/garage furniture, catalogue clearance");
        DollhouseApartmentValidation.RunScene(ScenePath, "family");
    }
}
