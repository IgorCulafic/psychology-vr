using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace PsychologyVR
{
    // How somebody carries themselves on the way in or out. Speed in m/s, step in metres, angles in degrees.
    public struct WalkStyle
    {
        public float speed,step,swing,lean,head,curl,sit;public bool slam,storming;
        public static WalkStyle For(string emotion,bool leaving)
        {
            var s=new WalkStyle{speed=1.06f,step=.61f,swing=1,lean=2,head=0,curl=14,sit=1.55f};
            switch(emotion)
            {
                case "sad":case "despondent":case "numb":case "crying":case "ashamed":case "guilty":
                    s.speed=.80f;s.step=.52f;s.swing=.55f;s.lean=6;s.head=12;s.sit=1.85f;break;
                case "anxious":case "afraid":case "panicked":
                    s.speed=.92f;s.step=.52f;s.swing=.60f;s.lean=4;s.head=6;s.curl=26;s.sit=1.6f;break;
            }
            if(!leaving)return s;
            if(emotion=="afraid"||emotion=="panicked"||emotion=="anxious"||emotion=="crying")
            {s.speed=1.42f;s.step=.62f;s.swing=.7f;s.lean=7;s.head=9;s.curl=30;s.sit=.95f;return s;}
            // Ending the session is a protest: quick to their feet, long hard steps, fists half closed.
            return new WalkStyle{speed=1.46f,step=.64f,swing=1.3f,lean=7,head=3,curl=40,sit=.90f,slam=emotion=="angry"||emotion=="frustrated"||emotion=="disgusted",storming=true};
        }
    }

    // Walking, turning, sitting down and standing up. Feet are planted one after the other
    // and stay where they land; the legs, hips, back and arms follow from that.
    // It is layered over the seated pose by MetaHumanJointRig and does nothing while the client sits.
    public sealed class ClientWalk
    {
        public enum Phase {Seated,Entering,Sitting,Rising,Leaving,Away}
        struct Leg {public Transform thigh,calf,foot,ball;public float upper,lower;public Vector3 ankle,ballPoint,heelPoint,hinge;public Quaternion footRest,ballRest;}
        struct Arm {public Transform upper,lower,hand;public Quaternion upperRest;public Vector3 upperDirection;}
        struct Finger {public int bone;public Vector3 axis;public float share;}
        struct Key {public float time;public Vector3 position;public float yaw;}
        struct Step {public int side;public float lift,land,length;public Vector3 from,to;public float yawFrom,yawTo;}
        struct Stop {public Vector3 position;public float yaw,hold;}

        readonly Transform root;readonly Transform[] bones;readonly Vector3[] standP,seatP;readonly Quaternion[] standQ,seatQ;
        readonly bool[] free;                      // bones blended by angle; the pelvis and legs are solved
        readonly Transform pelvis,neck,head;readonly Transform[] spine;readonly Leg[] legs=new Leg[2];readonly Arm[] arms=new Arm[2];readonly List<Finger> fingers=new List<Finger>();
        readonly Vector3 pelvisRest;readonly Quaternion pelvisRestQ;
        readonly List<Key> keys=new List<Key>();readonly List<Step> steps=new List<Step>();readonly List<KeyValuePair<float,Action>> events=new List<KeyValuePair<float,Action>>();
        Vector3 seatPosition;Quaternion seatRotation;Vector3 stand;float standYaw;readonly Vector3[] seatAnkles=new Vector3[2];
        float clock,duration,height,effort,seat=1,reachFrom,reachTo,stepTime;int landed;Func<Vector3> reachPoint;WalkStyle style;
        public Phase State {get;private set;}=Phase.Seated;
        public bool Active=>State!=Phase.Seated&&State!=Phase.Away;
        public bool Travelling=>State==Phase.Entering||State==Phase.Leaving;
        public float SeatWeight=>seat;
        public WalkStyle Style=>style;
        // Measured by the built-in check: how far a planted foot slid, and how far a leg was out of reach.
        public float WorstSlide {get;private set;}
        public float WorstReach {get;private set;}
        public Func<Vector3,float> FloorHeight=_=>0;
        public Action<Vector3,float> Footstep;
        public Action Arrived,Left;

        // Call while the exported standing pose is still in place.
        public static ClientWalk Create(Transform root,GameObject body,Dictionary<string,Transform> named)
        {
            foreach(string n in new[]{"pelvis","spine_01","spine_03","spine_05","neck_01","head"})if(!named.ContainsKey(n))return null;
            foreach(string s in new[]{"l","r"})foreach(string n in new[]{"thigh_","calf_","foot_","ball_","upperarm_","lowerarm_","hand_","index_01_","middle_01_","pinky_01_"})if(!named.ContainsKey(n+s))return null;
            return new ClientWalk(root,body,named);
        }
        ClientWalk(Transform root,GameObject body,Dictionary<string,Transform> named)
        {
            this.root=root;bones=body.GetComponentsInChildren<Transform>().Where(t=>t!=body.transform&&!t.GetComponent<Renderer>()).ToArray();
            standP=bones.Select(b=>b.localPosition).ToArray();standQ=bones.Select(b=>b.localRotation).ToArray();seatP=new Vector3[bones.Length];seatQ=new Quaternion[bones.Length];
            pelvis=named["pelvis"];neck=named["neck_01"];head=named["head"];spine=new[]{"spine_01","spine_02","spine_03","spine_04","spine_05"}.Where(named.ContainsKey).Select(n=>named[n]).ToArray();
            Vector3 Local(Transform t)=>root.InverseTransformPoint(t.position);Quaternion LocalQ(Transform t)=>Quaternion.Inverse(root.rotation)*t.rotation;
            pelvisRest=Local(pelvis);pelvisRestQ=LocalQ(pelvis);
            var solved=new HashSet<Transform>{pelvis};
            for(int i=0;i<2;i++)
            {
                // Index 0 is the client's left, 1 the right.
                string s=i==0?"l":"r";var leg=new Leg{thigh=named["thigh_"+s],calf=named["calf_"+s],foot=named["foot_"+s],ball=named["ball_"+s]};
                leg.upper=Vector3.Distance(leg.thigh.position,leg.calf.position);leg.lower=Vector3.Distance(leg.calf.position,leg.foot.position);
                leg.ankle=Local(leg.foot);var ball=Local(leg.ball);leg.ballPoint=new Vector3(ball.x,0,ball.z);var along=(new Vector3(ball.x-leg.ankle.x,0,ball.z-leg.ankle.z)).normalized;
                leg.heelPoint=new Vector3(leg.ankle.x,0,leg.ankle.z)-along*.055f;leg.footRest=LocalQ(leg.foot);leg.ballRest=LocalQ(leg.ball);
                leg.hinge=leg.thigh.InverseTransformDirection(root.right);legs[i]=leg;
                foreach(var t in new[]{leg.thigh,leg.calf,leg.foot,leg.ball})solved.Add(t);
                var arm=new Arm{upper=named["upperarm_"+s],lower=named["lowerarm_"+s],hand=named["hand_"+s]};arm.upperRest=LocalQ(arm.upper);
                arm.upperDirection=root.InverseTransformDirection(arm.lower.position-arm.upper.position).normalized;arms[i]=arm;
                var palm=Vector3.Cross(named["index_01_"+s].position-arm.hand.position,named["pinky_01_"+s].position-arm.hand.position).normalized;if(i==1)palm=-palm;
                foreach(string finger in new[]{"index","middle","ring","pinky"})for(int j=1;j<=3;j++)
                {
                    if(!named.TryGetValue(finger+"_0"+j+"_"+s,out var joint))continue;
                    var tip=j<3&&named.TryGetValue(finger+"_0"+(j+1)+"_"+s,out var next)?next.position-joint.position:joint.position-joint.parent.position;
                    fingers.Add(new Finger{bone=Array.IndexOf(bones,joint),axis=joint.InverseTransformDirection(Vector3.Cross(tip.normalized,palm).normalized),share=j==2?1.25f:1});
                }
            }
            free=bones.Select(b=>!solved.Contains(b)).ToArray();
        }

        static float Smooth(float t){t=Mathf.Clamp01(t);return t*t*(3-2*t);}
        static Quaternion Heading(float yaw)=>Quaternion.Euler(0,yaw,0);
        static float Bearing(Vector3 d)=>Mathf.Atan2(d.x,d.z)*Mathf.Rad2Deg;
        static Vector3 Flat(Vector3 v)=>new Vector3(v.x,0,v.z);

        // The seated pose must be showing: the client will sit back down onto exactly these feet.
        void ReadSeat(Vector3 position,Quaternion rotation)
        {
            seatPosition=position;seatRotation=rotation;var away=position-root.position;
            for(int i=0;i<2;i++)seatAnkles[i]=Flat(legs[i].foot.position+away);
            standYaw=rotation.eulerAngles.y;
            float ankle=(legs[0].ankle.z+legs[1].ankle.z)/2;
            stand=(seatAnkles[0]+seatAnkles[1])/2-Heading(standYaw)*new Vector3((legs[0].ankle.x+legs[1].ankle.x)/2,0,ankle);
        }
        // Positions along a rounded line through the given floor points.
        static List<Vector3> Line(params Vector3[] points)
        {
            var line=new List<Vector3>();
            for(int i=0;i<points.Length-1;i++)
            {
                Vector3 a=points[Mathf.Max(0,i-1)],b=points[i],c=points[i+1],d=points[Mathf.Min(points.Length-1,i+2)];
                for(int k=0;k<24;k++){float t=k/24f;line.Add(.5f*(2*b+(c-a)*t+(2*a-5*b+4*c-d)*t*t+(3*b-a-3*c+d)*t*t*t));}
            }
            line.Add(points[points.Length-1]);return line;
        }
        void Along(List<Stop> stops,List<Vector3> line,float step,bool includeLast)
        {
            float total=0;for(int i=1;i<line.Count;i++)total+=Vector3.Distance(line[i-1],line[i]);
            int count=Mathf.Max(1,Mathf.RoundToInt(total/step));float each=total/count,travelled=0,next=each;
            for(int i=1;i<line.Count&&stops!=null;i++)
            {
                float piece=Vector3.Distance(line[i-1],line[i]);
                while(piece>1e-5f&&next<=travelled+piece+1e-4f&&next<=total+1e-3f)
                {
                    if(next>total-each*.5f&&!includeLast)return;
                    // Face along the coming half step rather than the exact tangent.
                    var at=Vector3.Lerp(line[i-1],line[i],(next-travelled)/piece);var ahead=line[Mathf.Min(line.Count-1,i+4)]-line[Mathf.Max(0,i-5)];
                    stops.Add(new Stop{position=at,yaw=Bearing(ahead)});next+=each;
                }
                travelled+=piece;
            }
        }
        void Turn(List<Stop> stops,Vector3 at,float yaw,float largest)
        {
            var last=stops[stops.Count-1];float delta=Mathf.DeltaAngle(last.yaw,yaw);int count=Mathf.Max(1,Mathf.CeilToInt(Mathf.Abs(delta)/largest));
            for(int i=1;i<=count;i++)stops.Add(new Stop{position=Vector3.Lerp(last.position,at,(float)i/count),yaw=last.yaw+delta*i/count});
        }
        // Turns a list of body positions into timed footsteps and a smooth path for the body.
        void Plan(List<Stop> stops,int firstSide,Vector3[] startFeet,float startYaw,Vector3[] endFeet)
        {
            keys.Clear();steps.Clear();events.Clear();landed=0;stepTime=style.step/style.speed;
            Vector3 Print(Stop s,int side){var a=legs[side].ankle;return Flat(s.position)+Heading(s.yaw)*new Vector3(a.x*.72f,0,a.z);}
            var feet=new Vector3[2];var yaws=new[]{startYaw,startYaw};for(int i=0;i<2;i++)feet[i]=startFeet!=null?startFeet[i]:Print(stops[0],i);
            float time=stops[0].hold;keys.Add(new Key{time=0,position=stops[0].position,yaw=stops[0].yaw});
            if(time>0)keys.Add(new Key{time=time,position=stops[0].position,yaw=stops[0].yaw});
            int side=firstSide;
            for(int k=1;k<stops.Count;k++)
            {
                var stop=stops[k];var to=Print(stop,side);if(endFeet!=null&&k>=stops.Count-2)to=endFeet[side];
                float distance=Vector3.Distance(feet[side],to);
                // Short steps, such as turning on the spot, take a little less time.
                float length=stepTime*Mathf.Lerp(.78f,1,Mathf.Clamp01(distance/(style.step*1.2f)));
                steps.Add(new Step{side=side,from=feet[side],to=to,yawFrom=yaws[side],yawTo=stop.yaw,lift=time+length*.22f,land=time+length,length=distance});
                feet[side]=to;yaws[side]=stop.yaw;time+=length;
                var before=stops[k-1];keys.Add(new Key{time=time,position=(before.position+stop.position)/2,yaw=Mathf.LerpAngle(before.yaw,stop.yaw,.5f)});
                if(stop.hold>0){time+=stop.hold;keys.Add(new Key{time=time,position=keys[keys.Count-1].position,yaw=keys[keys.Count-1].yaw});}
                side=1-side;
            }
            duration=time;
            for(int i=1;i<keys.Count;i++){var k=keys[i];k.yaw=keys[i-1].yaw+Mathf.DeltaAngle(keys[i-1].yaw,k.yaw);keys[i]=k;}
        }
        void At(float time,Action action){events.Add(new KeyValuePair<float,Action>(Mathf.Clamp(time,0,duration),action));events.Sort((a,b)=>a.Key.CompareTo(b.Key));}
        float WhenBody(Func<Vector3,bool> test,float after=0){for(float t=after;t<duration;t+=.02f)if(test(Body(t).position))return t;return duration;}

        // From the hallway to the chair. The door may be null, for a room without one.
        public void Enter(RoomDoor door,WalkStyle how,Vector3 chair,Quaternion facing)
        {
            style=how;ReadSeat(chair,facing);
            var stops=new List<Stop>{new Stop{position=new Vector3(-3.62f,0,-1.70f),yaw=90,hold=door?.70f:.1f}};
            Along(stops,Line(stops[0].position,new Vector3(-2.75f,0,-1.68f),new Vector3(-1.85f,0,-1.25f),new Vector3(-1.10f,0,-.42f),stand+new Vector3(-.34f,0,-.10f)),style.step,true);
            int turning=stops.Count;Turn(stops,stand,standYaw,48);stops.Add(stops[stops.Count-1]);
            // Start on the foot that lets the right foot open the turn into the chair.
            Plan(stops,turning%2,null,90,seatAnkles);
            if(door)
            {
                At(.12f,()=>door.Open(.85f));Reach(()=>door.HandleOutside,0,1.25f);
                At(WhenBody(p=>Vector3.Distance(Flat(p),new Vector3(-2.82f,0,-2.14f))>1.45f&&p.x>-2.3f),()=>door.Close(1.15f,false));
            }
            Begin(Phase.Entering);
        }
        // Stand up, cross the room, pull the door open and go.
        public void Leave(RoomDoor door,WalkStyle how)
        {
            style=how;ReadSeat(root.position,root.rotation);
            // The latch side, clear of the door as it swings inwards.
            var latch=new Vector3(-2.18f,0,-1.10f);
            var stops=new List<Stop>{new Stop{position=stand,yaw=standYaw}};
            Along(stops,Line(stand,new Vector3(-.66f,0,.08f),new Vector3(-1.34f,0,-.48f),latch),style.step,true);
            var reached=stops[stops.Count-1];reached.yaw=256;stops[stops.Count-1]=reached;int pause=stops.Count;
            stops.Add(new Stop{position=latch,yaw=256,hold=.34f});
            Along(stops,Line(latch,new Vector3(-2.55f,0,-1.45f),new Vector3(-3.05f,0,-1.70f),new Vector3(-3.85f,0,-1.74f)),style.step,true);
            stops.Add(stops[stops.Count-1]);
            Plan(stops,1,seatAnkles,standYaw,null);
            float grab=steps[pause-1].land;
            if(door)
            {
                Reach(()=>door.HandleInside,grab-.42f,grab+.62f);At(grab-.04f,()=>door.Open(.55f));
                float through=WhenBody(p=>p.x<-3.20f,grab);At(through,()=>door.Close(style.slam?.30f:.75f,style.slam));
                duration=Mathf.Max(duration,through+(style.slam?.45f:.9f));
            }
            Begin(Phase.Rising);
        }
        void Reach(Func<Vector3> point,float from,float to){reachPoint=point;reachFrom=from;reachTo=to;}
        void Begin(Phase phase)
        {
            State=phase;clock=0;effort=0;height=0;seat=phase==Phase.Rising?1:0;WorstSlide=WorstReach=0;
            if(phase==Phase.Entering){var b=Body(0);root.SetPositionAndRotation(b.position,Heading(b.yaw));}
        }
        // Back in the chair at once, for a new character, a reset or a diagnostic.
        public void Cancel()
        {
            if(State!=Phase.Seated&&seatRotation!=default)root.SetPositionAndRotation(seatPosition,seatRotation);
            State=Phase.Seated;seat=1;events.Clear();reachPoint=null;
        }

        Key Body(float time)
        {
            int i=0;while(i<keys.Count-2&&keys[i+1].time<=time)i++;
            var a=keys[i];if(keys.Count<2)return a;var b=keys[i+1];float span=Mathf.Max(1e-4f,b.time-a.time),t=Mathf.Clamp01((time-a.time)/span);
            Vector4 Pack(Key k)=>new Vector4(k.position.x,k.position.z,k.yaw*.01f,0);
            Vector4 Slope(int k)
            {
                if(k<=0||k>=keys.Count-1)return Vector4.zero;Vector4 back=Pack(keys[k])-Pack(keys[k-1]),on=Pack(keys[k+1])-Pack(keys[k]);
                if(back.sqrMagnitude<1e-6f||on.sqrMagnitude<1e-6f)return Vector4.zero;return (back+on)/(keys[k+1].time-keys[k-1].time);
            }
            float t2=t*t,t3=t2*t;var v=Pack(a)*(2*t3-3*t2+1)+Slope(i)*span*(t3-2*t2+t)+Pack(b)*(3*t2-2*t3)+Slope(i+1)*span*(t3-t2);
            return new Key{time=time,position=new Vector3(v.x,0,v.y),yaw=v.z*100};
        }
        // Where one foot is: on the floor, or in the air between two footprints.
        void Foot(int side,float time,out Vector3 print,out float yaw,out float tilt,out float lift,out bool planted)
        {
            int current=-1,next=-1;
            for(int i=0;i<steps.Count;i++){if(steps[i].side!=side)continue;if(steps[i].lift<=time)current=i;else{next=i;break;}}
            if(current<0){int first=steps.FindIndex(s=>s.side==side);print=steps[first].from;yaw=steps[first].yawFrom;}
            else{print=steps[current].to;yaw=steps[current].yawTo;}
            tilt=lift=0;planted=true;
            float Size(int i)=>Mathf.Clamp01(steps[i].length/(2*style.step));
            if(current>=0&&time<steps[current].land)
            {
                var s=steps[current];float u=(time-s.lift)/(s.land-s.lift),size=Size(current);planted=false;
                print=Vector3.Lerp(s.from,s.to,Smooth(u));yaw=Mathf.LerpAngle(s.yawFrom,s.yawTo,Smooth(u));
                tilt=Mathf.Lerp(46,-17,Smooth(u/.82f))*size;lift=Mathf.Sin(Mathf.PI*u)*(.030f+.022f*size);return;
            }
            if(current>=0){float since=(time-steps[current].land)/(stepTime*.24f);if(since<1)tilt=-17*Size(current)*(1-Smooth(since));}
            if(next>=0){float before=1-(steps[next].lift-time)/(stepTime*.46f);if(before>0)tilt=46*Size(next)*before*before*(1.6f-.6f*before);}
        }
        // Two-bone reach. "bend" is the side the middle joint moves towards.
        static float Bend(Transform a,Transform b,Transform c,float upper,float lower,Vector3 target,Vector3 bend)
        {
            Vector3 start=a.position,line=target-start;float wanted=line.magnitude,distance=Mathf.Clamp(wanted,Mathf.Abs(upper-lower)+.001f,(upper+lower)*.9995f);
            var direction=line/Mathf.Max(1e-5f,wanted);float along=(upper*upper-lower*lower+distance*distance)/(2*distance);
            var side=Vector3.ProjectOnPlane(bend,direction).normalized;var middle=start+direction*along+side*Mathf.Sqrt(Mathf.Max(0,upper*upper-along*along));
            a.rotation=Quaternion.FromToRotation(b.position-start,middle-start)*a.rotation;
            b.rotation=Quaternion.FromToRotation(c.position-b.position,start+direction*distance-b.position)*b.rotation;
            return wanted-distance;
        }

        // Called every frame after the seated pose and gestures have been written to the body.
        public void Apply(float dt)
        {
            if(!Active)return;
            // Standing in front of the chair: from here the pose is anchored to the seat.
            if(State==Phase.Entering&&clock>=duration){State=Phase.Sitting;clock=0;root.SetPositionAndRotation(seatPosition,seatRotation);}
            else if(State==Phase.Rising&&clock>=style.sit){State=Phase.Leaving;clock=0;effort=0;}
            clock+=dt;
            for(int i=0;i<bones.Length;i++){seatP[i]=bones[i].localPosition;seatQ[i]=bones[i].localRotation;}
            Vector3 seatPelvis=pelvis.position,seatKneeL=legs[0].calf.position-(legs[0].thigh.position+legs[0].foot.position)/2,seatKneeR=legs[1].calf.position-(legs[1].thigh.position+legs[1].foot.position)/2;
            Quaternion seatPelvisQ=pelvis.rotation;var seatFoot=new[]{legs[0].foot.position,legs[1].foot.position};var seatFootQ=new[]{legs[0].foot.rotation,legs[1].foot.rotation};var seatBallQ=new[]{legs[0].ball.rotation,legs[1].ball.rotation};

            float time,progress=0;Key body;
            if(State==Phase.Sitting||State==Phase.Rising)
            {
                progress=Mathf.Clamp01(clock/style.sit);seat=State==Phase.Sitting?progress:1-progress;
                time=State==Phase.Sitting?duration:0;body=new Key{position=stand,yaw=standYaw};
            }
            else
            {
                time=Mathf.Min(clock,duration);body=Body(time);seat=0;root.SetPositionAndRotation(body.position,Heading(body.yaw));
                while(events.Count>0&&events[0].Key<=clock){var action=events[0].Value;events.RemoveAt(0);action();}
                while(landed<steps.Count&&steps[landed].land<=clock){Footstep?.Invoke(steps[landed].to,Mathf.Lerp(.35f,1,steps[landed].length/(2*style.step))*(style.storming?1.5f:1));landed++;}
            }
            float w=Smooth(seat);
            float pace=Travelling?Vector3.Distance(Body(Mathf.Min(duration,time+.06f)).position,Body(Mathf.Max(0,time-.06f)).position)/.12f/style.speed:0;
            effort=Mathf.Lerp(effort,Smooth(pace),1-Mathf.Exp(-dt*9));

            // Phase of the walk: whole numbers are the moments a foot lands.
            float cycle=0;int lead=0;
            if(steps.Count>0)
            {
                int k=steps.FindIndex(s=>time<s.land);if(k<0)k=steps.Count-1;float begin=k==0?steps[0].lift-(steps[0].land-steps[0].lift)*.28f:steps[k-1].land;
                cycle=k+Mathf.Clamp01((time-begin)/Mathf.Max(.01f,steps[k].land-begin));lead=steps[0].side==0?-1:1;
            }
            float swing=lead*Mathf.Cos(Mathf.PI*cycle)*effort,sway=-lead*Mathf.Sin(Mathf.PI*cycle)*effort;
            var heading=Heading(body.yaw);Vector3 right=heading*Vector3.right,forward=heading*Vector3.forward;

            for(int i=0;i<bones.Length;i++){bones[i].localPosition=standP[i];bones[i].localRotation=standQ[i];}
            // Hips turn with the leading leg, drop slightly on the swinging side and drift over the standing foot.
            pelvis.rotation=heading*Quaternion.Euler(style.lean*.4f*Mathf.Max(.35f,effort),swing*4.5f,sway*2.2f)*pelvisRestQ;
            var hips=body.position+heading*new Vector3(pelvisRest.x+sway*.020f,0,pelvisRest.z+.012f*effort);
            var prints=new Vector3[2];var onFloor=new bool[2];var footQ=new Quaternion[2];var ankles=new Vector3[2];var ballQ=new Quaternion[2];float limit=pelvisRest.y*.992f+FloorHeight(body.position);
            for(int i=0;i<2;i++)
            {
                Foot(i,time,out var print,out float yaw,out float tilt,out float lift,out bool planted);
                var leg=legs[i];var turned=Heading(yaw);var pitch=Quaternion.AngleAxis(tilt,Vector3.right);var pivot=(tilt>0?leg.ballPoint:leg.heelPoint)-new Vector3(leg.ankle.x,0,leg.ankle.z);
                print.y=FloorHeight(print);prints[i]=print;onFloor[i]=planted;
                ankles[i]=print+Vector3.up*lift+turned*(pivot+pitch*(new Vector3(0,leg.ankle.y,0)-pivot));footQ[i]=turned*pitch*leg.footRest;
                // Toes stay flat while the heel comes up.
                ballQ[i]=turned*Quaternion.AngleAxis(tilt>0?tilt*.25f:tilt,Vector3.right)*leg.ballRest;
                if(!planted)continue;
                pelvis.position=hips;var joint=leg.thigh.position-hips;var level=Flat(hips+joint-ankles[i]);float reach=(leg.upper+leg.lower)*.992f;
                limit=Mathf.Min(limit,ankles[i].y+Mathf.Sqrt(Mathf.Max(.2f,reach*reach-level.sqrMagnitude))-joint.y);
            }
            height=height<=0?limit:Mathf.Lerp(height,limit,1-Mathf.Exp(-Mathf.Max(dt,1e-4f)*30));hips.y=height;

            // The back counters the hips so that the chest and shoulders stay over the path.
            float share=1f/spine.Length;
            foreach(var bone in spine)bone.rotation=heading*Quaternion.Euler(style.lean*.6f*share*(.4f+.6f*effort),-swing*10.5f*share,-sway*2.6f*share)*Quaternion.Inverse(heading)*bone.rotation;
            foreach(var bone in new[]{neck,head})bone.rotation=heading*Quaternion.Euler((style.head-style.lean*.5f)*.5f,swing*3f,0)*Quaternion.Inverse(heading)*bone.rotation;
            pelvis.position=hips;
            for(int i=0;i<2;i++)
            {
                int side=i==0?-1:1;var arm=arms[i];float ahead=side*swing;
                float angle=(ahead>0?19:23)*ahead*style.swing+(style.storming?2:0),elbow=(style.storming?26:15)+Mathf.Max(0,ahead)*14*style.swing+(style.curl>20?6:0);
                var down=heading*(Quaternion.AngleAxis(-angle,Vector3.right)*Quaternion.AngleAxis(side*9,Vector3.forward)*Vector3.down);
                arm.upper.rotation=Quaternion.FromToRotation(heading*arm.upperDirection,down)*heading*arm.upperRest;
                var fore=heading*(Quaternion.AngleAxis(-angle-elbow,Vector3.right)*Quaternion.AngleAxis(side*4,Vector3.forward)*Vector3.down);
                arm.lower.rotation=Quaternion.FromToRotation(arm.hand.position-arm.lower.position,fore)*arm.lower.rotation;
            }
            float reaching=reachPoint!=null&&Travelling?Mathf.Min(Smooth((time-reachFrom)/.34f),Smooth((reachTo-time)/.34f)):0;
            if(reaching>.001f)
            {
                // The door handle is on the client's left both ways.
                var arm=arms[0];var target=reachPoint();float upper=Vector3.Distance(arm.upper.position,arm.lower.position),lower=Vector3.Distance(arm.lower.position,arm.hand.position);
                Quaternion upperQ=arm.upper.rotation,lowerQ=arm.lower.rotation;var from=arm.upper.position;
                // The wrist stops short of the handle; the fingers close around it.
                target-=(target-from).normalized*.085f;Bend(arm.upper,arm.lower,arm.hand,upper,lower,target,Vector3.down-right*.45f);
                var reachedUpper=arm.upper.rotation;var reachedLower=arm.lower.rotation;arm.upper.rotation=Quaternion.Slerp(upperQ,reachedUpper,reaching);arm.lower.rotation=Quaternion.Slerp(lowerQ,reachedLower,reaching);
            }
            foreach(var finger in fingers)if(finger.bone>=0)bones[finger.bone].localRotation*=Quaternion.AngleAxis(style.curl*finger.share,finger.axis);

            var pelvisQ=pelvis.rotation;float bow=0;
            if(w>0)
            {
                for(int i=0;i<bones.Length;i++)if(free[i])
                {bones[i].localPosition=Vector3.Lerp(bones[i].localPosition,seatP[i],w);bones[i].localRotation=Quaternion.Slerp(bones[i].localRotation,seatQ[i],w);}
                // Hips go back before they go down, and the chest comes forward to balance.
                float back=Smooth(Mathf.Clamp01(seat*1.18f)),fall=Smooth(Mathf.Clamp01((seat-.06f)/.94f));
                hips=new Vector3(Mathf.Lerp(hips.x,seatPelvis.x,back),Mathf.Lerp(hips.y,seatPelvis.y,fall),Mathf.Lerp(hips.z,seatPelvis.z,back));
                bow=Mathf.Pow(Mathf.Max(0,Mathf.Sin(Mathf.PI*Mathf.Pow(seat,.92f))),1.35f)*(State==Phase.Rising?36:32);
                pelvisQ=heading*Quaternion.AngleAxis(bow,Vector3.right)*Quaternion.Inverse(heading)*Quaternion.Slerp(pelvisQ,seatPelvisQ,w);
                pelvis.SetPositionAndRotation(hips,pelvisQ);
                foreach(var bone in new[]{neck,head})bone.rotation=heading*Quaternion.AngleAxis(-bow*.30f,Vector3.right)*Quaternion.Inverse(heading)*bone.rotation;
            }
            for(int i=0;i<2;i++)
            {
                var leg=legs[i];int thigh=Array.IndexOf(bones,leg.thigh),calf=Array.IndexOf(bones,leg.calf),foot=Array.IndexOf(bones,leg.foot),ball=Array.IndexOf(bones,leg.ball);
                foreach(int b in new[]{thigh,calf,foot,ball}){bones[b].localPosition=Vector3.Lerp(standP[b],seatP[b],w);bones[b].localRotation=Quaternion.Slerp(standQ[b],seatQ[b],w);}
                var target=Vector3.Lerp(ankles[i],seatFoot[i],w);var rotation=Quaternion.Slerp(footQ[i],seatFootQ[i],w);
                // Knees point where the foot points, shared with the hips during a turn.
                var toe=Flat(footQ[i]*Quaternion.Inverse(leg.footRest)*Vector3.forward).normalized;var knee=Vector3.Slerp((toe+forward*.7f).normalized,(i==0?seatKneeL:seatKneeR).normalized,w);
                Bend(leg.thigh,leg.calf,leg.foot,leg.upper,leg.lower,target,knee);
                var line=(leg.calf.position-leg.thigh.position).normalized;var hinge=Vector3.Cross(knee,line);
                if(hinge.sqrMagnitude>1e-6f&&w<1)
                {
                    float roll=Vector3.SignedAngle(Vector3.ProjectOnPlane(leg.thigh.rotation*leg.hinge,line),Vector3.ProjectOnPlane(hinge,line),line);
                    leg.thigh.rotation=Quaternion.AngleAxis(roll*(1-w),line)*leg.thigh.rotation;
                }
                float miss=Bend(leg.thigh,leg.calf,leg.foot,leg.upper,leg.lower,target,knee);if(onFloor[i])WorstReach=Mathf.Max(WorstReach,miss);
                leg.foot.rotation=rotation;leg.ball.rotation=Quaternion.Slerp(ballQ[i],seatBallQ[i],w);
            }
            Advance();
        }
        void Advance()
        {
            if(State==Phase.Sitting&&clock>=style.sit){State=Phase.Seated;seat=1;reachPoint=null;Arrived?.Invoke();}
            else if(State==Phase.Leaving&&clock>=duration){State=Phase.Away;reachPoint=null;Left?.Invoke();}
        }
        // For the built-in check: ankle position and whether that foot should be still.
        internal Transform Ankle(int side)=>legs[side].foot;
        internal Transform Knee(int side)=>legs[side].calf;
        internal Transform Hip(int side)=>legs[side].thigh;
        internal Transform Pelvis=>pelvis;
        internal bool FootFlat(int side){if(!Travelling)return false;Foot(side,Mathf.Min(clock,duration),out _,out _,out float tilt,out float lift,out bool planted);return planted&&Mathf.Abs(tilt)<.01f;}
        internal void RecordSlide(float metres)=>WorstSlide=Mathf.Max(WorstSlide,metres);
    }
}
