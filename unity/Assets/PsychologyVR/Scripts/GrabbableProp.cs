using UnityEngine;

namespace PsychologyVR
{
    // Something on the desk that can be picked up, moved, dropped or thrown.
    public sealed class GrabbableProp : MonoBehaviour
    {
        public float fingerCurl=.6f;       // how far the fingers close around it
        public bool snaps;                 // tools take a fixed place in the hand
        public Vector3 snapPosition;
        public Quaternion snapRotation=Quaternion.identity;
        public Rigidbody Body {get;private set;}
        public bool Held {get;private set;}
        public Vector3 Home {get;private set;}
        Quaternion homeRotation;Renderer[] renderers;MaterialPropertyBlock block;bool lit;float lost;
        const int Samples=6;readonly Vector3[] positions=new Vector3[Samples];readonly float[] times=new float[Samples];int sample;
        Quaternion lastRotation;Vector3 spin;
        public void Initialize(float mass)
        {
            Body=gameObject.AddComponent<Rigidbody>();Body.mass=mass;Body.interpolation=RigidbodyInterpolation.Interpolate;
            Body.collisionDetectionMode=CollisionDetectionMode.ContinuousDynamic;Body.angularDamping=.6f;Body.sleepThreshold=.01f;Body.maxDepenetrationVelocity=.6f;
            Home=transform.position;homeRotation=transform.rotation;renderers=GetComponentsInChildren<Renderer>();block=new MaterialPropertyBlock();
            foreach(var t in GetComponentsInChildren<Transform>())t.gameObject.layer=PropInteraction.PropLayer;
        }
        public void Highlight(bool on)
        {
            if(on==lit)return;lit=on;
            foreach(var r in renderers)for(int i=0;i<r.sharedMaterials.Length;i++)
            {
                if(!on){r.SetPropertyBlock(null,i);continue;}
                var m=r.sharedMaterials[i];if(!m||!m.HasProperty("_BaseColor"))continue;
                // Brighter rather than outlined, so the room keeps its look.
                var c=m.GetColor("_BaseColor");block.Clear();block.SetColor("_BaseColor",new Color(c.r*1.35f+.05f,c.g*1.35f+.05f,c.b*1.35f+.04f,c.a));r.SetPropertyBlock(block,i);
            }
        }
        // A pen in the hand must touch the paper without pushing the clipboard away.
        void Solid(bool on){if(snaps)foreach(var c in GetComponents<Collider>())c.isTrigger=!on;}
        public void Take()
        {
            Held=true;lost=0;Solid(false);Body.interpolation=RigidbodyInterpolation.None;Body.isKinematic=true;sample=0;lastRotation=transform.rotation;spin=Vector3.zero;
            for(int i=0;i<Samples;i++){positions[i]=transform.position;times[i]=Time.time;}
        }
        public void Follow(Vector3 position,Quaternion rotation)
        {
            transform.SetPositionAndRotation(position,rotation);positions[sample]=position;times[sample]=Time.time;sample=(sample+1)%Samples;
            (rotation*Quaternion.Inverse(lastRotation)).ToAngleAxis(out float angle,out var axis);if(angle>180)angle-=360;
            if(Time.deltaTime>0&&!float.IsInfinity(axis.x))spin=Vector3.Lerp(spin,axis*(angle*Mathf.Deg2Rad/Time.deltaTime),.4f);lastRotation=rotation;
        }
        public Vector3 ReleaseVelocity()
        {
            int newest=(sample+Samples-1)%Samples;float elapsed=times[newest]-times[sample];
            return elapsed>.0001f?Vector3.ClampMagnitude((positions[newest]-positions[sample])/elapsed,6):Vector3.zero;
        }
        public void Drop()
        {
            if(!Held)return;Held=false;Solid(true);Body.isKinematic=false;Body.interpolation=RigidbodyInterpolation.Interpolate;
            Body.linearVelocity=ReleaseVelocity();Body.angularVelocity=Vector3.ClampMagnitude(spin,12);
        }
        public void ReturnHome()
        {
            Held=false;Solid(true);Body.isKinematic=false;Body.linearVelocity=Body.angularVelocity=Vector3.zero;transform.SetPositionAndRotation(Home,homeRotation);Body.position=Home;Body.rotation=homeRotation;Body.Sleep();lost=0;
        }
        // A seated person cannot pick things up from the floor, so they come back by themselves.
        public void CheckLost(Vector3 shoulders,float dt)
        {
            bool away=!Held&&(transform.position.y<.45f||Vector3.Distance(transform.position,shoulders)>1.15f);
            lost=away?lost+dt:0;if(lost>3||transform.position.y<-1)ReturnHome();
        }
    }
}
