using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

/// <summary>Scene-only adaptation. Does not change the baseline, source prefabs or runtime scripts.</summary>
public static class DollhouseApartmentSetup
{
    public const string ScenePath = "Assets/Scenes/DollhouseApartment.unity";
    const string BaselinePath = "Assets/Scenes/BaselineRoom.unity";
    const string Pack = "Assets/LowPolyInteriorsFree/Prefabs/Rooms/SM_LPI_Room_";
    public static readonly string[] Layouts = { "FlatCompact", "Living", "Office" };

    [MenuItem("Team/Dollhouse Apartment/Open and frame")]
    public static void Open() => OpenScene(ScenePath);

    public static void OpenScene(string scenePath)
    {
        if (EditorApplication.isPlayingOrWillChangePlaymode) return;
        if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
        var scene = EditorSceneManager.OpenScene(scenePath);
        var wim = InScene<WIMController>(scene).Single();
        var room = Rooms(wim)[0].GetComponent<RReference>().referredRoom;
        Selection.activeGameObject = room.gameObject;
        var bounds = room.GetComponent<BoxCollider>().bounds;
        SceneView.lastActiveSceneView?.LookAt(bounds.center, Quaternion.Euler(55, -30, 0),
            Mathf.Max(bounds.size.x, bounds.size.z) * .8f);
    }

    // Batch entry point; deliberately refuses to overwrite a scene that may have hand edits.
    public static void Create() => CreateScene(ScenePath, Layouts, "Apartment Rooms");

    public static void CreateScene(string scenePath, string[] layouts, string containerName, float? firstMiniScale = null)
    {
        if (File.Exists(scenePath)) throw new InvalidOperationException("Scene already exists; edit it directly instead of rebuilding over it: " + scenePath);
        if (!AssetDatabase.CopyAsset(BaselinePath, scenePath)) throw new IOException("Cannot copy baseline scene.");
        var scene = EditorSceneManager.OpenScene(scenePath, OpenSceneMode.Additive);
        var previous = SceneManager.GetActiveScene();
        SceneManager.SetActiveScene(scene);
        try
        {
            var wim = InScene<WIMController>(scene).Single();
            var rooms = Rooms(wim);
            if (rooms.Length != layouts.Length) throw new InvalidOperationException("Expected three existing room slots.");
            var template = rooms[0].GetComponentsInChildren<Grabbable>(true).First(g => !g.isCamera);
            var regular = MaterialOf(template, "regularMaterial");
            var warning = MaterialOf(template, "warningMaterial");
            var marker = (Transform)new SerializedObject(wim).FindProperty("view").objectReferenceValue;
            var fullRooms = new GameObject(containerName).transform;
            for (int i = 0; i < rooms.Length; i++)
            {
                var mini = rooms[i].transform;
                if (i == 0 && firstMiniScale.HasValue) mini.localScale = Vector3.one * firstMiniScale.Value;
                var full = mini.GetComponent<RReference>().referredRoom;
                // Grabbable's trigger callback expects the room collider to have a parent.
                full.SetParent(fullRooms, true);
                ClearRoom(mini, marker);
                ClearRoom(full, marker);
                Populate(full, mini, layouts[i], regular, warning);
                full.gameObject.SetActive(i == 0);
                mini.gameObject.SetActive(i == 0);
            }
            AlignCatalogue(wim);
            if (firstMiniScale.HasValue) SpaceCatalogue(wim, rooms[0].transform);
            var first = rooms[0].GetComponent<RReference>().referredRoom;
            var spawn = FindSpawn(first);
            var rig = (Transform)new SerializedObject(wim).FindProperty("XRRig").objectReferenceValue;
            rig.position = spawn;
            rig.rotation = Quaternion.Euler(0, -90, 0);
            marker.SetParent(rooms[0].transform, false);
            marker.localPosition = spawn;
            marker.localRotation = rig.rotation;
            ConfigureLighting(scene);
            EditorSceneManager.MarkSceneDirty(scene);
            if (!EditorSceneManager.SaveScene(scene)) throw new IOException("Apartment scene save failed.");
            Debug.Log("DOLLHOUSE_SCENE_CREATED " + scenePath + " spawn=" + spawn.ToString("F3"));
        }
        finally
        {
            if (previous.IsValid() && previous.isLoaded) SceneManager.SetActiveScene(previous);
            EditorSceneManager.CloseScene(scene, true);
        }
    }

