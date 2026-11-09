using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

/// <summary>
/// VR pointing and annotation (left controller).
///   Tracked left controller    : always-visible aiming laser + surface dot
///   Left trigger, fully pressed: draw a line on whatever you point at
///   Y button                   : undo the last line
/// A line is anchored to the furniture it was started on (moves with it),
/// otherwise to the room, so it stays at the same spot in the shared scene.
/// </summary>
public sealed class VRAnnotator : MonoBehaviour
{
    public bool alwaysShowPointer = true;
    public float pointThreshold = 0.02f;   // used only when alwaysShowPointer is disabled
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
    readonly Stack<List<GameObject>> history = new Stack<List<GameObject>>();
    List<GameObject> gesture;
    Transform strokeAnchor;
    public float maxSurfaceGap = 0.35f;

    // Query-only mesh colliders live in a separate physics scene: they cannot
    // change walking, grabbing, or furniture placement collisions.
    sealed class Surface
    {
        public MeshFilter mesh;
        public Renderer renderer;
        public MeshCollider query;
    }
    readonly List<Surface> surfaces = new List<Surface>();
    Scene queryScene;
    Transform cachedRoom;
    float refreshAt;
    bool lastUndo;

    public int LineCount => history.Count(group => group.Any(go => go));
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
        Tick(new Ray(leftHand.position, leftHand.forward), trigger, undo, tracked);
    }

    /// <summary>One frame of input: pointer ray, trigger amount (0-1), undo button held.</summary>
    public void Tick(Ray ray, float trigger, bool undoHeld, bool tracked = true)
    {
        if (!tracked) { trigger = 0; undoHeld = false; }
        if (undoHeld && !lastUndo) Undo();
        lastUndo = undoHeld;

        bool pointing = tracked && (alwaysShowPointer || trigger >= pointThreshold);
        bool drawing = tracked && trigger >= drawThreshold;
        Vector3 point = default, normal = Vector3.up;
        Transform anchor = null;
        bool hit = pointing && Cast(ray, out point, out normal, out anchor);

        laser.enabled = pointing;
        laser.widthMultiplier = drawing ? 0.006f : 0.0025f;
        laser.startColor = laser.endColor = drawing ? lineColor : pointerColor;
        dot.gameObject.SetActive(hit);
        if (pointing)
        {
            laser.SetPosition(0, ray.origin);
            laser.SetPosition(1, hit ? point : ray.origin + ray.direction * maxDistance);
        }
        if (hit) dot.position = point;

        if (!drawing) gesture = null;
        if (drawing && hit)
        {
            var surface = point + normal * 0.006f; // lift off the surface to avoid flicker
            // Compare in the anchor's current pose, including furniture moved by the PC.
            var previous = stroke && stroke.positionCount > 0
                ? stroke.transform.TransformPoint(stroke.GetPosition(stroke.positionCount - 1)) : surface;
            if (stroke && (anchor != strokeAnchor || Vector3.Distance(previous, surface) > maxSurfaceGap))
                EndStroke();
            if (!stroke) BeginStroke(anchor);
            if (strokeWorld.Count == 0 || Vector3.Distance(previous, surface) > 0.008f)
            {
                strokeWorld.Add(surface);
                stroke.positionCount = strokeWorld.Count;
                stroke.SetPosition(strokeWorld.Count - 1, stroke.transform.InverseTransformPoint(surface));
            }
        }
        else if (stroke)
        {
            EndStroke();
        }
    }

    public void Undo()
    {
        if (stroke) EndStroke();
        gesture = null;
        while (history.Count > 0)
        {
            var last = history.Pop();
            bool alive = last.Any(go => go);
            foreach (var go in last) if (go) Destroy(go);
            if (alive) return;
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
        strokeAnchor = anchor;
        if (gesture == null) { gesture = new List<GameObject>(); history.Push(gesture); }
        gesture.Add(go);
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
        strokeAnchor = null;
        strokeWorld.Clear();
    }

    bool Cast(Ray ray, out Vector3 point, out Vector3 normal, out Transform anchor)
    {
        var room = rooms.Cast<Transform>().FirstOrDefault(t => t.gameObject.activeInHierarchy);
        point = default; normal = Vector3.up; anchor = room;
        if (!room) return false;

        RefreshSurfaces(room);
        var candidates = new List<Surface>();
        foreach (var s in surfaces)
        {
            if (!s.mesh || !s.renderer || !s.renderer.enabled || !s.mesh.gameObject.activeInHierarchy) continue;
            if (!s.renderer.bounds.IntersectRay(ray, out float entry) || entry > maxDistance) continue;
            s.query.transform.SetPositionAndRotation(s.mesh.transform.position, s.mesh.transform.rotation);
            s.query.transform.localScale = s.mesh.transform.lossyScale;
            if (s.query.sharedMesh != s.mesh.sharedMesh) s.query.sharedMesh = s.mesh.sharedMesh;
            candidates.Add(s);
        }
        Physics.SyncTransforms();
        float nearest = maxDistance;
        bool found = false;
        foreach (var s in candidates)
        {
            if (!s.query.Raycast(ray, out var h, nearest)) continue;
            nearest = h.distance;
            point = h.point;
            normal = h.normal;
            var item = s.mesh.GetComponentInParent<Grabbable>();
            // Doors and other fixed meshes also retain their own moving annotations.
            anchor = item ? item.transform : s.mesh.transform;
            found = true;
        }
        if (found) return true;

        // Nothing with a collider: fall back to the room's floor.
        return FloorPoint(ray, room, out point, out normal);
    }

    void RefreshSurfaces(Transform room)
    {
        if (cachedRoom == room && Time.unscaledTime < refreshAt) return;
        cachedRoom = room;
        refreshAt = Time.unscaledTime + 0.5f;
        if (!queryScene.IsValid())
            queryScene = SceneManager.CreateScene("Annotation surface queries " + System.Guid.NewGuid().ToString("N"),
                new CreateSceneParameters(LocalPhysicsMode.Physics3D));
        var meshes = room.GetComponentsInChildren<MeshFilter>(true)
            .Where(m => m.sharedMesh && m.GetComponent<Renderer>() && m.name != "Placement Indicator"
                && !(m.GetComponentInParent<Grabbable>()?.isCamera ?? false)).ToArray();
        for (int i = surfaces.Count - 1; i >= 0; i--)
        {
            if (surfaces[i].mesh && meshes.Contains(surfaces[i].mesh)) continue;
            Destroy(surfaces[i].query.gameObject);
            surfaces.RemoveAt(i);
        }
        foreach (var mesh in meshes)
        {
            if (surfaces.Any(s => s.mesh == mesh)) continue;
            var go = new GameObject("Annotation query: " + mesh.name);
            go.hideFlags = HideFlags.HideInHierarchy | HideFlags.DontSave;
            SceneManager.MoveGameObjectToScene(go, queryScene);
            var query = go.AddComponent<MeshCollider>();
            query.sharedMesh = mesh.sharedMesh;
            surfaces.Add(new Surface { mesh = mesh, renderer = mesh.GetComponent<Renderer>(), query = query });
        }
    }

    void OnDestroy()
    {
        if (queryScene.IsValid() && queryScene.isLoaded) SceneManager.UnloadSceneAsync(queryScene);
        if (lineMaterial) Destroy(lineMaterial);
        if (pointerMaterial) Destroy(pointerMaterial);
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
