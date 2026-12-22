using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.XR;

namespace PsychologyVR
{
    // Desk objects, the two tracked hands and the desktop mouse. Runs after the arms are posed.
    [DefaultExecutionOrder(60)]
    public sealed class PropInteraction : MonoBehaviour
    {
        public const int PropLayer=9,SolidLayer=10;
        sealed class Hand {public XRNode node;public bool left;public GrabbableProp held,near;public Vector3 offset;public Quaternion turn;public bool closed;}
        readonly List<GrabbableProp> props=new List<GrabbableProp>();readonly Hand[] hands={new Hand{node=XRNode.LeftHand,left=true},new Hand{node=XRNode.RightHand}};
        readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();readonly Collider[] found=new Collider[24];
        SeatedPlayerAvatar avatar;Camera view;GrabbableProp pen,clipboard,mouseProp,mouseNear;Transform paper,penTip;float mouseDistance;Vector3 mouseOffset;bool reading,mouseWriting,wrote;float nextTick;
        public NotePad Notes {get;private set;}
        public IReadOnlyList<GrabbableProp> Props=>props;
        public bool Reading=>reading;
        public Func<bool> Blocked=()=>false;
        public GrabbableProp HeldBy(bool left)=>hands[left?0:1].held;
        public GrabbableProp Find(string name)=>props.FirstOrDefault(p=>p.name==name);
        Material Paint(string name,Color colour,float smooth){var m=PrototypeRoom.Material(name,colour);m.SetFloat("_Smoothness",smooth);owned.Add(m);return m;}
        GrabbableProp Prop(string name,Vector3 position,Quaternion rotation,float mass,float curl)
        {
            var o=new GameObject(name);o.transform.SetParent(transform,false);o.transform.SetPositionAndRotation(position,rotation);var p=o.AddComponent<GrabbableProp>();p.fingerCurl=curl;props.Add(p);return p;
        }
        static BoxCollider BoxFor(GrabbableProp p,Vector3 centre,Vector3 size){var b=p.gameObject.AddComponent<BoxCollider>();b.center=centre;b.size=size;return b;}

