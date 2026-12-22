using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PsychologyVR
{
    // Small repairs that only matter once a client stands up and turns round:
    // the waistband belongs under the shirt, and very short hair needs a dark scalp.
    // Works on copies in memory; the character files are not changed.
    public sealed class ClientOutfit : MonoBehaviour
    {
        readonly List<Object> owned=new List<Object>();
        public int Tucked {get;private set;}
        // Call while the exported standing pose is still in place.
        public static void Prepare(MetaHumanJointRig rig)
        {
            var outfit=rig.gameObject.AddComponent<ClientOutfit>();
            outfit.TuckWaistband(rig);Debug.Log("CLIENT_OUTFIT tucked="+outfit.Tucked);
        }
        // Call once the head has joined the body; until then the face model lies on its back.
        public static void PrepareHead(MetaHumanJointRig rig)
        {
            var outfit=rig.GetComponent<ClientOutfit>();if(outfit&&outfit.Belongs(rig,"nikola"))outfit.DarkenScalp(rig);
        }
        bool Belongs(MetaHumanJointRig rig,string id)=>rig.GetComponentsInChildren<Renderer>(true).SelectMany(r=>r.sharedMaterials).Any(m=>m&&m.name.ToLowerInvariant().Contains(id))||rig.name.ToLowerInvariant().Contains(id);
        void TuckWaistband(MetaHumanJointRig rig)
        {
            var skins=rig.GetComponentsInChildren<SkinnedMeshRenderer>();
            var trousers=skins.FirstOrDefault(s=>s.name.Contains("Trousers"));
            var shirt=skins.FirstOrDefault(s=>s!=trousers&&s.sharedMaterials.Any(m=>m&&m.name.ToLowerInvariant().Contains("shirt")));
            if(!trousers||!shirt||!trousers.sharedMesh.isReadable||!shirt.sharedMesh.isReadable){Debug.Log("CLIENT_OUTFIT_PARTS "+string.Join(" | ",skins.Select(s=>s.name+":"+string.Join(",",s.sharedMaterials.Select(m=>m?m.name:"none"))+":"+s.sharedMesh.isReadable)));return;}
            Vector3[] Posed(SkinnedMeshRenderer skin)
            {
                var baked=new Mesh();skin.BakeMesh(baked,true);var points=baked.vertices;Destroy(baked);
                for(int i=0;i<points.Length;i++)points[i]=transform.InverseTransformPoint(skin.transform.TransformPoint(points[i]));return points;
            }
            var legs=Posed(trousers);var top=Posed(shirt);
            // Only the shirt itself; the same mesh may also hold skin.
            var cloth=new HashSet<int>();for(int sub=0;sub<shirt.sharedMesh.subMeshCount&&sub<shirt.sharedMaterials.Length;sub++)if(shirt.sharedMaterials[sub]&&shirt.sharedMaterials[sub].name.ToLowerInvariant().Contains("shirt"))cloth.UnionWith(shirt.sharedMesh.GetTriangles(sub));
            if(cloth.Count==0)return;
            float hem=cloth.Min(i=>top[i].y),waist=legs.Max(p=>p.y);if(waist<=hem)return;
            // Shirt radius around the body, by direction and height.
            const int around=48;const float slice=.012f;int rows=Mathf.CeilToInt((waist-hem)/slice)+3;var radius=new float[around,rows];
            var band=cloth.Where(i=>top[i].y<waist+.03f&&Mathf.Abs(top[i].x)<.32f).Select(i=>top[i]).ToArray();if(band.Length<20)return;
            var middle=new Vector3((band.Min(p=>p.x)+band.Max(p=>p.x))/2,0,(band.Min(p=>p.z)+band.Max(p=>p.z))/2);
            int Direction(Vector3 p)=>(int)Mathf.Repeat(Mathf.Atan2(p.x-middle.x,p.z-middle.z)/(2*Mathf.PI)*around+around,around);
            float Out(Vector3 p)=>new Vector2(p.x-middle.x,p.z-middle.z).magnitude;
            foreach(var p in band)
            {
                int a=Direction(p),r=(int)((p.y-hem)/slice);float d=Out(p);
                for(int da=-1;da<=1;da++)for(int dr=-1;dr<=1;dr++)
                {
                    int x=(a+da+around)%around,y=r+dr;if(y<0||y>=rows)continue;
                    // The tightest nearby cloth decides how far in the waistband has to go.
                    radius[x,y]=radius[x,y]<=0?d:Mathf.Min(radius[x,y],d);
                }
            }
            var mesh=Instantiate(trousers.sharedMesh);mesh.name=trousers.sharedMesh.name+" tucked";owned.Add(mesh);var vertices=mesh.vertices;
            // Mesh space may be scaled or turned relative to the actor.
            var weights=mesh.boneWeights;var binds=mesh.bindposes;var bones=trousers.bones;
            for(int i=0;i<legs.Length;i++)
            {
                var p=legs[i];if(p.y<hem+.004f)continue;int row=(int)((p.y-hem)/slice);if(row>=rows)row=rows-1;
                float cover=radius[Direction(p),row],d=Out(p);if(cover<=0||d<cover-.016f||d<.03f)continue;
                // Ease in over the first centimetres above the hem so that no ledge shows below it.
                float inward=(d-(cover-.016f))*Mathf.Clamp01((p.y-hem)/.018f);var move=new Vector3(middle.x-p.x,0,middle.z-p.z).normalized*Mathf.Min(inward,.07f);
                int bone=weights[i].boneIndex0;var skin=bones[bone].localToWorldMatrix*binds[bone];
                vertices[i]+=skin.inverse.MultiplyVector(transform.TransformVector(move));Tucked++;
            }
            mesh.vertices=vertices;mesh.RecalculateBounds();trousers.sharedMesh=mesh;
        }
        // A thin cap just above the skin, under the hair cards only.
        void DarkenScalp(MetaHumanJointRig rig)
        {
            var hair=rig.GetComponentsInChildren<Renderer>().FirstOrDefault(r=>r.sharedMaterial&&r.sharedMaterial.name.StartsWith("Hair_cards"));if(!hair||!rig.skin)return;
            Mesh source;if(hair is SkinnedMeshRenderer s){source=s.sharedMesh;}else source=hair.GetComponent<MeshFilter>().sharedMesh;
            if(!source.isReadable||!rig.skin.sharedMesh.isReadable){Debug.Log("CLIENT_OUTFIT_HAIR unreadable");return;}
            const float cell=.007f;Vector3Int Cell(Vector3 p)=>Vector3Int.FloorToInt(p/cell);var near=new Dictionary<Vector3Int,int>();
            Matrix4x4 to=transform.worldToLocalMatrix*hair.transform.localToWorldMatrix;
            foreach(var v in source.vertices){var c=Cell(to.MultiplyPoint3x4(v));for(int x=-1;x<=1;x++)for(int y=-1;y<=1;y++)for(int z=-1;z<=1;z++){var k=c+new Vector3Int(x,y,z);near.TryGetValue(k,out int n);near[k]=n+1;}}
            var baked=new Mesh();rig.skin.BakeMesh(baked,true);var p=baked.vertices;var normals=baked.normals;var head=rig.Head;
            var map=new Dictionary<int,int>();var points=new List<Vector3>();var directions=new List<Vector3>();var triangles=new List<int>();
            var strands=source.vertices.Select(v=>to.MultiplyPoint3x4(v)).ToArray();float back=strands.Min(v=>v.z),front=strands.Max(v=>v.z),low=strands.Min(v=>v.y),high=strands.Max(v=>v.y);
            bool Covered(int i)
            {
                // Back and crown only: the hairline at the forehead, temples and ears stays as it was drawn.
                var at=transform.InverseTransformPoint(rig.skin.transform.TransformPoint(p[i]));float forward=Mathf.InverseLerp(back,front,at.z),up=Mathf.InverseLerp(low,high,at.y);
                if(forward>.80f||forward>.48f&&up<.70f)return false;
                return near.TryGetValue(Cell(at),out int n)&&n>=3;
            }
            for(int sub=0;sub<baked.subMeshCount;sub++)
            {
                if(sub<rig.skin.sharedMaterials.Length&&!rig.skin.sharedMaterials[sub].name.Contains("Skin"))continue;var index=baked.GetTriangles(sub);
                for(int i=0;i<index.Length;i+=3)
                {
                    if(!Covered(index[i])||!Covered(index[i+1])||!Covered(index[i+2]))continue;
                    for(int k=0;k<3;k++)
                    {
                        int v=index[i+k];if(!map.TryGetValue(v,out int at))
                        {at=map[v]=points.Count;var n=rig.skin.transform.TransformDirection(normals[v]).normalized;points.Add(head.InverseTransformPoint(rig.skin.transform.TransformPoint(p[v])+n*.0012f));directions.Add(head.InverseTransformDirection(n));}
                        triangles.Add(at);
                    }
                }
            }
            Destroy(baked);if(triangles.Count==0)return;
            var cap=new Mesh{name="Scalp under short hair",indexFormat=UnityEngine.Rendering.IndexFormat.UInt32};cap.SetVertices(points);cap.SetNormals(directions);cap.SetTriangles(triangles,0);cap.RecalculateBounds();owned.Add(cap);
            var material=PrototypeRoom.Material("Short hair",new Color(.12f,.085f,.066f));material.SetFloat("_Smoothness",.12f);owned.Add(material);
            var o=new GameObject("Scalp");o.transform.SetParent(head,false);o.AddComponent<MeshFilter>().sharedMesh=cap;var renderer=o.AddComponent<MeshRenderer>();renderer.sharedMaterial=material;renderer.shadowCastingMode=UnityEngine.Rendering.ShadowCastingMode.Off;
            Debug.Log("CLIENT_OUTFIT_SCALP triangles="+triangles.Count/3);
        }
        void OnDestroy(){foreach(var item in owned)if(item)Destroy(item);}
    }
}
