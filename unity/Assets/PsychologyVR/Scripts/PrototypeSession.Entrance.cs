using System;
using UnityEngine;

namespace PsychologyVR
{
    // The client comes in through the door when a conversation starts, and leaves by it
    // when they end the session. Looks without a full skeleton stay seated, as before.
    public partial class PrototypeSession
    {
        RoomDoor door;MetaHumanJointRig clientRig;AudioSource steps;
        internal RoomDoor Door=>door;
        internal ClientWalk Walk=>clientRig?clientRig.Walk:null;
        public bool WalksInAndOut {get;private set;}=true;
        // The opening line waits for this; the answer itself is prepared during the walk.
        public bool ClientMoving=>Walk!=null&&Walk.Active;
        public bool ClientAway=>Walk!=null&&Walk.State==ClientWalk.Phase.Away;
        float leaveDelay;

        public void SetWalking(bool value){WalksInAndOut=value;PlayerPrefs.SetInt("WalkInAndOut",value?1:0);PlayerPrefs.Save();if(!value)SeatClient();}
        void InitializeDoor(GameObject room)
        {
            WalksInAndOut=PlayerPrefs.GetInt("WalkInAndOut",1)==1;
            door=room.AddComponent<RoomDoor>();if(!door.Build()){Destroy(door);door=null;}
        }
        void PrepareClient(GameObject character)
        {
            // A new character always starts in the chair; WalkIn() then moves them to the door.
            leaveDelay=0;if(door)door.Shut();clientRig=character.GetComponent<MetaHumanJointRig>();steps=null;
            if(Walk==null)return;
            steps=RoomSounds.Source("Footsteps",character.transform,new Vector3(0,.05f,0));
            Walk.FloorHeight=p=>Mathf.Abs(p.x)<1.55f&&Mathf.Abs(p.z-.22f)<1.55f?.019f:0;
            Walk.Footstep=(at,strength)=>
            {
                bool rug=Mathf.Abs(at.x)<1.55f&&Mathf.Abs(at.z-.22f)<1.55f;steps.pitch=UnityEngine.Random.Range(.92f,1.08f)*(rug?.8f:1);
                steps.PlayOneShot(RoomSounds.Step,Mathf.Clamp01(strength*(rug?.28f:.55f)));
            };
            Walk.Arrived=()=>{clientRig.AutomaticGestures=true;Debug.Log("CLIENT_SEATED");};
            Walk.Left=()=>{actor.SetActive(false);Debug.Log("CLIENT_LEFT");};
        }
        // Without a door in the room model the client simply appears in the chair.
        internal bool WalkIn()
        {
            if(!WalksInAndOut||Walk==null||!door)return false;
            SeatClient();if(chairCushions)chairCushions.ClearSeat();clientRig.AutomaticGestures=false;
            Walk.Enter(door,WalkStyle.For(performance?performance.Emotion:"neutral",false),actor.transform.position,actor.transform.rotation);
            Debug.Log("CLIENT_ENTERS");return true;
        }
        internal bool WalkOut()
        {
            if(!WalksInAndOut||Walk==null||!door||Walk.State!=ClientWalk.Phase.Seated)return false;
            clientRig.StopGesture(true);clientRig.AutomaticGestures=false;
            Walk.Leave(door,WalkStyle.For(performance?performance.Emotion:"angry",true));
            Debug.Log("CLIENT_LEAVES emotion="+(performance?performance.Emotion:"none"));return true;
        }
        internal void SeatClient()
        {
            leaveDelay=0;if(Walk==null)return;
            if(!actor.activeSelf)actor.SetActive(true);
            if(door)door.Shut();if(Walk.State==ClientWalk.Phase.Seated)return;
            Walk.Cancel();clientRig.RestartSeatedIdle();clientRig.AutomaticGestures=true;
        }
        string WalkStatus()
        {
            if(Walk==null||!Walk.Active)return null;string name=CurrentScenario.character_name;
            return Walk.State==ClientWalk.Phase.Entering||Walk.State==ClientWalk.Phase.Sitting?name+" is coming in…":name+" is leaving…";
        }
        void UpdateClientWalk()
        {
            // Wait until the last words have been played, then a moment longer.
            if(!SessionEnded||busy||IsSwitching||paused||voice&&voice.isPlaying||Walk==null||Walk.State!=ClientWalk.Phase.Seated){leaveDelay=0;return;}
            leaveDelay+=Time.deltaTime;if(leaveDelay>.55f){leaveDelay=0;WalkOut();}
        }
    }
}
