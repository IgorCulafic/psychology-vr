using System.Collections.Generic;
using UnityEngine;

namespace PsychologyVR
{
    // One upper-body insert over the recorded idle. Pelvis/legs are never sampled here.
    internal sealed class MetaHumanSeatedGestures
    {
        sealed class Binding
        {
            public MetaHumanGestureLibrary.Gesture gesture;
            public Transform[] bones;
            public Quaternion[] idle;
            public bool[] absolute;
        }
        readonly GameObject body;
        readonly Binding[] bindings;
        readonly bool promptSpeechGestures;
        Transform[] seatedFingers=System.Array.Empty<Transform>();
        Quaternion[] seatedFingerPose=System.Array.Empty<Quaternion>();
        Binding active;
        string previous="";
        float time,weight,release=-1,releaseWeight;
        float idleWait=16,speechWait,headWait=35,cooldown,speed=1,strength=1;
        readonly Queue<string> recent=new Queue<string>();
        bool wasSpeaking;
        public bool Automatic=true;
        public string Active=>active==null?"":active.gesture.id;
        public float Time=>time;
        public float HeadContactWeight=>active!=null&&active.gesture.headContact?weight:0;

        public MetaHumanSeatedGestures(GameObject body,MetaHumanGestureLibrary library,Dictionary<string,Transform> bones)
        {
            this.body=body;promptSpeechGestures=library.promptSpeechGestures;bindings=new Binding[library.gestures.Length];
            for(int i=0;i<bindings.Length;i++)
            {
                var gesture=library.gestures[i];var targets=new Transform[gesture.bones.Length];var absolute=new bool[targets.Length];
                for(int k=0;k<targets.Length;k++)
                {
                    string name=gesture.bones[k];targets[k]=bones[name];
                    absolute[k]=gesture.absoluteFingerPose&&(name.StartsWith("thumb_")||name.StartsWith("index_")||name.StartsWith("middle_")||name.StartsWith("ring_")||name.StartsWith("pinky_"));
                }
                bindings[i]=new Binding{gesture=gesture,bones=targets,idle=new Quaternion[targets.Length],absolute=absolute};
            }
            if(library.restingFingerPose)
            {
                seatedFingers=new Transform[library.restingFingerBones.Length];
                seatedFingerPose=new Quaternion[seatedFingers.Length];
                var previous=new Quaternion[seatedFingers.Length];
                for(int i=0;i<seatedFingers.Length;i++)
                {
                    seatedFingers[i]=bones[library.restingFingerBones[i]];
                    previous[i]=seatedFingers[i].localRotation;
                }
                library.restingFingerPose.SampleAnimation(body,0);
                for(int i=0;i<seatedFingers.Length;i++)
                {
                    seatedFingerPose[i]=seatedFingers[i].localRotation;
                    seatedFingers[i].localRotation=previous[i];
                }
            }
        }

        public void ApplySeatedHands()
        {
            for(int i=0;i<seatedFingers.Length;i++)seatedFingers[i].localRotation=seatedFingerPose[i];
        }

        public void RelaxSeatedFingers(Dictionary<string,Quaternion> rest)
        {
            for(int i=0;i<seatedFingers.Length;i++)
                if(rest.TryGetValue(seatedFingers[i].name,out var rotation))
                    seatedFingerPose[i]=Quaternion.Slerp(seatedFingerPose[i],rotation,.8f);
        }
        public void CaptureSeatedFingers()
        {
            for(int i=0;i<seatedFingers.Length;i++)seatedFingerPose[i]=seatedFingers[i].localRotation;
        }

