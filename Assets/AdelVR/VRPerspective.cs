using System.Linq;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

/// <summary>
/// Perspective switching for the VR user, controlled from the PC (desktop) view.
/// A small "VR VIEW" panel in the Room Studio top bar offers Adult / Toddler / Cat
/// and a height setting for the adult. Switching changes the VR user's eye height.
/// A simple 3D body model (adult, toddler or cat) follows the VR user so the
/// desktop user can see where they are and which way they face. The VR user
/// does not see their own body.
/// </summary>
public sealed class VRPerspective : MonoBehaviour
{
    public enum Body { Normal, Adult, Toddler, Cat }

    public Body body = Body.Normal;   // start at the VR user's real height
    [Range(1.2f, 2.1f)] public float adultHeight = 1.60f;
    public const float ToddlerHeight = 0.90f, CatEyeHeight = 0.25f;
    public const float MinHeight = 1.20f, MaxHeight = 2.10f, HeightStep = 0.05f;

    const int BodyLayer = 29; // seen by the desktop camera, hidden from the headset

    XROrigin origin;
    Transform offsetObject, head, rooms;
    Camera headCamera;
    float extraOffset;      // added to the XR camera offset to reach the chosen eye height
    bool pendingApply = true;
    Transform model;
    Body modelBody;
    float modelHeight;
    Shader unlit;

    float naturalEye; // the VR user's real eye height (no offset)

