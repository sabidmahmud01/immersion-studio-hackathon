using UnityEngine;
using UnityEngine.Rendering;

public partial class DesktopDesigner
{
    CommandBuffer selectionBuffer;
    Material selectionMaterial;
    bool selectionShaderMissing;

    // This draw pass belongs to the desktop camera only; it never changes the shared materials.
    void LateUpdate()
    {
        if(!view || selectionShaderMissing)return;
        if(selectionBuffer==null)
        {
            var shader=Resources.Load<Shader>("RoomStudioSelection");
            if(!shader){selectionShaderMissing=true;Debug.LogError("Room Studio selection shader is missing");return;}
            selectionMaterial=new Material(shader){hideFlags=HideFlags.HideAndDontSave};
            selectionBuffer=new CommandBuffer{name="PC furniture selection"};
            view.AddCommandBuffer(CameraEvent.AfterForwardAlpha,selectionBuffer);
        }
        selectionBuffer.Clear();
        if(!selected || !selected.gameObject.activeInHierarchy)return;
        var visual=selected.transform.Find("Dollhouse Visual");
        if(!visual)return;
        foreach(var renderer in visual.GetComponentsInChildren<Renderer>())
        {
            if(!renderer.enabled || !renderer.gameObject.activeInHierarchy)continue;
            int count=renderer.sharedMaterials.Length;
            var filter=renderer.GetComponent<MeshFilter>();
            if(filter && filter.sharedMesh)count=filter.sharedMesh.subMeshCount;
            for(int index=0;index<count;index++)
            {
                selectionBuffer.DrawRenderer(renderer,selectionMaterial,index,0);
                selectionBuffer.DrawRenderer(renderer,selectionMaterial,index,1);
            }
        }
    }
    void DisposeSelection()
    {
        if(selectionBuffer!=null)
        {
            if(view)view.RemoveCommandBuffer(CameraEvent.AfterForwardAlpha,selectionBuffer);
            selectionBuffer.Release();selectionBuffer=null;
        }
        if(selectionMaterial)Destroy(selectionMaterial);
    }
}