        public bool Play(string id)
        {
            if(active!=null)return false;
            foreach(var binding in bindings)if(binding.gesture.id==id){Start(binding);return true;}
            return false;
        }
        // A gesture the dialogue asked for. Automatic gestures give way to it.
        public bool PlayFirst(params string[] ids)
        {
            foreach(string id in ids)if(Play(id))return true;
            return false;
        }
        void Start(Binding binding)
        {
            active=binding;previous=binding.gesture.id;time=weight=0;release=-1;
            speed=strength=1;var timing=MovementRhythm.Current;
            // The rest is counted from the end of the movement, so long gestures never run together.
            idleWait=binding.gesture.clip.length+MovementRhythm.Pick(timing.quietGap);
            cooldown=binding.gesture.clip.length+MovementRhythm.Pick(timing.speechGap);
            if(binding.gesture.headContact)headWait=MovementRhythm.Pick(timing.touchGap);
            recent.Enqueue(previous);while(recent.Count>3)recent.Dequeue();
        }
        public void Stop(bool interrupt)
        {
            if(active!=null&&(interrupt||active.gesture.kind==MetaHumanGestureLibrary.Kind.Speech)&&release<0)
            {release=0;releaseWeight=weight;}
        }
        bool Choose(MetaHumanGestureLibrary.Kind kind)
        {
            Binding choice=null,repeat=null;int count=0;
            foreach(var binding in bindings)
            {
                var g=binding.gesture;
                if(g.kind!=kind||(g.headContact&&headWait>0))continue;
                if(recent.Contains(g.id)){if(g.id!=previous||repeat==null)repeat=binding;continue;}
                if(Random.Range(0,++count)==0)choice=binding;
            }
            if(choice==null)choice=repeat;
            if(choice==null)return false;
            Start(choice);
            // Small differences stop a familiar gesture from looking like a replay.
            speed=Random.Range(.92f,1.1f);strength=Random.Range(.82f,1f);
            return true;
        }
        public void Apply(string emotion,float intensity,bool speaking,float dt)
        {
            headWait-=dt;cooldown-=dt;
            // Anger still uses the hands while speaking; collapse, panic and numbness do not.
            bool strong=(emotion=="crying"||emotion=="panicked"||emotion=="numb"||emotion=="angry"&&!speaking)&&intensity>.6f;
            var timing=MovementRhythm.Current;
            if(speaking&&!wasSpeaking)speechWait=promptSpeechGestures?Random.Range(.35f,.7f):Random.value<timing.openingChance?MovementRhythm.Pick(timing.opening):MovementRhythm.Pick(timing.speechGap);
            if(!speaking&&wasSpeaking)Stop(false);
            wasSpeaking=speaking;
            if(Automatic&&active==null&&!strong)
            {
                if(speaking)
                {
                    speechWait-=dt;
                    if(speechWait<=0&&cooldown<=0)
                    {Choose(MetaHumanGestureLibrary.Kind.Speech);speechWait=.5f;}
                }
                else
                {
                    idleWait-=dt;
                    if(idleWait<=0)
                    {
                        var kind=emotion=="anxious"||emotion=="afraid"?MetaHumanGestureLibrary.Kind.Tension:
                            emotion=="sad"?MetaHumanGestureLibrary.Kind.Thoughtful:MetaHumanGestureLibrary.Kind.Idle;
                        if(!Choose(kind))Choose(MetaHumanGestureLibrary.Kind.Idle);
                        if(active==null)idleWait=MovementRhythm.Pick(timing.quietGap);
                    }
                }
            }
            if(active==null)return;
            time+=dt*speed;
            var clip=active.gesture.clip;
            bool large=active.gesture.headContact||active.gesture.id=="fold_arms";
            weight=Mathf.SmoothStep(0,1,time/(large?1f:.8f))*Mathf.SmoothStep(0,1,(clip.length-time)/(large?.95f:.8f));
            if(release>=0)
            {
                release+=dt;weight=Mathf.Min(weight,releaseWeight*(1-Mathf.SmoothStep(0,1,release/.75f)));
            }
            if(time>=clip.length||(release>=.75f))
            {active=null;weight=0;return;}
            for(int i=0;i<active.bones.Length;i++)active.idle[i]=active.bones[i].localRotation;
            clip.SampleAnimation(body,time);
            for(int i=0;i<active.bones.Length;i++)
            {
                var target=active.bones[i];var q=target.localRotation;
                if(active.gesture.additive&&!active.absolute[i])q=active.idle[i]*q;
                target.localRotation=Quaternion.Slerp(active.idle[i],q,weight*strength);
            }
        }
    }
}
