using UnityEngine;

namespace PsychologyVR
{
    public enum MovementLevel {Calm,Natural,Lively}

    // One place for how often seated people move. All values are seconds unless noted.
    public static class MovementRhythm
    {
        public struct Timing
        {
            public float openingChance;          // chance to gesture near the start of a reply
            public Vector2 opening,speechGap,quietGap,nodGap,touchGap;
        }
        static readonly Timing[] Timings=
        {
            new Timing{openingChance=.45f,opening=new Vector2(1,2.2f),speechGap=new Vector2(9,15),quietGap=new Vector2(30,46),nodGap=new Vector2(8,14),touchGap=new Vector2(110,170)},
            new Timing{openingChance=.8f,opening=new Vector2(.5f,1.4f),speechGap=new Vector2(4,8),quietGap=new Vector2(16,28),nodGap=new Vector2(4.5f,9),touchGap=new Vector2(60,95)},
            new Timing{openingChance=1,opening=new Vector2(.35f,.9f),speechGap=new Vector2(2,4.5f),quietGap=new Vector2(9,17),nodGap=new Vector2(3,6),touchGap=new Vector2(38,60)}
        };
        static int level=-1;
        public static MovementLevel Level
        {
            get{if(level<0)level=Mathf.Clamp(PlayerPrefs.GetInt("MovementLevel",1),0,2);return (MovementLevel)level;}
        }
        public static void Set(MovementLevel value,bool save=true)
        {
            level=(int)value;
            if(save){PlayerPrefs.SetInt("MovementLevel",level);PlayerPrefs.Save();}
        }
        public static Timing Current=>Timings[(int)Level];
        public static float Pick(Vector2 range)=>Random.Range(range.x,range.y);
    }

    // Plays a recorded facial take, then rests before the next one. The emotion's
    // ordinary expression stays on the face during the rest.
    public sealed class FacialTakeRhythm
    {
        float time,rest;
        public bool Resting=>rest>0;
        public void Restart(){time=0;rest=0;}
        public float Tick(float duration,bool speaking,float dt,out float sampleTime)
        {
            duration=Mathf.Max(.1f,duration);
            if(rest>0)
            {
                rest-=dt;sampleTime=0;
                if(rest>0)return 0;
                time=0;
            }
            else time+=dt;
            if(time>=duration)
            {
                // Listening is quieter than speaking about it.
                rest=speaking?Random.Range(2.5f,5f):Random.Range(6f,12f);
                time=0;sampleTime=0;return 0;
            }
            sampleTime=time;
            return Mathf.SmoothStep(0,1,Mathf.Min(time/.35f,(duration-time)/.6f));
        }
    }
}
