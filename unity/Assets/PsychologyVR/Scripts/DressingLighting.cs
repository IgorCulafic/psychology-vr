using System;
using System.Collections.Generic;
using UnityEngine;

namespace PsychologyVR
{
    // Baked light for the furnishings that RoomDressing builds when the game loads.
    // Made by BounceLightingSetup; bake again after changing the shapes in RoomDressing.
    public class DressingLighting : ScriptableObject
    {
        [Serializable] public struct Entry { public string name; public Mesh mesh; public int vertices, lightmap; public Vector4 scaleOffset; }
        public Entry[] entries;
        public int Apply(Transform root)
        {
            var known=new Dictionary<string,Entry>();foreach(var entry in entries)known[entry.name]=entry;int applied=0;
            foreach(var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
            {
                var filter=renderer.GetComponent<MeshFilter>();
                // A changed shape keeps its own mesh and takes its light from the probes instead.
                if(!filter||!filter.sharedMesh||!known.TryGetValue(renderer.name,out var entry)||!entry.mesh||entry.vertices!=filter.sharedMesh.vertexCount)continue;
                filter.sharedMesh=entry.mesh;renderer.lightmapIndex=entry.lightmap;renderer.lightmapScaleOffset=entry.scaleOffset;applied++;
            }
            return applied;
        }
    }
}
