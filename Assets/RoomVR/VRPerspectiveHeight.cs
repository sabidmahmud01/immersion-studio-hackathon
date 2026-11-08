using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;

// Keep tracked poses intact; an extra parent offsets both the headset and hands.
[DefaultExecutionOrder(-110)]
public sealed class VRPerspectiveHeight : MonoBehaviour
{
    [Range(.4f, 2.2f)] public float customEyeHeight = 1.2f;
    public int CurrentPerspective { get; private set; }
    public string CurrentLabel => Names[CurrentPerspective];
    static readonly string[] Names = { "Normal", "Adult", "Toddler", "Dog", "Custom" };
    Transform head, rooms, offset, trackingRoot;
    TextMesh notice;
    static VRPerspectiveHeight active;
    static Rect ControlRect => new Rect(Mathf.Max(8, Screen.width - 335), 65, 325, 205);

    // Input System mouse coordinates start at the bottom; IMGUI starts at the top.
    public static bool PointerOverControls(Vector2 pointer) => active && active.isActiveAndEnabled
        && ControlRect.Contains(new Vector2(pointer.x, Screen.height - pointer.y));

    void OnEnable() => active = this;
    float noticeUntil;
    string message;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name != "DollhouseFamily") return;
        var rig = GameObject.Find("XR Rig");
        if (rig && !rig.GetComponent<VRPerspectiveHeight>()) rig.AddComponent<VRPerspectiveHeight>();
    }

    void Start()
    {
        head = Camera.main ? Camera.main.transform : null;
        rooms = GameObject.Find("Family Rooms")?.transform;
        trackingRoot = transform.Find("Camera Offset");
        if (!head || !rooms || !trackingRoot || !head.IsChildOf(trackingRoot))
        {
            Debug.LogError("Perspective heights: missing tracked camera, Camera Offset or Family Rooms.");
            enabled = false;
            return;
        }
        InitializeOffset(trackingRoot);
        var label = new GameObject("Perspective notice");
        label.transform.SetParent(head, false);
        label.transform.localPosition = new Vector3(0, -.18f, .8f);
        notice = label.AddComponent<TextMesh>();
        notice.anchor = TextAnchor.MiddleCenter;
        notice.alignment = TextAlignment.Center;
        notice.characterSize = .025f;
        notice.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        notice.GetComponent<MeshRenderer>().sharedMaterial = notice.font.material;
        notice.fontSize = 48;
        notice.color = Color.white;
        Show("Normal height\nPerspective controlled by PC operator", 8);
    }

    void InitializeOffset(Transform trackedRoot)
    {
        offset = new GameObject("Perspective height offset").transform;
        offset.SetParent(trackedRoot.parent, false);
        trackedRoot.SetParent(offset, false);
    }

    void Update()
    {
        var keyboard = Keyboard.current;
        if (keyboard != null && keyboard.f7Key.wasPressedThisFrame) SelectPerspective(0);
        else if (keyboard != null && keyboard.f6Key.wasPressedThisFrame) CyclePerspective();
        if (notice) notice.gameObject.SetActive(Time.unscaledTime < noticeUntil);
    }

    [ContextMenu("Next perspective")]
    public void CyclePerspective() => SelectPerspective((CurrentPerspective + 1) % Names.Length);

    [ContextMenu("Restore normal height")]
    public void RestoreNormalHeight() => SelectPerspective(0);

    public void SelectPerspective(int index)
    {
        if (!offset || !head || !rooms || index < 0 || index >= Names.Length) return;
        var room = rooms.Cast<Transform>().FirstOrDefault(t => t.gameObject.activeInHierarchy);
        if (!room) return;
        if (GetComponentsInChildren<RegularGrabber>(true).Any(g => g.IsHoldingObject))
        {
            Show("Release the held object before changing height");
            return;
        }
        float target = index == 1 ? 1.65f : index == 2 ? .85f : index == 3 ? .45f : Mathf.Clamp(customEyeHeight, .4f, 2.2f);
        float delta = index == 0 ? -transform.TransformVector(offset.localPosition).y
            : room.position.y + target - head.position.y;
        Physics.SyncTransforms();
        if (!ClearPath(room, delta))
        {
            Show("Move into open space before changing height");
            return;
        }
        ApplyHeightDelta(delta);
        CurrentPerspective = index;
        Show(index == 0 ? "Normal height" : Names[index] + " eye height: " + target.ToString("0.00") + " m");
    }

    bool ClearPath(Transform room, float delta)
    {
        var destination = head.position + Vector3.up * delta;
        if (Physics.OverlapSphere(destination, .10f, ~0, QueryTriggerInteraction.Collide).Any(c => Blocks(c, room))) return false;
        if (Mathf.Abs(delta) < .001f) return true;
        return !Physics.SphereCastAll(head.position, .10f, Vector3.up * Mathf.Sign(delta), Mathf.Abs(delta),
            ~0, QueryTriggerInteraction.Collide).Any(h => Blocks(h.collider, room));
    }

    static bool Blocks(Collider collider, Transform room)
    {
        if (collider.transform == room || !collider.transform.IsChildOf(room)
            || collider.name.StartsWith("Outside floor plan ")) return false;
        var item = collider.GetComponentInParent<Grabbable>();
        return !item || !item.isCamera;
    }

    void ApplyHeightDelta(float delta) => offset.position += Vector3.up * delta;

    void Show(string text, float seconds = 3)
    {
        message = text;
        noticeUntil = Time.unscaledTime + seconds;
        if (notice) { notice.text = text; notice.gameObject.SetActive(true); }
    }

    void OnGUI()
    {
        int previousDepth = GUI.depth;
        GUI.depth = -100; // Above the desktop room render texture.
        var rect = ControlRect;
        GUI.Box(rect, "VR perspective — PC operator");
        GUI.BeginGroup(rect);
        GUI.Label(new Rect(12, 24, 301, 22), "Current: " + CurrentLabel + "   |   F6: next / F7: normal");
        for (int i = 0; i < Names.Length; i++)
        {
            string label = (i == CurrentPerspective ? "• " : "") + Names[i];
            if (GUI.Button(new Rect(12 + (i % 3) * 102, 50 + (i / 3) * 32, 97, 28), label))
                SelectPerspective(i);
        }
        GUI.Label(new Rect(12, 116, 135, 22), "Custom: " + customEyeHeight.ToString("0.00") + " m");
        customEyeHeight = GUI.HorizontalSlider(new Rect(145, 123, 90, 20), customEyeHeight, .4f, 2.2f);
        if (GUI.Button(new Rect(242, 114, 71, 27), "Apply")) SelectPerspective(4);
        var statusStyle = new GUIStyle(GUI.skin.label) { wordWrap = true };
        GUI.Label(new Rect(12, 148, 301, 50), Time.unscaledTime < noticeUntil ? message :
            "Choose the VR player's eye height. Headset movement remains tracked.", statusStyle);
        GUI.EndGroup();
        GUI.depth = previousDepth;
    }

    void OnDisable()
    {
        if (offset) offset.localPosition = Vector3.zero;
        CurrentPerspective = 0;
        if (active == this) active = null;
        if (notice) notice.gameObject.SetActive(false);
    }

    void OnDestroy()
    {
        if (notice) { if (Application.isPlaying) Destroy(notice.gameObject); else DestroyImmediate(notice.gameObject); }
        if (!offset) return;
        if (trackingRoot) trackingRoot.SetParent(offset.parent, false);
        if (Application.isPlaying) Destroy(offset.gameObject); else DestroyImmediate(offset.gameObject);
    }
}
