using System;
using UnityEngine;

public class DesignerCatalog : ScriptableObject
{
    [Serializable]
    public class Item
    {
        public string label;
        public string category;
        public GameObject prefab;
    }

    public Item[] items;
}
