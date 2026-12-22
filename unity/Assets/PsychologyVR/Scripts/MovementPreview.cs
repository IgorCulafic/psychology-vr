using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PsychologyVR
{
    // Explicit offline check of how often seated characters move. It plays a recorded
    // phrase, then listens, and measures gestures, nods, eye contact and hand clearance.
    public static class MovementPreview
    {
        [Serializable] public sealed class Report
        {
            public string character,level;
            public bool passed;
            public float seconds,contactShare,maxHeadStep,maxWristStep,maxLapDepth,maxHeadAngle,maxEyeYaw,contactGazeError;
            public string lapGesture,wristGesture;
            public int speechGestures,quietGestures,nods,looksAway;
            public string[] timeline;
        }
        public static IEnumerator Run(PrototypeSession session,PerformanceDriver performance,FacialPerformance face,AudioSource voice,string folder,string character,string emotion)
        {
            var rig=performance.GetComponent<MetaHumanJointRig>();var body=rig.bodyObject.GetComponentsInChildren<Transform>().ToDictionary(t=>t.name);
            var report=new Report{character=character,level=MovementRhythm.Level.ToString()};
            var clip=Resources.Load<AudioClip>("FaceDemo/speech");
            if(!clip)throw new InvalidOperationException("The offline speech recording is missing.");
            int frameRate=Time.captureFramerate;var active=RenderTexture.active;
            var target=new RenderTexture(480,480,24);var pixels=new Texture2D(480,480,TextureFormat.RGB24,false);
            var camera=new GameObject("Movement camera").AddComponent<Camera>();camera.enabled=false;camera.nearClipPlane=.02f;camera.fieldOfView=42;
            // Seen from the student's chair, slightly closer.
            camera.transform.position=rig.transform.TransformPoint(new Vector3(.25f,1.28f,1.75f));camera.transform.LookAt(rig.transform.TransformPoint(new Vector3(0,.95f,0)));
            var timeline=new List<string>();var random=UnityEngine.Random.state;
            try
            {
                UnityEngine.Random.InitState(4);Time.captureFramerate=30;
                performance.Apply(emotion,.6f,"none",true);
                var eyeBone=rig.faceObject.GetComponentsInChildren<Transform>().First(t=>t.name=="FACIAL_L_Eye");var eyeAhead=rig.EyeAhead;float contactFor=0,gazeError=0;int gazeFrames=0;
                string last="";bool contact=true;float elapsed=0;int frame=0,contactFrames=0,image=0;
                Transform[] hands={body["hand_l"],body["hand_r"]};
                yield return new WaitForSeconds(1.5f);
                var wl=hands[0].position;var wr=hands[1].position;var head=face.Head.rotation;
                // Speak 12 s, listen 12 s, prepare an answer 3 s; twice.
                while(elapsed<54)
                {
                    float phase=elapsed%27;bool speak=phase<12;
                    if(speak&&!voice.isPlaying){voice.clip=clip;voice.loop=true;face.BeginSpeech(voice,null);voice.Play();}
                    if(!speak&&voice.isPlaying){voice.Stop();voice.loop=false;voice.clip=null;face.StopSpeech();performance.StopGesture();}
                    session.MovementPreviewState(phase>=12&&phase<24,phase>=24);
                    yield return new WaitForEndOfFrame();elapsed+=Time.deltaTime;frame++;
                    if(rig.ActiveGesture!=last)
                    {
                        last=rig.ActiveGesture;
                        if(last!=""){if(last.StartsWith("speech_"))report.speechGestures++;else report.quietGestures++;timeline.Add(elapsed.ToString("F1")+(speak?" speaking ":" listening ")+last);}
                    }
                    if(rig.HeadActing.EyeContact){contactFrames++;if(!contact)contact=true;}else if(contact){contact=false;report.looksAway++;}
                    var eye=eyeBone.TransformDirection(eyeAhead);var toView=(face.conversationTarget.position-eyeBone.position).normalized;
                    report.maxEyeYaw=Mathf.Max(report.maxEyeYaw,Mathf.Abs(rig.HeadActing.Eyes.y));
                    if(rig.HeadActing.EyeContact)contactFor+=Time.deltaTime;else contactFor=0;
                    // Once a look has settled, the eyes really must point at the student.
                    if(contactFor>1&&!rig.PlayingRecordedFace&&last==""){gazeError+=Vector3.Angle(eye,toView);gazeFrames++;}
                    float depth=rig.LapDepth;if(last!=""&&depth>report.maxLapDepth){report.maxLapDepth=depth;report.lapGesture=last+"@"+elapsed.ToString("F1");}
                    float step=Mathf.Max(Vector3.Distance(wl,hands[0].position),Vector3.Distance(wr,hands[1].position));
                    if(step>report.maxWristStep){report.maxWristStep=step;report.wristGesture=last+"@"+elapsed.ToString("F1");}
                    report.maxHeadStep=Mathf.Max(report.maxHeadStep,Quaternion.Angle(head,face.Head.rotation));
                    report.maxHeadAngle=Mathf.Max(report.maxHeadAngle,rig.HeadActing.Head.magnitude);
                    wl=hands[0].position;wr=hands[1].position;head=face.Head.rotation;
                    if(frame%45==0)
                    {
                        UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.RenderPipeline.StandardRequest{destination=target});
                        RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,480,480),0,0);pixels.Apply();
                        File.WriteAllBytes(Path.Combine(folder,character+"-"+(image++).ToString("D3")+".jpg"),pixels.EncodeToJPG(88));
                    }
                }
                report.seconds=elapsed;report.contactGazeError=gazeError/Mathf.Max(1,gazeFrames);report.contactShare=(float)contactFrames/frame;report.nods=rig.HeadActing.Nods;report.timeline=timeline.ToArray();
                // Someone angry or crying does not nod along.
                bool still=emotion=="angry"||emotion=="crying";
                report.passed=report.speechGestures>=2&&report.speechGestures<=7&&(report.nods>=1||still)&&report.looksAway>=2&&report.contactShare>.25f&&report.contactShare<.95f&&report.maxWristStep<.065f&&report.maxHeadStep<6&&report.contactGazeError<6&&report.maxLapDepth<.022f;
                File.WriteAllText(Path.Combine(folder,character+"-movement.json"),JsonUtility.ToJson(report,true));
                Debug.Log((report.passed?"MOVEMENT_CHECK_OK ":"MOVEMENT_CHECK_FAILED ")+JsonUtility.ToJson(report));
            }
            finally
            {
                Time.captureFramerate=frameRate;UnityEngine.Random.state=random;RenderTexture.active=active;session.MovementPreviewState(null,false);
                if(voice){voice.Stop();voice.loop=false;voice.clip=null;}face.StopSpeech();
                target.Release();UnityEngine.Object.Destroy(target);UnityEngine.Object.Destroy(pixels);UnityEngine.Object.Destroy(camera.gameObject);
            }
        }
    }
    public partial class PrototypeSession
    {
        bool? previewListening;bool previewThinking;
        internal void MovementPreviewState(bool? listening,bool thinking){previewListening=listening;previewThinking=thinking;}
        IEnumerator MovementCheck()
        {
            Status="Movement check";
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"--capture-path"),who=Array.IndexOf(args,"--character-id"),mood=Array.IndexOf(args,"--emotion");
            if(at<0||at+1>=args.Length){Application.Quit(2);yield break;}
            string folder=args[at+1];Directory.CreateDirectory(folder);
            // Compare the other people using Ivan's recorded gestures, in memory only.
            MetaHumanGestureLibrary shared=null;
            if(Array.IndexOf(args,"--shared-gestures")>=0)
                shared=Resources.Load<GameObject>(Array.Find(appearances,a=>a.id=="metahuman-ivan").resourcePath).GetComponent<MetaHumanJointRig>().gestureLibrary;
            foreach(var scenario in Catalog.scenarios.GroupBy(s=>s.character_id).Select(g=>g.First()))
            {
                if(who>=0&&scenario.character_id!=args[who+1])continue;
                string id="metahuman-"+scenario.character_id;if(!HasAppearance(id))continue;
                if(shared)
                {
                    var library=Resources.Load<GameObject>(Array.Find(appearances,a=>a.id==id).resourcePath).GetComponent<MetaHumanJointRig>().gestureLibrary;
                    if(library&&library.gestures.Length==0)library.gestures=shared.gestures;
                }
                CurrentScenario=scenario;SpawnCharacter(id);yield return new WaitForSeconds(1);
                yield return MovementPreview.Run(this,performance,face,voice,folder,scenario.character_id,mood>=0?args[mood+1]:"neutral");
            }
            Application.Quit(0);
        }
    }
}
