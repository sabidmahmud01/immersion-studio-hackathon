using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

public partial class DesktopDesigner : MonoBehaviour
{
    DesignerThumbnails thumbnails; // A dedicated non-XR camera renders only the monitor view.
    Camera view;
    RenderTexture screen;
    Transform room;
    DesignerCatalog catalog;
    Grabbable selected;
    GameObject preview;
    bool placing, creating;
    Vector3 original;
    Quaternion originalRot;
    Vector3 focus;
    float yaw = 45, zoom = 13, spacing = .5f;
    bool snap = false, grid = true;
    string category = "", search = "", message = "Drag furniture to rearrange your room";
    Vector2 scroll;
    Material ghostMaterial, lineMaterial;
    bool valid;
    readonly Stack<Edit> undo = new Stack<Edit>(), redo = new Stack<Edit>();
    class Edit
    {
        public Transform parent;
        public GameObject obj;
        public Vector3 before, after;
        public Quaternion br, ar;
        public bool ba, aa;
    }

    float SidebarWidth => Screen.width >= 1100 ? 360 : 280;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name == "DollhouseFamily")
            new GameObject("Desktop Designer").AddComponent<DesktopDesigner>();
    }

    void Start()
    {
        var rooms = GameObject.Find("Family Rooms");
        if (!rooms)
        {
            Debug.LogError("Room Studio: Family Rooms root is missing");
            enabled = false;
            return;
        }

        room = rooms.transform.Cast<Transform>().First(t => t.gameObject.activeSelf);
        focus = room.GetComponent<BoxCollider>().bounds.center;
        zoom = Mathf.Clamp(room.GetComponent<BoxCollider>().bounds.extents.magnitude * .85f, 4, 20);
        catalog = Resources.Load<DesignerCatalog>("DesignerCatalog");
        thumbnails = gameObject.AddComponent<DesignerThumbnails>();
        view = new GameObject("Designer Camera").AddComponent<Camera>();
        view.stereoTargetEye = StereoTargetEyeMask.None;
        view.cullingMask = ~(1 << 31);
        view.orthographic = true;
        view.nearClipPlane = .05f;
        view.farClipPlane = 200;
        view.clearFlags = CameraClearFlags.Skybox;
        ghostMaterial = new Material(Shader.Find("Standard"));
        ghostMaterial.SetFloat("_Mode", 3);
        ghostMaterial.SetInt("_SrcBlend", 5);
        ghostMaterial.SetInt("_DstBlend", 10);
        ghostMaterial.SetInt("_ZWrite", 0);
        ghostMaterial.EnableKeyword("_ALPHABLEND_ON");
        ghostMaterial.renderQueue = 3000;
        lineMaterial = new Material(Shader.Find("Hidden/Internal-Colored"));
        lineMaterial.SetInt("_SrcBlend", 5);
        lineMaterial.SetInt("_DstBlend", 10);
        lineMaterial.SetInt("_Cull", 0);
        lineMaterial.SetInt("_ZWrite", 0);
        view.gameObject.AddComponent<DesignerGrid>().owner = this;
        ResetCamera();
        Resize();
    }

    void Resize()
    {
        if (screen && screen.width == Mathf.Max(1, Screen.width - (int)SidebarWidth) && screen.height == Screen.height)
            return;
        if (screen)
        {
            screen.Release();
            Destroy(screen);
        }

        screen = new RenderTexture(Mathf.Max(1, Screen.width - (int)SidebarWidth), Mathf.Max(1, Screen.height), 24);
        view.targetTexture = screen;
    }

    bool Busy() => selected && (selected.GetCurrentGrabber() != null || (selected.GetComponent<DReference>().referObj && selected.GetComponent<DReference>().referObj.GetComponent<Grabbable>().GetCurrentGrabber() != null));
    bool Valid(Transform t)
    {
        var box = t.GetComponent<BoxCollider>();
        if (!box)
            return false;
        Physics.SyncTransforms();
        var center = t.TransformPoint(box.center);
        var half = Vector3.Scale(box.size, t.lossyScale) * .48f;
        var bounds = room.GetComponent<BoxCollider>().bounds;
        var b = new Bounds(center, Vector3.zero);
        for (int ix = -1; ix <= 1; ix += 2)
            for (int iz = -1; iz <= 1; iz += 2)
                b.Encapsulate(center + t.rotation * new Vector3(ix * half.x, 0, iz * half.z));
        if (b.min.x < bounds.min.x || b.max.x > bounds.max.x || b.min.z < bounds.min.z || b.max.z > bounds.max.z)
            return false;
        return !Physics.OverlapBox(center, half, t.rotation, ~0, QueryTriggerInteraction.Collide).Any(c => c.transform != room && c.transform.IsChildOf(room) && !c.transform.IsChildOf(t) && (!selected || !c.transform.IsChildOf(selected.transform)));
    }

    void BeginMove()
    {
        if (!selected || Busy() || placing)
            return;
        original = selected.transform.localPosition;
        originalRot = selected.transform.localRotation;
        preview = new GameObject("Placement preview");
        preview.transform.SetParent(room, false);
        preview.transform.localPosition = original;
        preview.transform.localRotation = originalRot;
        preview.transform.localScale = selected.transform.localScale;
        var box = preview.AddComponent<BoxCollider>();
        var source = selected.GetComponent<BoxCollider>();
        box.center = source.center;
        box.size = source.size;
        box.enabled = false;
        var visual = Instantiate(selected.transform.Find("Dollhouse Visual").gameObject, preview.transform);
        foreach (var c in visual.GetComponentsInChildren<Collider>())
            c.enabled = false;
        foreach (var r in visual.GetComponentsInChildren<Renderer>())
            r.sharedMaterials = r.sharedMaterials.Select(_ => ghostMaterial).ToArray();
        placing = true;
        valid = Valid(preview.transform);
        message = "Placing " + FriendlyName(selected.name);
    }

    void Cancel()
    {
        if (dragging && selected && !creating && !Busy())
            RestoreOriginal();
        dragging = false;
        dragCandidate = false;
        if (preview)
            Destroy(preview);
        preview = null;
        placing = false;
        if (creating && selected)
        {
            var pair = selected.GetComponent<DReference>().referObj;
            if (pair)
                Destroy(pair.gameObject);
            Destroy(selected.gameObject);
            selected = null;
        }

        creating = false;
    }

    void Commit()
    {
        var obj = selected.gameObject;
        var e = new Edit
        {
            parent = room,
            obj = obj,
            before = original,
            br = originalRot,
            ba = !creating,
            after = preview.transform.localPosition,
            ar = preview.transform.localRotation,
            aa = true
        };
        Apply(e, true);
        undo.Push(e);
        redo.Clear();
        creating = false;
        dragging = false;
        dragCandidate = false;
        Destroy(preview);
        preview = null;
        placing = false;
        message = "Placed " + obj.name;
    }

    void Apply(Edit e, bool forward)
    {
        if (!e.obj)
            return;
        var g = e.obj.GetComponent<Grabbable>();
        if (g.GetCurrentGrabber() != null)
            return;
        var pair = e.obj.GetComponent<DReference>().referObj;
        e.obj.SetActive(forward ? e.aa : e.ba);
        if (pair)
            pair.gameObject.SetActive(e.obj.activeSelf);
        e.obj.transform.localPosition = forward ? e.after : e.before;
        e.obj.transform.localRotation = forward ? e.ar : e.br;
        e.obj.GetComponent<DReference>().UpdateRefObject();
        Physics.SyncTransforms();
    }

    void History(bool back)
    {
        if (placing || Busy())
            return;
        var from = back ? undo : redo;
        var to = back ? redo : undo;
        if (from.Count == 0)
            return;
        var e = from.Peek();
        if (e.obj)
        {
            var g = e.obj.GetComponent<Grabbable>();
            var p = e.obj.GetComponent<DReference>().referObj;
            if (g.GetCurrentGrabber() != null || (p && p.GetComponent<Grabbable>().GetCurrentGrabber() != null))
            {
                message = "VR is holding that object";
                return;
            }
        }

        if (e.obj && (e.obj.transform.parent != e.parent || e.obj.transform.localPosition != (back ? e.after : e.before) || Quaternion.Angle(e.obj.transform.localRotation, back ? e.ar : e.br) > .01f))
        {
            message = "That object changed since this edit; undo skipped";
            from.Pop();
            return;
        }

        from.Pop();
        Apply(e, !back);
        to.Push(e);
        if (selected && !selected.gameObject.activeInHierarchy)
            selected = null;
        message = back ? "Undid last edit" : "Redid last edit";
    }

    void Delete()
    {
        if (!selected || !selected.gameObject.activeInHierarchy || Busy() || placing)
            return;
        var t = selected.transform;
        var e = new Edit
        {
            parent = room,
            obj = t.gameObject,
            before = t.localPosition,
            after = t.localPosition,
            br = t.localRotation,
            ar = t.localRotation,
            ba = true,
            aa = false
        };
        Apply(e, true);
        undo.Push(e);
        redo.Clear();
        selected = null;
    }

    void Spawn(GameObject prefab)
    {
        Cancel();
        var template = room.GetComponentsInChildren<Grabbable>().FirstOrDefault(g => !g.isCamera && !g.GetCurrentGrabber());
        if (!template)
        {
            message = "Release a furniture item in VR first";
            return;
        }

        var root = Instantiate(template.gameObject);
        root.SetActive(false);
        root.name = prefab.name.Replace("SM_LPI_", "");
        root.transform.SetParent(room, false);
        root.transform.localScale = Vector3.one;
        root.transform.localPosition = Vector3.zero;
        root.transform.localRotation = Quaternion.identity;
        var old = root.transform.Find("Dollhouse Visual");
        foreach (Transform child in old.Cast<Transform>().ToArray())
        {
            child.gameObject.SetActive(false);
            child.SetParent(null);
            Destroy(child.gameObject);
        }

        old.localPosition = Vector3.zero;
        old.localRotation = Quaternion.identity;
        old.localScale = Vector3.one;
        var visual = Instantiate(prefab, old);
        visual.transform.localPosition = Vector3.zero;
        foreach (var c in visual.GetComponentsInChildren<Collider>())
            c.enabled = false;
        var bounds = new Bounds();
        bool first = true;
        foreach (var r in visual.GetComponentsInChildren<Renderer>(true))
        {
            var rb = r.localBounds;
            for (int x = -1; x <= 1; x += 2)
                for (int y = -1; y <= 1; y += 2)
                    for (int z = -1; z <= 1; z += 2)
                    {
                        var v = root.transform.InverseTransformPoint(r.transform.TransformPoint(rb.center + Vector3.Scale(rb.extents, new Vector3(x, y, z))));
                        if (first)
                        {
                            bounds = new Bounds(v, Vector3.zero);
                            first = false;
                        }
                        else
                            bounds.Encapsulate(v);
                    }
        }

        old.localPosition -= Vector3.up * bounds.min.y;
        var box = root.GetComponent<BoxCollider>();
        box.center = bounds.center - Vector3.up * bounds.min.y;
        box.size = bounds.size;
        box.isTrigger = true;
        var indicator = root.transform.Find("Placement Indicator");
        if (indicator)
        {
            indicator.localPosition = new Vector3(box.center.x, .025f, box.center.z);
            indicator.localScale = new Vector3(box.size.x + .06f, .015f, box.size.z + .06f);
        }

        var mini = room.GetComponent<RReference>().referredRoom;
        var other = Instantiate(root, mini, false);
        root.GetComponent<DReference>().referObj = other.transform;
        other.GetComponent<DReference>().referObj = root.transform;
        other.GetComponent<Grabbable>().isOut = false;
        root.GetComponent<Grabbable>().isOut = true;
        selected = root.GetComponent<Grabbable>();
        BeginMove();
        creating = true;
    }

    void Duplicate()
    {
        if (!selected || !selected.gameObject.activeInHierarchy || Busy() || placing)
            return;
        var source = selected;
        Cancel();
        var root = Instantiate(source.gameObject, room, false);
        root.SetActive(false);
        var pair = Instantiate(source.GetComponent<DReference>().referObj.gameObject, room.GetComponent<RReference>().referredRoom, false);
        pair.SetActive(false);
        root.GetComponent<DReference>().referObj = pair.transform;
        pair.GetComponent<DReference>().referObj = root.transform;
        selected = root.GetComponent<Grabbable>();
        BeginMove();
        creating = true;
    }

    public void DrawGrid()
    {
        if (!room)
            return;
        lineMaterial.SetPass(0);
        GL.PushMatrix();
        GL.Begin(GL.LINES);
        GL.Color(new Color(.3f, .8f, 1, .22f));
        var b = room.GetComponent<BoxCollider>().bounds;
        if (grid)
            for (float x = b.min.x; x <= b.max.x; x += spacing)
            {
                GL.Vertex3(x, .04f, b.min.z);
                GL.Vertex3(x, .04f, b.max.z);
            }

        if (grid)
            for (float z = b.min.z; z <= b.max.z; z += spacing)
            {
                GL.Vertex3(b.min.x, .04f, z);
                GL.Vertex3(b.max.x, .04f, z);
            }

        if (selected && selected.gameObject.activeInHierarchy)
        {
            GL.Color(accent);
            var box = selected.GetComponent<BoxCollider>();
            var t = selected.transform;
            var center = box.center;
            var ext = box.size * .5f;
            Vector3[] corners =
            {
                new Vector3(-ext.x, 0, -ext.z),
                new Vector3(ext.x, 0, -ext.z),
                new Vector3(ext.x, 0, ext.z),
                new Vector3(-ext.x, 0, ext.z)
            };
            for (int i = 0; i < 4; i++)
            {
                GL.Vertex(t.TransformPoint(new Vector3(center.x, .06f, center.z) + corners[i]));
                GL.Vertex(t.TransformPoint(new Vector3(center.x, .06f, center.z) + corners[(i + 1) % 4]));
            }
        }

        GL.End();
        GL.PopMatrix();
    }

    Texture2D Thumbnail(DesignerCatalog.Item item) => thumbnails.Get(item.prefab);
    void OnDestroy()
    {
        EndLook();
        Cancel();
        DisposeStyles();
        DisposeSelection();
        if (view)
            Destroy(view.gameObject);
        if (screen)
        {
            screen.Release();
            Destroy(screen);
        }

        if (ghostMaterial)
            Destroy(ghostMaterial);
        if (lineMaterial)
            Destroy(lineMaterial);
    }
}

public class DesignerGrid : MonoBehaviour
{
    public DesktopDesigner owner;
    void OnPostRender()
    {
        if (owner)
            owner.DrawGrid();
    }
}

