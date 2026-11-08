using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

[DefaultExecutionOrder(100)]
public sealed class RoomVRControls : MonoBehaviour
{
    [Range(.3f,2f)] public float walkSpeed=1.2f;
    [Range(.1f,.5f)] public float stickDeadzone=.2f;
    const float BodyRadius=.18f;
    Transform head,rightHand,rooms,room;
    RegularGrabber grabber;
    TextMesh prompt;
    bool lastA;
    float feedbackUntil;

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    static void Boot()
    {
        if(SceneManager.GetActiveScene().name!="DollhouseFamily")return;
        var rig=GameObject.Find("XR Rig");
        if(rig && !rig.GetComponent<RoomVRControls>())rig.AddComponent<RoomVRControls>();
    }
    void Start()
    {
        head=Camera.main?Camera.main.transform:null;
        rightHand=GetComponentsInChildren<Transform>(true).FirstOrDefault(t=>t.name=="RightHand Controller");
        rooms=GameObject.Find("Family Rooms")?.transform;
        if(!head || !rightHand || !rooms){Debug.LogError("Room VR: missing rig camera, right controller or Family Rooms");enabled=false;return;}
        grabber=rightHand.GetComponentInChildren<RegularGrabber>(true);
        var leaf=Resources.Load<GameObject>("VRDoorLeaf");
        foreach(Transform fullRoom in rooms)
        {
            var reference=fullRoom.GetComponent<RReference>();
            foreach(Transform child in fullRoom.Cast<Transform>().ToArray())
            {
                if(!child.name.StartsWith("SM_LPI_Open_DoorSet_"))continue;
                var door=RoomDoor.Create(child,leaf,head);
                var miniature=reference && reference.referredRoom?reference.referredRoom.Find(child.name):null;
                if(door && miniature)door.PairWith(RoomDoor.Create(miniature,leaf,head));
            }
        }
        var label=new GameObject("Door interaction hint");
        label.transform.SetParent(transform,false);label.layer=2;
        prompt=label.AddComponent<TextMesh>();
        prompt.font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
        prompt.GetComponent<Renderer>().sharedMaterial=prompt.font.material;
        prompt.fontSize=48;prompt.characterSize=.007f;prompt.anchor=TextAnchor.MiddleCenter;prompt.color=Color.white;
        label.SetActive(false);
    }
    void Update()
    {
        if(!rooms || !head || !rightHand)return;
        room=rooms.Cast<Transform>().FirstOrDefault(t=>t.gameObject.activeInHierarchy);
        if(!room)return;
        var device=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if(!device.isValid){lastA=false;prompt.gameObject.SetActive(false);return;}
        device.TryGetFeatureValue(CommonUsages.isTracked,out bool tracked);
        device.TryGetFeatureValue(CommonUsages.primaryButton,out bool a);
        device.TryGetFeatureValue(CommonUsages.gripButton,out bool gripping);
        bool holding=gripping || (grabber && grabber.IsHoldingObject);
        if(!tracked){lastA=a;prompt.gameObject.SetActive(false);return;}
        Physics.SyncTransforms();
        if(!holding && device.TryGetFeatureValue(CommonUsages.primary2DAxis,out Vector2 stick))
        {
            float magnitude=Mathf.Clamp01(stick.magnitude);
            if(magnitude>stickDeadzone)
            {
                var forward=Vector3.ProjectOnPlane(head.forward,Vector3.up).normalized;
                if(forward.sqrMagnitude<.1f)forward=Vector3.ProjectOnPlane(transform.forward,Vector3.up).normalized;
                var right=Vector3.Cross(Vector3.up,forward);
                var input=stick.normalized*((magnitude-stickDeadzone)/(1-stickDeadzone));
                Move((forward*input.y+right*input.x)*walkSpeed*Mathf.Min(Time.deltaTime,.05f));
            }
        }
        var door=holding?null:PointedDoor();
        if(door && a && !lastA)
        {
            bool changed=door.Toggle();
            if(!changed){feedbackUntil=Time.time+1.2f;prompt.text="Step back to close the door";}
        }
        lastA=a;
        prompt.gameObject.SetActive(door);
        if(door)
        {
            if(Time.time>=feedbackUntil)prompt.text=door.IsOpen?"A  ·  Close door":"A  ·  Open door";
            prompt.transform.position=rightHand.position+rightHand.forward*.28f-Vector3.up*.06f;
            prompt.transform.rotation=Quaternion.LookRotation(prompt.transform.position-head.position,Vector3.up);
        }
    }
    bool Blocks(Collider collider)
    {
        if(!collider || collider.transform==room || !collider.transform.IsChildOf(room))return false;
        var item=collider.GetComponentInParent<Grabbable>();
        if(item && item.isCamera)return false;
        return collider.bounds.max.y>room.position.y+.09f;
    }
    static float BoundedStep(float current,float delta,float min,float max)
    {
        if(current<min)return Mathf.Max(0,delta);
        if(current>max)return Mathf.Min(0,delta);
        return Mathf.Clamp(current+delta,min,max)-current;
    }
    void Move(Vector3 movement)
    {
        // Sweeps include trigger furniture and the existing floor-plan void blockers.
        // A CharacterController alone would ignore those trigger colliders.
        var bounds=room.GetComponent<BoxCollider>().bounds;
        var next=head.position+movement;
        next.x=head.position.x+BoundedStep(head.position.x,movement.x,bounds.min.x+BodyRadius,bounds.max.x-BodyRadius);
        next.z=head.position.z+BoundedStep(head.position.z,movement.z,bounds.min.z+BodyRadius,bounds.max.z-BodyRadius);
        movement=new Vector3(next.x-head.position.x,0,next.z-head.position.z);
        var moved=Vector3.zero;
        float floor=room.position.y;
        float height=Mathf.Clamp(head.position.y-floor,.7f,2.2f);
        for(int pass=0;pass<2 && movement.sqrMagnitude>.000001f;pass++)
        {
            var bottom=new Vector3(head.position.x,floor+BodyRadius+.06f,head.position.z)+moved;
            var top=bottom+Vector3.up*Mathf.Max(.05f,height-2*BodyRadius-.06f);
            float distance=movement.magnitude;
            var hits=Physics.CapsuleCastAll(bottom,top,BodyRadius,movement/distance,distance+.015f,~0,QueryTriggerInteraction.Collide);
            var blocking=hits.Where(h=>Blocks(h.collider)).OrderBy(h=>h.distance).ToArray();
            if(blocking.Length==0){moved+=movement;break;}
            var hit=blocking[0];
            var step=movement/distance*Mathf.Clamp(hit.distance-.015f,0,distance);
            moved+=step;
            var normal=Vector3.ProjectOnPlane(hit.normal,Vector3.up).normalized;
            movement=Vector3.ProjectOnPlane(movement-step,normal);
        }
        transform.position+=moved;
        var pair=room.GetComponent<RReference>();
        if(pair && pair.referredRoom)
        {
            var marker=pair.referredRoom.GetComponentsInChildren<Grabbable>().FirstOrDefault(g=>g.isCamera);
            if(marker && !marker.GetCurrentGrabber())marker.transform.localPosition=transform.position;
        }
    }
    RoomDoor PointedDoor()
    {
        foreach(var hit in Physics.RaycastAll(rightHand.position,rightHand.forward,2.5f,~0,QueryTriggerInteraction.Collide).OrderBy(h=>h.distance))
        {
            if(!Blocks(hit.collider))continue;
            var door=hit.collider.GetComponentInParent<RoomDoor>();
            return door && Vector3.Distance(head.position,hit.point)<2.5f?door:null;
        }
        return null;
    }
    void OnDisable(){if(prompt)prompt.gameObject.SetActive(false);lastA=false;}
    void OnDestroy(){if(prompt)Destroy(prompt.gameObject);}
}

