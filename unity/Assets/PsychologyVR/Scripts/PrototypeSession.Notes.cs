using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Networking;
using UnityEngine.XR;
using CommonUsages=UnityEngine.XR.CommonUsages;

namespace PsychologyVR
{
    [Serializable] public class NoteRequest {public string session_id,text,source,note_id,png_base64;public float elapsed_seconds;public int page;}
    [Serializable] public class NoteReply {public bool ok;public string note_id,text,error;}
    public sealed class NoteEntry {public string id,text,source;public float seconds;}

    // The student's private notes. They go to the session log only, never to the client.
    public partial class PrototypeSession
    {
        public PropInteraction Props {get;private set;}
        public readonly List<NoteEntry> Notes=new List<NoteEntry>();
        public string NoteStatus {get;private set;}="";
        public string NoteDraft {get;set;}="";
        public bool CanTakeNotes=>!string.IsNullOrEmpty(sessionId)&&!string.IsNullOrEmpty(StudentName)&&!IsSwitching;
        public bool DictatingNote=>recording&&recordingNote;
        bool recordingNote,noteHeld,savingPage;float conversationStarted;

        void InitializeProps(GameObject room)
        {
            Props=new GameObject("Desk objects").AddComponent<PropInteraction>();
            Props.Initialize(playerAvatar,view,room);Props.Blocked=()=>MenuOpen;Bounce?.RegisterAvatar(Props.gameObject);
        }
        float ConversationSeconds=>HasConversation?Mathf.Max(0,Time.realtimeSinceStartup-conversationStarted):0;

        IEnumerator PostNote(string path,NoteRequest body,Action<NoteReply> done)
        {
            // Not tied to the reply in progress: stopping the client must not lose a note.
            using(var request=new UnityWebRequest(serviceUrl+path,"POST"))
            {
                request.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(body)));request.downloadHandler=new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type","application/json");request.timeout=60;yield return request.SendWebRequest();
                done(request.result==UnityWebRequest.Result.Success?JsonUtility.FromJson<NoteReply>(request.downloadHandler.text):null);
            }
        }
        public void AddNote(string text,string source)
        {
            if(string.IsNullOrWhiteSpace(text))return;
            if(!CanTakeNotes){NoteStatus="Start a conversation first. Notes are saved with its log.";return;}
            StartCoroutine(SaveNote(text.Trim(),source));
        }
        IEnumerator SaveNote(string text,string source)
        {
            string key=sessionId;float seconds=ConversationSeconds;NoteStatus="Saving note…";NoteReply reply=null;
            yield return PostNote("/session/note",new NoteRequest{session_id=key,text=text,source=source,elapsed_seconds=seconds},value=>reply=value);
            if(reply==null||!reply.ok){NoteStatus="The note was not saved. Check the local service and try again.";if(source=="typed"&&NoteDraft=="")NoteDraft=text;yield break;}
            if(key!=sessionId)yield break;
            Notes.Add(new NoteEntry{id=reply.note_id,text=reply.text,source=source,seconds=seconds});NoteStatus="Note saved.";RefreshNotesPage();
        }
        public void RemoveNote(NoteEntry note){StartCoroutine(DeleteNote(note));}
        IEnumerator DeleteNote(NoteEntry note)
        {
            string key=sessionId;NoteReply reply=null;yield return PostNote("/session/note/remove",new NoteRequest{session_id=key,note_id=note.id},value=>reply=value);
            if(reply==null){NoteStatus="The note could not be removed.";yield break;}
            Notes.Remove(note);NoteStatus="Note removed from this list. The log keeps a record of it.";RefreshNotesPage();
        }
        void RefreshNotesPage(){if(MenuOpen&&menu.CurrentPage==ConsultationMenu.Page.Notes&&!NamePromptOpen)menu.Render(ConsultationMenu.Page.Notes);}

        void UpdateNotes()
        {
            InputDevices.GetDeviceAtXRNode(XRNode.LeftHand).TryGetFeatureValue(CommonUsages.secondaryButton,out bool held);
            var keyboard=Keyboard.current;if(keyboard!=null&&!MenuOpen)held|=keyboard.bKey.isPressed;
            if(held&&!noteHeld)StartNoteDictation();if(!held&&noteHeld&&DictatingNote)EndRecording();noteHeld=held;
            if(!savingPage&&CanTakeNotes&&Props&&Props.Notes&&Props.Notes.PageToSave(false)>=0)StartCoroutine(SavePages(sessionId,false));
        }
        void StartNoteDictation()
        {
            if(recording||MenuOpen)return;
            if(!CanTakeNotes){Status=NoteStatus="Start a conversation before taking notes.";return;}
            recordingNote=BeginMicrophone();if(recordingNote)Status="Private note… release when finished. The client does not hear this.";
        }
        IEnumerator TranscribeNote(byte[] wav)
        {
            string text=null;string before=busy?null:Status="Writing your note…";
            using(var request=new UnityWebRequest(serviceUrl+"/transcribe","POST"))
            {
                request.uploadHandler=new UploadHandlerRaw(Encoding.UTF8.GetBytes(JsonUtility.ToJson(new RequestBody{wav_base64=Convert.ToBase64String(wav)})));request.downloadHandler=new DownloadHandlerBuffer();
                request.SetRequestHeader("Content-Type","application/json");request.timeout=60;yield return request.SendWebRequest();
                if(request.result==UnityWebRequest.Result.Success)text=JsonUtility.FromJson<Transcript>(request.downloadHandler.text).text;
            }
            string result;
            if(string.IsNullOrWhiteSpace(text))result=text==null?"The note could not be transcribed.":"No speech detected. Try the note again.";
            else{yield return SaveNote(text.Trim(),"dictated");result=NoteStatus;}
            NoteStatus=result;if(before!=null&&!busy&&!recording)Status=result+" Hold Space / right A to speak.";
        }
        IEnumerator SavePages(string key,bool all)
        {
            while(savingPage)yield return null;
            savingPage=true;
            try
            {
                int page;
                while(Props&&(page=Props.Notes.PageToSave(all))>=0)
                {
                    var work=Props.Notes.Encode(page);while(!work.IsCompleted)yield return null;
                    if(work.IsFaulted){Debug.LogWarning("NOTE_PAGE_FAILED "+work.Exception?.GetBaseException().GetType().Name);yield break;}
                    NoteReply reply=null;yield return PostNote("/session/note/page",new NoteRequest{session_id=key,page=page+1,png_base64=Convert.ToBase64String(work.Result)},value=>reply=value);
                    if(reply==null||!reply.ok){Props.Notes.MarkUnsaved(page);NoteStatus="Handwritten page not saved yet.";yield break;}
                    NoteStatus="Handwritten page "+(page+1)+" saved.";Debug.Log("NOTE_PAGE_SAVED page="+(page+1));
                }
            }
            finally{savingPage=false;}
        }
        // Finish the old student's pages before their session closes, then start a clean pad.
        IEnumerator FinishNotes()
        {
            if(!Props||string.IsNullOrEmpty(StudentName)||string.IsNullOrEmpty(sessionId))yield break;
            yield return SavePages(sessionId,true);
            if(Props.Notes.PageToSave(true)<0){Props.Notes.Clear();}
            else Status="The last handwritten page could not be saved, so it stays on the clipboard.";
        }
    }
}
