using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PsychologyVR
{
    // Adds furnishings, surfaces and light to the prepared room when the game loads.
    // Player at z -1.5 looking along +z; window on +x; back wall at z 2.93.
    public sealed class RoomDressing : MonoBehaviour
    {
        public Light Sun {get;private set;}
        Renderer pendant;float pendantHeight;
        public Light FloorLamp {get;private set;}
        public Transform Root=>root;
        public int BakedSurfaces {get;private set;}
        readonly List<Light> fills=new List<Light>();
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        readonly List<Renderer> replaced=new List<Renderer>();
        readonly Dictionary<string,Material> surfaces=new Dictionary<string,Material>();
        Transform root,hourHand,minuteHand;Material mapped,glowing;float nextClock;
        Renderer Find(string name)=>GetComponentsInChildren<Renderer>(true).FirstOrDefault(r=>r.name==name);
        T Own<T>(T item) where T:UnityEngine.Object{owned.Add(item);return item;}
        Material Plain(string name,Color colour,float smoothness=.25f,Texture2D map=null)
        {
            var m=Own(PrototypeRoom.Material(name,colour));m.SetFloat("_Smoothness",smoothness);if(map)m.SetTexture("_BaseMap",Own(map));return m;
        }
        // Starts from a prepared surface so the player build already contains its shader variant.
        Material Mapped(string name,Color colour,Texture2D map,Texture2D normal,Texture2D finish,float bump)
        {
            if(!mapped)return Plain(name,colour,.25f,map);
            var m=Own(new Material(mapped){name=name});m.SetColor("_BaseColor",colour);m.SetTexture("_BaseMap",Own(map));m.SetTexture("_BumpMap",Own(normal));m.SetTexture("_MetallicGlossMap",Own(finish));
            m.SetFloat("_BumpScale",bump);m.SetFloat("_Smoothness",1);return m;
        }
        // Surfaces that shine by themselves. RoomGlow keeps this shader variant in player builds.
        Material Glow(string name,Color colour,Color emission,Texture2D map=null)
        {
            Material m;
            if(glowing)
            {
                m=Own(new Material(glowing){name=name});m.EnableKeyword("_EMISSION");m.SetColor("_BaseColor",colour);m.SetColor("_EmissionColor",emission);m.SetFloat("_Smoothness",.05f);
                if(map)m.SetTexture("_EmissionMap",Own(map));return m;
            }
            m=Own(new Material(Shader.Find("Universal Render Pipeline/Unlit")??Shader.Find("Sprites/Default")){name=name,color=emission});if(map)m.mainTexture=Own(map);return m;
        }
        void Hide(Func<string,bool> match){foreach(var r in GetComponentsInChildren<Renderer>())if(match(r.name)&&!r.transform.IsChildOf(root))replaced.Add(r);}

        public void Build(bool useBakedLight=true)
        {
            float started=Time.realtimeSinceStartup;
            var library=Resources.Load<RoomSurfaceLibrary>("Visuals/RoomSurfaces");
            mapped=library?library.entries.FirstOrDefault(e=>e.original&&e.original.name=="Room_Plaster").enhanced:null;
            glowing=Resources.Load<Material>("Visuals/RoomGlow");
            root=new GameObject("Room dressing").transform;root.SetParent(transform,false);
            Hide(n=>n.StartsWith("Botanical")||n.StartsWith("Rug border")||n=="Woven rug"||n=="Window exterior"||n.StartsWith("Book binding"));

            RoomTextures.Plaster(out var plaster,out var plasterRelief);RoomTextures.Oak(out var oak,out var oakRelief,out var oakFinish);RoomTextures.Rug(out var rug,out var weave);
            var matte=RoomTextures.Finish(.22f);
            surfaces["Room_Plaster"]=Mapped("Warm white walls",new Color(.90f,.86f,.78f),plaster,plasterRelief,matte,.35f);
            surfaces["Room_Sage"]=Mapped("Sage feature wall",new Color(.47f,.57f,.49f),plaster,plasterRelief,matte,.35f);
            surfaces["Ceiling"]=Mapped("White ceiling",new Color(.95f,.93f,.89f),plaster,plasterRelief,matte,.25f);
            surfaces["Oak floor"]=Mapped("Light oak floor",Color.white,oak,oakRelief,oakFinish,.7f);
            var wood=Mapped("Oak furniture",new Color(.84f,.79f,.72f),oak,oakRelief,oakFinish,.25f);
            var white=Plain("White paint",new Color(.90f,.88f,.83f),.42f);var bronze=Plain("Dark metal",new Color(.09f,.08f,.07f),.55f);

            // Rug: thicker, patterned, with fringes at both ends.
            var rugMaterial=Mapped("Woven rug",Color.white,rug,weave,RoomTextures.Finish(.08f),.9f);rugMaterial.SetTextureScale("_BaseMap",Vector2.one);
            var sketch=new MeshSketch{Cell=new Rect(0,0,1,1)};sketch.Box(new Vector3(0,.011f,.22f),new Vector3(3.1f,.018f,3.1f),.008f).Build("Patterned rug",root,rugMaterial);
            sketch=new MeshSketch();var random=new System.Random(6);
            foreach(float z in new[]{-1.345f,1.785f})for(int i=0;i<150;i++){sketch.At=Matrix4x4.TRS(new Vector3(-1.53f+i*.0205f,.007f,z),Quaternion.Euler(0,(float)random.NextDouble()*24-12,0),Vector3.one);sketch.Box(Vector3.zero,new Vector3(.007f,.005f,.05f+(float)random.NextDouble()*.02f),.002f);}
            sketch.Build("Rug fringe",root,Plain("Fringe",new Color(.80f,.74f,.62f),.05f),false);

            // The side table's boards have hairline gaps between them; a thin board underneath stops the floor from sparkling through.
            var table=GetComponentsInChildren<MeshRenderer>().FirstOrDefault(r=>r.name.StartsWith("side_table_01"));
            if(table)
            {
                // The table stands turned by 12 degrees, so its own width and depth follow from the box around it.
                const float turn=-12;float cos=Mathf.Cos(turn*Mathf.Deg2Rad),sin=Mathf.Abs(Mathf.Sin(turn*Mathf.Deg2Rad)),both=cos*cos-sin*sin;var box=table.bounds;
                float width=(box.size.x*cos-box.size.z*sin)/both,depth=(box.size.z*cos-box.size.x*sin)/both;
                sketch=new MeshSketch{At=Matrix4x4.TRS(root.InverseTransformPoint(new Vector3(box.center.x,box.max.y-.012f,box.center.z)),Quaternion.Euler(0,turn,0),Vector3.one)};
                sketch.Box(Vector3.zero,new Vector3(width-.03f,.004f,depth-.03f),.001f).Build("Side table backing",root,wood,false);
                Debug.Log("ROOM_TABLE_BACKING width="+width.ToString("F2")+" depth="+depth.ToString("F2")+" top="+box.max.y.ToString("F2"));
            }
            Pictures();WindowSide(white,wood);Bookcase(wood);Lamp(bronze);Clock(bronze);
            var day=new Color(.90f,.95f,1);
            Fill("Daylight in the window corner",new Vector3(1.95f,1.75f,1.75f),1.5f,3.6f,day);Fill("Daylight across the room",new Vector3(.9f,1.75f,-.6f),1.7f,5,day);Fill("Daylight on the far wall",new Vector3(-1.9f,1.8f,-.6f),.9f,4,new Color(1,.95f,.88f));
            // Ceiling moulding softens the hard line where the walls end.
            sketch=new MeshSketch();
            foreach(float s in new[]{-1f,1f})
            {
                sketch.Box(new Vector3(s*2.905f,2.86f,0),new Vector3(.05f,.09f,5.86f),.012f).Box(new Vector3(s*2.875f,2.885f,0),new Vector3(.09f,.035f,5.86f),.012f);
                sketch.Box(new Vector3(0,2.86f,s*2.905f),new Vector3(5.86f,.09f,.05f),.012f).Box(new Vector3(0,2.885f,s*2.875f),new Vector3(5.86f,.035f,.09f),.012f);
            }
            sketch.Box(new Vector3(-2.915f,1.12f,-1.02f),new Vector3(.012f,.085f,.085f),.004f).Box(new Vector3(-2.907f,1.12f,-1.02f),new Vector3(.012f,.05f,.028f),.003f);
            sketch.Build("Ceiling moulding and light switch",root,white);
            foreach(var child in root.GetComponentsInChildren<Transform>())child.gameObject.layer=8;
            var baked=useBakedLight?Resources.Load<DressingLighting>("Visuals/DressingLighting"):null;if(baked)BakedSurfaces=baked.Apply(root);
            Sun=GetComponentsInChildren<Light>().FirstOrDefault(l=>l.name=="Window daylight");
            Debug.Log("ROOM_DRESSING_READY seconds="+(Time.realtimeSinceStartup-started).ToString("F2")+" renderers="+root.GetComponentsInChildren<Renderer>().Length+" baked="+BakedSurfaces);
        }
        void Pictures()
        {
            for(int i=0;i<3;i++)new MeshSketch().Picture(new Vector3(.86f*(i-1),1.94f,2.836f),Vector3.back,Vector3.up,.44f,.587f).Build("Painting "+i,root,Plain("Painting "+i,Color.white,.18f,RoomTextures.Painting(i)),false);
            var frame=new MeshSketch();var c=new Vector3(-2.90f,1.72f,1.05f);
            foreach(float s in new[]{-1f,1f})frame.Box(c+new Vector3(0,s*.43f,0),new Vector3(.04f,.035f,1.335f),.005f).Box(c+new Vector3(0,0,s*.65f),new Vector3(.04f,.84f,.035f),.005f);
            frame.Build("Landscape frame",root,Plain("Dark oak frame",new Color(.20f,.13f,.08f),.4f));
            new MeshSketch().Picture(c+new Vector3(-.008f,0,0),Vector3.right,Vector3.up,1.27f,.83f).Build("Coastal landscape",root,Plain("Coastal landscape",Color.white,.18f,RoomTextures.Painting(3)),false);
        }
        void WindowSide(Material white,Material wood)
        {
            // Far enough away that the view shifts when the student leans.
            new MeshSketch().Picture(new Vector3(11,2.35f,2.5f),Vector3.left,Vector3.up,22,11).Build("Garden view",root,Glow("Garden view",Color.black,Color.white*1.15f,RoomTextures.WindowView()),false);
            var radiator=new MeshSketch();
            for(int i=0;i<18;i++)radiator.Box(new Vector3(2.845f,.45f,.27f+i*.068f),new Vector3(.075f,.56f,.05f),.018f);
            radiator.Rod(new Vector3(2.845f,.20f,.22f),new Vector3(2.845f,.20f,1.47f),.017f).Rod(new Vector3(2.845f,.70f,.22f),new Vector3(2.845f,.70f,1.47f),.017f).Rod(new Vector3(2.845f,.0f,1.50f),new Vector3(2.845f,.24f,1.50f),.010f);
            radiator.Lathe(new Vector3(2.845f,.235f,1.50f),new[]{new Vector2(0,0),new Vector2(.022f,0),new Vector2(.022f,.05f),new Vector2(.016f,.065f),new Vector2(0,.065f)});
            radiator.Build("Radiator",root,white);
            // Things people leave on a window sill.
            new MeshSketch().Lathe(new Vector3(2.79f,.98f,1.62f),new[]{new Vector2(0,0),new Vector2(.045f,0),new Vector2(.062f,.05f),new Vector2(.058f,.11f),new Vector2(.030f,.16f),new Vector2(.027f,.19f),new Vector2(.034f,.20f),new Vector2(.026f,.20f),new Vector2(.022f,.17f),new Vector2(0,.10f)}).Build("Blue vase",root,Plain("Blue glaze",new Color(.16f,.30f,.38f),.72f));
        }
        void Bookcase(Material wood)
        {
            // Stands left of the pictures, facing the student.
            var origin=new Vector3(-2.18f,0,2.74f);const float w=1.12f,h=2.05f,d=.32f;var s=new MeshSketch();s.At=Matrix4x4.Translate(origin);
            foreach(float x in new[]{-1f,1f})s.Box(new Vector3(x*(w/2-.0125f),h/2,0),new Vector3(.025f,h,d),.003f);
            float[] shelves={.08f,.50f,.86f,1.22f,1.56f,1.86f};
            foreach(float y in shelves)s.Box(new Vector3(0,y,0),new Vector3(w-.05f,.024f,d-.01f),.003f);
            s.Box(new Vector3(0,h,0),new Vector3(w+.03f,.028f,d+.02f),.004f).Box(new Vector3(0,.035f,.0f),new Vector3(w-.05f,.07f,d-.04f),.003f).Box(new Vector3(0,h/2,d/2-.006f),new Vector3(w-.03f,h-.03f,.010f),.001f);
            // Cupboard doors at the bottom.
            foreach(float x in new[]{-1f,1f})s.Box(new Vector3(x*.268f,.29f,-d/2+.004f),new Vector3(.528f,.385f,.018f),.004f);
            s.Build("Bookcase",root,wood);
            var knobs=new MeshSketch();foreach(float x in new[]{-.03f,.03f})knobs.Rod(origin+new Vector3(x,.33f,-d/2-.004f),origin+new Vector3(x,.33f,-d/2-.026f),.008f);knobs.Build("Cupboard handles",root,Plain("Brass",new Color(.62f,.47f,.24f),.6f));

            var random=new System.Random(12);var books=new MeshSketch();var pages=new MeshSketch();float R(float a,float b)=>a+(float)random.NextDouble()*(b-a);
            void Row(float shelf,float from,float to,float limit)
            {
                float x=from;while(x<to-.02f)
                {
                    float t=R(.018f,.042f),bh=Mathf.Min(limit,R(.19f,.27f)),bd=R(.15f,.20f);if(x+t>to)break;float lean=0;
                    if(x+t>to-.05f&&to<w/2-.06f){lean=9;x+=.022f;}
                    var at=Matrix4x4.TRS(origin+new Vector3(x+t/2,shelf+.012f,-.045f),Quaternion.Euler(0,0,lean),Vector3.one);int cell=random.Next(16);
                    books.At=at;books.Cell=new Rect((cell%8)/8f+.004f,(cell/8)/2f+.004f,.117f,.492f);
                    float z=(.20f-bd)*.5f;books.Box(new Vector3(0,bh/2,-z),new Vector3(t,bh,bd),.0035f);
                    pages.At=at;pages.Box(new Vector3(0,bh/2+.001f,-z+.004f),new Vector3(t*.78f,bh+.0012f,bd*.96f),.001f);x+=t+.0012f;
                }
            }
            Row(.50f,-.52f,.50f,.28f);Row(.86f,-.52f,.12f,.27f);Row(1.22f,-.20f,.52f,.27f);Row(1.56f,-.52f,-.05f,.24f);
            // The floating shelf on the right.
            origin=new Vector3(1.94f,0,2.80f);Row(1.337f,-.10f,.42f,.24f);origin=new Vector3(-2.18f,0,2.74f);
            // A few lie flat, as they do in a used bookcase.
            for(int i=0;i<3;i++){books.At=Matrix4x4.TRS(origin+new Vector3(.33f+i*.008f,.888f+i*.034f,-.04f),Quaternion.Euler(0,90+i*5,90),Vector3.one);int cell=(i*5+3)%16;books.Cell=new Rect((cell%8)/8f+.004f,(cell/8)/2f+.004f,.117f,.492f);books.Box(new Vector3(0,0,0),new Vector3(.032f,.24f,.17f),.003f);}
            books.Build("Books",root,Plain("Book cloth",Color.white,.22f,RoomTextures.BookSpines()));pages.Build("Book pages",root,Plain("Paper",new Color(.86f,.81f,.70f),.05f),false);
            var pot=new MeshSketch();
            pot.Lathe(origin+new Vector3(-.36f,1.232f,-.03f),new[]{new Vector2(0,0),new Vector2(.05f,0),new Vector2(.085f,.06f),new Vector2(.088f,.11f),new Vector2(.055f,.18f),new Vector2(.040f,.22f),new Vector2(.050f,.235f),new Vector2(.036f,.235f),new Vector2(.03f,.2f),new Vector2(0,.12f)});
            pot.Lathe(origin+new Vector3(.30f,1.572f,-.03f),new[]{new Vector2(0,0),new Vector2(.05f,0),new Vector2(.055f,.012f),new Vector2(.12f,.075f),new Vector2(.125f,.082f),new Vector2(.115f,.080f),new Vector2(.05f,.024f),new Vector2(0,.02f)});
            pot.Lathe(new Vector3(1.55f,1.349f,2.76f),new[]{new Vector2(0,0),new Vector2(.04f,0),new Vector2(.052f,.03f),new Vector2(.050f,.09f),new Vector2(.040f,.115f),new Vector2(.036f,.115f),new Vector2(.044f,.085f),new Vector2(0,.03f)});
            pot.Build("Clay vase and bowl",root,Plain("Clay glaze",new Color(.70f,.46f,.32f),.5f));
            var frame=new MeshSketch();frame.At=Matrix4x4.TRS(origin+new Vector3(.12f,1.69f,-.02f),Quaternion.Euler(8,6,0),Vector3.one);frame.Box(Vector3.zero,new Vector3(.17f,.215f,.014f),.003f);frame.Build("Small frame",root,Plain("Brass frame",new Color(.52f,.40f,.22f),.55f));
            var photo=new MeshSketch();photo.At=frame.At;photo.Picture(new Vector3(0,0,-.0085f),Vector3.back,Vector3.up,.135f,.18f).Build("Small print",root,Plain("Small print",Color.white,.3f,RoomTextures.Painting(0)),false);
            // A second plant on top, copied from the one on the coffee table.
            foreach(string part in new[]{"potted_plant_02_dirt","potted_plant_02_leaves","potted_plant_02_pot"})
            {
                var source=GetComponentsInChildren<MeshRenderer>().FirstOrDefault(r=>r.name==part&&r.bounds.center.x<0);if(!source)continue;
                var copy=new GameObject("Shelf plant "+part);copy.transform.SetParent(root,false);copy.transform.SetPositionAndRotation(source.transform.position+(origin+new Vector3(.28f,2.065f,-.02f)-new Vector3(-2.08f,.40f,1.45f)),source.transform.rotation);copy.transform.localScale=source.transform.lossyScale;
                copy.AddComponent<MeshFilter>().sharedMesh=source.GetComponent<MeshFilter>().sharedMesh;copy.AddComponent<MeshRenderer>().sharedMaterials=source.sharedMaterials;
            }
        }
        void Lamp(Material metal)
        {
            var p=new Vector3(-1.38f,0,2.62f);var s=new MeshSketch();
            s.Lathe(p,new[]{new Vector2(0,0),new Vector2(.14f,0),new Vector2(.14f,.012f),new Vector2(.03f,.028f),new Vector2(.011f,.04f),new Vector2(.011f,1.50f),new Vector2(0,1.50f)});s.Build("Floor lamp stand",root,metal);
            var shade=new MeshSketch();shade.Lathe(p+Vector3.up*1.30f,new[]{new Vector2(.185f,0),new Vector2(.125f,.25f)},36).Lathe(p+Vector3.up*1.30f,new[]{new Vector2(.122f,.25f),new Vector2(.182f,0)},36);
            shade.Build("Floor lamp shade",root,Glow("Linen lamp shade",new Color(.86f,.76f,.60f),new Color(1.25f,.80f,.42f)),false);
            // The lit glass of the ceiling lamp.
            new MeshSketch().Disc(new Vector3(0,2.299f,.45f),Vector3.down,Vector3.forward,.185f).Build("Ceiling lamp glass",root,Glow("Lamp glass",new Color(.9f,.88f,.84f),new Color(1.15f,1.02f,.84f)),false);
            FloorLamp=new GameObject("Floor lamp light").AddComponent<Light>();FloorLamp.transform.SetParent(root,false);FloorLamp.transform.localPosition=p+new Vector3(0,1.40f,-.05f);
            FloorLamp.type=LightType.Point;FloorLamp.color=new Color(1,.74f,.48f);FloorLamp.intensity=.95f;FloorLamp.range=3.6f;FloorLamp.shadows=LightShadows.None;
        }
        // Soft daylight that has bounced off the floor and curtains; no visible source.
        void Fill(string name,Vector3 position,float intensity,float range,Color colour)
        {
            var light=new GameObject(name).AddComponent<Light>();light.transform.SetParent(root,false);light.transform.localPosition=position;
            light.type=LightType.Point;light.intensity=intensity;light.range=range;light.color=colour;light.shadows=LightShadows.None;fills.Add(light);
        }
        // The bake holds this light with real soft shadows, so the stand-ins are only for rooms without one.
        public void SetBakedLight(bool on){foreach(var light in fills)light.enabled=!on;if(FloorLamp)FloorLamp.enabled=!on;}
        void Clock(Material metal)
        {
            // Visible over the client's shoulder, so the student can keep time discreetly.
            var c=new Vector3(1.94f,2.18f,2.925f);var rim=new MeshSketch();rim.At=Matrix4x4.TRS(c,Quaternion.Euler(-90,0,0),Vector3.one);
            rim.Lathe(Vector3.zero,new[]{new Vector2(.155f,0),new Vector2(.165f,.02f),new Vector2(.160f,.036f),new Vector2(.146f,.036f),new Vector2(.146f,.018f)},48);rim.Build("Wall clock",root,metal);
            new MeshSketch().Disc(c+Vector3.back*.02f,Vector3.back,Vector3.up,.148f).Build("Clock face",root,Plain("Clock face",Color.white,.35f,RoomTextures.ClockFace()),false);
            Transform Hand(string name,float length,float width,float depth){var o=new MeshSketch().Box(new Vector3(0,length*.40f,0),new Vector3(width,length,.002f),.0008f).Build(name,root,metal,false);o.transform.localPosition=c+Vector3.back*depth;return o.transform;}
            hourHand=Hand("Hour hand",.082f,.008f,.025f);minuteHand=Hand("Minute hand",.120f,.005f,.028f);
        }
        void Update()
        {
            if(!hourHand||Time.unscaledTime<nextClock)return;nextClock=Time.unscaledTime+1;var now=DateTime.Now;
            // Seen from the front, clockwise is a negative turn about the axis pointing at the wall.
            minuteHand.localRotation=Quaternion.Euler(0,0,-(now.Minute+now.Second/60f)*6);hourHand.localRotation=Quaternion.Euler(0,0,-(now.Hour%12+now.Minute/60f)*30);
        }
        public Material SurfaceFor(Renderer renderer,Material original)=>
            surfaces.TryGetValue(renderer.name,out var own)?own:original&&surfaces.TryGetValue(original.name,out own)?own:null;
        public void SetActive(bool on)
        {
            // Raised out of the line between the two chairs; the cord runs on into the ceiling.
            if(!pendant){pendant=Find("modern_ceiling_lamp_01");if(pendant)pendantHeight=pendant.transform.position.y;}
            if(pendant&&!pendant.isPartOfStaticBatch)pendant.transform.position=new Vector3(pendant.transform.position.x,pendantHeight+(on?.30f:0),pendant.transform.position.z);

            root.gameObject.SetActive(on);foreach(var r in replaced)if(r)r.enabled=!on;
        }
        void OnDestroy(){foreach(var item in owned)if(item)Destroy(item);}
    }
}
