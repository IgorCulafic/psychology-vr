using UnityEngine;

namespace PsychologyVR
{
    // Eye contact, looking away, nods and head posture, layered over the recorded body.
    // Angles are degrees in the actor's frame: x is down, y is the actor's right, z is tilt.
    public sealed class SeatedHeadActing
    {
        public struct Input
        {
            public string emotion,gesture,gaze;
            public float intensity,gestureTime,gestureDuration,dt;
            public bool speaking,listening,thinking,suppressed,recordedFace;
            public Vector2 listener,body;        // directions (down,right) to the listener and of the unposed head
        }
        public Vector3 Head {get;private set;}
        public Vector2 Eyes {get;private set;}
        public bool EyeContact {get;private set;}=true;
        public bool ShiftedGaze {get;private set;}
        public int Nods {get;private set;}
        const float EyeYaw=24,EyePitch=16;
        Vector2 away,focus,saccade,follow;
        Vector3 posture;
        float gazeLeft,saccadeLeft,nodWait=3,nodTime=-1,nodSize,nodLength;

        // How much of the time this person looks at the listener.
        public static float ContactShare(string emotion,float intensity,bool speaking,bool thinking)
        {
            float share=thinking?.38f:speaking?.58f:.80f;
            share-=EmotionLibrary.Find(emotion).lookAwayChance*.45f*Mathf.Clamp01(intensity+.2f);
            float withdrawn=emotion=="ashamed"||emotion=="guilty"||emotion=="crying"?.32f:
                emotion=="despondent"||emotion=="numb"?.28f:emotion=="sad"?.14f:0;
            return Mathf.Clamp(share-withdrawn*intensity,.1f,.92f);
        }

        void ChooseGaze(in Input i)
        {
            bool contact=Random.value<ContactShare(i.emotion,i.intensity,i.speaking,i.thinking);
            // Repeated short looks away read as nervous, so an averted look returns next time.
            if(!contact&&!EyeContact&&!i.thinking)contact=Random.value<.6f;
            if(contact!=EyeContact)ShiftedGaze=true;
            EyeContact=contact;
            if(contact){gazeLeft=Random.Range(2.4f,6f);return;}
            bool low=i.emotion=="ashamed"||i.emotion=="guilty"||i.emotion=="sad"||i.emotion=="crying"||i.emotion=="despondent"||i.emotion=="numb";
            float side=Random.value<.5f?-1:1;
            away=low||Random.value<.6f?new Vector2(Random.Range(11f,20f),side*Random.Range(3f,15f)):
                new Vector2(Random.Range(-5f,4f),side*Random.Range(12f,21f));
            gazeLeft=i.thinking?Random.Range(1.6f,3.8f):Random.Range(.9f,2.4f);
            if(low)gazeLeft*=1.5f;
        }

        public void Tick(in Input i)
        {
            ShiftedGaze=false;
            float dt=Mathf.Max(0,i.dt);
            gazeLeft-=dt;if(gazeLeft<=0)ChooseGaze(i);
            Vector2 offset=EyeContact?Vector2.zero:away;
            if(i.gaze=="listener")offset=Vector2.zero;
            else if(i.gaze=="down")offset=new Vector2(19,offset.y*.4f);
            else if(i.gaze=="away"&&offset.sqrMagnitude<64)offset=new Vector2(5,away.y<0?-18:18);
            saccadeLeft-=dt;
            if(saccadeLeft<=0)
            {
                saccadeLeft=Random.Range(.5f,1.9f);
                saccade=i.suppressed?Vector2.zero:new Vector2(Random.Range(-.9f,.9f),Random.Range(-1.4f,1.4f));
            }
            focus=i.listener+offset;

            // The eyes lead; the head follows part of the way.
            Vector2 wanted=(focus-i.body)*.5f;
            wanted=new Vector2(Mathf.Clamp(wanted.x,-8,11),Mathf.Clamp(wanted.y,-15,15));
            follow=Vector2.Lerp(follow,wanted,1-Mathf.Exp(-dt*3));

            var preset=EmotionLibrary.Find(i.emotion);
            // Recorded faces already include the actor's head posture.
            var pose=i.recordedFace?Vector3.zero:new Vector3(preset.headPitch*.9f,preset.headYaw*.5f,0)*i.intensity;
            if(!i.recordedFace&&(i.emotion=="confused"||i.emotion=="skeptical"))pose.z=(i.emotion=="confused"?-7:5)*i.intensity;
            posture=Vector3.Lerp(posture,pose,1-Mathf.Exp(-dt*1.8f));

            Vector3 action=Vector3.zero;
            if(!i.suppressed)
            {
                if(i.gestureDuration>0&&i.gestureTime<i.gestureDuration)
                {
                    float t=i.gestureTime,envelope=Mathf.Sin(Mathf.Clamp01(t/i.gestureDuration)*Mathf.PI);
                    if(i.gesture=="nod")action.x+=Mathf.Sin(t*7)*envelope*7;
                    else if(i.gesture=="look_down")action.x+=envelope*13;
                    else if(i.gesture=="glance_away")action.y+=envelope*(away.y<0?-17:17);
                    else if(i.gesture=="wince"){action.x+=envelope*6;action.z+=envelope*4;}
                }
                action.x+=ListeningNod(i,dt);
            }
            else nodTime=-1;
            Head=new Vector3(follow.x,follow.y,0)+posture+action;
            var eyes=focus+saccade-i.body-new Vector2(Head.x,Head.y);
            Eyes=new Vector2(Mathf.Clamp(eyes.x,-EyePitch,EyePitch),Mathf.Clamp(eyes.y,-EyeYaw,EyeYaw));
        }

        float ListeningNod(in Input i,float dt)
        {
            bool closed=(i.emotion=="panicked"||i.emotion=="crying"||i.emotion=="angry"||i.emotion=="numb"||i.emotion=="disgusted")&&i.intensity>.45f;
            if(nodTime>=0)
            {
                nodTime+=dt;
                if(nodTime<nodLength)return Mathf.Pow(Mathf.Sin(nodTime/nodLength*Mathf.PI*(nodLength>.9f?2:1)),2)*nodSize;
                nodTime=-1;nodWait=MovementRhythm.Pick(MovementRhythm.Current.nodGap);
            }
            if(!i.listening||i.speaking||closed)return 0;
            nodWait-=dt;
            if(nodWait>0)return 0;
            nodTime=0;nodSize=Random.Range(2.8f,5.2f);nodLength=Random.value<.4f?Random.Range(1.1f,1.4f):Random.Range(.55f,.75f);Nods++;
            return 0;
        }
    }
}
