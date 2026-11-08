using System.Linq;
using UnityEditor;
using UnityEditor.Build;
using UnityEditor.Build.Reporting;
using UnityEngine;

// Keep the runtime catalogue in sync with the supplied prefab library.
[InitializeOnLoad]
public class DesignerCatalogBuilder : IPreprocessBuildWithReport
{
    public int callbackOrder => 0;

    static DesignerCatalogBuilder()
    {
        EditorApplication.delayCall += Ensure;
    }

    static void Ensure()
    {
        if (!AssetDatabase.LoadAssetAtPath<DesignerCatalog>("Assets/Resources/DesignerCatalog.asset"))
            Rebuild();
    }

    public void OnPreprocessBuild(BuildReport report)
    {
        Rebuild();
    }

    [MenuItem("Tools/Room Studio/Refresh catalogue")]
    public static void Rebuild()
    {
        if (!AssetDatabase.IsValidFolder("Assets/Resources"))
            AssetDatabase.CreateFolder("Assets", "Resources");
        const string path = "Assets/Resources/DesignerCatalog.asset";
        var catalog = AssetDatabase.LoadAssetAtPath<DesignerCatalog>(path);
        if (!catalog)
        {
            catalog = ScriptableObject.CreateInstance<DesignerCatalog>();
            AssetDatabase.CreateAsset(catalog, path);
        }

        var items = AssetDatabase.FindAssets("t:Prefab", new[] { "Assets/LowPolyInteriorsFree/Prefabs" }).Select(AssetDatabase.GUIDToAssetPath).Where(p => !p.Contains("/Rooms/") && !p.Contains("/FX/")).Select(p => new DesignerCatalog.Item { prefab = AssetDatabase.LoadAssetAtPath<GameObject>(p), category = p.Split('/')[3], label = System.IO.Path.GetFileNameWithoutExtension(p).Replace("SM_LPI_", "").Replace('_', ' ') }).Where(i => i.prefab && i.prefab.GetComponentInChildren<Renderer>(true)).OrderBy(i => i.category).ThenBy(i => i.label).ToArray();
        if(items.Length==0)throw new System.InvalidOperationException("Catalogue import failed: prefab data could not be loaded. Reimport the asset library.");catalog.items=items;
        EditorUtility.SetDirty(catalog);
        AssetDatabase.SaveAssets();
        Debug.Log("Room Studio catalogue: " + catalog.items.Length + " assets");
    }
}

