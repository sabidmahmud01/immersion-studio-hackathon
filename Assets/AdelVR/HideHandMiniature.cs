using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;

/// <summary>
/// Hides the miniature floor-plan model (WIM) that sits on top of the left controller.
/// Only the miniature rooms are hidden; the furniture catalogue (WareHouse, toggled
/// with X) lives under the same object and keeps working.
/// </summary>
public sealed class HideHandMiniature : MonoBehaviour
{
    Transform wim;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if (SceneManager.GetActiveScene().name != "DollhouseFamily") return;
        new GameObject("Hide Hand Miniature").AddComponent<HideHandMiniature>();
    }

    void Start()
    {
        var rig = GameObject.Find("XR Rig");
        var left = rig ? rig.GetComponentsInChildren<Transform>(true).FirstOrDefault(t => t.name == "LeftHand Controller") : null;
        wim = left ? left.Find("WIM") : null;
        if (!wim) { Debug.LogWarning("Hide Hand Miniature: no WIM under the left controller"); enabled = false; return; }
        Hide();
    }

    // Kept hidden every frame in case anything re-enables a miniature room.
    void LateUpdate() { if (wim) Hide(); }

    void Hide()
    {
        foreach (Transform child in wim)
            if (child.name != "WareHouse" && child.gameObject.activeSelf)
                child.gameObject.SetActive(false);
    }
}
