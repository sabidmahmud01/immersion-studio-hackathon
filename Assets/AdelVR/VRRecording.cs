using System;
using Unity.XR.CoreUtils;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// "REC VR" button in the PC view that records what the VR user sees to an MP4.
/// A separate, non-XR recording camera copies the headset pose every frame and
/// renders into a 1920x1080 texture; Unity Recorder (editor only, see
/// Editor/VRRecorderBridge.cs) encodes that texture. Videos are saved outside the
/// project: Movies (Mac) / Videos (Windows) → "VR Room Recordings".
/// </summary>
public sealed class VRRecording : MonoBehaviour
{
    // Hooked up by the editor bridge (Unity Recorder only exists in the Editor).
    public static Action<VRRecording> StartRequested, StopRequested;

    public int width = 1920, height = 1080;
    [Range(50, 100)] public float fieldOfView = 70f;

    public RenderTexture Target { get; private set; }
    public bool IsRecording { get; set; }
    public string CurrentFile { get; set; }
    public string Message { get; set; }

    Camera head, recorderCamera;
    RenderTexture smooth; // anti-aliased render target, resolved into Target for the Recorder
    float startedAt, messageUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name != "DollhouseFamily") return;
        new GameObject("VR Recording").AddComponent<VRRecording>();
    }

    void Start()
    {
        var origin = FindFirstObjectByType<XROrigin>();
        head = origin && origin.Camera ? origin.Camera : Camera.main;
        if (!head) { Debug.LogError("VR Recording: no headset camera"); enabled = false; return; }

        // The camera renders anti-aliased into 'smooth'; each frame it is resolved into the
        // plain 'Target' that the Recorder reads (reading an MSAA texture directly gives streaks).
        smooth = new RenderTexture(width, height, 24, RenderTextureFormat.ARGB32) { name = "VR POV (MSAA)", antiAliasing = 4 };
        smooth.Create();
        Target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { name = "VR POV recording" };
        Target.Create();
        recorderCamera = new GameObject("VR POV Recording Camera").AddComponent<Camera>();
        recorderCamera.transform.SetParent(transform, false);
        recorderCamera.CopyFrom(head);               // same layers, clear flags, clipping
        recorderCamera.stereoTargetEye = StereoTargetEyeMask.None;
        recorderCamera.fieldOfView = fieldOfView;
        recorderCamera.targetTexture = smooth;
        recorderCamera.depth = head.depth - 1;
        recorderCamera.enabled = false;              // only renders while recording
        Application.onBeforeRender += FollowHead;
        Camera.onPostRender += Resolve;
    }

    void Resolve(Camera cam)
    {
        if (cam == recorderCamera && IsRecording) Graphics.Blit(smooth, Target);
    }

    void OnDestroy()
    {
        Application.onBeforeRender -= FollowHead;
        Camera.onPostRender -= Resolve;
        if (IsRecording) Stop();
        if (Target) Target.Release();
        if (smooth) smooth.Release();
    }

    void LateUpdate() => FollowHead();

    void FollowHead()
    {
        if (recorderCamera && head && IsRecording)
            recorderCamera.transform.SetPositionAndRotation(head.transform.position, head.transform.rotation);
    }

    public void Begin()
    {
        if (IsRecording || !Target) return;
        if (StartRequested == null) { Say("Recording works in the Unity Editor only"); return; }
        recorderCamera.cullingMask = head.cullingMask; // keep in sync (e.g. hidden body models)
        FollowHead();
        recorderCamera.enabled = true;
        StartRequested(this);
        if (IsRecording) startedAt = Time.unscaledTime;
        else recorderCamera.enabled = false;
    }

    public void Stop()
    {
        if (!IsRecording) return;
        StopRequested?.Invoke(this);
        IsRecording = false;
        if (recorderCamera) recorderCamera.enabled = false;
        Say("Saved: " + System.IO.Path.GetFileName(CurrentFile));
    }

    public void Say(string text) { Message = text; messageUntil = Time.unscaledTime + 6f; }

    // ---------- PC view button (left of the VR VIEW panel) ----------

    GUIStyle recStyle, stopStyle, noteStyle;

    void OnGUI()
    {
        if (!Target) return;
        GUI.depth = -10;
        if (recStyle == null) MakeStyles();

        const float panelW = 586, w = 132, h = 44;
        float sidebar = Screen.width >= 1100 ? 360 : 280;
        bool top = Screen.width - panelW - 12 - w - 8 >= sidebar + 560;
        var rect = top
            ? new Rect(Screen.width - panelW - 12 - w - 8, 7, w, h)
            : new Rect(Screen.width - panelW - 12 - w - 8, Screen.height - h - 2, w, h);

        if (IsRecording)
        {
            int t = Mathf.FloorToInt(Time.unscaledTime - startedAt);
            if (GUI.Button(rect, $"■  STOP  {t / 60:00}:{t % 60:00}", stopStyle)) Stop();
        }
        else if (GUI.Button(rect, "●  REC VR", recStyle)) Begin();

        if (!string.IsNullOrEmpty(Message) && Time.unscaledTime < messageUntil)
        {
            var note = top ? new Rect(rect.x - 380, rect.y + 52, 380 + w + panelW + 8, 22)
                           : new Rect(rect.x - 380, rect.y - 24, 380 + w + panelW + 8, 22);
            GUI.Label(note, Message, noteStyle);
        }
    }

    void MakeStyles()
    {
        Texture2D Tex(Color c) { var t = new Texture2D(1, 1); t.SetPixel(0, 0, c); t.Apply(); return t; }
        recStyle = new GUIStyle(GUI.skin.button)
        {
            normal = { background = Tex(new Color(0.095f, 0.13f, 0.18f, 0.95f)), textColor = new Color(1f, 0.42f, 0.45f) },
            hover = { background = Tex(new Color(0.16f, 0.20f, 0.26f, 0.95f)), textColor = new Color(1f, 0.55f, 0.58f) },
            active = { background = Tex(new Color(0.08f, 0.10f, 0.14f, 0.95f)), textColor = Color.white },
            fontSize = 14, fontStyle = FontStyle.Bold, border = new RectOffset(0, 0, 0, 0)
        };
        stopStyle = new GUIStyle(recStyle)
        {
            normal = { background = Tex(new Color(0.85f, 0.18f, 0.22f)), textColor = Color.white },
            hover = { background = Tex(new Color(0.92f, 0.25f, 0.30f)), textColor = Color.white }
        };
        noteStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, alignment = TextAnchor.MiddleRight, normal = { textColor = new Color(0.20f, 0.24f, 0.30f) } };
    }
}
