using UnityEngine;
using UnityEngine.InputSystem;
using System.Linq;

public partial class DesktopDesigner
{
    bool looking, dragging, dragCandidate;
    Vector2 pressPosition;
    Vector3 dragOffset;
    Vector3 cameraPosition;
    float pitch = 55, flySpeed = 7;
    CursorLockMode previousLock;
    bool previousCursorVisible;
    // All picking uses the same viewport rectangle as the rendered desktop camera.
    bool InRoomView(Vector2 p) => p.x >= SidebarWidth && p.x < Screen.width && p.y > 42 && p.y < Screen.height - 58 && !VRPerspectiveHeight.PointerOverControls(p);
    Ray PointerRay(Vector2 p) => view.ViewportPointToRay(new Vector3((p.x - SidebarWidth) / Mathf.Max(1, Screen.width - SidebarWidth), p.y / Mathf.Max(1, Screen.height), 0));
    bool FloorPoint(Vector2 p, out Vector3 point)
    {
        var ray = PointerRay(p);
        var plane = new Plane(room.up, room.position);
        if (plane.Raycast(ray, out float distance))
        {
            point = room.InverseTransformPoint(ray.GetPoint(distance));
            return true;
        }

        point = Vector3.zero;
        return false;
    }

    void ResetCamera()
    {
        var bounds = room.GetComponent<BoxCollider>().bounds;
        focus = bounds.center;
        yaw = 45;
        pitch = 55;
        zoom = Mathf.Clamp(bounds.extents.magnitude * .95f, 3, 30);
        view.orthographic = true;
        view.orthographicSize = zoom;
        view.transform.rotation = Quaternion.Euler(pitch, yaw, 0);
        cameraPosition = focus - view.transform.forward * 35;
        view.transform.position = cameraPosition;
    }

    void SetPerspective(bool perspective)
    {
        if (view.orthographic == !perspective)
            return;
        // Keep the same apparent size when entering the free camera from the plan view.
        float distance = Mathf.Max(1, zoom / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad));
        if (perspective)
            cameraPosition = focus - view.transform.forward * distance;
        else
        {
            focus = cameraPosition + view.transform.forward * distance;
        }

