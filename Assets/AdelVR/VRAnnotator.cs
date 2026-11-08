using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

/// <summary>
/// VR pointing and annotation (left controller).
///   Left trigger, half pressed : laser pointer + dot (also visible in the desktop view)
///   Left trigger, fully pressed: draw a line on whatever you point at
///   Y button                   : undo the last line
/// A line is anchored to the furniture it was started on (moves with it),
/// otherwise to the room, so it stays at the same spot in the shared scene.
/// </summary>
public sealed class VRAnnotator : MonoBehaviour
{
    public float pointThreshold = 0.02f;   // trigger amount that shows the pointer (lightest touch)
    public float drawThreshold = 0.6f;     // trigger amount that draws
    public float maxDistance = 15f;
    public float lineWidth = 0.012f;
    public Color lineColor = new Color(1f, 0.25f, 0.42f);
    public Color pointerColor = new Color(1f, 0.55f, 0.68f);       // laser: lighter shade of the line colour

    /// <summary>When true, the controller is not read; call Tick() yourself (used by tests).</summary>
    public bool externalInput;

    Transform rig, leftHand, rooms;
    Material lineMaterial, pointerMaterial;
    LineRenderer laser;
    Transform dot;
    LineRenderer stroke;
    readonly List<Vector3> strokeWorld = new List<Vector3>();
    readonly Stack<GameObject> history = new Stack<GameObject>();
    bool lastUndo;

