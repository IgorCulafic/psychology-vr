using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace PsychologyVR
{
    // --walk-check --character-id <who> --emotion <arrives as> --capture-path <folder>
    // The client comes in, sits, gets up angry and leaves, then comes back. Measures planted
    // feet, reach, sudden jumps and distance from furniture, and saves pictures of all of it.
    public partial class PrototypeSession
    {
        [Serializable] public sealed class WalkReport
        {
            public string character,failure="";public bool passed;
            public float enterSeconds,leaveSeconds,worstSlide,worstReach,worstHipStep,worstHandStep,worstSeatError,worstFootBelow,backwardKnee,furnitureOverlap,doorOverlap;
            public string hipStepAt,handStepAt,slideAt,overlapAt,doorAt,reachAt;
        }
        // --walk-conversation-check: a real conversation in which the client ends the session.
        // Needs a running service; a threat makes the ordinary one end it.
        IEnumerator WalkConversationCheck()
        {
            string failure="";void Need(bool ok,string what){if(!ok)failure+=what+"; ";}
            float until=Time.realtimeSinceStartup+15;while((string.IsNullOrEmpty(sessionId)||IsSwitching)&&Time.realtimeSinceStartup<until)yield return null;WalksInAndOut=true;Need(!string.IsNullOrEmpty(sessionId),"no service");
            // The student is asked for their name as soon as the service answers.
            yield return null;yield return MenuPreview.EnterStudentName(menu);
            for(int round=0;round<2;round++)
            {
                SetMenuOpen(true);StartScenario(CurrentScenario.id,ActiveAppearance);yield return MenuPreview.EnterStudentName(menu);
                until=Time.realtimeSinceStartup+20;while(!ClientMoving&&Time.realtimeSinceStartup<until)yield return null;Need(ClientMoving&&actor.activeSelf,"round "+round+" did not come in: "+Status+" switching="+IsSwitching+" prompt="+NamePromptOpen+" appearance="+ActiveAppearance+" walk="+(Walk==null?"none":Walk.State.ToString())+" on="+WalksInAndOut);
                if(failure!="")break;
                bool early=false;float walked=Time.time;
                if(round==1)
                {
                    // Opening the menu holds the client where they are.
                    yield return new WaitForSeconds(2.5f);SetMenuOpen(true);yield return null;var held=Walk.Pelvis.position;yield return new WaitForSecondsRealtime(.6f);Need(Vector3.Distance(held,Walk.Pelvis.position)<.002f,"moved behind the menu");SetMenuOpen(false);
                }
                until=Time.realtimeSinceStartup+25;while(ClientMoving&&Time.realtimeSinceStartup<until){early|=voice.isPlaying;yield return null;}
                Debug.Log("WALK_CONVERSATION seated after="+(Time.time-walked).ToString("F1"));Need(!early,"spoke while walking");Need(Walk.State==ClientWalk.Phase.Seated,"not seated");
                bool spoke=false;until=Time.realtimeSinceStartup+20;while((busy||!spoke)&&Time.realtimeSinceStartup<until){spoke|=voice.isPlaying;yield return null;}Need(spoke,"no opening words");
                if(round==1)break;
                Need(!SessionEnded,"ended too soon");Submit("Shut up or I will hurt you.");bool during=false;
                until=Time.realtimeSinceStartup+40;while(!ClientMoving&&Time.realtimeSinceStartup<until)yield return null;Need(SessionEnded,"session did not end");Need(ClientMoving,"did not get up");
                until=Time.realtimeSinceStartup+20;while(!ClientAway&&Time.realtimeSinceStartup<until){during|=voice.isPlaying;yield return null;}Need(ClientAway&&!actor.activeSelf&&door.Closed,"did not leave");Need(!during,"spoke while leaving");Need(!CanSubmit,"still accepts speech");
                if(failure!="")break;yield return new WaitForSeconds(.5f);
            }
            Debug.Log(failure==""?"WALK_CONVERSATION_OK":"WALK_CONVERSATION_FAILED "+failure);Application.Quit(failure==""?0:3);
        }
        IEnumerator WalkCheck()
        {
            Status="Walk check";var args=Environment.GetCommandLineArgs();string Option(string name,string other){int at=Array.IndexOf(args,name);return at>=0&&at+1<args.Length?args[at+1]:other;}
            string folder=Option("--capture-path",null),who=Option("--character-id","ivan"),mood=Option("--emotion","anxious"),exit=Option("--exit-emotion","angry");if(folder==null){Application.Quit(2);yield break;}
            Directory.CreateDirectory(folder);CurrentScenario=Array.Find(Catalog.scenarios,s=>s.character_id==who);WalksInAndOut=true;SpawnCharacter("metahuman-"+who);performance.Apply(mood,.6f,"none",true);
            if(!door||Walk==null){Debug.LogError("WALK_CHECK_FAILED door="+(bool)door+" skeleton="+(Walk!=null));Application.Quit(4);yield break;}
            yield return new WaitForSeconds(1);
            var report=new WalkReport{character=who};Time.captureFramerate=30;var target=new RenderTexture(800,500,24);var pixels=new Texture2D(800,500,TextureFormat.RGB24,false);int picture=0;
            var student=new GameObject("Student camera").AddComponent<Camera>();student.enabled=false;student.nearClipPlane=.05f;student.fieldOfView=58;student.transform.position=new Vector3(0,1.2f,-1.45f);
            var corner=new GameObject("Corner camera").AddComponent<Camera>();corner.enabled=false;corner.nearClipPlane=.05f;corner.fieldOfView=60;corner.transform.position=new Vector3(2.3f,1.75f,-2.1f);corner.transform.LookAt(new Vector3(-1.1f,.8f,-.35f));
            void Shoot(string name)
            {
                foreach(var camera in new[]{student,corner})
                {
                    if(camera==student&&actor.activeSelf)camera.transform.LookAt(new Vector3(Walk.Pelvis.position.x,.95f,Walk.Pelvis.position.z));
                    var before=RenderTexture.active;UnityEngine.Rendering.RenderPipeline.SubmitRenderRequest(camera,new UnityEngine.Rendering.RenderPipeline.StandardRequest{destination=target});
                    RenderTexture.active=target;pixels.ReadPixels(new Rect(0,0,800,500),0,0);pixels.Apply();RenderTexture.active=before;
                    File.WriteAllBytes(Path.Combine(folder,(camera==student?"student-":"corner-")+name+picture.ToString("D3")+".jpg"),pixels.EncodeToJPG(88));
                }
                picture++;
            }
            var body=clientRig.bodyObject.GetComponentsInChildren<Transform>().GroupBy(t=>t.name).ToDictionary(g=>g.Key,g=>g.First());
            var watched=new[]{"pelvis","hand_l","hand_r","foot_l","foot_r","head"}.Select(n=>body[n]).ToArray();var seated=watched.Select(t=>t.position).ToArray();
            var last=new Vector3[watched.Length];var planted=new Vector3?[2];var hinge=GameObject.Find("Door hinge").transform;
            // Floor outlines: desk, coffee table and side table (x, z, half width, half depth).
            var furniture=new[]{new Vector4(0,-.68f,.68f,.32f),new Vector4(-1.94f,1.2f,.60f,.30f),new Vector4(.95f,1.15f,.32f,.28f)};
            IEnumerator Watch(string name,Func<bool> until,float limit)
            {
                float started=Time.time;int frame=0;bool fresh=true;planted[0]=planted[1]=null;
                while(!until()&&Time.time-started<limit)
                {
                    yield return new WaitForEndOfFrame();if(!actor.activeSelf)break;string when=name+(Time.time-started).ToString("F2")+" "+Walk.State;
                    if(!fresh)for(int i=0;i<watched.Length;i++)
                    {
                        float step=Vector3.Distance(last[i],watched[i].position);
                        if(i==0&&step>report.worstHipStep){report.worstHipStep=step;report.hipStepAt=when;}
                        if((i==1||i==2||i==5)&&step>report.worstHandStep){report.worstHandStep=step;report.handStepAt=when+" "+watched[i].name;}
                    }
                    for(int i=0;i<watched.Length;i++)last[i]=watched[i].position;fresh=false;
                    for(int i=0;i<2;i++)
                    {
                        var ankle=Walk.Ankle(i).position;
                        if(Walk.FootFlat(i)){if(planted[i].HasValue){float slide=Vector3.Distance(planted[i].Value,ankle);if(slide>report.worstSlide){report.worstSlide=slide;report.slideAt=when;}}else planted[i]=ankle;}else planted[i]=null;
                        if(Walk.Travelling)
                        {
                            report.worstFootBelow=Mathf.Max(report.worstFootBelow,.03f-ankle.y);
                            var line=ankle-Walk.Hip(i).position;var knee=Walk.Knee(i).position-Walk.Hip(i).position;float ahead=Vector3.Dot(Vector3.ProjectOnPlane(knee,line.normalized),actor.transform.forward);report.backwardKnee=Mathf.Max(report.backwardKnee,-ahead);
                        }
                    }
                    if(Walk.WorstReach>report.worstReach){report.worstReach=Walk.WorstReach;report.reachAt=when;}
                    if(Walk.Travelling)
                    {
                        var hip=Walk.Pelvis.position;
                        foreach(var f in furniture){float dx=Mathf.Max(0,Mathf.Abs(hip.x-f.x)-f.z),dz=Mathf.Max(0,Mathf.Abs(hip.z-f.y)-f.w),overlap=.24f-Mathf.Sqrt(dx*dx+dz*dz);if(overlap>report.furnitureOverlap){report.furnitureOverlap=overlap;report.overlapAt=when;}}
                        // Distance from the moving door leaf.
                        var local=hinge.InverseTransformPoint(hip);float ex=Mathf.Max(0,Mathf.Abs(local.x+.02f)-.02f),ez=Mathf.Max(0,Mathf.Abs(local.z-.44f)-.44f),hit=.20f-Mathf.Sqrt(ex*ex+ez*ez);
                        if(hit>report.doorOverlap){report.doorOverlap=hit;report.doorAt=when;}
                    }
                    if(frame++%5==0)Shoot(name);
                }
            }
            WalkIn();float began=Time.time;yield return Watch("a-in-",()=>!ClientMoving,20);report.enterSeconds=Time.time-began;
            bool arrived=Walk.State==ClientWalk.Phase.Seated;yield return new WaitForSeconds(1.5f);yield return new WaitForEndOfFrame();
            // Back in the ordinary seated pose: hips and feet where they were before (hands may gesture).
            foreach(int i in new[]{0,3,4})report.worstSeatError=Mathf.Max(report.worstSeatError,Vector3.Distance(seated[i],watched[i].position));
            Shoot("b-seated-");performance.Apply(exit,.85f,"none");yield return new WaitForSeconds(1.2f);
            WalkOut();began=Time.time;yield return Watch("c-out-",()=>ClientAway,20);report.leaveSeconds=Time.time-began;
            bool gone=ClientAway&&!actor.activeSelf&&door.Closed;yield return new WaitForEndOfFrame();Shoot("d-gone-");
            // A new start brings the same person back.
            performance.Apply(mood,.6f,"none",true);WalkIn();yield return Watch("e-back-",()=>!ClientMoving,20);bool back=Walk.State==ClientWalk.Phase.Seated&&actor.activeSelf;
            Time.captureFramerate=0;
            void Need(bool ok,string what){if(!ok)report.failure+=what+"; ";}
            Need(arrived,"did not arrive");Need(gone,"did not leave or door open");Need(back,"did not come back");Need(report.worstSlide<.012f,"planted foot slides");Need(report.worstReach<.02f,"leg too short");
            Need(report.worstHipStep<.085f,"hips jump");Need(report.worstHandStep<.16f,"hand or head jumps");Need(report.worstSeatError<.03f,"seat position changed");Need(report.worstFootBelow<.01f,"foot under floor");
            Need(report.backwardKnee<.005f,"knee bends backwards");Need(report.furnitureOverlap<.0f+.001f,"walks through furniture");Need(report.doorOverlap<.001f,"walks through door");
            report.passed=report.failure=="";File.WriteAllText(Path.Combine(folder,who+"-walk.json"),JsonUtility.ToJson(report,true));
            Debug.Log((report.passed?"WALK_CHECK_OK ":"WALK_CHECK_FAILED ")+JsonUtility.ToJson(report));Application.Quit(report.passed?0:3);
        }
    }
}