        public void Initialize(SeatedPlayerAvatar player,Camera camera,GameObject room)
        {
            avatar=player;view=camera;for(int i=0;i<32;i++)Physics.IgnoreLayerCollision(PropLayer,i,i!=PropLayer&&i!=SolidLayer);
            float desk=.745f;
            if(room)
            {
                foreach(var r in room.GetComponentsInChildren<Renderer>())
                    if(r.name=="Cup body"||r.name=="Torus"||r.name=="Water surface"||r.name=="pencil"||r.name.StartsWith("binder_notebook"))r.enabled=false;
                var table=room.GetComponentsInChildren<Renderer>().FirstOrDefault(r=>r.name=="small_wooden_table_01");if(table)desk=table.bounds.max.y;
            }
            Solids(room);
            var grip=new PhysicsMaterial("Desk objects"){dynamicFriction=.55f,staticFriction=.65f,bounciness=.05f};owned.Add(grip);

            // Mug with a handle and coffee.
            var mug=Prop("Mug",new Vector3(.40f,desk+.001f,-.72f),Quaternion.Euler(0,-35,0),.3f,.52f);
            var s=new MeshSketch();s.Lathe(Vector3.zero,new[]{new Vector2(0,0),new Vector2(.030f,0),new Vector2(.037f,.006f),new Vector2(.040f,.03f),new Vector2(.040f,.088f),new Vector2(.0385f,.092f),new Vector2(.036f,.088f),new Vector2(.036f,.012f),new Vector2(0,.010f)},36);
            var ring=new Vector3[13];for(int i=0;i<13;i++){float a=(-78+i*13)*Mathf.Deg2Rad;ring[i]=new Vector3(.037f+Mathf.Cos(a)*.027f,.048f+Mathf.Sin(a)*.028f,0);}
            for(int i=0;i<12;i++)s.Rod(ring[i],ring[i+1],.0052f,10);
            s.Build("Mug body",mug.transform,Paint("Speckled glaze",new Color(.34f,.45f,.43f),.62f));
            new MeshSketch().Disc(new Vector3(0,.076f,0),Vector3.up,Vector3.forward,.0362f,32).Build("Coffee",mug.transform,Paint("Coffee",new Color(.10f,.055f,.03f),.85f),false);
            BoxFor(mug,new Vector3(0,.046f,0),new Vector3(.076f,.092f,.076f));BoxFor(mug,new Vector3(.053f,.048f,0),new Vector3(.03f,.055f,.012f));

            // Soft ball to squeeze.
            var ball=Prop("Stress ball",new Vector3(.27f,desk+.034f,-.86f),Quaternion.identity,.06f,.45f);
            var round=new Vector2[15];for(int i=0;i<15;i++){float a=(i/14f-.5f)*Mathf.PI;round[i]=new Vector2(Mathf.Max(0,Mathf.Cos(a))*.033f,Mathf.Sin(a)*.033f);}
            new MeshSketch().Lathe(Vector3.zero,round,28).Build("Ball",ball.transform,Paint("Soft foam",new Color(.76f,.45f,.30f),.18f));
            var sphere=ball.gameObject.AddComponent<SphereCollider>();sphere.radius=.033f;var bouncy=new PhysicsMaterial("Soft foam"){bounciness=.45f,dynamicFriction=.6f,staticFriction=.6f};owned.Add(bouncy);

            // A hardback with separate pages and cover.
            var book=Prop("Book",new Vector3(-.36f,desk+.016f,-.83f),Quaternion.Euler(0,14,0),.4f,.5f);
            new MeshSketch().Box(new Vector3(0,.0135f,0),new Vector3(.145f,.003f,.21f),.001f).Box(new Vector3(0,-.0135f,0),new Vector3(.145f,.003f,.21f),.001f).Box(new Vector3(-.0715f,0,0),new Vector3(.004f,.030f,.21f),.0015f).Build("Cover",book.transform,Paint("Book cloth",new Color(.20f,.31f,.36f),.2f));
            new MeshSketch().Box(new Vector3(-.001f,0,0),new Vector3(.137f,.0245f,.202f),.001f).Build("Pages",book.transform,Paint("Book pages",new Color(.88f,.83f,.72f),.05f));
            new MeshSketch().Box(new Vector3(.006f,.0152f,.045f),new Vector3(.075f,.0006f,.045f),.0002f).Build("Title panel",book.transform,Paint("Gold print",new Color(.74f,.60f,.34f),.5f),false);
            BoxFor(book,Vector3.zero,new Vector3(.146f,.031f,.211f));

            // Sand timer: a quiet object with some weight.
            var timer=Prop("Sand timer",new Vector3(-.43f,desk+.0005f,-.60f),Quaternion.identity,.2f,.6f);
            s=new MeshSketch();foreach(float y in new[]{0f,.112f})s.Lathe(new Vector3(0,y,0),new[]{new Vector2(0,0),new Vector2(.034f,0),new Vector2(.036f,.004f),new Vector2(.034f,.010f),new Vector2(0,.010f)},32);
            for(int i=0;i<3;i++){float a=i*Mathf.PI*2/3;var p=new Vector3(Mathf.Cos(a)*.029f,.008f,Mathf.Sin(a)*.029f);s.Rod(p,p+Vector3.up*.107f,.0026f,10);}
            s.Build("Timer frame",timer.transform,Paint("Turned oak",new Color(.52f,.34f,.19f),.4f));
            new MeshSketch().Lathe(Vector3.zero,new[]{new Vector2(0,.010f),new Vector2(.021f,.012f),new Vector2(.021f,.036f),new Vector2(.003f,.060f),new Vector2(.003f,.062f),new Vector2(.021f,.086f),new Vector2(.021f,.110f),new Vector2(0,.112f)},28).Build("Timer glass and sand",timer.transform,Paint("Pale sand",new Color(.87f,.78f,.60f),.75f));
            BoxFor(timer,new Vector3(0,.061f,0),new Vector3(.070f,.122f,.070f));

            // Clipboard with paper. The paper lies in the local x/z plane, top towards +z.
            clipboard=Prop("Clipboard",new Vector3(-.03f,desk+.004f,-.82f),Quaternion.Euler(0,-3,0),.35f,.75f);
            new MeshSketch{UvPerMetre=3}.Box(Vector3.zero,new Vector3(.225f,.0045f,.325f),.002f).Build("Board",clipboard.transform,Paint("Pressed board",new Color(.36f,.23f,.14f),.35f));
            new MeshSketch().Box(new Vector3(0,.0055f,.146f),new Vector3(.105f,.007f,.026f),.003f).Rod(new Vector3(-.045f,.0095f,.155f),new Vector3(.045f,.0095f,.155f),.0045f).Build("Clip",clipboard.transform,Paint("Steel",new Color(.55f,.56f,.57f),.72f));
            var paperMaterial=Paint("Paper",Color.white,.08f);
            paper=new MeshSketch().Picture(new Vector3(0,.0032f,-.008f),Vector3.up,Vector3.forward,NotePad.PaperSize.x,NotePad.PaperSize.y).Build("Paper",clipboard.transform,paperMaterial,false).transform;
            Notes=clipboard.gameObject.AddComponent<NotePad>();Notes.Initialize(paperMaterial);BoxFor(clipboard,new Vector3(0,.002f,0),new Vector3(.225f,.009f,.325f));

            // Pen. Its tip is at the local origin and its body runs along +z.
            pen=Prop("Pen",new Vector3(.135f,desk+.006f,-.88f),Quaternion.Euler(0,6,0),.02f,.72f);
            s=new MeshSketch();s.At=Matrix4x4.Rotate(Quaternion.Euler(90,0,0));s.Lathe(Vector3.zero,new[]{new Vector2(0,0),new Vector2(.0009f,.0008f),new Vector2(.0036f,.014f),new Vector2(.0046f,.022f),new Vector2(.0046f,.132f),new Vector2(.0038f,.138f),new Vector2(0,.138f)},18);
            s.Build("Pen body",pen.transform,Paint("Navy lacquer",new Color(.07f,.11f,.22f),.72f));
            new MeshSketch().Box(new Vector3(0,.0062f,.108f),new Vector3(.003f,.0016f,.044f),.0006f).Build("Pen clip",pen.transform,Paint("Brass",new Color(.70f,.55f,.30f),.7f),false);
            penTip=pen.transform;BoxFor(pen,new Vector3(0,0,.069f),new Vector3(.011f,.011f,.138f));
            pen.snaps=true;// Held like a pen: tip ahead of and below the palm, body leaning back over the hand.
            pen.snapRotation=Quaternion.Euler(-130,0,0);pen.snapPosition=new Vector3(0,-.035f,.055f);

            foreach(var p in props){foreach(var c in p.GetComponents<Collider>())c.sharedMaterial=p==ball?bouncy:grip;p.Initialize(p==mug?.3f:p==ball?.06f:p==pen?.02f:.35f);}
        }
        // Invisible floor, walls and table tops so dropped objects land where they should.
        void Solids(GameObject room)
        {
            var o=new GameObject("Solid surfaces"){layer=SolidLayer};o.transform.SetParent(transform,false);
            void Add(Vector3 c,Vector3 size){var b=o.AddComponent<BoxCollider>();b.center=c;b.size=size;}
            Add(new Vector3(0,-.10f,0),new Vector3(6.4f,.20f,6.4f));Add(new Vector3(0,3,0),new Vector3(6.4f,.2f,6.4f));
            foreach(float s in new[]{-1f,1f}){Add(new Vector3(s*3.03f,1.5f,0),new Vector3(.2f,3.2f,6.4f));Add(new Vector3(0,1.5f,s*3.03f),new Vector3(6.4f,3.2f,.2f));}
            if(!room)return;
            foreach(var r in room.GetComponentsInChildren<Renderer>())
            {
                var b=r.bounds;bool top=r.name=="small_wooden_table_01"||r.name=="side_table_01"||r.name=="modern_coffee_table_01"||r.name=="Window sill"||r.name=="Floating shelf";
                if(top)Add(new Vector3(b.center.x,b.max.y-.02f,b.center.z),new Vector3(b.size.x,.04f,b.size.z));
                else if(r.name=="Tissue box casing"||r.name=="Bookcase")Add(b.center,b.size);
                // Only the seat of the client's chair; the student's own chair must not catch objects.
                else if(r.name=="modern_arm_chair_01"&&b.center.z>0)Add(new Vector3(b.center.x,.22f,b.center.z),new Vector3(b.size.x,.42f,b.size.z));
            }
        }
        void LateUpdate()
        {
            if(!Notes)return;wrote=false;
            if(avatar)foreach(var hand in hands)UpdateHand(hand);
            if(!XRSettings.isDeviceActive&&(!avatar||!avatar.DiagnosticInput))UpdateMouse();
            if(!wrote)Notes.Lift();
            var shoulders=view.transform.position-Vector3.up*.25f;foreach(var p in props)p.CheckLost(shoulders,Time.deltaTime);
        }
        void UpdateHand(Hand hand)
        {
            bool tracked=avatar.HandPose(hand.left,out var palm,out var rotation,out float grip,out float trigger);
            if(!tracked){if(hand.held)Release(hand);SetNear(hand,null);return;}
            if(!hand.held)
            {
                bool wasClosed=hand.closed;hand.closed=grip>(hand.closed?.35f:.6f);
                SetNear(hand,hand.closed?null:Nearest(palm,hand));
                // Closing the hand on something takes it; an already closed fist does not.
                if(hand.closed&&!wasClosed){var target=Nearest(palm,hand);if(target)Take(hand,target,palm,rotation);}
            }
            else if(grip<.35f){hand.closed=false;Release(hand);}
            if(!hand.held)return;
            var position=palm+rotation*hand.offset;var turn=rotation*hand.turn;
            if(hand.held==pen)position=Write(position,turn,trigger>.5f,hand);
            hand.held.Follow(position,turn);
        }
        void SetNear(Hand hand,GrabbableProp prop)
        {
            if(hand.near==prop)return;var old=hand.near;hand.near=prop;if(old&&!hands.Any(h=>h.near==old))old.Highlight(false);
            if(prop){prop.Highlight(true);Tick(hand,.12f,.015f);}
        }
        GrabbableProp Nearest(Vector3 palm,Hand hand)
        {
            int count=Physics.OverlapSphereNonAlloc(palm,.085f,found,1<<PropLayer);GrabbableProp best=null;float distance=9;
            for(int i=0;i<count;i++)
            {
                var p=found[i].GetComponentInParent<GrabbableProp>();if(!p)continue;float d=Vector3.Distance(found[i].ClosestPoint(palm),palm);
                // The pen lies beside the paper; prefer the smaller object when both are in reach.
                if(p==pen)d-=.03f;if(d<distance){distance=d;best=p;}
            }
            return best;
        }
        void Take(Hand hand,GrabbableProp prop,Vector3 palm,Quaternion rotation)
        {
            foreach(var other in hands)if(other.held==prop){other.held=null;avatar.SetHold(other.left,-1);}
            reading=false;SetNear(hand,null);hand.held=prop;prop.Take();
            if(prop.snaps){hand.offset=prop.snapPosition;hand.turn=prop.snapRotation;}
            else{hand.offset=Quaternion.Inverse(rotation)*(prop.transform.position-palm);hand.turn=Quaternion.Inverse(rotation)*prop.transform.rotation;}
            avatar.SetHold(hand.left,prop.fingerCurl);Tick(hand,.35f,.03f);
        }
        void Release(Hand hand){hand.held.Drop();hand.held=null;avatar.SetHold(hand.left,-1);}
        static void Tick(Hand hand,float strength,float seconds){var d=InputDevices.GetDeviceAtXRNode(hand.node);if(d.isValid)d.SendHapticImpulse(0,strength,seconds);}
        Vector2 PaperPoint(Vector3 world,out float height)
        {
            var p=clipboard.transform.InverseTransformPoint(world);height=p.y-.0032f;return new Vector2(p.x/NotePad.PaperSize.x+.5f,(p.z+.008f)/NotePad.PaperSize.y+.5f);
        }
        // Pressing "through" the page still writes: there is no real paper to stop the hand.
        Vector3 Write(Vector3 tip,Quaternion turn,bool erase,Hand hand)
        {
            var uv=PaperPoint(tip,out float height);bool over=uv.x>-.02f&&uv.x<1.02f&&uv.y>-.02f&&uv.y<1.02f;
            if(!over||height>.004f||height<-.07f)return tip;
            wrote=true;
            if(Notes.Touch(uv,erase)&&Time.time>nextTick){nextTick=Time.time+.045f;Tick(hand,erase?.10f:.05f,.01f);}
            return tip-clipboard.transform.up*height;
        }
        void UpdateMouse()
        {
            var mouse=Mouse.current;var keyboard=Keyboard.current;bool blocked=Blocked();
            if(!blocked&&keyboard!=null&&keyboard.nKey.wasPressedThisFrame)SetReading(!reading);
            if(mouse==null)return;
            if(blocked||!mouse.leftButton.isPressed){mouseWriting=false;if(mouseProp){mouseProp.Drop();mouseProp=null;}}
            GrabbableProp near=null;var ray=view.ScreenPointToRay(mouse.position.ReadValue());
            if(!blocked&&!mouseProp&&Physics.Raycast(ray,out var hit,3,1<<PropLayer))
            {
                near=hit.collider.GetComponentInParent<GrabbableProp>();
                if(near==clipboard)
                {
                    near=null;var uv=PaperPoint(hit.point,out _);
                    if(mouse.leftButton.wasPressedThisFrame)mouseWriting=true;
                    if(mouseWriting&&mouse.leftButton.isPressed){wrote=true;Notes.Touch(uv,keyboard!=null&&keyboard.leftShiftKey.isPressed);}
                }
                else if(mouse.leftButton.wasPressedThisFrame)
                {mouseProp=near;near.Take();mouseDistance=Vector3.Dot(near.transform.position-ray.origin,ray.direction);mouseOffset=near.transform.position-ray.GetPoint(mouseDistance);near=null;}
            }
            if(near!=mouseNear){if(mouseNear)mouseNear.Highlight(false);mouseNear=near;if(near)near.Highlight(true);}
            if(mouseProp)
            {
                mouseDistance=Mathf.Clamp(mouseDistance+mouse.scroll.ReadValue().y*.03f,.3f,1.6f);var p=ray.GetPoint(mouseDistance)+mouseOffset;
                // Keep the object above the desk while the mouse moves it.
                p.y=Mathf.Max(p.y,Mathf.Abs(p.x)<.7f&&p.z>-1.02f&&p.z<-.34f?mouseProp.Home.y+.003f:.05f);mouseProp.Follow(p,mouseProp.transform.rotation);
            }
            if(reading&&!clipboard.Held)reading=false;
            if(reading)clipboard.Follow(view.transform.position+view.transform.forward*.40f-view.transform.up*.015f,view.transform.rotation*Quaternion.Euler(-90,0,0));
        }
        // Desktop: bring the clipboard close enough to write on.
        public void SetReading(bool on)
        {
            if(on==reading)return;reading=on;if(on)clipboard.Take();else clipboard.ReturnHome();
        }
        void OnDestroy(){foreach(var item in owned)if(item)Destroy(item);}
    }
}
