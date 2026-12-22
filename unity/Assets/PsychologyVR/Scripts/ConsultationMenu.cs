using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.UI;

namespace PsychologyVR
{
    public partial class ConsultationMenu:MonoBehaviour
    {
        public enum Page {Session,Characters,Settings,Preview,Visuals,Graphics,Rendering,Models,Display,Notes}
        public Page CurrentPage {get;private set;}
        public bool Visible=>canvas && canvas.gameObject.activeSelf;
        public bool DescriptionsHidden {get;private set;}
        PrototypeSession session;Camera view;Canvas canvas;RectTransform content;Font font;
        Text status,transcript,volumeLabel,micLabel;InputField message;
        string pending,appearance;int characterPage;
        WorldButton hovered;
        readonly List<(Button button,Func<bool> enabled)> conditions=new List<(Button,Func<bool>)>();
        static readonly Color Ink=new Color(.89f,.92f,.87f),Muted=new Color(.61f,.70f,.65f),Panel=new Color(.165f,.215f,.200f),Card=new Color(.225f,.285f,.266f),Raised=new Color(.315f,.390f,.362f),Accent=new Color(.64f,.79f,.55f);
        public void Initialize(PrototypeSession owner,Camera camera)
        {
            session=owner;view=camera;font=Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            DescriptionsHidden=PlayerPrefs.GetInt("HideCharacterDescriptions",0)==1;
            if(!EventSystem.current){var events=new GameObject("Menu input",typeof(EventSystem));events.AddComponent<InputSystemUIInputModule>().AssignDefaultActions();}
            var obj=new GameObject("Consultation menu",typeof(RectTransform),typeof(Canvas),typeof(CanvasScaler),typeof(GraphicRaycaster));obj.layer=5;
            obj.transform.SetParent(transform,false);canvas=obj.GetComponent<Canvas>();canvas.renderMode=RenderMode.WorldSpace;canvas.worldCamera=view;canvas.sortingOrder=20;
            var rect=obj.GetComponent<RectTransform>();rect.sizeDelta=new Vector2(Wide,760);rect.localScale=Vector3.one*.00108f;
            // Draw letters at the size they are seen, so text stays sharp in the headset.
            obj.GetComponent<CanvasScaler>().dynamicPixelsPerUnit=3;
            pending=session.CurrentScenario.id;appearance=session.CurrentScenario.avatar_id;
            canvas.gameObject.SetActive(false);
        }
        public void Show(bool visible)
        {
            Hover(null);canvas.gameObject.SetActive(visible);
            if(!visible){EventSystem.current?.SetSelectedGameObject(null);return;}
            Reposition();Render(CurrentPage);
        }
        public void Reposition()
        {
            Vector3 forward=Vector3.ProjectOnPlane(view.transform.forward,Vector3.up).normalized;
            if(forward.sqrMagnitude<.1f)forward=Vector3.forward;
            canvas.transform.position=view.transform.position+forward*1.08f-Vector3.up*.02f;
            canvas.transform.rotation=Quaternion.LookRotation(forward,Vector3.up);
        }
        public void Render(Page page)
        {
            if(WaitingForStudentName){RenderStudentName();return;}
            CurrentPage=page;Hover(null);conditions.Clear();status=transcript=volumeLabel=micLabel=noteStatus=null;message=null;quitArmed=false;
            if(content){content.gameObject.SetActive(false);Destroy(content.gameObject);}
            content=Rect("Menu content",canvas.transform,0,0,Wide,760);Surface(content,Panel);
            // Left rail: where you are, who is here, and the way back to the room.
            Box(0,0,Rail,760,RailColour);
            TextAt("Consultation",28,30,190,34,25,Ink,FontStyle.Bold);
            string who=!string.IsNullOrEmpty(session.PendingStudentName)?session.PendingStudentName+"\n(next conversation)":string.IsNullOrEmpty(session.StudentName)?"No student yet":session.StudentName;
            var student=TextAt(who,28,70,176,48,16,Muted);student.supportRichText=false;
            bool settings=page!=Page.Session&&page!=Page.Characters&&page!=Page.Notes;
            RailButton("Session","Session",138,()=>Render(Page.Session),page==Page.Session);
            RailButton("Clients","Characters & situations",198,()=>Render(Page.Characters),page==Page.Characters);
            RailButton("Notes","Notes",258,()=>Render(Page.Notes),page==Page.Notes);
            RailButton("Settings","Settings",318,()=>Render(Page.Settings),settings);
            var quit=ButtonAt("Quit game",20,630,188,40,()=>{},colour:RailColour);var quitText=quit.GetComponentInChildren<Text>();quitText.fontSize=16;quitText.color=Muted;
            quit.onClick.AddListener(()=>{if(quitArmed)Application.Quit();else{quitArmed=true;quitText.text="Press again to quit";}});
            ButtonAt("Return to room",20,684,188,52,()=>session.SetMenuOpen(false),active:settings||page==Page.Notes,colour:Raised);
            if(settings&&page!=Page.Preview&&page!=Page.Models)SettingsTabs(page);
            if(page==Page.Session)SessionPage();else if(page==Page.Characters)CharactersPage();else if(page==Page.Notes)NotesPage();else if(page==Page.Settings)SoundPage();else if(page==Page.Display)ComfortPage();else if(page==Page.Visuals)LookPage();else if(page==Page.Graphics)GraphicsPage();else if(page==Page.Rendering)AdvancedPage();else if(page==Page.Models)ModelsPage();else PreviewPage();
            Refresh();
        }
        const float Wide=1120,Rail=228,Left=264,Span=820;bool quitArmed;Text noteStatus;int notePage;
        static readonly Color RailColour=new Color(.120f,.162f,.150f);
        void Title(string title,string line=null){TextAt(title,Left,30,Span,40,30,Ink,FontStyle.Bold);if(line!=null)TextAt(line,Left,74,Span,28,18,Muted);}
        void RailButton(string label,string name,float y,Action action,bool active)
        {
            var b=ButtonAt(label,20,y,188,50,action,active:active,name:name,colour:RailColour);var t=b.GetComponentInChildren<Text>();t.alignment=TextAnchor.MiddleLeft;
        }
        void SettingsTabs(Page page)
        {
            Title("Settings");string[] names={"Sound","Comfort","Look","Graphics","Advanced"};Page[] pages={Page.Settings,Page.Display,Page.Visuals,Page.Graphics,Page.Rendering};
            for(int i=0;i<5;i++){var target=pages[i];ButtonAt(names[i],Left+i*165.6f,88,157.6f,46,()=>Render(target),active:page==target);}
        }
        // One choice from a few, shown side by side.
        void Choice(string label,string line,float y,string[] options,int current,Action<int> choose)
        {
            TextAt(label,Left,y,Span,28,21,Ink);TextAt(line,Left,y+28,Span,26,17,Muted);float w=(Span-(options.Length-1)*8)/options.Length;
            for(int i=0;i<options.Length;i++){int index=i;ButtonAt(options[i],Left+i*(w+8),y+60,w,48,()=>choose(index),active:i==current);}
        }
        // The same in a single line, for pages with several choices.
        void Row(string label,float y,string[] options,int current,Action<int> choose)
        {
            Box(Left,y,Span,66,Card);var t=TextAt(label,Left+20,y,300,66,21,Ink);t.alignment=TextAnchor.MiddleLeft;const float w=112;
            for(int i=0;i<options.Length;i++){int index=i;ButtonAt(options[i],Left+Span-10-(options.Length-i)*(w+6)+6,y+10,w,46,()=>choose(index),active:i==current,name:label+": "+options[i],colour:Raised);}
        }
        void Stepper(string text,float y,Action less,Action more,Func<bool> canLess=null,Func<bool> canMore=null,Action<Text> keep=null)
        {
            Box(Left,y,Span,66,Card);var t=TextAt(text,Left+20,y,560,66,21,Ink);t.alignment=TextAnchor.MiddleLeft;keep?.Invoke(t);
            ButtonAt("−",Left+Span-140,y+10,60,46,less,canLess,colour:Raised);ButtonAt("+",Left+Span-70,y+10,60,46,more,canMore,colour:Raised);
        }
        void SessionPage()
        {
            var current=session.CurrentScenario;Title(current.character_name,SituationTitle(current));
            Box(Left,122,Span,170,Card);TextAt("LAST REPLY",Left+22,138,400,22,14,Muted);
            transcript=TextAt("",Left+22,168,Span-44,112,23,Ink);
            status=TextAt("",Left,308,Span,50,18,Accent);status.supportRichText=false;
            if(session.IsSpeechAudition)
            {
                TextAt("Recorded voice test. Select a clip.",Left,366,Span,28,18,Muted);
                string[] commands={"neutral","angry","closer","compare"},labels={"Neutral","Angry","Milder anger","Compare all"};
                for(int i=0;i<commands.Length;i++){string command=commands[i];ButtonAt(labels[i],Left+i*207,400,199,56,()=>session.PlaySpeechAudition(command),()=>session.CanSubmit);}
            }
            else if(!UnityEngine.XR.XRSettings.isDeviceActive)
            {
                message=InputAt(Left,366,Span-166,84,session.Draft);message.onValueChanged.AddListener(value=>session.Draft=value);
                ButtonAt("Send",Left+Span-156,366,156,84,()=>{session.SetMenuOpen(false);session.Submit(session.Draft);},()=>session.CanSubmit&&!string.IsNullOrWhiteSpace(session.Draft));
                TextAt("Or hold Space in the room and speak.",Left,458,Span,26,17,Muted);
            }
            else TextAt("In the room, hold right A while you speak and release to send.\nHold left Y to dictate a private note.",Left,372,Span,76,21,Ink);
            ButtonAt(session.HasConversation?"Start again":"Begin conversation",Left,510,406,60,()=>session.StartScenario(current.id,session.ActiveAppearance),()=>session.CanSelect,active:!session.HasConversation);
            ButtonAt("Stop reply",Left+414,510,406,60,()=>session.Interrupt(false),()=>session.IsBusy);
            ButtonAt("Save session log",Left,684,406,52,session.ExportSessionLog,()=>session.CanExportSession,name:"Export session log");
            ButtonAt("Change student",Left+414,684,406,52,session.ChangeStudent,()=>session.CanChangeStudent);
        }
        void CharactersPage()
        {
            var catalog=session.Catalog;if(catalog.Find(pending)==null)pending=session.CurrentScenario.id;var selected=catalog.Find(pending);
            var characters=catalog.scenarios.GroupBy(s=>s.character_id).Select(g=>g.First()).ToArray();
            Title("Clients","Choose who you will talk to.");const int per=4;characterPage=Mathf.Clamp(characterPage,0,Mathf.Max(0,(characters.Length-1)/per));
            for(int i=characterPage*per;i<Mathf.Min(characters.Length,characterPage*per+per);i++)
            {
                var entry=characters[i];float x=Left+(i%per)*207;bool active=entry.character_id==selected.character_id;
                var b=ButtonAt(entry.character_name,x,122,199,196,()=>{pending=entry.id;appearance=entry.avatar_id;Render(Page.Characters);},active:active);
                var t=b.GetComponentInChildren<Text>();t.rectTransform.anchoredPosition=new Vector2(10,-150);t.rectTransform.sizeDelta=new Vector2(179,40);
                Portrait(entry,entry.avatar_id,x+36,134,127,127*1.0f);
            }
            if(characters.Length>per){ButtonAt("‹",Left+Span-108,70,50,40,()=>{characterPage--;Render(Page.Characters);},()=>characterPage>0);ButtonAt("›",Left+Span-50,70,50,40,()=>{characterPage++;Render(Page.Characters);},()=>characterPage<(characters.Length-1)/per);}
            Box(Left,334,Span,266,Card);
            var situations=catalog.scenarios.Where(s=>s.character_id==selected.character_id).ToArray();int at=Array.FindIndex(situations,s=>s.id==pending);
            TextAt(selected.character_name+", "+selected.age,Left+24,350,420,26,18,Accent);
            TextAt(SituationTitle(selected),Left+24,380,Span-180,38,26,Ink,FontStyle.Bold);
            if(situations.Length>1)
            {
                void Step(int by){var s=situations[(at+by+situations.Length)%situations.Length];pending=s.id;appearance=s.avatar_id;Render(Page.Characters);}
                ButtonAt("‹",Left+Span-190,352,50,44,()=>Step(-1),colour:Raised);ButtonAt("›",Left+Span-70,352,50,44,()=>Step(1),colour:Raised);
                var n=TextAt((at+1)+" / "+situations.Length,Left+Span-138,352,66,44,17,Muted);n.alignment=TextAnchor.MiddleCenter;
            }
            TextAt(DescriptionsHidden?"Discover their story through conversation.":selected.summary,Left+24,426,Span-48,104,20,Ink);
            TextAt(DescriptionsHidden?"Description hidden":selected.focus,Left+24,540,Span-48,48,17,Muted);
            status=TextAt("",Left,610,Span,60,17,Muted);
            ButtonAt(DescriptionsHidden?"Show descriptions":"Hide descriptions",Left,684,264,52,()=>SetDescriptionsHidden(!DescriptionsHidden));
            ButtonAt(session.CanSelect?"Start new conversation":"Preview character",Left+272,684,Span-272,52,()=>session.StartScenario(pending,appearance),()=>!session.IsSwitching&&session.HasAppearance(appearance),active:true);
        }
        void Portrait(ScenarioEntry entry,string look,float x,float y,float w,float h)
        {
            var texture=Resources.Load<Texture2D>("Menu/"+look)??Resources.Load<Texture2D>("Menu/"+entry.character_id);if(!texture)return;
            var photo=Rect("Portrait",content,x,y,w,h).gameObject.AddComponent<RawImage>();photo.texture=texture;photo.raycastTarget=false;
            photo.uvRect=entry.character_id=="alex"&&!look.StartsWith("metahuman-")?new Rect(.28f,.16f,.44f,.7f):new Rect(0,0,1,1);
        }
        void NotesPage()
        {
            Title("Notes","Private. Saved with your session log and never shown to the client.");const float list=524;const int per=5;
            int pages=Mathf.Max(1,(session.Notes.Count+per-1)/per);notePage=Mathf.Clamp(notePage,0,pages-1);
            if(session.Notes.Count==0){Box(Left,122,list,120,Card);TextAt(UnityEngine.XR.XRSettings.isDeviceActive?"No notes yet. In the room, hold left Y to dictate one, or pick up the pen and write on the clipboard.":"No notes yet. Type one below, hold B in the room to dictate, or press N to write on the clipboard.",Left+20,138,list-40,96,19,Muted);}
            for(int i=0;i<per;i++)
            {
                // Newest first.
                int index=session.Notes.Count-1-notePage*per-i;if(index<0)break;var note=session.Notes[index];float y=122+i*76;Box(Left,y,list,68,Card);
                int seconds=(int)note.seconds;TextAt((seconds/60)+":"+(seconds%60).ToString("00"),Left+16,y+10,60,24,16,Accent);
                var t=TextAt(note.text,Left+76,y+8,list-146,54,17,Ink);t.supportRichText=false;ButtonAt("×",Left+list-56,y+12,44,44,()=>session.RemoveNote(note),colour:Raised,name:"Remove note");
            }
            if(pages>1){ButtonAt("‹",Left,506,50,40,()=>{notePage--;Render(Page.Notes);},()=>notePage>0);ButtonAt("›",Left+58,506,50,40,()=>{notePage++;Render(Page.Notes);},()=>notePage<pages-1);TextAt((notePage+1)+" / "+pages,Left+122,514,100,26,17,Muted);}
            if(!UnityEngine.XR.XRSettings.isDeviceActive)
            {
                var field=InputAt(Left,560,list-134,100,session.NoteDraft);field.gameObject.name="Note";((Text)field.placeholder).text="Write a note…";field.onValueChanged.AddListener(value=>session.NoteDraft=value);
                ButtonAt("Save note",Left+list-124,560,124,100,()=>{var text=session.NoteDraft;session.NoteDraft="";field.text="";session.AddNote(text,"typed");},()=>session.CanTakeNotes&&!string.IsNullOrWhiteSpace(session.NoteDraft));
            }
            noteStatus=TextAt("",Left,684,list,50,17,Accent);
            var pad=session.Props?session.Props.Notes:null;if(!pad)return;
            float px=Left+list+20,pw=Span-list-20;Box(px,122,pw,pw*1.4167f+16,Card);
            var page=Rect("Handwritten page",content,px+8,130,pw-16,(pw-16)*1.4167f).gameObject.AddComponent<RawImage>();page.texture=pad.Texture;page.raycastTarget=false;
            float below=130+(pw-16)*1.4167f+24;ButtonAt("‹",px,below,60,46,()=>{pad.Turn(-1);Render(Page.Notes);},()=>pad.Page>0,name:"Previous page");ButtonAt("›",px+pw-60,below,60,46,()=>{pad.Turn(1);Render(Page.Notes);},()=>pad.Page<NotePad.Pages-1,name:"Next page");
            var number=TextAt("Clipboard "+(pad.Page+1)+" / "+NotePad.Pages,px+62,below,pw-124,46,17,Muted);number.alignment=TextAnchor.MiddleCenter;
        }
        void SoundPage()
        {
            Stepper("",164,()=>{session.SetVolume(session.SpeechVolume-.1f);Refresh();},()=>{session.SetVolume(session.SpeechVolume+.1f);Refresh();},keep:t=>volumeLabel=t);
            Box(Left,250,Span,92,Card);TextAt("MICROPHONE",Left+20,262,400,20,14,Muted);micLabel=TextAt("",Left+20,290,Span-180,42,19,Ink);
            ButtonAt("Next",Left+Span-130,271,110,50,()=>{session.NextMicrophone();Refresh();},()=>!session.IsRecording&&Microphone.devices.Length>1,colour:Raised);
            Choice("Subtitles","Shown below the client while they speak.",372,new[]{"On","Off"},session.SubtitlesEnabled?0:1,i=>{session.SetSubtitles(i==0);Render(Page.Settings);});
            TextAt(UnityEngine.XR.XRSettings.isDeviceActive?"Right A: hold to speak     Left Y: hold to dictate a note     Right B: menu\nGrip: pick up     Right trigger with the pen: erase     Left X: recentre":"Space: hold to speak     B: hold to dictate a note     N: clipboard     Esc: menu\nLeft mouse: pick up or write     Shift: erase     Right mouse: look around",Left,540,Span,70,17,Muted);
        }
        void ComfortPage()
        {
            ButtonAt("Recentre seated view",Left,164,Span,56,()=>{session.Recenter();Show(true);});
            Choice("Client movement","How often clients gesture, nod and shift in the chair.",250,new[]{"Calm","Natural","Lively"},(int)MovementRhythm.Level,i=>{MovementRhythm.Set((MovementLevel)i);Render(Page.Display);});
            bool headset=UnityEngine.XR.XRSettings.isDeviceActive;
            ButtonAt("Client walks in and out: "+(session.WalksInAndOut?"On":"Off"),Left,headset?390:612,Span,52,()=>{session.SetWalking(!session.WalksInAndOut);Render(Page.Display);});
            if(headset)return;
            Choice("Window","F11 switches at any time.",390,new[]{"Full screen","Window"},session.Borderless?0:1,i=>{session.SetBorderless(i==0);Render(Page.Display);});
            Stepper("Subtitle size  "+session.DesktopSubtitleSize,530,()=>{session.SetDesktopSubtitleSize(session.DesktopSubtitleSize-2);Render(Page.Display);},()=>{session.SetDesktopSubtitleSize(session.DesktopSubtitleSize+2);Render(Page.Display);});
            Stepper("Field of view  "+session.FieldOfView+"°",672,()=>{session.SetFieldOfView(session.FieldOfView-5);Render(Page.Display);},()=>{session.SetFieldOfView(session.FieldOfView+5);Render(Page.Display);});
        }
        void LookPage()
        {
            var visuals=session.Visuals;
            Choice("Colour style",ConsultationVisuals.Descriptions[visuals.Preset],160,ConsultationVisuals.Names,visuals.Preset,i=>{visuals.Select(i,visuals.Strength,visuals.Glow);Render(Page.Visuals);});
            string light=visuals.Brightness==0?"Normal":(visuals.Brightness>0?"+":"−")+Mathf.Abs(visuals.Brightness);
            Stepper("Brightness  "+light,296,()=>{visuals.SetBrightness(visuals.Brightness-1);Render(Page.Visuals);},()=>{visuals.SetBrightness(visuals.Brightness+1);Render(Page.Visuals);},()=>visuals.Brightness>-ConsultationVisuals.MaxBrightness,()=>visuals.Brightness<ConsultationVisuals.MaxBrightness);
            if(visuals.Preset==0)return;
            Stepper("Style strength  "+Mathf.RoundToInt(visuals.Strength*100)+"%",370,()=>{visuals.Select(visuals.Preset,visuals.Strength-.1f,visuals.Glow);Render(Page.Visuals);},()=>{visuals.Select(visuals.Preset,visuals.Strength+.1f,visuals.Glow);Render(Page.Visuals);},()=>visuals.Strength>0,()=>visuals.Strength<1);
            ButtonAt("Soft glow: "+(visuals.Glow?"On":"Off"),Left,444,Span,52,()=>{visuals.Select(visuals.Preset,visuals.Strength,!visuals.Glow);Render(Page.Visuals);});
        }
        void GraphicsPage()
        {
            bool headset=UnityEngine.XR.XRSettings.isDeviceActive;void Again()=>Render(Page.Graphics);
            Choice("Quality",RenderQuality.Descriptions[RenderQuality.Level],160,RenderQuality.Names,RenderQuality.Level,i=>{RenderQuality.Set(i);Again();});
            Stepper("Resolution  "+RenderQuality.Resolution+"%",290,()=>{RenderQuality.SetResolution(RenderQuality.Resolution-5);Again();},()=>{RenderQuality.SetResolution(RenderQuality.Resolution+5);Again();},()=>RenderQuality.Resolution>RenderQuality.MinResolution,()=>RenderQuality.Resolution<RenderQuality.MaxResolution);
            Row("Edge smoothing",364,RenderQuality.SmoothingNames,RenderQuality.Smoothing,i=>{RenderQuality.SetSmoothing(i);Again();});
            Row("Shadows",438,RenderQuality.ShadowNames,RenderQuality.Shadows,i=>{RenderQuality.SetShadows(i);Again();});
            Row("Contact shading",512,RenderQuality.ContactNames,RenderQuality.Contact,i=>{RenderQuality.SetContact(i);Again();});
            Row("Reflections",586,RenderQuality.ReflectionNames,RenderQuality.Reflections,i=>{RenderQuality.SetReflections(i);Again();});
            ButtonAt("Show frame rate: "+(session.FrameRateShown?"On":"Off"),Left,684,headset?Span:406,52,()=>{session.ShowFrameRate(!session.FrameRateShown);Again();});
            if(!headset)ButtonAt("Frame limit: "+(session.FrameLimit>0?session.FrameLimit.ToString():"None"),Left+414,684,406,52,()=>{session.SetFrameLimit(session.FrameLimit==60?120:session.FrameLimit==120?0:60);Again();});
        }
        void AdvancedPage()
        {
            TextAt("For setup and testing. A conversation does not need any of these.",Left,150,Span,28,18,Muted);float half=406,right=Left+414;
            ButtonAt("Dialogue model",Left,192,half,54,()=>{Render(Page.Models);session.RefreshModels();});ButtonAt("Reconnect",right,192,half,54,()=>session.Reconnect(),()=>!session.IsSwitching);
            ButtonAt("Character preview",Left,254,half,54,()=>Render(Page.Preview));
            var look=session.Appearances.FirstOrDefault(a=>a.id==appearance);
            ButtonAt("Appearance: "+(look?.label??"Unavailable"),right,254,half,54,()=>{int n=Array.FindIndex(session.Appearances,a=>a.id==appearance);appearance=session.Appearances[(n+1)%session.Appearances.Length].id;Render(Page.Rendering);},()=>session.Appearances.Length>1);
            if(session.Room)ButtonAt("Room detail: "+(session.Room.Enhanced?"Enhanced":"Original"),Left,316,half,54,()=>{session.Room.SetEnhanced(!session.Room.Enhanced);Render(Page.Rendering);});
            ButtonAt("Bounced lighting: "+(session.Bounce&&session.Bounce.Active?"On":"Off"),right,316,half,54,()=>{session.Bounce.SetRequested(!session.Bounce.Requested);Render(Page.Rendering);},()=>session.Bounce&&session.Bounce.Available&&session.Room.Enhanced);
            ButtonAt("Skin shading: "+(session.NaturalSkin?"Natural":"Original"),Left,378,half,54,()=>{session.SetNaturalSkin(!session.NaturalSkin);Render(Page.Rendering);});
            TextAt("The appearance applies to the next conversation you start from Clients.",Left,446,Span,26,17,Muted);
            status=TextAt("",Left,500,Span,60,17,Accent);TextAt(session.Providers,Left,590,Span,60,16,Muted);
        }
        void PreviewPage()
        {
            Title("Character preview","See an expression without starting a conversation.");
            Stepper("Intensity  "+Mathf.RoundToInt(session.PreviewIntensity*100)+"%",122,()=>{session.PreviewIntensity=Mathf.Clamp01(session.PreviewIntensity-.1f);Render(Page.Preview);},()=>{session.PreviewIntensity=Mathf.Clamp01(session.PreviewIntensity+.1f);Render(Page.Preview);});
            var moods=EmotionLibrary.Catalog.emotions;for(int i=0;i<moods.Length;i++){var mood=moods[i];ButtonAt(mood.label,Left+(i%4)*207,212+(i/4)*56,199,48,()=>{session.PreviewEmotion(mood.name);session.SetMenuOpen(false);});}
            ButtonAt("Back",Left,684,Span,52,()=>Render(Page.Rendering));
        }
        void ModelsPage()
        {
            Title("Dialogue model","Changes apply between replies. Your conversation is kept.");var models=session.Models;
            if(models?.models!=null)for(int i=0;i<models.models.Length;i++)
            {
                var model=models.models[i];float y=130+i*112;Box(Left,y,Span,100,Card);
                ButtonAt(model.label+(models.current==model.id?"  ✓":!model.installed?" (not installed)":""),Left+14,y+20,340,60,()=>session.ChangeModel(model.id),()=>session.CanChangeModel&&model.installed&&models.enabled&&!models.switching&&models.current!=model.id,active:models.current==model.id,colour:Raised);
                var t=TextAt(model.description,Left+376,y+10,Span-396,80,18,Muted);t.alignment=TextAnchor.MiddleLeft;
            }
            else TextAt("Loading models…",Left,130,Span,40,22,Ink);
            status=TextAt("",Left,600,Span,60,17,Accent);ButtonAt("Back",Left,684,Span,52,()=>Render(Page.Rendering));
        }
        void Update(){if(!Visible)return;if(WaitingForStudentName)UpdateStudentName();else Refresh();}
        public void SetDescriptionsHidden(bool hidden)
        {
            DescriptionsHidden=hidden;PlayerPrefs.SetInt("HideCharacterDescriptions",hidden?1:0);PlayerPrefs.Save();
            if(Visible)Render(CurrentPage);
        }
        string SituationTitle(ScenarioEntry entry)
        {
            if(!DescriptionsHidden)return entry.title;
            var situations=session.Catalog.scenarios.Where(s=>s.character_id==entry.character_id).ToArray();
            return "Case "+(Array.FindIndex(situations,s=>s.id==entry.id)+1);
        }
        void Refresh()
        {
            if(status)status.text=CurrentPage==Page.Session&&!string.IsNullOrEmpty(session.SessionExportStatus)?session.SessionExportStatus:CurrentPage==Page.Session&&session.IsBusy&&!session.IsSwitching?"Conversation paused. Return to the room to continue.":session.Status;
            if(transcript)transcript.text=string.IsNullOrWhiteSpace(session.Subtitle)?"Take a moment. Begin when you are ready.":session.Subtitle;
            if(noteStatus)noteStatus.text=session.NoteStatus;
            if(volumeLabel)volumeLabel.text="Speech volume  "+Mathf.RoundToInt(session.SpeechVolume*100)+"%";
            if(micLabel)micLabel.text=session.MicrophoneName;
            foreach(var item in conditions)if(item.button)item.button.interactable=item.enabled();
        }
        public void Hover(WorldButton target)
        {
            if(target==hovered)return;
            var data=new PointerEventData(EventSystem.current);
            if(hovered)hovered.GetComponent<Button>()?.OnPointerExit(data);
            hovered=target;if(hovered)hovered.GetComponent<Button>()?.OnPointerEnter(data);
        }
        RectTransform Rect(string name,Transform parent,float x,float y,float w,float h)
        {
            var go=new GameObject(name,typeof(RectTransform));go.layer=5;var r=go.GetComponent<RectTransform>();r.SetParent(parent,false);r.anchorMin=r.anchorMax=new Vector2(0,1);r.pivot=new Vector2(0,1);r.anchoredPosition=new Vector2(x,-y);r.sizeDelta=new Vector2(w,h);return r;
        }
        void Box(float x,float y,float w,float h,Color color)=>Surface(Rect("Card",content,x,y,w,h),color);
        static Sprite rounded;
        // Rounded panels from one small generated shape.
        static Image Surface(RectTransform rect,Color color)
        {
            if(!rounded)
            {
                const int n=48,r=20;var t=new Texture2D(n,n,TextureFormat.RGBA32,false){name="Rounded panel",wrapMode=TextureWrapMode.Clamp};
                for(int y=0;y<n;y++)for(int x=0;x<n;x++)
                {
                    float dx=Mathf.Max(0,Mathf.Max(r-x-.5f,x+.5f-(n-r))),dy=Mathf.Max(0,Mathf.Max(r-y-.5f,y+.5f-(n-r)));
                    t.SetPixel(x,y,new Color(1,1,1,Mathf.Clamp01(r+.5f-Mathf.Sqrt(dx*dx+dy*dy))));
                }
                t.Apply();rounded=Sprite.Create(t,new Rect(0,0,n,n),Vector2.one*.5f,100,0,SpriteMeshType.FullRect,new Vector4(r,r,r,r));
            }
            var image=rect.gameObject.AddComponent<Image>();image.sprite=rounded;image.type=Image.Type.Sliced;image.pixelsPerUnitMultiplier=1.5f;image.color=color;return image;
        }
        Text TextAt(string value,float x,float y,float w,float h,int size,Color color,FontStyle style=FontStyle.Normal,Transform parent=null)
        {
            var t=Rect(value,parent?parent:content,x,y,w,h).gameObject.AddComponent<Text>();t.font=font;t.text=value;t.fontSize=size;t.color=color;t.fontStyle=style;t.raycastTarget=false;t.horizontalOverflow=HorizontalWrapMode.Wrap;t.verticalOverflow=VerticalWrapMode.Truncate;return t;
        }
        Button ButtonAt(string label,float x,float y,float w,float h,Action action,Func<bool> enabled=null,bool active=false,string name=null,Color? colour=null)
        {
            var r=Rect(name??label,content,x,y,w,h);var image=Surface(r,active?Accent:colour??Card);
            var button=r.gameObject.AddComponent<Button>();button.targetGraphic=image;var colors=button.colors;colors.highlightedColor=new Color(.82f,.93f,.75f);colors.pressedColor=new Color(.58f,.73f,.53f);colors.disabledColor=new Color(.4f,.4f,.4f,.55f);button.colors=colors;
            button.onClick.AddListener(()=>action());
            var text=TextAt(label,12,0,w-24,h,20,active?Panel:Ink,FontStyle.Normal,r);text.alignment=TextAnchor.MiddleCenter;
            var collider=r.gameObject.AddComponent<BoxCollider>();collider.size=new Vector3(w,h,8);collider.center=new Vector3(w*.5f,-h*.5f,0);
            r.gameObject.AddComponent<WorldButton>().Clicked=()=>{if(button.interactable)button.onClick.Invoke();};
            if(enabled!=null)conditions.Add((button,enabled));return button;
        }
        InputField InputAt(float x,float y,float w,float h,string text)
        {
            var r=Rect("Message",content,x,y,w,h);Surface(r,new Color(.120f,.162f,.150f));
            var field=r.gameObject.AddComponent<InputField>();field.textComponent=TextAt("",16,12,w-32,h-24,22,Ink,parent:r);
            field.placeholder=TextAt("Type a message…",16,12,w-32,h-24,22,Muted,parent:r);field.lineType=InputField.LineType.MultiLineNewline;field.characterLimit=2000;field.text=text;return field;
        }
    }
}