    public float EyeHeight =>
        body == Body.Normal ? naturalEye :
        body == Body.Cat ? CatEyeHeight :
        body == Body.Toddler ? ToddlerHeight - 0.10f :
        adultHeight - 0.11f;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name != "DollhouseFamily") return;
        new GameObject("VR Perspective").AddComponent<VRPerspective>();
    }

    void Start()
    {
        origin = FindFirstObjectByType<XROrigin>();
        rooms = GameObject.Find("Family Rooms")?.transform;
        unlit = Resources.Load<Shader>("AdelUnlit");
        if (!origin || !origin.Camera || !rooms || !unlit)
        {
            Debug.LogError("VR Perspective: missing XR Origin, camera, Family Rooms or AdelUnlit shader");
            enabled = false;
            return;
        }
        headCamera = origin.Camera;
        head = headCamera.transform;
        offsetObject = origin.CameraFloorOffsetObject ? origin.CameraFloorOffsetObject.transform : head.parent;
        headCamera.cullingMask &= ~(1 << BodyLayer);
    }

    public void Select(Body newBody) { body = newBody; pendingApply = true; }
    public void SetAdultHeight(float h)
    {
        adultHeight = Mathf.Clamp(Mathf.Round(h / HeightStep) * HeightStep, MinHeight, MaxHeight);
        body = Body.Adult;
        pendingApply = true;
    }

    Transform ActiveRoom => rooms ? rooms.Cast<Transform>().FirstOrDefault(t => t.gameObject.activeInHierarchy) : null;

    float BaseOffset =>
        origin.CurrentTrackingOriginMode == TrackingOriginModeFlags.Device ? origin.CameraYOffset : 0f;

    void LateUpdate()
    {
        if (!origin) return;
        var room = ActiveRoom;
        float floor = room ? room.position.y : 0f;

        // With a headset, wait until it is tracked so we measure the person's real eye height.
        bool headsetReady = !XRSettings.isDeviceActive ||
            (InputDevices.GetDeviceAtXRNode(XRNode.Head).TryGetFeatureValue(CommonUsages.isTracked, out bool tracked) && tracked);
        // Eye height the headset has with only the XR Origin's own offset.
        naturalEye = head.position.y - floor - (offsetObject.localPosition.y - BaseOffset);
        if (pendingApply && headsetReady)
        {
            extraOffset = body == Body.Normal ? 0f : EyeHeight - naturalEye;
            pendingApply = false;
        }

        // Re-applied every frame so the XR Origin's own offset handling can't undo it.
        var p = offsetObject.localPosition;
        p.y = BaseOffset + extraOffset;
        offsetObject.localPosition = p;

        UpdateModel(floor);
    }

    // ---------- body model (desktop view only) ----------

    void UpdateModel(float floor)
    {
        float height = body == Body.Adult ? adultHeight : body == Body.Toddler ? ToddlerHeight : 0;
        if (body == Body.Normal) // real height, rounded so the model isn't rebuilt every frame
            height = Mathf.Clamp(Mathf.Round((naturalEye + 0.11f) / HeightStep) * HeightStep, MinHeight, MaxHeight);
        if (!model || modelBody != body || !Mathf.Approximately(modelHeight, height))
        {
            if (model) Destroy(model.gameObject);
            model = body == Body.Cat ? BuildCat() : BuildHuman(height, body == Body.Toddler);
            modelBody = body;
            modelHeight = height;
        }
        float yaw = head.eulerAngles.y;
        model.SetPositionAndRotation(new Vector3(head.position.x, floor, head.position.z), Quaternion.Euler(0, yaw, 0));
    }

    Transform BuildHuman(float height, bool toddler)
    {
        var root = NewRoot(toddler ? "Body: Toddler" : "Body: Adult");
        var shirt = toddler ? new Color(1f, 0.78f, 0.25f) : new Color(0.27f, 0.52f, 0.86f);
        var pants = toddler ? new Color(0.45f, 0.62f, 0.95f) : new Color(0.20f, 0.24f, 0.32f);
        var skin = new Color(0.96f, 0.80f, 0.66f);

        float headSize = toddler ? height * 0.24f : height * 0.13f;
        float legs = toddler ? height * 0.34f : height * 0.47f;
        float torso = height - legs - headSize;
        float width = toddler ? height * 0.30f : height * 0.24f;

        Part(root, PrimitiveType.Cube, pants, new Vector3(-width * 0.22f, legs / 2, 0), new Vector3(width * 0.36f, legs, width * 0.4f));
        Part(root, PrimitiveType.Cube, pants, new Vector3(width * 0.22f, legs / 2, 0), new Vector3(width * 0.36f, legs, width * 0.4f));
        Part(root, PrimitiveType.Capsule, shirt, new Vector3(0, legs + torso / 2, 0), new Vector3(width, torso / 2, width * 0.55f));
        Part(root, PrimitiveType.Capsule, shirt, new Vector3(-width * 0.62f, legs + torso * 0.55f, 0), new Vector3(width * 0.22f, torso * 0.42f, width * 0.22f));
        Part(root, PrimitiveType.Capsule, shirt, new Vector3(width * 0.62f, legs + torso * 0.55f, 0), new Vector3(width * 0.22f, torso * 0.42f, width * 0.22f));
        var headY = height - headSize / 2;
        Part(root, PrimitiveType.Sphere, skin, new Vector3(0, headY, 0), Vector3.one * headSize);
        // Eyes and nose show which way the VR user is facing.
        Part(root, PrimitiveType.Sphere, Color.black, new Vector3(-headSize * 0.2f, headY + headSize * 0.08f, headSize * 0.45f), Vector3.one * headSize * 0.13f);
        Part(root, PrimitiveType.Sphere, Color.black, new Vector3(headSize * 0.2f, headY + headSize * 0.08f, headSize * 0.45f), Vector3.one * headSize * 0.13f);
        Part(root, PrimitiveType.Cube, new Color(0.9f, 0.6f, 0.5f), new Vector3(0, headY - headSize * 0.08f, headSize * 0.5f), new Vector3(headSize * 0.12f, headSize * 0.16f, headSize * 0.16f));
        return root;
    }

    Transform BuildCat()
    {
        var root = NewRoot("Body: Cat");
        var fur = new Color(0.95f, 0.55f, 0.20f);
        var dark = new Color(0.55f, 0.28f, 0.10f);
        Part(root, PrimitiveType.Capsule, fur, new Vector3(0, 0.17f, -0.05f), new Vector3(0.17f, 0.22f, 0.17f), Quaternion.Euler(90, 0, 0));
        foreach (var x in new[] { -0.06f, 0.06f })
            foreach (var z in new[] { -0.17f, 0.08f })
                Part(root, PrimitiveType.Cube, fur, new Vector3(x, 0.05f, z), new Vector3(0.04f, 0.10f, 0.04f));
        Part(root, PrimitiveType.Sphere, fur, new Vector3(0, 0.25f, 0.16f), Vector3.one * 0.14f);
        Part(root, PrimitiveType.Cube, dark, new Vector3(-0.04f, 0.33f, 0.15f), new Vector3(0.035f, 0.05f, 0.02f), Quaternion.Euler(0, 0, 20));
        Part(root, PrimitiveType.Cube, dark, new Vector3(0.04f, 0.33f, 0.15f), new Vector3(0.035f, 0.05f, 0.02f), Quaternion.Euler(0, 0, -20));
        Part(root, PrimitiveType.Sphere, Color.black, new Vector3(-0.03f, 0.27f, 0.225f), Vector3.one * 0.022f);
        Part(root, PrimitiveType.Sphere, Color.black, new Vector3(0.03f, 0.27f, 0.225f), Vector3.one * 0.022f);
        Part(root, PrimitiveType.Capsule, dark, new Vector3(0, 0.27f, -0.30f), new Vector3(0.03f, 0.12f, 0.03f), Quaternion.Euler(-35, 0, 0));
        return root;
    }

    Transform NewRoot(string name)
    {
        var root = new GameObject(name).transform;
        root.SetParent(transform, false);
        root.gameObject.layer = BodyLayer;
        return root;
    }

    void Part(Transform root, PrimitiveType type, Color color, Vector3 pos, Vector3 scale, Quaternion? rot = null)
    {
        var go = GameObject.CreatePrimitive(type);
        Destroy(go.GetComponent<Collider>()); // never blocks walking, grabbing or drawing
        go.layer = BodyLayer;
        go.transform.SetParent(root, false);
        go.transform.localPosition = pos;
        go.transform.localRotation = rot ?? Quaternion.identity;
        go.transform.localScale = scale;
        var r = go.GetComponent<MeshRenderer>();
        var lit = Shader.Find("Standard");
        r.sharedMaterial = new Material(lit ? lit : unlit) { color = color };
        r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
    }

    // ---------- PC view control panel (Room Studio top bar, right side) ----------

    GUIStyle panelStyle, buttonStyle, activeStyle, labelStyle, valueStyle;

    void OnGUI()
    {
        if (!origin) return;
        GUI.depth = -10; // draw above Room Studio
        if (panelStyle == null) MakeStyles();

        const float w = 586, h = 44;
        // Top bar, right side. If the window is too narrow, use the bottom bar instead
        // so Room Studio's own toolbar buttons are never covered.
        float sidebar = Screen.width >= 1100 ? 360 : 280;
        float toolbarEnd = sidebar + 560;
        var area = Screen.width - w - 12 >= toolbarEnd
            ? new Rect(Screen.width - w - 12, 7, w, h)
            : new Rect(Screen.width - w - 12, Screen.height - h - 2, w, h);
        GUI.Box(area, GUIContent.none, panelStyle);
        float x = area.x + 12, y = area.y + 7;

        GUI.Label(new Rect(x, y, 70, 30), "VR VIEW", labelStyle);
        x += 72;
        foreach (var b in new[] { Body.Normal, Body.Adult, Body.Toddler, Body.Cat })
        {
            if (GUI.Button(new Rect(x, y, 76, 30), b.ToString(), body == b ? activeStyle : buttonStyle)) Select(b);
            x += 80;
        }
        x += 8;
        GUI.Label(new Rect(x, y, 50, 30), "Height", labelStyle);
        x += 52;
        if (GUI.Button(new Rect(x, y, 26, 30), "–", buttonStyle)) SetAdultHeight(adultHeight - HeightStep);
        x += 28;
        GUI.Label(new Rect(x, y, 52, 30), adultHeight.ToString("0.00") + " m", body == Body.Adult ? valueStyle : labelStyle);
        x += 54;
        if (GUI.Button(new Rect(x, y, 26, 30), "+", buttonStyle)) SetAdultHeight(adultHeight + HeightStep);
    }

    void MakeStyles()
    {
        Texture2D Tex(Color c) { var t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply(); return t; }
        panelStyle = new GUIStyle { normal = { background = Tex(new Color(0.095f, 0.13f, 0.18f, 0.95f)) } };
        buttonStyle = new GUIStyle(GUI.skin.button)
        {
            normal = { background = Tex(new Color(0.24f, 0.30f, 0.38f)), textColor = Color.white },
            hover = { background = Tex(new Color(0.30f, 0.37f, 0.46f)), textColor = Color.white },
            active = { background = Tex(new Color(0.20f, 0.25f, 0.32f)), textColor = Color.white },
            fontSize = 13, border = new RectOffset(0, 0, 0, 0)
        };
        activeStyle = new GUIStyle(buttonStyle)
        {
            normal = { background = Tex(new Color(0.36f, 0.71f, 0.60f)), textColor = Color.white },
            hover = { background = Tex(new Color(0.40f, 0.76f, 0.65f)), textColor = Color.white },
            fontStyle = FontStyle.Bold
        };
        labelStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, alignment = TextAnchor.MiddleLeft, normal = { textColor = new Color(0.75f, 0.80f, 0.86f) } };
        valueStyle = new GUIStyle(labelStyle) { fontStyle = FontStyle.Bold, normal = { textColor = Color.white } };
    }
}
