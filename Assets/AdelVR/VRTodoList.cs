using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Small head-locked to-do list in the lower-left corner of the VR user's view.
/// It is parented to the headset camera, so it moves with the head.
/// Tasks tick themselves off when the item is placed on the target.
/// </summary>
public sealed class VRTodoList : MonoBehaviour
{
    [System.Serializable]
    public class Task
    {
        public string label;
        public string itemName;    // movable furniture (Grabbable root) to check
        public string targetName;  // object the item must be placed on
        [HideInInspector] public bool done;
        public Task(string label, string itemName, string targetName)
        { this.label = label; this.itemName = itemName; this.targetName = targetName; }
    }

    public List<Task> tasks = new List<Task>
    {
        new Task("Put the toy box on the kids' rug", "Kids_ToyBox_01.001", "SM_LPI_Kids_Rug_01.001"),
    };

    // Placement relative to the eyes (metres): lower-left corner, 0.6 m in front.
    public Vector3 offset = new Vector3(-0.30f, -0.17f, 0.6f);

    const int HudLayer = 30;              // only the headset camera renders this layer
    const float Pad = 0.010f, LineHeight = 0.0125f;

    Camera head;
    Transform rooms;
    TextMesh text;
    Transform panel;
    Material textMaterial;
    float nextCheck;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name != "DollhouseFamily") return;
        var cam = Camera.main;
        if (!cam) { Debug.LogWarning("VR To-Do: no headset camera found"); return; }
        new GameObject("VR To-Do List").AddComponent<VRTodoList>().head = cam;
    }

    void Start()
    {
        rooms = GameObject.Find("Family Rooms")?.transform;
        var shader = Resources.Load<Shader>("AdelHudOverlay");
        if (!shader) { Debug.LogError("VR To-Do: AdelHudOverlay shader missing"); enabled = false; return; }

        transform.SetParent(head.transform, false);
        transform.localPosition = offset;
        transform.localRotation = Quaternion.LookRotation(offset.normalized, Vector3.up); // face the eye
        gameObject.layer = HudLayer;

        // Background panel (built by hand: no collider, white vertex colours).
        panel = new GameObject("Panel").transform;
        panel.SetParent(transform, false);
        panel.gameObject.layer = HudLayer;
        panel.gameObject.AddComponent<MeshFilter>().sharedMesh = Quad();
        var bg = new Material(shader) { color = new Color(0.06f, 0.09f, 0.13f, 0.78f), renderQueue = 4000 };
        panel.gameObject.AddComponent<MeshRenderer>().sharedMaterial = bg;

        // Text
        var font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        var label = new GameObject("Text");
        label.transform.SetParent(transform, false);
        label.layer = HudLayer;
        text = label.AddComponent<TextMesh>();
        text.font = font;
        text.fontSize = 64;
        text.characterSize = LineHeight / 6.4f;
        text.lineSpacing = 1.1f;
        text.anchor = TextAnchor.UpperLeft;
        text.color = Color.white;
        text.richText = true;
        textMaterial = new Material(shader) { mainTexture = font.material.mainTexture, renderQueue = 4001 };
        label.GetComponent<MeshRenderer>().sharedMaterial = textMaterial;

        Refresh();
    }

    void LateUpdate()
    {
        if (!head) return;

        // Keep the HUD out of every other camera (e.g. the desktop designer view).
        foreach (var cam in Camera.allCameras)
            if (cam != head) cam.cullingMask &= ~(1 << HudLayer);

        if (textMaterial.mainTexture != text.font.material.mainTexture)
            textMaterial.mainTexture = text.font.material.mainTexture;
        FitPanel();

        if (Time.unscaledTime >= nextCheck)
        {
            nextCheck = Time.unscaledTime + 0.25f;
            foreach (var t in tasks) t.done = IsOnTarget(t);
            Refresh();
        }
    }

    void Refresh()
    {
        int done = tasks.Count(t => t.done);
        var lines = new List<string> { $"<b>TO DO</b>   {done}/{tasks.Count}" };
        foreach (var t in tasks)
            lines.Add(t.done ? $"<color=#5BE3A8>[x]  {t.label}</color>" : $"[  ]  {t.label}");
        if (tasks.Count > 0 && done == tasks.Count) lines.Add("<color=#5BE3A8>All done!</color>");
        text.text = string.Join("\n", lines);
        text.transform.localPosition = new Vector3(Pad, -Pad, 0);
    }

    // Size the background to the text's real measured size, plus padding.
    void FitPanel()
    {
        var size = text.GetComponent<MeshRenderer>().localBounds.size;
        if (size.x <= 0) return;
        float width = size.x + Pad * 2, height = size.y + Pad * 2;
        panel.localScale = new Vector3(width, height, 1);
        panel.localPosition = new Vector3(width / 2, -height / 2, 0.001f);
    }

    bool IsOnTarget(Task t)
    {
        var item = FindInActiveRoom(t.itemName);
        var target = FindInActiveRoom(t.targetName);
        if (!item || !target) return false;
        if (!Bounds(item, out var ib) || !Bounds(target, out var tb)) return false;
        bool overXZ = ib.center.x > tb.min.x && ib.center.x < tb.max.x &&
                      ib.center.z > tb.min.z && ib.center.z < tb.max.z;
        bool resting = Mathf.Abs(ib.min.y - tb.max.y) < 0.25f;
        return overXZ && resting;
    }

    Transform FindInActiveRoom(string name)
    {
        if (!rooms) return null;
        return rooms.GetComponentsInChildren<Transform>(false).FirstOrDefault(x => x.name == name);
    }

    static bool Bounds(Transform root, out Bounds b)
    {
        b = default;
        bool any = false;
        foreach (var r in root.GetComponentsInChildren<Renderer>())
        {
            if (!r.enabled) continue;
            if (!any) { b = r.bounds; any = true; } else b.Encapsulate(r.bounds);
        }
        return any;
    }

    static Mesh Quad()
    {
        var m = new Mesh { name = "HUD Quad" };
        m.vertices = new[] { new Vector3(-.5f, -.5f), new Vector3(.5f, -.5f), new Vector3(-.5f, .5f), new Vector3(.5f, .5f) };
        m.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
        m.colors = Enumerable.Repeat(Color.white, 4).ToArray();
        m.triangles = new[] { 0, 2, 1, 2, 3, 1 };
        m.RecalculateBounds();
        return m;
    }
}
