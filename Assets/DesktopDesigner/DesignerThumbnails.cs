using System.Collections.Generic;
using UnityEngine;

// Render small catalogue images lazily, so builds also have previews without editor APIs.
public sealed class DesignerThumbnails : MonoBehaviour
{
    readonly Dictionary<GameObject, Texture2D> images = new Dictionary<GameObject, Texture2D>();
    Camera previewCamera;
    RenderTexture target;
    int lastFrame = -1;
    public Texture2D Get(GameObject prefab)
    {
        if (images.TryGetValue(prefab, out var image))
            return image;
        if (lastFrame == Time.frameCount || Event.current.type != EventType.Repaint)
            return null;
        lastFrame = Time.frameCount;
        if (!previewCamera)
        {
            previewCamera = new GameObject("Catalogue preview camera").AddComponent<Camera>();
            previewCamera.enabled = false;
            previewCamera.stereoTargetEye = StereoTargetEyeMask.None;
            previewCamera.orthographic = true;
            previewCamera.clearFlags = CameraClearFlags.SolidColor;
            previewCamera.backgroundColor = new Color(.12f, .16f, .21f);
            previewCamera.cullingMask = 1 << 31;
            previewCamera.nearClipPlane = .01f;
            previewCamera.farClipPlane = 100;
            target = new RenderTexture(96, 96, 16);
            previewCamera.targetTexture = target;
        }

        var model = Instantiate(prefab, new Vector3(0, -10000, 0), Quaternion.identity);
        foreach (var child in model.GetComponentsInChildren<Transform>(true))
            child.gameObject.layer = 31;
        foreach (var collider in model.GetComponentsInChildren<Collider>())
            collider.enabled = false;
        var renderers = model.GetComponentsInChildren<Renderer>();
        if (renderers.Length > 0)
        {
            var bounds = renderers[0].bounds;
            foreach (var renderer in renderers)
                bounds.Encapsulate(renderer.bounds);
            float radius = Mathf.Max(.1f, bounds.extents.magnitude);
            previewCamera.orthographicSize = radius * 1.12f;
            previewCamera.transform.rotation = Quaternion.Euler(25, 135, 0);
            previewCamera.transform.position = bounds.center - previewCamera.transform.forward * (radius + 5);
            previewCamera.farClipPlane = radius * 3 + 10;
            var previous = RenderTexture.active;
            previewCamera.Render();
            RenderTexture.active = target;
            image = new Texture2D(96, 96, TextureFormat.RGB24, false);
            image.ReadPixels(new Rect(0, 0, 96, 96), 0, 0);
            image.Apply();
            RenderTexture.active = previous;
        }

        model.SetActive(false);
        Destroy(model);
        images[prefab] = image;
        return image;
    }

    void OnDestroy()
    {
        foreach (var image in images.Values)
            if (image)
                Destroy(image);
        if (previewCamera)
            Destroy(previewCamera.gameObject);
        if (target)
        {
            target.Release();
            Destroy(target);
        }
    }
}
