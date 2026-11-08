using UnityEngine;

// The supplied DoorSet is one static mesh. Build a fixed frame and a separate hinged
// leaf from the pack, at runtime, so the saved room layout remains unchanged.
public sealed class RoomDoor : MonoBehaviour
{
    Transform hinge;
    Quaternion closedRotation;
    float angle, targetAngle, leafWidth;
    RoomDoor pair;
    bool driven;
    Transform viewer;
    float closeAfter;
    const float OpenDistance=2.0f, CloseDistance=3.0f;
    public bool WaitingToClose => Mathf.Abs(targetAngle)<.1f && Mathf.Abs(angle)>.1f && PersonInSwing();
    public bool IsOpen => Mathf.Abs(targetAngle)>.1f;
    public Vector3 InteractionPoint => transform.TransformPoint(hinge.localPosition+closedRotation*new Vector3(leafWidth*.5f,1,0));

    public static RoomDoor Create(Transform source, GameObject leafPrefab, Transform head)
    {
        if(source.GetComponent<RoomDoor>())return source.GetComponent<RoomDoor>();
        var renderer=source.GetComponent<MeshRenderer>();
        if(!renderer || !leafPrefab)return null;
        var bounds=renderer.localBounds;
        if(bounds.size.y<1 || Mathf.Max(bounds.size.x,bounds.size.z)<.4f)return null;
        var door=source.gameObject.AddComponent<RoomDoor>();
        door.viewer=head;
        door.Build(renderer,bounds,leafPrefab);
        return door;
    }
    public void PairWith(RoomDoor other){pair=other;if(other)other.driven=true;}

    void Build(MeshRenderer source,Bounds bounds,GameObject prefab)
    {
        bool acrossX=bounds.size.x>=bounds.size.z;
        float width=acrossX?bounds.size.x:bounds.size.z;
        float depth=Mathf.Clamp(acrossX?bounds.size.z:bounds.size.x,.08f,.25f);
        float border=Mathf.Clamp(width*.07f,.04f,.1f);
        leafWidth=width-border*2-.02f;
        float height=bounds.size.y-border-.02f;
        var material=source.sharedMaterial;
        foreach(var collider in GetComponents<Collider>())collider.enabled=false;
        source.enabled=false;
        var postSize=acrossX?new Vector3(border,bounds.size.y,depth):new Vector3(depth,bounds.size.y,border);
        var left=bounds.center;var right=bounds.center;
        if(acrossX){left.x=bounds.min.x+border*.5f;right.x=bounds.max.x-border*.5f;}
        else {left.z=bounds.min.z+border*.5f;right.z=bounds.max.z-border*.5f;}
        Frame("Left frame",left,postSize,material);
        Frame("Right frame",right,postSize,material);
        var top=bounds.center;top.y=bounds.max.y-border*.5f;
        Frame("Lintel",top,acrossX?new Vector3(width,border,depth):new Vector3(depth,border,width),material);
        hinge=new GameObject("Door hinge").transform;
        hinge.SetParent(transform,false);
        hinge.localPosition=acrossX?new Vector3(bounds.min.x+border+.01f,bounds.min.y+.01f,bounds.center.z):new Vector3(bounds.center.x,bounds.min.y+.01f,bounds.min.z+border+.01f);
        closedRotation=Quaternion.Euler(0,acrossX?0:-90,0);
        hinge.localRotation=closedRotation;
        var leaf=Instantiate(prefab,hinge,false);
        leaf.name="Door leaf";
        foreach(var collider in leaf.GetComponentsInChildren<Collider>(true))collider.enabled=false;
        leaf.transform.localPosition=Vector3.zero;
        leaf.transform.localScale=Vector3.one;
        leaf.transform.localRotation=Quaternion.identity;
        var modelBounds=LocalBounds(leaf.transform,hinge);
        if(modelBounds.size.z>modelBounds.size.x)leaf.transform.localRotation=Quaternion.Euler(0,90,0);
        modelBounds=LocalBounds(leaf.transform,hinge);
        // Scale through a parent so a source leaf authored on either horizontal axis fits.
        var fit=new GameObject("Leaf fit").transform;fit.SetParent(hinge,false);
        leaf.transform.SetParent(fit,false);
        fit.localScale=new Vector3(leafWidth/Mathf.Max(.01f,modelBounds.size.x),height/Mathf.Max(.01f,modelBounds.size.y),.055f/Mathf.Max(.01f,modelBounds.size.z));
        fit.localPosition=-Vector3.Scale(fit.localScale,new Vector3(modelBounds.min.x,modelBounds.min.y,modelBounds.center.z));
        var box=hinge.gameObject.AddComponent<BoxCollider>();
        box.center=new Vector3(leafWidth*.5f,height*.5f,0);
        box.size=new Vector3(leafWidth,height,.06f);
    }
    void Frame(string name,Vector3 position,Vector3 size,Material material)
    {
        var frame=GameObject.CreatePrimitive(PrimitiveType.Cube);frame.name=name;
        frame.transform.SetParent(transform,false);frame.transform.localPosition=position;frame.transform.localScale=size;
        frame.GetComponent<Renderer>().sharedMaterial=material;
    }
    static Bounds LocalBounds(Transform model,Transform relative)
    {
        var result=new Bounds();bool first=true;
        foreach(var renderer in model.GetComponentsInChildren<Renderer>(true))
        {
            var bounds=renderer.localBounds;
            for(int x=-1;x<=1;x+=2)for(int y=-1;y<=1;y+=2)for(int z=-1;z<=1;z+=2)
            {
                var point=relative.InverseTransformPoint(renderer.transform.TransformPoint(bounds.center+Vector3.Scale(bounds.extents,new Vector3(x,y,z))));
                if(first){result=new Bounds(point,Vector3.zero);first=false;}else result.Encapsulate(point);
            }
        }
        return result;
    }
    bool PersonInSwing()
    {
        if(!viewer)return false;
        var p=hinge.InverseTransformPoint(viewer.position);
        float scale=Mathf.Max(.001f,hinge.lossyScale.x);
        return new Vector2(p.x,p.z).magnitude<leafWidth+.22f/scale && p.y>-.2f && p.y<3;
    }
    void Update()
    {
        if(driven || !hinge || !viewer)return;
        // Each full-size door watches the headset directly, independent of controller tracking,
        // grip state, button bindings, aiming and line-of-sight raycasts.
        var offset=viewer.position-InteractionPoint;
        float distance=new Vector2(offset.x,offset.z).magnitude;
        bool nearby=distance<OpenDistance && Mathf.Abs(offset.y)<3;
        if(nearby)
        {
            closeAfter=Time.time+1.25f;
            if(!IsOpen)
            {
                var normal=transform.TransformDirection(closedRotation*Vector3.forward);
                float direction=Mathf.Abs(angle)>5?Mathf.Sign(angle):(Vector3.Dot(viewer.position-hinge.position,normal)>=0?1:-1);
                targetAngle=direction*95;
            }
        }
        else if(distance>CloseDistance && Time.time>=closeAfter && !PersonInSwing())targetAngle=0;
        if(Mathf.Abs(targetAngle)<.1f && PersonInSwing() && Mathf.Abs(angle)>.1f)return;
        angle=Mathf.MoveTowards(angle,targetAngle,100*Time.deltaTime);
        hinge.localRotation=closedRotation*Quaternion.Euler(0,angle,0);
        if(pair && pair.hinge){pair.hinge.localRotation=pair.closedRotation*Quaternion.Euler(0,angle,0);pair.angle=angle;pair.targetAngle=targetAngle;}
    }
}

