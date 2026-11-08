using System.Linq;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.XR;

// Move the rig before RegularGrabber updates the held furniture's position.
[DefaultExecutionOrder(-100)]
public sealed class RoomVRControls : MonoBehaviour
{
    [Range(.3f,2f)] public float walkSpeed=1.2f;
    [Range(.1f,.5f)] public float stickDeadzone=.2f;
    [Range(15f,120f)] public float turnSpeed=60f;
    [Range(10f,60f)] public float lookSpeed=30f;
    public bool allowStickPitch=true;
    [Range(0f,45f)] public float maxLookPitch=30f;
    const float BodyRadius=.15f;
    CapsuleCollider bodyProbe;
    Transform head,rightHand,rooms,room;
    RegularGrabber grabber;
    WIMController[] miniatureControllers;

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
        var probeObject=new GameObject("Walking collision probe");probeObject.transform.SetParent(transform,false);
        bodyProbe=probeObject.AddComponent<CapsuleCollider>();bodyProbe.enabled=false;bodyProbe.radius=BodyRadius;
        grabber=rightHand.GetComponentInChildren<RegularGrabber>(true);
        if(grabber)grabber.LocomotionOwnsStick=true;
        miniatureControllers=FindObjectsByType<WIMController>(FindObjectsInactive.Include)
            .Where(c=>c.gameObject.scene==gameObject.scene).ToArray();
        foreach(var controller in miniatureControllers)controller.LocomotionOwnsStick=true;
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
    }
    void Update()
    {
        if(!rooms || !head || !rightHand)return;
        room=rooms.Cast<Transform>().FirstOrDefault(t=>t.gameObject.activeInHierarchy);
        if(!room)return;
        UpdateLook();
        var device=InputDevices.GetDeviceAtXRNode(XRNode.RightHand);
        if(!device.isValid)return;
        device.TryGetFeatureValue(CommonUsages.isTracked,out bool tracked);
        if(!tracked)return;
        Physics.SyncTransforms();
        if(device.TryGetFeatureValue(CommonUsages.primary2DAxis,out Vector2 stick))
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
    }
    float StickAxis(float value)
    {
        return Mathf.Abs(value)<=stickDeadzone?0:Mathf.Sign(value)*(Mathf.Abs(value)-stickDeadzone)/(1-stickDeadzone);
    }
    void UpdateLook()
    {
        var device=InputDevices.GetDeviceAtXRNode(XRNode.LeftHand);
        if(!device.isValid || !device.TryGetFeatureValue(CommonUsages.isTracked,out bool tracked) || !tracked)return;
        device.TryGetFeatureValue(CommonUsages.primary2DAxis,out Vector2 stick);
        device.TryGetFeatureValue(CommonUsages.primary2DAxisClick,out bool resetPitch);
        float yaw=StickAxis(stick.x),pitch=allowStickPitch?StickAxis(stick.y):0;
        if(yaw==0 && pitch==0 && !resetPitch)return;
        float dt=Mathf.Min(Time.deltaTime,.05f);
        var angles=transform.eulerAngles;
        float tilt=Mathf.DeltaAngle(0,angles.x);
        tilt=resetPitch?0:Mathf.Clamp(tilt-pitch*lookSpeed*dt,-maxLookPitch,maxLookPitch);
        // Rotate around the headset, not the rig origin: seated/room-scale offsets
        // must not orbit the player through a wall. Never overwrite tracked camera pose.
        var pivot=head.position;
        transform.rotation=Quaternion.Euler(tilt,angles.y+yaw*turnSpeed*dt,0);
        transform.position+=pivot-head.position;
        SyncViewMarker();
    }
    void OnDestroy()
    {
        if(grabber)grabber.LocomotionOwnsStick=false;
        if(miniatureControllers!=null)
            foreach(var controller in miniatureControllers)if(controller)controller.LocomotionOwnsStick=false;
    }
    bool Blocks(Collider collider)
    {
        if(!collider || collider.transform==room || !collider.transform.IsChildOf(room))return false;
        // These rasterized floor-tile gaps constrain furniture placement, not people.
        // They also cover interior thresholds (including the kitchen/hall doorway).
        // Keep them enabled for placement, but use the actual walls/doors for walking.
        if(collider.name.StartsWith("Outside floor plan "))return false;
        var item=collider.GetComponentInParent<Grabbable>();
        if(item && item.isCamera)return false;
        if(item && grabber && grabber.HeldObject)
        {
            var held=grabber.HeldObject;
            var reference=held.GetComponent<DReference>();
            // A miniature grab drives its full-size counterpart as well.
            if(item==held || (reference && reference.referObj==item.transform))return false;
        }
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
        // Sweeps include trigger furniture, but exclude placement-only floor-plan gaps.
        // A CharacterController alone would ignore those trigger colliders.
        var bounds=room.GetComponent<BoxCollider>().bounds;
        var next=head.position+movement;
        next.x=head.position.x+BoundedStep(head.position.x,movement.x,bounds.min.x+BodyRadius,bounds.max.x-BodyRadius);
        next.z=head.position.z+BoundedStep(head.position.z,movement.z,bounds.min.z+BodyRadius,bounds.max.z-BodyRadius);
        movement=new Vector3(next.x-head.position.x,0,next.z-head.position.z);
        var moved=Vector3.zero;
        float floor=room.position.y;
        float height=Mathf.Clamp(head.position.y-floor,.7f,1.7f);
        bodyProbe.height=height-.06f;bodyProbe.center=Vector3.zero;
        // Recover existing overlaps before sweeping, including furniture moved onto the player.
        for(int recovery=0;recovery<4;recovery++)
        {
            var centre=new Vector3(head.position.x,floor+(height+.06f)*.5f,head.position.z)+moved;
            float half=Mathf.Max(0,bodyProbe.height*.5f-BodyRadius);
            bool corrected=false;
            foreach(var obstacle in Physics.OverlapCapsule(centre-Vector3.up*half,centre+Vector3.up*half,BodyRadius,~0,QueryTriggerInteraction.Collide))
            {
                if(!Blocks(obstacle))continue;
                if(Physics.ComputePenetration(bodyProbe,centre,Quaternion.identity,obstacle,obstacle.transform.position,obstacle.transform.rotation,out var direction,out float depth))
                {
                    var horizontal=Vector3.ProjectOnPlane(direction,Vector3.up);
                    if(horizontal.sqrMagnitude<.1f)continue;
                    moved+=horizontal.normalized*Mathf.Min(depth+.005f,.12f);corrected=true;break;
                }
            }
            if(!corrected)break;
        }
        for(int pass=0;pass<4 && movement.sqrMagnitude>.000001f;pass++)
        {
            var bottom=new Vector3(head.position.x,floor+BodyRadius+.06f,head.position.z)+moved;
            var top=bottom+Vector3.up*Mathf.Max(.05f,height-2*BodyRadius-.06f);
            float distance=movement.magnitude;
            var hits=Physics.CapsuleCastAll(bottom,top,BodyRadius,movement/distance,distance+.015f,~0,QueryTriggerInteraction.Collide);
            var blocking=hits.Where(h=>Blocks(h.collider) && Vector3.Dot(movement,h.normal)<-.00001f && Mathf.Abs(h.normal.y)<.8f).OrderBy(h=>h.distance).ToArray();
            if(blocking.Length==0){moved+=movement;break;}
            var hit=blocking[0];
            var step=movement/distance*Mathf.Clamp(hit.distance-.015f,0,distance);
            moved+=step;
            var normal=Vector3.ProjectOnPlane(hit.normal,Vector3.up).normalized;
            movement=Vector3.ProjectOnPlane(movement-step,normal);
        }
        transform.position+=moved;
        SyncViewMarker();
    }
    void SyncViewMarker()
    {
        var pair=room.GetComponent<RReference>();
        if(pair && pair.referredRoom)
        {
            var marker=pair.referredRoom.GetComponentsInChildren<Grabbable>().FirstOrDefault(g=>g.isCamera);
            if(marker && !marker.GetCurrentGrabber())
            {
                marker.transform.localPosition=transform.position;
                marker.transform.localRotation=Quaternion.Euler(0,head.eulerAngles.y,0);
            }
        }
    }
}