    public int LineCount => history.Count(h => h);
    public bool PointerVisible => laser && laser.enabled;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name != "DollhouseFamily") return;
        new GameObject("VR Annotations").AddComponent<VRAnnotator>();
    }

    void Start()
    {
        rig = GameObject.Find("XR Rig")?.transform;
        rooms = GameObject.Find("Family Rooms")?.transform;
        leftHand = rig ? rig.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "LeftHand Controller") : null;
        var shader = Resources.Load<Shader>("AdelUnlit");
        if (!rig || !rooms || !leftHand || !shader)
        {
            Debug.LogError("VR Annotations: missing XR Rig, left controller, Family Rooms or AdelUnlit shader");
            enabled = false;
            return;
        }
        lineMaterial = new Material(shader);
        pointerMaterial = new Material(shader);

        laser = NewLine("Pointer laser", transform, pointerMaterial, 0.006f);
        laser.useWorldSpace = true;
        laser.positionCount = 2;
        laser.startColor = laser.endColor = pointerColor;
        laser.enabled = false;

        var sphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
        sphere.name = "Pointer dot";
        Destroy(sphere.GetComponent<Collider>());
        sphere.transform.SetParent(transform, false);
        sphere.transform.localScale = Vector3.one * 0.04f;
        var dotMaterial = new Material(shader) { color = lineColor }; // the dot marks where the line will be drawn
        sphere.GetComponent<MeshRenderer>().sharedMaterial = dotMaterial;
        dot = sphere.transform;
        dot.gameObject.SetActive(false);
    }

    void Update()
    {
        if (externalInput || !leftHand) return;
        var device = InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        float trigger = 0;
        bool undo = false, tracked = false;
        if (device.isValid)
        {
            device.TryGetFeatureValue(CommonUsages.isTracked, out tracked);
            device.TryGetFeatureValue(CommonUsages.trigger, out trigger);
            device.TryGetFeatureValue(CommonUsages.secondaryButton, out undo); // Y
        }
        if (!tracked) trigger = 0;
        Tick(new Ray(leftHand.position, leftHand.forward), trigger, undo);
    }

    /// <summary>One frame of input: pointer ray, trigger amount (0-1), undo button held.</summary>
    public void Tick(Ray ray, float trigger, bool undoHeld)
    {
        if (undoHeld && !lastUndo) Undo();
        lastUndo = undoHeld;

        bool pointing = trigger >= pointThreshold;
        bool drawing = trigger >= drawThreshold;
        Vector3 point = default, normal = Vector3.up;
        Transform anchor = null;
        bool hit = pointing && Cast(ray, out point, out normal, out anchor);

        laser.enabled = pointing;
        dot.gameObject.SetActive(hit);
        if (pointing)
        {
            laser.SetPosition(0, ray.origin);
            laser.SetPosition(1, hit ? point : ray.origin + ray.direction * maxDistance);
        }
        if (hit) dot.position = point;

        if (drawing && hit)
        {
            var surface = point + normal * 0.006f; // lift off the surface to avoid flicker
            if (!stroke) BeginStroke(anchor);
            if (strokeWorld.Count == 0 || Vector3.Distance(strokeWorld[strokeWorld.Count - 1], surface) > 0.008f)
            {
                strokeWorld.Add(surface);
                stroke.positionCount = strokeWorld.Count;
                stroke.SetPosition(strokeWorld.Count - 1, stroke.transform.InverseTransformPoint(surface));
            }
        }
        else if (!drawing && stroke)
        {
            EndStroke();
        }
    }

    public void Undo()
    {
        if (stroke) EndStroke();
        while (history.Count > 0)
        {
            var last = history.Pop();
            if (last) { Destroy(last); return; }
        }
    }

    void BeginStroke(Transform anchor)
    {
        var go = new GameObject("Annotation " + (history.Count + 1));
        go.transform.SetParent(anchor, false);
        // Cancel the anchor's scale so the line width stays the same in the world.
        var s = anchor.lossyScale;
        go.transform.localScale = new Vector3(1 / Mathf.Max(1e-4f, s.x), 1 / Mathf.Max(1e-4f, s.y), 1 / Mathf.Max(1e-4f, s.z));
        stroke = NewLine(go.name, null, lineMaterial, lineWidth, go);
        stroke.useWorldSpace = false;
        stroke.startColor = stroke.endColor = lineColor;
        stroke.numCapVertices = 4;
        stroke.numCornerVertices = 4;
        strokeWorld.Clear();
        history.Push(go);
    }

    void EndStroke()
    {
        if (stroke && stroke.positionCount < 2)
        {
            // A single tap leaves a small mark instead of nothing.
            var p = stroke.GetPosition(0);
            stroke.positionCount = 2;
            stroke.SetPosition(1, p + stroke.transform.InverseTransformVector(Vector3.up * 0.01f));
        }
        stroke = null;
        strokeWorld.Clear();
    }

    bool Cast(Ray ray, out Vector3 point, out Vector3 normal, out Transform anchor)
    {
        var room = rooms.Cast<Transform>().FirstOrDefault(t => t.gameObject.activeInHierarchy);
        point = default; normal = Vector3.up; anchor = room;
        if (!room) return false;

        foreach (var h in Physics.RaycastAll(ray, maxDistance, ~0, QueryTriggerInteraction.Collide).OrderBy(h => h.distance))
        {
            var c = h.collider;
            if (!c || c.transform.IsChildOf(rig)) continue;               // own hands, miniature
            if (c.transform == room) continue;                              // room bounding box
            if (!c.transform.IsChildOf(room)) continue;                     // other rooms / UI
            if (c.name.StartsWith("Outside floor plan ")) continue;          // placement-only blockers
            var item = c.GetComponentInParent<Grabbable>();
            if (item && item.isCamera) continue;
            point = h.point;
            normal = h.normal;
            anchor = item ? item.transform : room;
            // The room shell's collider is below the visible floor tiles (no colliders),
            // so a floor hit is moved up onto the tiles (room floor height) and lifted over rugs.
            if (!item && Vector3.Dot(h.normal, room.up) > 0.7f && h.point.y < room.position.y + 0.03f)
                return FloorPoint(ray, room, out point, out normal);
            return true;
        }

        // Nothing with a collider: fall back to the room's floor.
        return FloorPoint(ray, room, out point, out normal);
    }

    const float FloorLift = 0.014f; // above floor tiles and thin rugs

    bool FloorPoint(Ray ray, Transform room, out Vector3 point, out Vector3 normal)
    {
        normal = room.up;
        point = default;
        var floor = new Plane(room.up, room.position + room.up * FloorLift);
        if (!floor.Raycast(ray, out float d) || d > maxDistance) return false;
        point = ray.GetPoint(d);
        return true;
    }

    static LineRenderer NewLine(string name, Transform parent, Material material, float width, GameObject host = null)
    {
        if (!host)
        {
            host = new GameObject(name);
            host.transform.SetParent(parent, false);
        }
        var line = host.AddComponent<LineRenderer>();
        line.sharedMaterial = material;
        line.widthMultiplier = width;
        line.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        line.receiveShadows = false;
        line.alignment = LineAlignment.View;
        line.positionCount = 0;
        return line;
    }
}
