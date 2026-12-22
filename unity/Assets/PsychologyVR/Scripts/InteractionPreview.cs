using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace PsychologyVR
{
    // Built-in check for the desk objects, notes and menu: --interaction-check --capture-path <folder>
    public static class InteractionPreview
    {
        [Serializable] class Report
        {
            public bool mugTaken,mugFollows,mugLandsOnDesk,thrown,returnsHome,handOver,penWrites,penErases,pageTurns,pageSaved,noteSaved,noteRemoved,cleanForNextStudent,menuPages,passed;
            public float restDrift,mugGrabGap;public int inkPixels,erasedPixels;public List<string> overflowing=new List<string>();
        }
        public static IEnumerator Run(PrototypeSession session,ConsultationMenu menu,Camera view,SeatedPlayerAvatar avatar,Action<Camera,string> capture)
        {
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"--capture-path");
            if(at<0||at+1>=args.Length){Debug.LogError("INTERACTION_FAILED: missing capture folder");Application.Quit(2);yield break;}
            string folder=args[at+1];Directory.CreateDirectory(folder);var r=new Report();var props=session.Props;
            string File_(string name)=>Path.Combine(folder,name+".png");
            float until=Time.realtimeSinceStartup+20;while(!session.CanSelect&&Time.realtimeSinceStartup<until)yield return null;
            bool service=session.CanSelect;
            if(service)
            {
                session.StartScenario(session.CurrentScenario.id,session.ActiveAppearance);yield return MenuPreview.EnterStudentName(menu);until=Time.realtimeSinceStartup+20;
                while((session.IsSwitching||!session.CanTakeNotes)&&Time.realtimeSinceStartup<until)yield return null;
            }
            session.SetMenuOpen(false);yield return new WaitForSeconds(1.5f);
            foreach(var p in props.Props){float drift=Vector3.Distance(p.transform.position,p.Home);r.restDrift=Mathf.Max(r.restDrift,drift);Debug.Log("PROP_REST "+p.name+" drift="+drift.ToString("F4")+" y="+p.transform.position.y.ToString("F3")+" sleeping="+p.Body.IsSleeping());}
            Vector3 upright=view.transform.localPosition,head=upright+new Vector3(0,-.05f,.14f);Quaternion look=Quaternion.Euler(38,0,0);
            Vector3 l=new Vector3(-.28f,.95f,.36f),h=new Vector3(.28f,.95f,.36f);Quaternion lq=Quaternion.Euler(0,10,0),hq=Quaternion.Euler(0,-10,0);
            void Where(string what,GrabbableProp p){avatar.HandPose(false,out var palm,out _,out float g,out _);Debug.Log("PROP_REACH "+what+" palm="+palm.ToString("F3")+" prop="+p.transform.position.ToString("F3")+" grip="+g+" held="+(props.HeldBy(false)?props.HeldBy(false).name:"-")+" error="+avatar.RightReachError.ToString("F3"));}
            void Pose(float grip)=>avatar.SetDiagnosticPose(head,look,l,lq,h,hq,grip);
            // Move the controller until the right palm is where the check wants it.
            IEnumerator Reach(Vector3 goal,float grip,float seconds=.35f)
            {
                Vector3 from=h;Pose(grip);yield return null;avatar.HandPose(false,out var start,out _,out _,out _);
                for(float t=0;t<seconds;t+=Time.deltaTime){h=from+(goal-start)*Mathf.SmoothStep(0,1,t/seconds);Pose(grip);yield return null;}
                for(int i=0;i<12;i++){avatar.HandPose(false,out var palm,out _,out _,out _);h+=(goal-palm)*.7f;Pose(grip);yield return null;}
            }
            // Mug: reach, close, lift, open.
            var mug=props.Find("Mug");hq=Quaternion.Euler(10,-20,75);yield return Reach(mug.transform.position+new Vector3(-.055f,.05f,-.02f),0);
            avatar.HandPose(false,out var gap,out _,out _,out _);r.mugGrabGap=Vector3.Distance(gap,mug.transform.position+Vector3.up*.05f);
            yield return new WaitForEndOfFrame();capture(view,File_("hand-reach"));
            Pose(1);yield return null;yield return null;r.mugTaken=props.HeldBy(false)==mug;Where("mug",mug);
            float height=mug.transform.position.y;yield return Reach(new Vector3(.25f,1.02f,-.86f),1);r.mugFollows=mug.Held&&mug.transform.position.y>height+.12f;
            yield return new WaitForSeconds(.2f);yield return new WaitForEndOfFrame();capture(view,File_("hand-mug"));
            yield return Reach(new Vector3(.25f,.88f,-.62f),1);Pose(0);yield return new WaitForSeconds(1.3f);
            r.mugLandsOnDesk=!mug.Held&&mug.transform.position.y>.70f&&mug.transform.position.y<.85f;
            // Ball: throw it away; it comes back.
            var ball=props.Find("Stress ball");hq=Quaternion.Euler(20,0,0);yield return Reach(ball.transform.position+Vector3.up*.045f,0);Pose(1);yield return null;yield return null;bool ballTaken=props.HeldBy(false)==ball;Where("ball",ball);
            yield return new WaitForEndOfFrame();capture(view,File_("hand-ball"));
            yield return Reach(new Vector3(.2f,1.0f,-1.0f),1);for(int i=0;i<8;i++){h+=new Vector3(0,.012f,.03f);Pose(1);yield return null;}
            Pose(0);yield return null;yield return new WaitForSeconds(.15f);float speed=ball.Body.linearVelocity.magnitude;yield return new WaitForSeconds(.45f);r.thrown=ballTaken&&speed>.6f&&Vector3.Distance(ball.transform.position,ball.Home)>.25f;
            Debug.Log("PROP_THROW speed="+speed.ToString("F2")+" at="+ball.transform.position);
            // Pen: pick up, then draw a wave on the page.
            var pen=props.Find("Pen");var board=props.Find("Clipboard");hq=Quaternion.Euler(20,-10,0);yield return Reach(pen.transform.position+pen.transform.forward*.07f+Vector3.up*.04f,0);Pose(1);yield return null;yield return null;bool penTaken=props.HeldBy(false)==pen;Where("pen",pen);
            avatar.SetDiagnosticPose(head,look,l,lq,h,hq,1);
            // Holding needs the grip only; the trigger would erase.
            void Write(float trigger)=>avatar.SetDiagnosticPose(head,look,l,lq,h,hq,1,true,trigger);
            Vector3 OnPage(float x,float y)=>board.transform.TransformPoint(new Vector3((x-.5f)*NotePad.PaperSize.x,.0032f,(y-.5f)*NotePad.PaperSize.y-.008f));
            IEnumerator Tip(Vector3 goal,float trigger,int frames,float lift=0)
            {
                for(int i=0;i<frames;i++){avatar.HandPose(false,out var palm,out var rot,out _,out _);h+=(goal+Vector3.up*lift-(palm+rot*pen.snapPosition))*.5f;Write(trigger);yield return null;}
            }
            int Ink(){int n=0;foreach(var c in props.Notes.Texture.GetRawTextureData<Color32>())if(c.r<90&&c.b<140)n++;return n;}
            int blank=Ink();yield return Tip(OnPage(.2f,.7f),0,14,.05f);
            for(int i=0;i<=70;i++){float u=i/70f;yield return Tip(OnPage(.2f+u*.6f,.7f+Mathf.Sin(u*18)*.05f),0,1,-.012f);}
            yield return null;r.inkPixels=Ink()-blank;r.penWrites=penTaken&&r.inkPixels>900;
            yield return new WaitForEndOfFrame();capture(view,File_("hand-writing"));
            var pos=view.transform.localPosition;yield return Tip(OnPage(.8f,.7f),0,10,.06f);int before=Ink();
            yield return Tip(OnPage(.5f,.7f),1,12,.05f);for(int i=0;i<=30;i++)yield return Tip(OnPage(.35f+i/30f*.3f,.7f+Mathf.Sin((.35f+i/30f*.3f-.2f)/.6f*18)*.05f),1,1,-.012f);
            yield return null;r.erasedPixels=before-Ink();r.penErases=r.erasedPixels>150;
            yield return Tip(OnPage(.5f,.5f),0,10,.06f);
            if(service){until=Time.realtimeSinceStartup+9;while(!session.NoteStatus.Contains("page 1 saved")&&Time.realtimeSinceStartup<until)yield return null;r.pageSaved=session.NoteStatus.Contains("page 1 saved");}
            yield return Tip(OnPage(.93f,.035f),0,14,.05f);yield return Tip(OnPage(.93f,.035f),0,10,-.008f);yield return Tip(OnPage(.5f,.5f),0,8,.06f);
            r.pageTurns=props.Notes.Page==1;props.Notes.Turn(-1);
            // Give the pen to nobody, then take the book with one hand and pass it to the other.
            Pose(0);yield return new WaitForSeconds(.2f);var book=props.Find("Book");lq=Quaternion.Euler(20,10,0);
            for(int i=0;i<25;i++){avatar.HandPose(true,out var palm,out _,out _,out _);l+=(book.transform.position+Vector3.up*.05f-palm)*.4f;Pose(0);yield return null;}
            Pose(1);yield return null;yield return null;r.handOver=props.HeldBy(true)==book;
            for(int i=0;i<25;i++){l+=new Vector3(.004f,.008f,-.003f);Pose(1);yield return null;}
            yield return new WaitForEndOfFrame();capture(view,File_("hand-book"));Pose(0);yield return null;
            until=Time.realtimeSinceStartup+6;while(Vector3.Distance(ball.transform.position,ball.Home)>.05f&&Time.realtimeSinceStartup<until)yield return null;
            r.returnsHome=Vector3.Distance(ball.transform.position,ball.Home)<.05f;
            avatar.SetDiagnosticPose(upright,Quaternion.identity,l,lq,h,hq,0,false);avatar.DiagnosticInput=false;
            foreach(var p in props.Props)if(!p.Held)p.ReturnHome();
            yield return new WaitForSeconds(.5f);
            session.PreviewCaption("I keep checking the door. Every small noise and I think it is starting again, and then I cannot sleep for the rest of the night.");
            yield return null;yield return null;yield return new WaitForEndOfFrame();capture(view,File_("headset-subtitles"));session.PreviewCaption(null);
            // Desktop clipboard held up to read.
            props.SetReading(true);yield return null;yield return new WaitForEndOfFrame();capture(view,File_("desktop-clipboard"));props.SetReading(false);
            if(service)
            {
                session.AddNote("Avoided the question about sleep. Ask again more gently, and leave room for silence.","typed");until=Time.realtimeSinceStartup+6;while(session.Notes.Count<1&&Time.realtimeSinceStartup<until)yield return null;
                session.AddNote("Looked away when his brother was mentioned.","dictated");until=Time.realtimeSinceStartup+6;while(session.Notes.Count<2&&Time.realtimeSinceStartup<until)yield return null;
                r.noteSaved=session.Notes.Count==2;
            }
            session.SetMenuOpen(true);r.menuPages=true;
            foreach(ConsultationMenu.Page page in Enum.GetValues(typeof(ConsultationMenu.Page)))
            {
                menu.Render(page);yield return null;yield return new WaitForEndOfFrame();capture(view,File_("page-"+page.ToString().ToLowerInvariant()));r.menuPages&=menu.CurrentPage==page;
                Canvas.ForceUpdateCanvases();
                foreach(var t in menu.GetComponentsInChildren<Text>())
                {
                    if(string.IsNullOrEmpty(t.text)||t.resizeTextForBestFit)continue;var size=t.rectTransform.rect.size;var need=t.cachedTextGenerator.GetPreferredHeight(t.text,t.GetGenerationSettings(new Vector2(size.x,0)))/t.pixelsPerUnit;
                    if(need>size.y+3)r.overflowing.Add(page+": "+t.text.Substring(0,Mathf.Min(40,t.text.Length)).Replace("\n"," ")+" "+need.ToString("F0")+">"+size.y.ToString("F0"));
                }
            }
            if(service&&session.Notes.Count>0){session.RemoveNote(session.Notes[0]);until=Time.realtimeSinceStartup+5;while(session.Notes.Count>1&&Time.realtimeSinceStartup<until)yield return null;r.noteRemoved=session.Notes.Count==1;}
            if(service)
            {
                // The next student must never see the previous student's notes.
                session.StartScenario(session.CurrentScenario.id,session.ActiveAppearance);yield return MenuPreview.EnterStudentName(menu);until=Time.realtimeSinceStartup+15;
                while((session.IsSwitching||!session.HasConversation)&&Time.realtimeSinceStartup<until)yield return null;
                yield return null;r.cleanForNextStudent=session.HasConversation&&session.Notes.Count==0&&!props.Notes.HasInk(0)&&Ink()<=blank;
            }
            r.passed=r.cleanForNextStudent&&r.restDrift<.02f&&r.mugTaken&&r.mugFollows&&r.mugLandsOnDesk&&r.thrown&&r.returnsHome&&r.handOver&&r.penWrites&&r.penErases&&r.pageTurns&&r.pageSaved&&r.noteSaved&&r.noteRemoved&&r.menuPages&&r.overflowing.Count==0;
            File.WriteAllText(Path.Combine(folder,"interaction-check.json"),JsonUtility.ToJson(r,true));Debug.Log(r.passed?"INTERACTION_OK":"INTERACTION_FAILED");Application.Quit(r.passed?0:4);
        }
    }
}
