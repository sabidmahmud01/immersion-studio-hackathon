using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.SceneManagement;
using UnityEngine.XR.Management;
using Object = UnityEngine.Object;

/// <summary>Run in a disposable project copy; headset tracking and comfort require hardware.</summary>
[InitializeOnLoad]
public static class DollhouseApartmentValidation
{
    const string SessionKey = "DollhouseApartmentSmoke";
    static readonly StringBuilder Report = new StringBuilder();
    static IEnumerator routine;
    static double started, waitUntil;
    static int errors, searchErrors;
    static Gamepad pad;
    static InputAction stick;
    static string reportPrefix = SessionState.GetString(SessionKey + "Report", "apartment");

    static DollhouseApartmentValidation()
    {
        if (!SessionState.GetBool(SessionKey, false)) return;
        started = EditorApplication.timeSinceStartup;
        Application.logMessageReceived += Log;
        EditorApplication.update += Tick;
    }

    public static void Run() => RunScene(DollhouseApartmentSetup.ScenePath, "apartment");

    public static void RunScene(string scenePath, string reportName)
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run this validation in a disposable batch-mode project copy.");
        reportPrefix = reportName;
        SessionState.SetString(SessionKey + "Report", reportName);
        var scene = EditorSceneManager.OpenScene(scenePath);
        var transforms = DollhouseApartmentSetup.InScene<Transform>(scene).ToArray();
        Require(!transforms.Any(t => t.name.StartsWith("SM_LPI_RoomCam")), "Pack camera guide meshes removed");
        Require(transforms.Sum(t => GameObjectUtility.GetMonoBehavioursWithMissingScriptCount(t.gameObject)) == 0, "No missing scripts");
        Require(DollhouseApartmentSetup.InScene<MeshFilter>(scene).All(m => m.sharedMesh), "No missing meshes");
        Require(DollhouseApartmentSetup.InScene<Renderer>(scene).All(r => r.sharedMaterials.All(m => m && m.shader && m.shader.isSupported)), "Materials and shaders resolve");
        var rooms = DollhouseApartmentSetup.Rooms(DollhouseApartmentSetup.InScene<WIMController>(scene).Single());
        Require(rooms.Length == 3, "Three room-switching slots retained");
        foreach (var mini in rooms)
        {
            var full = mini.GetComponent<RReference>().referredRoom;
            Require(full && full.GetComponent<RReference>().referredRoom == mini.transform, mini.name + " reciprocal room links");
            Require(full.Find("floor") && full.Find("floor").GetComponent<MeshRenderer>(), mini.name + " named ray-intersection floor");
            var furniture = mini.GetComponentsInChildren<Grabbable>(true).Where(g => !g.isCamera).ToArray();
            Require(furniture.Length >= 5, mini.name + " furnished: " + furniture.Length + " movable items");
            foreach (var g in furniture)
            {
                var pair = g.GetComponent<DReference>().referObj;
                Require(pair && pair.parent == full && pair.GetComponent<DReference>().referObj == g.transform, g.name + " paired");
                Require(g.transform.parent == mini.transform && g.GetComponent<BoxCollider>() && g.GetComponent<Rigidbody>(), g.name + " direct selection root");
                Require(Vector3.Distance(g.transform.localPosition, pair.localPosition) < .001f, g.name + " position matches");
                Require(Quaternion.Angle(g.transform.localRotation, pair.localRotation) < .01f, g.name + " rotation matches");
                Require(Vector3.Distance(g.transform.localScale, pair.localScale) < .001f, g.name + " scale matches");
                var so = new SerializedObject(g);
                foreach (string field in new[] { "mySelf", "indicator", "regularMaterial", "warningMaterial" })
                    Require(so.FindProperty(field).objectReferenceValue, g.name + " " + field);
                var visual = (Transform)so.FindProperty("mySelf").objectReferenceValue;
                Require(!visual.GetComponentsInChildren<Collider>(true).Any(c => c.enabled), g.name + " child meshes do not intercept selection");
            }
        }
        Debug.Log("DOLLHOUSE_STATIC_PASS");
        Directory.CreateDirectory("Logs");
        File.WriteAllText("Logs/" + reportPrefix + "-static-validation.txt", Report.ToString());
        // Only the disposable validation project's in-memory XR startup setting is changed.
        // This allows input/physics checks on a machine with no connected headset.
        if (XRGeneralSettings.Instance) XRGeneralSettings.Instance.InitManagerOnStart = false;
        SessionState.SetBool(SessionKey, true);
        EditorApplication.EnterPlaymode();
    }

    static void Log(string message, string trace, LogType type)
    {
        if (trace.Contains("UnityEditor.Search.SearchDatabase")) { searchErrors++; return; }
        if (type == LogType.Exception || type == LogType.Error || type == LogType.Assert)
        { errors++; Report.AppendLine("ERROR: " + message); }
    }

    static void Tick()
    {
        if (EditorApplication.timeSinceStartup - started > 120) { Finish("Timed out waiting for Play Mode checks"); return; }
        if (!EditorApplication.isPlaying || EditorApplication.timeSinceStartup < waitUntil || EditorApplication.timeSinceStartup - started < 2) return;
        try
        {
            if (routine == null) routine = Exercise();
            if (!routine.MoveNext()) { Finish(null); return; }
            waitUntil = EditorApplication.timeSinceStartup + (routine.Current is float delay ? delay : .05f);
        }
        catch (Exception e) { Finish(e.ToString()); }
    }

    static IEnumerator Exercise()
    {
        var scene = SceneManager.GetActiveScene();
        var wim = DollhouseApartmentSetup.InScene<WIMController>(scene).Single();
        var hand = DollhouseApartmentSetup.InScene<RegularGrabber>(scene).Single();
        hand.enabled = false; // Test explicit input/physics steps without an untracked controller moving objects between them.
        var rooms = DollhouseApartmentSetup.Rooms(wim);
        var mini = rooms[0].transform;
        var full = mini.GetComponent<RReference>().referredRoom;
        Require(wim.currRoom == mini.gameObject && !wim.WareHouseIsOn(), "Startup room and catalogue visibility");
        var rig = (Transform)new SerializedObject(wim).FindProperty("XRRig").objectReferenceValue;
        Physics.SyncTransforms();
        Require(!Physics.OverlapCapsule(rig.position + Vector3.up * .4f, rig.position + Vector3.up * 1.65f, .35f,
            ~0, QueryTriggerInteraction.Collide).Any(c => c.transform != full && c.transform.IsChildOf(full)), "Headset starts in clear standing space");
        var g = full.Cast<Transform>().Select(t => t.GetComponent<Grabbable>()).First(x => x && x.name.Contains("Chair"));
        var pair = g.GetComponent<DReference>().referObj;
        var original = g.transform.localPosition;
        var target = ClearPosition(full, g);
        Set(hand, "currentObject", g);
        hand.Grab(default);
        g.UpdatePosAngNor(target);
        yield return .3f;
        Require(Vector3.Distance(pair.localPosition, g.transform.localPosition) < .001f, "Full-size movement follows in miniature");
        hand.Release(default);
        Require(Vector3.Distance(g.transform.position, target) < .001f, "Valid placement commits");

        // Exercise the real manipulation callback with Input System events.
        pad = InputSystem.AddDevice<Gamepad>();
        stick = new InputAction("Apartment smoke stick", InputActionType.Value, "<Gamepad>/leftStick");
        stick.performed += hand.ManipulateModel;
        stick.Enable();
        Set(hand, "currentObject", g);
        hand.Grab(default);
        var angle = g.transform.localRotation;
        SendStick(new Vector2(1, 0));
        yield return .1f;
        Require(Quaternion.Angle(angle, g.transform.localRotation) > .001f, "Stick rotates held furniture");
        SendStick(Vector2.zero);
        var scale = g.transform.localScale;
        SendStick(new Vector2(0, 1));
        yield return .1f;
        Require(Vector3.Distance(scale, g.transform.localScale) > .00001f, "Stick resizes held furniture");
        SendStick(Vector2.zero);
        g.GetComponent<DReference>().UpdateRefObject();
        hand.Release(default);
        Require(Quaternion.Angle(g.transform.localRotation, pair.localRotation) < .01f &&
            Vector3.Distance(g.transform.localScale, pair.localScale) < .001f, "Rotation and scale match counterpart");
        stick.performed -= hand.ManipulateModel;

        var committed = g.transform.localPosition;
        Set(hand, "currentObject", g);
        hand.Grab(default);
        g.UpdatePosAngNor(full.position + new Vector3(50, 0, 50));
        yield return .3f;
        hand.Release(default);
        Require(Vector3.Distance(g.transform.localPosition, committed) < .001f &&
            Vector3.Distance(pair.localPosition, committed) < .001f, "Out-of-room placement rolls back both copies");

        // Use an actual other furniture collider to trigger the inherited overlap rollback.
        var obstacle = full.Cast<Transform>().Select(t => t.GetComponent<Grabbable>()).First(x => x && x != g && x.name.Contains("Sofa"));
        Set(hand, "currentObject", g);
        hand.Grab(default);
        g.UpdatePosAngNor(obstacle.transform.position);
        yield return .3f;
        hand.Release(default);
        Require(Vector3.Distance(g.transform.localPosition, committed) < .001f, "Furniture collision rolls back placement");

        var voidBox = full.GetComponentsInChildren<BoxCollider>().First(c => c.name.StartsWith("Outside floor plan"));
        Set(hand, "currentObject", g);
        hand.Grab(default);
        var voidPoint = voidBox.bounds.center;
        voidPoint.y = 0;
        g.UpdatePosAngNor(voidPoint);
        yield return .3f;
        hand.Release(default);
        Require(Vector3.Distance(g.transform.localPosition, committed) < .001f, "Empty floor-plan region rejects placement");

        // Miniature -> full-size direction, not only the reverse direction.
        var small = pair.GetComponent<Grabbable>();
        Set(hand, "currentObject", small);
        hand.Grab(default);
        var smallTarget = mini.TransformPoint(target + new Vector3(.05f, 0, 0));
        small.UpdatePosAngNor(smallTarget);
        yield return .2f;
        hand.Release(default);
        Require(Vector3.Distance(small.transform.localPosition, g.transform.localPosition) < .001f, "Miniature movement follows at full size");

        wim.WareHouseOnOff(default);
        Require(wim.WareHouseIsOn(), "Catalogue opens");
        var warehouse = (GameObject)new SerializedObject(wim).FindProperty("wareHouse").objectReferenceValue;
        var catalogue = warehouse.GetComponentsInChildren<Grabbable>().First(x => !x.isCamera && x.name.Contains("Chair"));
        Set(hand, "wareHouseGrabber", true);
        Set(hand, "currentObject", catalogue);
        hand.Grab(default);
        var spawned = Get<Grabbable>(hand, "grabbedObject");
        var spawnedPair = spawned.GetComponent<DReference>().referObj;
        spawned.UpdatePosAngNor(mini.TransformPoint(ClearPosition(full, spawnedPair.GetComponent<Grabbable>())));
        yield return .3f;
        hand.Release(default);
        Require(spawned && spawnedPair && !spawned.isUnstable, "Catalogue creates a valid linked furniture pair");
        spawned.RemoveThis();
        yield return .2f;
        Require(!spawned && !spawnedPair, "Deleting furniture removes its counterpart");
        Set(hand, "wareHouseGrabber", false);
        wim.WareHouseOnOff(default);
        Require(!wim.WareHouseIsOn(), "Catalogue closes");

        // Room switching and the inherited viewpoint-marker path remain connected.
        var view = (Transform)new SerializedObject(wim).FindProperty("view").objectReferenceValue;
        var viewpoint = view.GetComponent<Grabbable>();
        Set(hand, "currentObject", viewpoint);
        hand.Grab(default);
        stick.Dispose();
        stick = new InputAction("Room switch smoke", InputActionType.Value, "<Gamepad>/rightStick");
        stick.performed += context =>
        {
            wim.TriggerDown(default);
            wim.ManipulateWIM(context);
            wim.TriggerUp(default);
        };
        stick.Enable();
        InputSystem.QueueDeltaStateEvent(pad.rightStick, new Vector2(1, 0));
        InputSystem.Update();
        yield return .2f;
        Require(wim.currRoom == rooms[1] && view.parent == rooms[1].transform, "Left trigger and stick switch miniature room while carrying viewpoint");
        viewpoint.UpdatePosAngNor(rooms[1].transform.TransformPoint(Vector3.zero));
        yield return .3f;
        hand.Release(default);
        var secondFull = rooms[1].GetComponent<RReference>().referredRoom;
        Require(secondFull.gameObject.activeSelf && !full.gameObject.activeSelf, "Placing viewpoint switches full-size room");
        stick.Dispose();
        InputSystem.RemoveDevice(pad);
        Debug.Log("DOLLHOUSE_RUNTIME_PASS");
    }

    static Vector3 ClearPosition(Transform room, Grabbable g)
    {
        Physics.SyncTransforms();
        var rootBounds = room.GetComponent<BoxCollider>().bounds;
        var collider = g.GetComponent<BoxCollider>();
        var half = Vector3.Scale(collider.size, g.transform.lossyScale) * .5f;
        for (float x = rootBounds.min.x + .5f; x < rootBounds.max.x - .5f; x += .25f)
        for (float z = rootBounds.min.z + .5f; z < rootBounds.max.z - .5f; z += .25f)
        {
            var point = new Vector3(x, 0, z);
            var centre = point + g.transform.TransformVector(collider.center);
            var hits = Physics.OverlapBox(centre, half + new Vector3(.03f, 0, .03f), g.transform.rotation, ~0, QueryTriggerInteraction.Collide);
            if (!hits.Any(c => c.transform != room && c.transform != g.transform && c.transform.IsChildOf(room))) return point;
        }
        throw new Exception("No collision-free placement found for " + g.name);
    }

    static void SendStick(Vector2 value)
    {
        InputSystem.QueueDeltaStateEvent(pad.leftStick, value);
        InputSystem.Update();
    }
    static FieldInfo Field(object obj, string name) => obj.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
    static void Set(object obj, string name, object value) => Field(obj, name).SetValue(obj, value);
    static T Get<T>(object obj, string name) => (T)Field(obj, name).GetValue(obj);
    static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
        Report.AppendLine("PASS: " + message);
    }
    static void Finish(string failure)
    {
        EditorApplication.update -= Tick;
        SessionState.SetBool(SessionKey, false);
        if (failure != null) { errors++; Report.AppendLine("FAIL: " + failure); }
        Report.AppendLine("Project errors: " + errors);
        Report.AppendLine("Unity editor search exceptions: " + searchErrors);
        Report.AppendLine("Headset tracking, button mapping, comfort and performance were not tested.");
        Directory.CreateDirectory("Logs");
        File.WriteAllText("Logs/" + reportPrefix + "-validation.txt", Report.ToString());
        Debug.Log("DOLLHOUSE_SMOKE_ERRORS=" + errors);
        EditorApplication.Exit(errors == 0 ? 0 : 1);
    }
}