        view.orthographic = !perspective;
        view.transform.position = cameraPosition;
    }

    void FrameSelection()
    {
        Bounds bounds = selected && selected.gameObject.activeInHierarchy ? selected.GetComponent<BoxCollider>().bounds : room.GetComponent<BoxCollider>().bounds;
        focus = bounds.center;
        zoom = Mathf.Clamp(bounds.extents.magnitude * 1.4f, 2, 30);
        float distance = view.orthographic ? 35 : zoom / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad);
        cameraPosition = focus - view.transform.forward * distance;
        view.transform.position = cameraPosition;
        view.orthographicSize = zoom;
    }

    void BeginLook()
    {
        if (placing)
            Cancel();
        dragCandidate = false;
        SetPerspective(true);
        looking = true;
        previousLock = Cursor.lockState;
        previousCursorVisible = Cursor.visible;
        Cursor.lockState = CursorLockMode.Locked;
        Cursor.visible = false;
        GUIUtility.keyboardControl = 0;
    }

    void EndLook()
    {
        if (!looking)
            return;
        looking = false;
        Cursor.lockState = previousLock;
        Cursor.visible = previousCursorVisible;
        focus = cameraPosition + view.transform.forward * Mathf.Max(2, zoom / Mathf.Tan(view.fieldOfView * .5f * Mathf.Deg2Rad));
    }

    void OnApplicationFocus(bool hasFocus)
    {
        if (!hasFocus)
        {
            EndLook();
            Cancel();
        }
    }

    void OnDisable()
    {
        EndLook();
        Cancel();
    }

    void Update()
    {
        if (!view || !room || Mouse.current == null)
            return;
        Resize();
        var active = room.parent.Cast<Transform>().FirstOrDefault(t => t.gameObject.activeSelf);
        if (active && active != room)
        {
            EndLook();
            Cancel();
            selected = null;
            room = active;
            ResetCamera();
        }

        var mouse = Mouse.current;
        var key = Keyboard.current;
        var pointer = mouse.position.ReadValue();
        bool over = InRoomView(pointer);
        if (key != null && key.escapeKey.wasPressedThisFrame)
        {
            EndLook();
            Cancel();
            message = "Placement cancelled";
            return;
        }

        if (mouse.rightButton.wasPressedThisFrame && over)
            BeginLook();
        if (looking && !mouse.rightButton.isPressed)
            EndLook();
        if (looking)
        {
            var delta = mouse.delta.ReadValue();
            yaw += delta.x * .16f;
            pitch = Mathf.Clamp(pitch - delta.y * .16f, -85, 85);
            view.transform.rotation = Quaternion.Euler(pitch, yaw, 0);
            flySpeed = Mathf.Clamp(flySpeed * Mathf.Exp(mouse.scroll.ReadValue().y * .0015f), .5f, 40);
            if (key != null)
            {
                float x = (key.dKey.isPressed ? 1 : 0) - (key.aKey.isPressed ? 1 : 0);
                float z = (key.wKey.isPressed ? 1 : 0) - (key.sKey.isPressed ? 1 : 0);
                float y = (key.eKey.isPressed ? 1 : 0) - (key.qKey.isPressed ? 1 : 0);
                var direction = view.transform.right * x + view.transform.forward * z + Vector3.up * y;
                cameraPosition += Vector3.ClampMagnitude(direction, 1) * flySpeed * (key.shiftKey.isPressed ? 3 : 1) * Time.unscaledDeltaTime;
            }

            view.transform.position = cameraPosition;
            return;
        }

        if (over)
        {
            if (mouse.middleButton.isPressed)
            {
                float scale = (view.orthographic ? zoom : Mathf.Max(2, Vector3.Distance(cameraPosition, focus)) * .5f) * 2 / Mathf.Max(1, Screen.height);
                var delta = mouse.delta.ReadValue();
                var shift = (-view.transform.right * delta.x - view.transform.up * delta.y) * scale;
                cameraPosition += shift;
                focus += shift;
            }

            float wheel = mouse.scroll.ReadValue().y;
            if (placing && Mathf.Abs(wheel) > .01f)
                RotatePlacement(Mathf.Sign(wheel));
            else if (view.orthographic)
                zoom = Mathf.Clamp(zoom * Mathf.Exp(-wheel * .0015f), 1, 50);
            else
            {
                var move = view.transform.forward * wheel * .012f;
                cameraPosition += move;
                focus += move;
            }

            if (key != null && GUIUtility.keyboardControl == 0)
            {
                if (key.gKey.wasPressedThisFrame)
                    snap = !snap;
                if (key.hKey.wasPressedThisFrame)
                    grid = !grid;
                if (key.fKey.wasPressedThisFrame)
                    FrameSelection();
                if (key.homeKey.wasPressedThisFrame)
                    ResetCamera();
                if (key.deleteKey.wasPressedThisFrame)
                    Delete();
                if (key.ctrlKey.isPressed && key.zKey.wasPressedThisFrame)
                    History(true);
                if (key.ctrlKey.isPressed && key.yKey.wasPressedThisFrame)
                    History(false);
                if (key.ctrlKey.isPressed && key.dKey.wasPressedThisFrame)
                    Duplicate();
                if (key.rKey.wasPressedThisFrame)
                    RotateSelection(key.shiftKey.isPressed ? -1 : 1);
            }
        }

        view.transform.position = cameraPosition;
        view.orthographicSize = zoom;
        if (placing && (!selected || Busy()))
        {
            Cancel();
            message = "This item is being moved in VR";
            return;
        }

        // Selection happens on press. A small threshold separates a click from a drag.
        if (!placing && over && mouse.leftButton.wasPressedThisFrame)
        {
            GUIUtility.keyboardControl = 0;
            selected = Physics.RaycastAll(PointerRay(pointer), 200, ~(1 << 31), QueryTriggerInteraction.Collide).OrderBy(h => h.distance).Select(h => h.collider.GetComponent<Grabbable>()).FirstOrDefault(g => g && !g.isCamera && g.transform.parent == room);
            dragCandidate = selected && !Busy() && FloorPoint(pointer, out _);
            pressPosition = pointer;
            if (dragCandidate && FloorPoint(pointer, out var floor))
                dragOffset = selected.transform.localPosition - floor;
            message = selected ? FriendlyName(selected.name) : "Drag furniture to rearrange your room";
        }

        if (dragCandidate && mouse.leftButton.isPressed && over && (pointer - pressPosition).sqrMagnitude > 25)
        {
            BeginMove();
            dragging = placing;
            dragCandidate = false;
        }

        if (placing)
        {
            valid = false;
            if (over && FloorPoint(pointer, out var point))
            {
                if (dragging)
                    point += dragOffset;
                if (snap)
                {
                    point.x = Mathf.Round(point.x / spacing) * spacing;
                    point.z = Mathf.Round(point.z / spacing) * spacing;
                }

                point.y = original.y;
                preview.transform.localPosition = point;
                valid = Valid(preview.transform);
                ghostMaterial.color = valid ? new Color(.18f, .94f, .7f, .42f) : new Color(1, .27f, .32f, .55f);
                // Valid drag positions are live in the shared room; an invalid drop rolls back.
                if (dragging && valid)
                {
                    selected.transform.localPosition = preview.transform.localPosition;
                    selected.transform.localRotation = preview.transform.localRotation;
                    selected.GetComponent<DReference>().UpdateRefObject();
                }
            }

            ghostMaterial.color = valid ? new Color(.18f, .94f, .7f, .42f) : new Color(1, .27f, .32f, .55f);
            foreach (var renderer in preview.GetComponentsInChildren<Renderer>())
                renderer.enabled = !dragging || !valid;
            if (dragging && mouse.leftButton.wasReleasedThisFrame)
            {
                if (over && valid)
                    Commit();
                else
                {
                    Cancel();
                    message = "Drop cancelled — choose clear floor space";
                }
            }
            else if (!dragging && over && mouse.leftButton.wasPressedThisFrame)
            {
                if (valid)
                    Commit();
                else
                    message = "Blocked — choose clear floor space";
            }
        }

        if (mouse.leftButton.wasReleasedThisFrame)
            dragCandidate = false;
    }

    void RestoreOriginal()
    {
        selected.transform.localPosition = original;
        selected.transform.localRotation = originalRot;
        selected.GetComponent<DReference>().UpdateRefObject();
        Physics.SyncTransforms();
    }

    void RotatePlacement(float direction)
    {
        if (preview)
            preview.transform.Rotate(0, direction * (snap ? 45 : 15), 0, Space.Self);
    }

    void RotateSelection(float direction)
    {
        if (placing)
        {
            RotatePlacement(direction);
            return;
        }

        if (!selected || !selected.gameObject.activeInHierarchy || Busy())
            return;
        BeginMove();
        RotatePlacement(direction);
        if (Valid(preview.transform))
            Commit();
        else
        {
            Cancel();
            message = "Not enough room to rotate here";
        }
    }
}

