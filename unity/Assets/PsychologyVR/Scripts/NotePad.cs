using System;
using System.Threading.Tasks;
using Unity.Collections;
using UnityEngine;

namespace PsychologyVR
{
    // Paper on the clipboard. The pen draws straight onto the page picture.
    public sealed class NotePad : MonoBehaviour
    {
        public const int Width=768,Height=1088,Pages=6;
        const int Footer=84;
        public static readonly Vector2 PaperSize=new Vector2(.200f,.2833f);
        static readonly Color32 Paper=new Color32(250,247,238,255),Rule=new Color32(190,203,214,255),Margin=new Color32(224,168,156,255),Ink=new Color32(28,42,84,255),Print=new Color32(120,122,118,255);
        readonly Color32[][] pages=new Color32[Pages][];readonly bool[] inked=new bool[Pages],dirty=new bool[Pages];readonly float[] changed=new float[Pages];
        Texture2D texture;Vector2 last;bool drawing,waitForLift,refresh;Color32[] blank;int blankPage=-1;
        public int Page {get;private set;}
        public bool HasInk(int page)=>inked[page];
        public Texture2D Texture=>texture;
        public void Initialize(Material material)
        {
            texture=new Texture2D(Width,Height,TextureFormat.RGBA32,false){name="Note page",wrapMode=TextureWrapMode.Clamp,filterMode=FilterMode.Trilinear,anisoLevel=8};
            material.SetTexture("_BaseMap",texture);Clear();
        }
        public void Clear()
        {
            for(int i=0;i<Pages;i++){pages[i]=null;inked[i]=dirty[i]=false;}
            Page=0;drawing=false;Show();
        }
        Color32[] Blank(int page)
        {
            var p=new Color32[Width*Height];
            for(int y=0;y<Height;y++)for(int x=0;x<Width;x++)p[y*Width+x]=y>Footer&&y<Height-70&&(y-Footer)%44<2?Rule:x>78&&x<81&&y>Footer?Margin:Paper;
            // Page dots and arrows, touched with the pen to turn the page.
            for(int i=0;i<Pages;i++){float cx=Width*.5f+(i-(Pages-1)*.5f)*40;Dot(p,cx,42,i==page?9:5,Print);}
            if(page>0){Line(p,new Vector2(74,62),new Vector2(50,42),3,Print);Line(p,new Vector2(50,42),new Vector2(74,22),3,Print);}
            if(page<Pages-1){Line(p,new Vector2(Width-74,62),new Vector2(Width-50,42),3,Print);Line(p,new Vector2(Width-50,42),new Vector2(Width-74,22),3,Print);}
            return p;
        }
        void Show()
        {
            if(pages[Page]==null)pages[Page]=Blank(Page);refresh=true;
        }
        public void Turn(int step)
        {
            int next=Mathf.Clamp(Page+step,0,Pages-1);if(next==Page)return;Page=next;drawing=false;Show();
        }
        static void Dot(Color32[] p,float cx,float cy,float radius,Color32 colour)
        {
            int x0=Mathf.Max(0,(int)(cx-radius-1)),x1=Mathf.Min(Width-1,(int)(cx+radius+1)),y0=Mathf.Max(0,(int)(cy-radius-1)),y1=Mathf.Min(Height-1,(int)(cy+radius+1));
            for(int y=y0;y<=y1;y++)for(int x=x0;x<=x1;x++)
            {
                float cover=Mathf.Clamp01(radius+.5f-Mathf.Sqrt((x-cx)*(x-cx)+(y-cy)*(y-cy)));if(cover<=0)continue;
                int i=y*Width+x;var under=p[i];
                // Darkest coverage wins, so overlapping dots keep a smooth edge.
                p[i]=new Color32((byte)Mathf.Min(under.r,under.r+(colour.r-under.r)*cover),(byte)Mathf.Min(under.g,under.g+(colour.g-under.g)*cover),(byte)Mathf.Min(under.b,under.b+(colour.b-under.b)*cover),255);
            }
        }
        static void Line(Color32[] p,Vector2 a,Vector2 b,float radius,Color32 colour)
        {
            int steps=Mathf.Max(1,Mathf.CeilToInt(Vector2.Distance(a,b)/(radius*.5f)));for(int i=0;i<=steps;i++){var c=Vector2.Lerp(a,b,(float)i/steps);Dot(p,c.x,c.y,radius,colour);}
        }
        void Rub(Vector2 at,float radius)
        {
            var p=pages[Page];int reach=(int)radius;if(blankPage!=Page||blank==null){blank=Blank(Page);blankPage=Page;}
            for(int y=Mathf.Max(Footer,(int)at.y-reach);y<=Mathf.Min(Height-1,(int)at.y+reach);y++)for(int x=Mathf.Max(0,(int)at.x-reach);x<=Mathf.Min(Width-1,(int)at.x+reach);x++)
                if((x-at.x)*(x-at.x)+(y-at.y)*(y-at.y)<radius*radius)p[y*Width+x]=blank[y*Width+x];
        }
        // uv runs from the bottom left to the top right of the page.
        public bool Touch(Vector2 uv,bool erase)
        {
            if(uv.x<0||uv.x>1||uv.y<0||uv.y>1){drawing=false;return false;}
            var at=new Vector2(uv.x*Width,uv.y*Height);
            if(at.y<Footer&&!drawing)
            {
                if(!waitForLift){waitForLift=true;if(at.x<150)Turn(-1);else if(at.x>Width-150)Turn(1);}
                return false;
            }
            if(waitForLift)return false;
            at.y=Mathf.Max(at.y,Footer+3);
            // Light smoothing removes hand tremor without lagging behind the pen.
            if(drawing)at=Vector2.Lerp(last,at,.65f);
            if(erase)Rub(at,20);else{Line(pages[Page],drawing?last:at,at,2.1f,Ink);inked[Page]=true;}
            bool moved=!drawing||(at-last).sqrMagnitude>.2f;last=at;drawing=true;refresh=true;dirty[Page]=true;changed[Page]=Time.unscaledTime;return moved;
        }
        public void Lift(){drawing=false;waitForLift=false;}
        void LateUpdate()
        {
            if(!refresh)return;refresh=false;texture.GetRawTextureData<Color32>().CopyFrom(pages[Page]);texture.Apply(false);
        }
        // The next page that has been left alone long enough to save, or any page when finishing.
        public int PageToSave(bool now)
        {
            for(int i=0;i<Pages;i++)if(dirty[i]&&inked[i]&&(now||!drawing&&Time.unscaledTime-changed[i]>3))return i;return -1;
        }
        public Task<byte[]> Encode(int page)
        {
            dirty[page]=false;var copy=(Color32[])pages[page].Clone();
            return Task.Run(()=>ImageConversion.EncodeArrayToPNG(copy,UnityEngine.Experimental.Rendering.GraphicsFormat.R8G8B8A8_SRGB,Width,Height));
        }
        public void MarkUnsaved(int page){dirty[page]=true;changed[page]=Time.unscaledTime;}
        public void MarkAllUnsaved(){for(int i=0;i<Pages;i++)if(inked[i])MarkUnsaved(i);}
        void OnDestroy(){if(texture)Destroy(texture);}
    }
}