    public static IEnumerable<T> InScene<T>(Scene scene) where T : Component =>
        scene.GetRootGameObjects().SelectMany(r => r.GetComponentsInChildren<T>(true));

    public static GameObject[] Rooms(WIMController wim)
    {
        var property = new SerializedObject(wim).FindProperty("rooms");
        return Enumerable.Range(0, property.arraySize)
            .Select(i => (GameObject)property.GetArrayElementAtIndex(i).objectReferenceValue).ToArray();
    }

    static Material MaterialOf(Grabbable template, string field) =>
        (Material)new SerializedObject(template).FindProperty(field).objectReferenceValue;

    static void ClearRoom(Transform room, Transform marker)
    {
        foreach (Transform child in room.Cast<Transform>().ToArray())
            if (child != marker && !(child.GetComponent<Grabbable>()?.isCamera ?? false))
                Object.DestroyImmediate(child.gameObject);
    }

    sealed class Piece
    {
        public Transform transform;
        public Bounds bounds;
        public string model;
    }

    static void Populate(Transform full, Transform mini, string layout, Material regular, Material warning)
    {
        var source = AssetDatabase.LoadAssetAtPath<GameObject>(Pack + layout + ".prefab");
        if (!source) throw new FileNotFoundException("Missing Dollhouse layout: " + layout);
        var assembly = Object.Instantiate(source);
        assembly.transform.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
        assembly.transform.localScale = Vector3.one;
        var pieces = assembly.transform.Cast<Transform>().Where(t => t.GetComponent<Renderer>())
            .Select(t => new Piece { transform = t, bounds = t.GetComponent<Renderer>().bounds,
                model = t.name.Split('.')[0] }).ToList();
        var floors = pieces.Where(p => p.model.StartsWith("SM_LPI_Floor_") || p.model.StartsWith("SM_LPI_Struct_Floor_")).ToArray();
        if (floors.Length == 0) throw new InvalidOperationException(layout + " has no floor geometry.");
        var footprint = floors[0].bounds;
        foreach (var p in floors.Skip(1)) footprint.Encapsulate(p.bounds);
        var offset = new Vector3(footprint.center.x, 0, footprint.center.z);
        // Build at the origin, so the source's authored metre dimensions and rotations stay intact.
        foreach (var p in pieces) p.transform.position -= offset;
        foreach (var p in pieces) p.bounds = p.transform.GetComponent<Renderer>().bounds;
        footprint.center -= offset;
        var furniture = pieces.Where(IsFurniture).ToList();
        var wrappers = new Dictionary<Piece, Transform>();
        foreach (var p in furniture)
        {
            var root = new GameObject(p.transform.name.Replace("SM_LPI_", ""));
            root.transform.position = new Vector3(p.transform.position.x, 0, p.transform.position.z);
            root.transform.rotation = p.transform.rotation;
            var visual = new GameObject("Dollhouse Visual").transform;
            visual.SetParent(root.transform, false);
            p.transform.SetParent(visual, true);
            wrappers.Add(p, root.transform);
        }
        // Books, cushions, lamps and desk accessories travel with their supporting furniture.
        foreach (var p in pieces.Except(furniture).Where(CanAttach))
        {
            var support = furniture.Where(f => Supports(f, p)).OrderBy(f =>
                f.bounds.size.x * f.bounds.size.z).FirstOrDefault();
            if (support != null) p.transform.SetParent(wrappers[support].Find("Dollhouse Visual"), true);
        }
        foreach (var p in furniture)
        {
            var root = wrappers[p];
            foreach (var col in root.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
            var box = root.gameObject.AddComponent<BoxCollider>();
            box.isTrigger = true;
            var bounds = VisualBounds(root, root.Find("Dollhouse Visual"));
            var bottom = Mathf.Max(.045f, bounds.min.y + .025f);
            box.center = new Vector3(bounds.center.x, (bottom + bounds.max.y) * .5f, bounds.center.z);
            box.size = new Vector3(Mathf.Max(.06f, bounds.size.x - .04f),
                Mathf.Max(.06f, bounds.max.y - bottom), Mathf.Max(.06f, bounds.size.z - .04f));
            var rb = root.gameObject.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            var indicator = GameObject.CreatePrimitive(PrimitiveType.Cube);
            indicator.name = "Placement Indicator";
            Object.DestroyImmediate(indicator.GetComponent<Collider>());
            indicator.transform.SetParent(root, false);
            indicator.transform.localPosition = new Vector3(box.center.x, .025f, box.center.z);
            indicator.transform.localScale = new Vector3(box.size.x + .06f, .015f, box.size.z + .06f);
            indicator.GetComponent<Renderer>().sharedMaterial = regular;
            indicator.SetActive(false);
            var grab = root.gameObject.AddComponent<Grabbable>();
            var serialized = new SerializedObject(grab);
            serialized.FindProperty("mySelf").objectReferenceValue = root.Find("Dollhouse Visual");
            serialized.FindProperty("indicator").objectReferenceValue = indicator.transform;
            serialized.FindProperty("regularMaterial").objectReferenceValue = regular;
            serialized.FindProperty("warningMaterial").objectReferenceValue = warning;
            serialized.ApplyModifiedPropertiesWithoutUndo();
            grab.isOut = true;
            root.gameObject.AddComponent<DReference>();
            root.SetParent(full, false);
        }
        // Fixed architecture and fixtures stay separate from movable furniture.
        foreach (Transform t in assembly.transform.Cast<Transform>().ToArray())
        {
            if (t.name.Contains("RoomCam")) { Object.DestroyImmediate(t.gameObject); continue; }
            t.SetParent(full, false);
            // Floor/rug contacts must not count as furniture overlaps. Small decor is visual only.
            if (!BlocksPlacement(t.name))
                foreach (var col in t.GetComponentsInChildren<Collider>()) Object.DestroyImmediate(col);
        }
        Object.DestroyImmediate(assembly);
        AddFloorPlanVoids(full, footprint, floors.Select(p => p.bounds).ToArray());
        var roomBox = full.GetComponent<BoxCollider>();
        roomBox.center = new Vector3(0, 1.5f, 0);
        roomBox.size = new Vector3(footprint.size.x, 3.2f, footprint.size.z);
        roomBox.isTrigger = true;
        // RegularGrabber intersects this renderer's bounds by the inherited literal name "floor".
        var floor = GameObject.CreatePrimitive(PrimitiveType.Cube);
        floor.name = "floor";
        Object.DestroyImmediate(floor.GetComponent<Collider>());
        floor.transform.SetParent(full, false);
        floor.transform.localPosition = new Vector3(0, -.015f, 0);
        floor.transform.localScale = new Vector3(footprint.size.x, .03f, footprint.size.z);
        floor.GetComponent<Renderer>().enabled = false;
        foreach (Transform child in full.Cast<Transform>().ToArray())
        {
            if (child.GetComponent<Grabbable>()?.isCamera == true) continue;
            var copy = Object.Instantiate(child.gameObject, mini, false);
            copy.name = child.name;
            var g = copy.GetComponent<Grabbable>();
            if (g)
            {
                g.isOut = false;
                copy.GetComponent<DReference>().referObj = child;
                child.GetComponent<DReference>().referObj = copy.transform;
            }
        }
        var miniBox = mini.GetComponent<BoxCollider>();
        miniBox.center = roomBox.center;
        miniBox.size = roomBox.size;
        Debug.Log($"DOLLHOUSE_LAYOUT {layout}: {furniture.Count} movable items, footprint {footprint.size:F2}");
    }

    static bool IsFurniture(Piece p)
    {
        if (p.bounds.min.y > .16f || p.bounds.max.y < .15f) return false;
        var n = p.model;
        return n.StartsWith("SM_LPI_Seat_") || n.StartsWith("SM_LPI_Table_") ||
            n.StartsWith("SM_LPI_Bed_") || n.StartsWith("SM_LPI_Storage_") ||
            n.StartsWith("SM_LPI_Plant_") || n.StartsWith("SM_LPI_Light_Floor_") ||
            new[] { "Office_Desk", "Office_Chair", "Office_FileCabinet", "Office_Pedestal", "Office_CoatStand", "Office_Wastebasket", "Util_Hamper", "Decor_CoatRack", "Decor_UmbrellaStand",
                "Kids_Bed", "Kids_BeanBag", "Kids_Chair", "Kids_Chest", "Kids_Table", "Kids_ToyBox", "Kids_Wardrobe", "Kids_RockingHorse",
                "Util_Workbench", "Util_ShelfRack", "Util_IronBoard", "Util_StepStool", "Util_Crate", "Util_Vacuum", "Util_Toolbox" }
                .Any(s => n.StartsWith("SM_LPI_" + s));
    }

    static bool CanAttach(Piece p) => p.bounds.min.y > .15f && !p.model.StartsWith("SM_LPI_RoomCam") &&
        (!p.model.StartsWith("SM_LPI_Util_") || p.model.StartsWith("SM_LPI_Util_Toolbox_") || p.model.StartsWith("SM_LPI_Util_Iron_")) &&
        !new[] { "Room", "Struct", "Floor", "Open", "Kitchen", "Appl", "Bath", "Fire" }
            .Any(s => p.model.StartsWith("SM_LPI_" + s + "_")) &&
        !new[] { "Wall", "Picture", "Mirror", "Curtain", "Pinboard", "Pendant", "Sconce" }
            .Any(s => p.model.Contains(s));

    static bool Supports(Piece f, Piece p)
    {
        var b = f.bounds;
        var c = p.bounds.center;
        return c.x >= b.min.x - .08f && c.x <= b.max.x + .08f &&
            c.z >= b.min.z - .08f && c.z <= b.max.z + .08f &&
            p.bounds.min.y <= b.max.y + .18f && p.bounds.min.y >= b.min.y + .12f;
    }

    static bool BlocksPlacement(string n) =>
        n.StartsWith("SM_LPI_Room_") || n.StartsWith("SM_LPI_Open_") ||
        n.StartsWith("SM_LPI_Kitchen_") || n.StartsWith("SM_LPI_Appl_") ||
        n.StartsWith("SM_LPI_Bath_Vanity") || n.StartsWith("SM_LPI_Bath_Tub") ||
        n.StartsWith("SM_LPI_Bath_Toilet") || n.StartsWith("SM_LPI_Fire_Surround");

    static void SpaceCatalogue(WIMController wim, Transform mini)
    {
        var warehouse = (GameObject)new SerializedObject(wim).FindProperty("wareHouse").objectReferenceValue;
        var roomBox = mini.GetComponent<BoxCollider>();
        var catalogueBox = warehouse.GetComponent<BoxCollider>();
        float rightEdge = mini.localPosition.x + (roomBox.center.x + roomBox.size.x * .5f) * mini.localScale.x;
        float catalogueLeft = (catalogueBox.center.x - catalogueBox.size.x * .5f) * warehouse.transform.localScale.x;
        var pos = warehouse.transform.localPosition;
        pos.x = Mathf.Max(pos.x, rightEdge - catalogueLeft + .1f);
        warehouse.transform.localPosition = pos;
    }

    static void AlignCatalogue(WIMController wim)
    {
        var warehouse = (GameObject)new SerializedObject(wim).FindProperty("wareHouse").objectReferenceValue;
        foreach (var g in warehouse.GetComponentsInChildren<Grabbable>(true).Where(g => !g.isCamera))
        {
            var visual = (Transform)new SerializedObject(g).FindProperty("mySelf").objectReferenceValue;
            var bounds = VisualBounds(g.transform, visual);
            // Legacy catalogue bounds extend below y=0. Lift only these scene instances so a
            // spawned item does not collide with the Dollhouse shell's physical floor forever.
            visual.localPosition -= Vector3.up * bounds.min.y;
            bounds.center -= Vector3.up * bounds.min.y;
            var box = g.GetComponent<BoxCollider>();
            float bottom = .045f / Mathf.Abs(g.transform.localScale.y);
            box.center = new Vector3(bounds.center.x, (bottom + bounds.max.y) * .5f, bounds.center.z);
            box.size = new Vector3(Mathf.Max(.06f, bounds.size.x - .025f),
                Mathf.Max(.06f, bounds.max.y - bottom), Mathf.Max(.06f, bounds.size.z - .025f));
        }
    }

    static Bounds VisualBounds(Transform root, Transform visual)
    {
        var meshes = visual.GetComponentsInChildren<MeshFilter>(true).Where(m => m.sharedMesh).ToArray();
        if (meshes.Length == 0) throw new InvalidOperationException("Visual missing: " + root.name);
        Bounds bounds = default;
        bool first = true;
        foreach (var mesh in meshes)
        {
            var b = mesh.sharedMesh.bounds;
            for (int corner = 0; corner < 8; corner++)
            {
                var p = b.center + Vector3.Scale(b.extents, new Vector3(
                    (corner & 1) == 0 ? -1 : 1, (corner & 2) == 0 ? -1 : 1, (corner & 4) == 0 ? -1 : 1));
                p = root.InverseTransformPoint(mesh.transform.TransformPoint(p));
                if (first) { bounds = new Bounds(p, Vector3.zero); first = false; }
                else bounds.Encapsulate(p);
            }
        }
        return bounds;
    }

    static void AddFloorPlanVoids(Transform room, Bounds footprint, Bounds[] tiles)
    {
        // The apartment has a non-rectangular outline. Block empty regions inside its enclosing
        // room box so the inherited overlap/rollback code cannot leave furniture in mid-air.
        const float cell = .2f;
        int columns = Mathf.CeilToInt(footprint.size.x / cell);
        int rows = Mathf.CeilToInt(footprint.size.z / cell);
        float dx = footprint.size.x / columns, dz = footprint.size.z / rows;
        for (int row = 0; row < rows; row++)
        {
            float z = footprint.min.z + (row + .5f) * dz;
            int start = -1;
            for (int col = 0; col <= columns; col++)
            {
                float x = footprint.min.x + (col + .5f) * dx;
                bool empty = col < columns && !tiles.Any(t => x >= t.min.x - .001f && x <= t.max.x + .001f &&
                    z >= t.min.z - .001f && z <= t.max.z + .001f);
                if (empty && start < 0) start = col;
                if (empty || start < 0) continue;
                var blocker = new GameObject("Outside floor plan " + row + "-" + start);
                blocker.transform.SetParent(room, false);
                var box = blocker.AddComponent<BoxCollider>();
                box.center = new Vector3(footprint.min.x + (start + col) * .5f * dx, 1.5f, z);
                box.size = new Vector3((col - start) * dx, 3, dz);
                box.isTrigger = true;
                start = -1;
            }
        }
    }

    static Vector3 FindSpawn(Transform room)
    {
        Physics.SyncTransforms();
        var box = room.GetComponent<BoxCollider>().bounds;
        var living = room.Cast<Transform>().FirstOrDefault(t => t.name == "SM_LPI_Room_Living");
        var preferred = living ? living.GetComponent<Renderer>().bounds.center : Vector3.zero;
        preferred.y = 0;
        // Prefer a clear standing space near the centre; never place the headset in furniture.
        for (float radius = 0; radius < Mathf.Max(box.size.x, box.size.z); radius += .25f)
        for (float x = -radius; x <= radius; x += .25f)
        for (float z = -radius; z <= radius; z += .25f)
        {
            if (Mathf.Abs(x) < radius && Mathf.Abs(z) < radius) continue;
            var point = preferred + new Vector3(x, 0, z);
            if (!box.Contains(point + Vector3.up)) continue;
            var hits = Physics.OverlapCapsule(point + Vector3.up * .4f, point + Vector3.up * 1.65f, .38f,
                ~0, QueryTriggerInteraction.Collide);
            if (hits.Any(c => c.transform != room && c.transform.IsChildOf(room))) continue;
            return point;
        }
        throw new InvalidOperationException("No clear standing area found in apartment.");
    }

    static void ConfigureLighting(Scene scene)
    {
        var sun = InScene<Light>(scene).FirstOrDefault(l => l.type == LightType.Directional);
        if (sun)
        {
            sun.color = new Color(1, .93f, .83f);
            sun.intensity = 1.05f;
            sun.transform.rotation = Quaternion.Euler(48, -38, 0);
        }
        var fill = new GameObject("Apartment daylight fill").AddComponent<Light>();
        fill.type = LightType.Directional;
        fill.color = new Color(.86f, .9f, 1);
        fill.intensity = .35f;
        fill.shadows = LightShadows.None;
        fill.transform.rotation = Quaternion.Euler(24, 152, 0);
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = new Color(.72f, .76f, .82f);
        RenderSettings.ambientEquatorColor = new Color(.64f, .61f, .56f);
        RenderSettings.ambientGroundColor = new Color(.4f, .37f, .33f);
    }
}
