using System;
using System.IO;
using System.Reflection;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

// Headset-free regression check: stick input must never replace physical head pitch/roll.
public static class VRHorizontalTurnCheck
{
    public static void Run()
    {
        if (!Application.isBatchMode) throw new InvalidOperationException("Run in a disposable batch-mode Unity project.");
        var rig = new GameObject("Yaw check rig");
        var room = new GameObject("Yaw check room");
        try
        {
            var head = new GameObject("Tracked head").transform;
            head.SetParent(rig.transform, false);
            // Physical room-scale offset and tracked looking must survive every stick turn.
            head.localPosition = new Vector3(.6f, 1.65f, -.35f);
            head.localRotation = Quaternion.Euler(24, 12, -9);
            var controls = rig.AddComponent<RoomVRControls>();
            Set(controls, "head", head);
            Set(controls, "room", room.transform);
            var apply = typeof(RoomVRControls).GetMethod("ApplyLook", BindingFlags.NonPublic | BindingFlags.Instance);
            if (apply == null) throw new Exception("Look input method missing.");
            var pose = head.localRotation;
            var localPosition = head.localPosition;
            foreach (var stick in new[] { Vector2.zero, Vector2.up, Vector2.down, new Vector2(.1f, 1), new Vector2(.2f, -1) })
                ExpectTurn(controls, apply, head, stick, .05f, 0, pose, localPosition);
            ExpectTurn(controls, apply, head, Vector2.right, .05f, 3, pose, localPosition);
            ExpectTurn(controls, apply, head, Vector2.left, .05f, -3, pose, localPosition);
            ExpectTurn(controls, apply, head, new Vector2(1, 1), .05f, 3, pose, localPosition);
            ExpectTurn(controls, apply, head, new Vector2(-1, -1), .05f, -3, pose, localPosition);
            ExpectTurn(controls, apply, head, new Vector2(.6f, 1), .05f, 1.5f, pose, localPosition);
            ExpectTurn(controls, apply, head, Vector2.right, .5f, 3, pose, localPosition);
            for (int i = 0; i < 150; i++)
                ExpectTurn(controls, apply, head, new Vector2(1, -1), .05f, 3, pose, localPosition);
            const string result = "PASS: vertical input ignored; horizontal turning, deadzone, diagonal input, full rotations and delta-time cap; upright rig; headset pivot and tracked local pose preserved.";
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/vr-horizontal-turn-check.txt", result + Environment.NewLine);
            Debug.Log("VR_HORIZONTAL_TURN_PASS " + result);
        }
        finally
        {
            Object.DestroyImmediate(rig);
            Object.DestroyImmediate(room);
        }
    }

    static void ExpectTurn(RoomVRControls controls, MethodInfo method, Transform head, Vector2 stick, float deltaTime,
        float expected, Quaternion trackedRotation, Vector3 trackedPosition)
    {
        var pivot = head.position;
        float heading = controls.transform.eulerAngles.y;
        method.Invoke(controls, new object[] { stick, deltaTime });
        float delta = Mathf.DeltaAngle(heading, controls.transform.eulerAngles.y);
        Require(Mathf.Abs(delta - expected) < .001f, "Incorrect horizontal turn for " + stick);
        Require(Vector3.Distance(controls.transform.up, Vector3.up) < .0001f, "Stick tilted the rig");
        Require(Vector3.Distance(head.position, pivot) < .0001f, "Turning moved the headset pivot");
        Require(Quaternion.Angle(head.localRotation, trackedRotation) < .001f, "Tracked head rotation changed");
        Require(Vector3.Distance(head.localPosition, trackedPosition) < .0001f, "Tracked head position changed");
    }
    static void Set(object instance, string name, object value) =>
        instance.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(instance, value);
    static void Require(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
}
