using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PsychologyVR
{
    // Turns the modelled door slab into a working door: an opening through the wall,
    // a casing, handles, a hinge and a short hallway that only exists while it is open.
    // The door is in the left wall (x -2.93), beside and slightly behind the student.
    public sealed class RoomDoor : MonoBehaviour
    {
        // Opening through the wall, slightly smaller than the leaf that covers it.
        public const float Low=-2.12f,High=-1.28f,Top=2.08f,Wall=-2.93f;
        static readonly Vector3 HingeAt=new Vector3(-2.8175f,0,-2.14f);
        const float OpenAngle=97,HandleZ=.80f;
        Transform hinge;GameObject hallway;AudioSource sound;
        float angle,from,to,time,length;bool slam;
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        public bool Paused {get;set;}
        public bool Closed=>angle<=.01f&&length<=0;
        public float Openness=>angle/OpenAngle;
        public Vector3 HandleInside=>hinge.TransformPoint(new Vector3(.055f,1.0f,HandleZ-.055f));
        public Vector3 HandleOutside=>hinge.TransformPoint(new Vector3(-.100f,1.0f,HandleZ-.055f));

        // Call after the room is furnished and before RoomRendering collects its materials.
        public bool Build()
        {
            Renderer Find(string name)=>GetComponentsInChildren<Renderer>(true).FirstOrDefault(r=>r.name==name);
            var leaf=Find("Oak door");var frame=Find("Door frame");var handle=Find("Door handle");var wall=Find("Right plaster");
            var skirting=GetComponentsInChildren<Renderer>(true).FirstOrDefault(r=>r.name.StartsWith("Skirting")&&r.bounds.center.x<-2.8f);
            var floor=Find("Oak floor");
            if(!leaf||!frame||!handle||!wall||!floor||leaf.isPartOfStaticBatch||wall.isPartOfStaticBatch||!wall.GetComponent<MeshFilter>().sharedMesh.isReadable)
            {
                Debug.LogWarning("DOOR_UNAVAILABLE leaf="+(bool)leaf+" frame="+(bool)frame+" handle="+(bool)handle+" wall="+(bool)wall+" floor="+(bool)floor+" merged="+(leaf&&leaf.isPartOfStaticBatch||wall&&wall.isPartOfStaticBatch)+" readable="+(wall&&wall.GetComponent<MeshFilter>().sharedMesh.isReadable));
                return false;
            }
            Cut(wall,new Vector2(Low,High),new Vector2(-.1f,Top));
            if(skirting)Cut(skirting,new Vector2(-2.2f,-1.2f),new Vector2(-.1f,.3f));
            Material trim=frame.sharedMaterial,metal=handle.sharedMaterial,plaster=wall.sharedMaterial;
            frame.enabled=false;handle.enabled=false;

            // Casing on both faces of the wall and a lining between them.
            var s=new MeshSketch();
            foreach(float x in new[]{-2.90f,-3.085f})
            {
                float depth=x>-3?.08f:.03f;
                s.Box(new Vector3(x,Top/2+.06f,Low-.04f),new Vector3(depth,Top+.12f,.08f),.006f).Box(new Vector3(x,Top/2+.06f,High+.04f),new Vector3(depth,Top+.12f,.08f),.006f);
                s.Box(new Vector3(x,Top+.06f,(Low+High)/2),new Vector3(depth-.002f,.12f,High-Low+.16f),.006f);
            }
            s.Box(new Vector3(-2.98f,Top/2,Low-.008f),new Vector3(.19f,Top,.022f),.002f).Box(new Vector3(-2.98f,Top/2,High+.008f),new Vector3(.19f,Top,.022f),.002f);
            s.Box(new Vector3(-2.98f,Top+.008f,(Low+High)/2),new Vector3(.19f,.022f,High-Low),.002f);
            s.Build("Door casing",transform,trim);

            hinge=new GameObject("Door hinge").transform;hinge.SetParent(transform,false);hinge.localPosition=HingeAt;
            leaf.transform.SetParent(hinge,true);
            // Recessed panels keep the leaf from reading as a plain board.
            s=new MeshSketch();
            foreach(float side in new[]{.0035f,-.0485f})foreach(var panel in new[]{new Vector4(.56f,.78f),new Vector4(1.50f,.88f)})
            {
                float half=panel.y/2;
                foreach(float e in new[]{-1f,1f})
                {
                    s.Box(new Vector3(side,panel.x+e*half,.44f),new Vector3(.009f,.022f,.60f),.004f);
                    s.Box(new Vector3(side,panel.x,.44f+e*.30f),new Vector3(.009f,panel.y+.022f,.022f),.004f);
                }
            }
            s.Build("Door mouldings",hinge,leaf.sharedMaterial);
            s=new MeshSketch();
            foreach(float side in new[]{1f,-1f})
            {
                float face=side>0?0:-.045f;
                s.Box(new Vector3(face+side*.004f,1.0f,HandleZ),new Vector3(.008f,.19f,.042f),.003f);
                s.Rod(new Vector3(face+side*.005f,1.0f,HandleZ),new Vector3(face+side*.055f,1.0f,HandleZ),.009f);
                s.Rod(new Vector3(face+side*.055f,1.0f,HandleZ+.008f),new Vector3(face+side*.055f,1.0f,HandleZ-.115f),.0095f);
            }
            foreach(float y in new[]{.25f,1.05f,1.85f})s.Rod(new Vector3(.004f,y-.045f,.002f),new Vector3(.004f,y+.045f,.002f),.008f);
            s.Build("Door handles and hinges",hinge,metal);

            hallway=new GameObject("Hallway");hallway.transform.SetParent(transform,false);var root=hallway.transform;
            new MeshSketch().Box(new Vector3(-3.84f,-.03f,-1.7f),new Vector3(1.53f,.06f,2.7f),.001f).Build("Hallway floor",root,floor.sharedMaterial,false);
            s=new MeshSketch();
            s.Box(new Vector3(-4.62f,1.25f,-1.7f),new Vector3(.08f,2.6f,2.7f),.001f).Box(new Vector3(-3.84f,1.25f,-3.05f),new Vector3(1.60f,2.6f,.08f),.001f).Box(new Vector3(-3.84f,1.25f,-.35f),new Vector3(1.60f,2.6f,.08f),.001f);
            s.Box(new Vector3(-3.84f,2.56f,-1.7f),new Vector3(1.60f,.08f,2.7f),.001f);
            s.Build("Hallway walls",root,plaster);
            s=new MeshSketch();s.Box(new Vector3(-4.57f,.075f,-1.7f),new Vector3(.03f,.15f,2.7f),.003f);s.Build("Hallway skirting",root,trim,false);
            var painting=Find("Painting 1");
            if(painting)
            {
                new MeshSketch().Box(new Vector3(-4.565f,1.55f,-1.75f),new Vector3(.03f,.76f,.58f),.005f).Build("Hallway frame",root,leaf.sharedMaterial,false);
                new MeshSketch().Picture(new Vector3(-4.548f,1.55f,-1.75f),Vector3.right,Vector3.up,.52f,.70f).Build("Hallway picture",root,painting.sharedMaterial,false);
            }
            var lamp=new GameObject("Hallway light").AddComponent<Light>();lamp.transform.SetParent(root,false);lamp.transform.localPosition=new Vector3(-3.75f,2.2f,-1.6f);
            lamp.type=LightType.Point;lamp.color=new Color(1,.88f,.72f);lamp.intensity=3.2f;lamp.range=3.0f;lamp.shadows=LightShadows.None;
            sound=RoomSounds.Source("Door sound",hinge,new Vector3(0,1,.6f));
            Set(0);
            Debug.Log("DOOR_READY");return true;
        }
        void Set(float value)
        {
            angle=value;hinge.localRotation=Quaternion.Euler(0,value,0);
            if(hallway.activeSelf!=(value>.01f||length>0))hallway.SetActive(value>.01f||length>0);
        }
        public void Open(float seconds)
        {
            sound.PlayOneShot(RoomSounds.Latch,.55f);sound.PlayOneShot(RoomSounds.Swing,.30f);Swing(OpenAngle,seconds,false);
        }
        public void Close(float seconds,bool slammed){Swing(0,seconds,slammed);}
        void Swing(float target,float seconds,bool slammed){from=angle;to=target;time=0;length=Mathf.Max(.05f,seconds);slam=slammed;Set(angle);}
        public void Shut(){length=0;if(hinge)Set(0);}
        void Update()
        {
            if(length<=0||Paused)return;
            time+=Time.deltaTime;float t=Mathf.Clamp01(time/length);
            // A slammed door is still gathering speed when it meets the frame.
            float eased=slam?t*t:t*t*(3-2*t);bool done=t>=1;
            if(done)length=0;
            Set(Mathf.Lerp(from,to,eased));
            if(done&&to<=0)sound.PlayOneShot(slam?RoomSounds.Slam:RoomSounds.Latch,slam?1:.6f);
        }
        void OnDestroy(){foreach(var item in owned)if(item)Destroy(item);}

        struct Corner
        {
            public Vector3 world,position,normal;public Vector4 tangent;public Vector2 uv,uv2;
            public static Corner Mix(in Corner a,in Corner b,float t)=>new Corner{world=Vector3.Lerp(a.world,b.world,t),position=Vector3.Lerp(a.position,b.position,t),normal=Vector3.Lerp(a.normal,b.normal,t).normalized,tangent=Vector4.Lerp(a.tangent,b.tangent,t),uv=Vector2.Lerp(a.uv,b.uv,t),uv2=Vector2.Lerp(a.uv2,b.uv2,t)};
        }
        // Removes a z/y rectangle from a wall. Texture and baked-light coordinates of the rest stay put.
        void Cut(Renderer renderer,Vector2 z,Vector2 y)
        {
            var filter=renderer.GetComponent<MeshFilter>();var mesh=filter.sharedMesh;var place=renderer.transform.localToWorldMatrix;
            Vector3[] p=mesh.vertices,n=mesh.normals;Vector4[] t=mesh.tangents;Vector2[] u=mesh.uv,l=mesh.uv2;
            Corner At(int i)=>new Corner{world=transform.InverseTransformPoint(place.MultiplyPoint3x4(p[i])),position=p[i],normal=n[i],tangent=t.Length>i?t[i]:default,uv=u.Length>i?u[i]:default,uv2=l.Length>i?l[i]:default};
            var corners=new List<Corner>();var sets=new List<int[]>();
            for(int sub=0;sub<mesh.subMeshCount;sub++)
            {
                var index=mesh.GetTriangles(sub);var output=new List<int>();
                void Keep(List<Corner> polygon)
                {
                    if(polygon.Count<3)return;int first=corners.Count;corners.AddRange(polygon);
                    for(int i=1;i<polygon.Count-1;i++){output.Add(first);output.Add(first+i);output.Add(first+i+1);}
                }
                for(int i=0;i<index.Length;i+=3)
                {
                    var rest=new List<Corner>{At(index[i]),At(index[i+1]),At(index[i+2])};
                    foreach(var plane in new[]{new Vector3(0,-1,-z.x),new Vector3(0,1,z.y),new Vector3(-1,0,-y.x),new Vector3(1,0,y.y)})
                    {
                        // Distance beyond this side of the opening; positive lies outside it.
                        float Beyond(in Corner c)=>c.world.y*plane.x+c.world.z*plane.y-plane.z;
                        var outside=new List<Corner>();var inside=new List<Corner>();
                        for(int k=0;k<rest.Count;k++)
                        {
                            var a=rest[k];var b=rest[(k+1)%rest.Count];float da=Beyond(a),db=Beyond(b);
                            (da>=0?outside:inside).Add(a);
                            if((da>=0)!=(db>=0)){var m=Corner.Mix(a,b,da/(da-db));outside.Add(m);inside.Add(m);}
                        }
                        Keep(outside);rest=inside;if(rest.Count<3)break;
                    }
                }
                sets.Add(output.ToArray());
            }
            var cut=new Mesh{name=mesh.name+" with doorway"};owned.Add(cut);
            cut.SetVertices(corners.Select(c=>c.position).ToList());cut.SetNormals(corners.Select(c=>c.normal).ToList());
            if(t.Length>0)cut.SetTangents(corners.Select(c=>c.tangent).ToList());if(u.Length>0)cut.SetUVs(0,corners.Select(c=>c.uv).ToList());if(l.Length>0)cut.SetUVs(1,corners.Select(c=>c.uv2).ToList());
            cut.subMeshCount=sets.Count;for(int i=0;i<sets.Count;i++)cut.SetTriangles(sets[i],i);cut.RecalculateBounds();
            filter.sharedMesh=cut;
        }
    }

    // Short sounds made in code, so the walk needs no recorded files.
    public static class RoomSounds
    {
        const int Rate=44100;
        static AudioClip step,latch,swing,slam;
        public static AudioClip Step=>step?step:step=Make("Footstep",.16f,(t,noise,low)=>low*3.2f*Mathf.Exp(-t*42)+Mathf.Sin(t*2*Mathf.PI*(92-t*220))*.55f*Mathf.Exp(-t*48)+noise*.07f*Mathf.Exp(-t*160),900);
        public static AudioClip Latch=>latch?latch:latch=Make("Door latch",.22f,(t,noise,low)=>
        {
            float Click(float at)=>t<at?0:(noise*.35f+Mathf.Sin((t-at)*2*Mathf.PI*2100)*.25f+low*1.4f)*Mathf.Exp(-(t-at)*150);
            return Click(.005f)+Click(.085f)*.8f;
        },3000);
        public static AudioClip Swing=>swing?swing:swing=Make("Door swing",.8f,(t,noise,low)=>low*1.1f*Mathf.Pow(Mathf.Sin(Mathf.PI*Mathf.Clamp01(t/.8f)),2),420);
        public static AudioClip Slam=>slam?slam:slam=Make("Door slam",.75f,(t,noise,low)=>
            Mathf.Sin(t*2*Mathf.PI*(74-t*30))*.75f*Mathf.Exp(-t*13)+low*2.6f*Mathf.Exp(-t*22)+noise*.30f*Mathf.Exp(-t*75)+(t<.055f?0:low*1.2f*Mathf.Exp(-(t-.055f)*30)),1500);
        static AudioClip Make(string name,float seconds,Func<float,float,float,float> wave,float cutoff)
        {
            var data=new float[(int)(seconds*Rate)];var random=new System.Random(name.Length*31+7);float low=0,k=1-Mathf.Exp(-2*Mathf.PI*cutoff/Rate);
            for(int i=0;i<data.Length;i++)
            {
                float t=(float)i/Rate,noise=(float)random.NextDouble()*2-1;low+=(noise-low)*k;
                // Fade the last few milliseconds so no clip ends with a click.
                data[i]=Mathf.Clamp(wave(t,noise,low)*Mathf.Clamp01((seconds-t)/.02f),-1,1);
            }
            var clip=AudioClip.Create(name,data.Length,1,Rate,false);clip.SetData(data,0);return clip;
        }
        public static AudioSource Source(string name,Transform parent,Vector3 at)
        {
            var o=new GameObject(name);o.transform.SetParent(parent,false);o.transform.localPosition=at;var source=o.AddComponent<AudioSource>();
            source.playOnAwake=false;source.spatialBlend=1;source.minDistance=1;source.maxDistance=9;source.dopplerLevel=0;return source;
        }
    }
}
