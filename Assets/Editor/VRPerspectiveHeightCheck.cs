using System;
using System.IO;
using System.Reflection;
using UnityEngine;
using Object = UnityEngine.Object;

public static class VRPerspectiveHeightCheck
{
    public static void Run()
    {
        if (!Application.isBatchMode) throw new Exception("Use an isolated batch-mode project.");
        var rig = new GameObject("Perspective test rig");
        var rooms = new GameObject("Perspective test rooms");
        try
        {
            rig.transform.position = new Vector3(4, 3, 6);
            rig.transform.rotation = Quaternion.Euler(0, 37, 0);
            var room = new GameObject("Room");
            room.transform.SetParent(rooms.transform);
            room.transform.position = new Vector3(0, 3, 0);
            var tracking = new GameObject("Camera Offset").transform;
            tracking.SetParent(rig.transform, false);
            var head = new GameObject("Head").transform;
            head.SetParent(tracking, false);
            head.localPosition = new Vector3(.3f, 1.72f, -.2f);
            head.localRotation = Quaternion.Euler(15, 22, 8);
            var hand = new GameObject("Hand").transform;
            hand.SetParent(tracking, false);
            hand.localPosition = new Vector3(.5f, 1.1f, .2f);
            var component = rig.AddComponent<VRPerspectiveHeight>();
            Set(component, "head", head); Set(component, "rooms", rooms.transform); Set(component, "trackingRoot", tracking);
            typeof(VRPerspectiveHeight).GetMethod("InitializeOffset", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(component, new object[] { tracking });
            var originalHead = head.localPosition;
            var originalRotation = head.localRotation;
            var relativeHand = hand.position - head.position;
            var originalRig = rig.transform.position;
            for (int cycle = 0; cycle < 3; cycle++)
            {
                foreach (var index in new[] { 1, 2, 3, 4, 0 })
                {
                    component.SelectPerspective(index);
                    float expected = index == 1 ? 1.65f : index == 2 ? .85f : index == 3 ? .45f : index == 4 ? 1.2f : 1.72f;
                    Require(Mathf.Abs(head.position.y - 3 - expected) < .001f, "Wrong eye height or accumulated drift");
                    Require(Vector3.Distance(head.localPosition, originalHead) < .001f, "Tracked head position overwritten");
                    Require(Quaternion.Angle(head.localRotation, originalRotation) < .001f, "Tracked head rotation overwritten");
                    Require(Vector3.Distance(hand.position - head.position, relativeHand) < .001f, "Hand/head offset changed");
                    Require(rig.transform.position == originalRig, "Rig navigation position changed");
                }
            }
            component.SelectPerspective(2);
            head.localPosition += Vector3.down * .15f;
            Require(Mathf.Abs(head.position.y - 3 - .7f) < .001f, "Physical crouching lost");
            component.RestoreNormalHeight();
            Require(Mathf.Abs(head.position.y - 3 - 1.57f) < .001f, "Normal did not restore tracked height");
            head.localPosition = originalHead;
            component.SelectPerspective(3);
            var obstruction = GameObject.CreatePrimitive(PrimitiveType.Cube);
            obstruction.transform.SetParent(room.transform);
            obstruction.transform.position = head.position + Vector3.up * .5f;
            obstruction.transform.localScale = new Vector3(1, .1f, 1);
            component.SelectPerspective(1);
            Require(component.CurrentPerspective == 3, "Height switch passed through obstruction");
            Object.DestroyImmediate(obstruction);
            rig.transform.position += new Vector3(2, 0, 1);
            Require(Mathf.Abs(head.position.y - 3 - .45f) < .001f, "Navigation lost perspective height");
            typeof(VRPerspectiveHeight).GetMethod("OnDisable", BindingFlags.NonPublic | BindingFlags.Instance).Invoke(component, null);
            Require(Mathf.Abs(head.position.y - 3 - 1.72f) < .001f, "Disable did not restore normal height");
            const string result = "PASS: all presets, repeated switching without drift, elevated floor, tracked head pose, hands, crouching, normal reset, obstacle rejection, navigation and disable cleanup.";
            Directory.CreateDirectory("Logs");
            File.WriteAllText("Logs/vr-perspective-height-check.txt", result);
            Debug.Log(result);
        }
        finally { Object.DestroyImmediate(rig); Object.DestroyImmediate(rooms); }
    }
    static void Set(object target, string name, object value) => target.GetType()
        .GetField(name, BindingFlags.NonPublic | BindingFlags.Instance).SetValue(target, value);
    static void Require(bool condition, string message) { if (!condition) throw new Exception(message); }
}
