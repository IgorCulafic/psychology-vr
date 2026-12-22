using System;
using System.Threading.Tasks;
using UnityEngine;

namespace PsychologyVR
{
    // Room surfaces painted by the game itself. Every pattern is original and needs no download.
    public static class RoomTextures
    {
        static float Hash(int x,int y,int seed)
        {
            unchecked{uint h=(uint)(x*374761393+y*668265263+seed*974711);h=(h^(h>>13))*1274126177;h^=h>>16;return (h&0xffffff)/16777215f;}
        }
        static int Wrap(int a,int n){a%=n;return a<0?a+n:a;}
        // Smooth noise that repeats every px by py cells, so tiled surfaces have no seams.
        public static float Noise(float x,float y,int px,int py,int seed)
        {
            int ix=(int)Math.Floor(x),iy=(int)Math.Floor(y);float fx=x-ix,fy=y-iy;fx=fx*fx*(3-2*fx);fy=fy*fy*(3-2*fy);
            int x0=Wrap(ix,px),x1=Wrap(ix+1,px),y0=Wrap(iy,py),y1=Wrap(iy+1,py);
            float a=Hash(x0,y0,seed),b=Hash(x1,y0,seed),c=Hash(x0,y1,seed),d=Hash(x1,y1,seed);
            return a+(b-a)*fx+(c-a+(a-b-c+d)*fx)*fy;
        }
        public static float Cloud(float u,float v,int cells,int octaves,int seed)
        {
            float sum=0,size=.5f,total=0;
            for(int i=0;i<octaves;i++){sum+=Noise(u*cells,v*cells,cells,cells,seed+i*17)*size;total+=size;size*=.5f;cells*=2;}
            return sum/total;
        }
        static Texture2D Paint(string name,int w,int h,Func<float,float,Color> paint,bool linear=false,TextureWrapMode wrap=TextureWrapMode.Repeat)
        {
            var pixels=new Color32[w*h];
            Parallel.For(0,h,y=>{for(int x=0;x<w;x++)pixels[y*w+x]=paint((x+.5f)/w,(y+.5f)/h);});
            return Upload(name,w,h,pixels,linear,wrap);
        }
        static Texture2D Upload(string name,int w,int h,Color32[] pixels,bool linear,TextureWrapMode wrap)
        {
            var t=new Texture2D(w,h,TextureFormat.RGBA32,true,linear){name=name,wrapMode=wrap,filterMode=FilterMode.Trilinear,anisoLevel=8};
            t.SetPixels32(pixels);t.Apply(true,true);return t;
        }
        static Texture2D NormalFrom(string name,int n,float[] height,float strength)
        {
            var pixels=new Color32[n*n];
            Parallel.For(0,n,y=>{for(int x=0;x<n;x++)
            {
                float dx=height[y*n+(x+1)%n]-height[y*n+(x+n-1)%n],dy=height[((y+1)%n)*n+x]-height[((y+n-1)%n)*n+x];
                var v=new Vector3(-dx*strength,-dy*strength,1).normalized;
                pixels[y*n+x]=new Color(v.x*.5f+.5f,v.y*.5f+.5f,v.z*.5f+.5f,1);
            }});
            return Upload(name,n,n,pixels,true,TextureWrapMode.Repeat);
        }
        static float[] Heights(int n,Func<float,float,float> f)
        {var h=new float[n*n];Parallel.For(0,n,y=>{for(int x=0;x<n;x++)h[y*n+x]=f((x+.5f)/n,(y+.5f)/n);});return h;}
        static Color Mix(Color a,Color b,float t)=>Color.LerpUnclamped(a,b,Mathf.Clamp01(t));
        static Color Hex(int v)=>new Color((v>>16&255)/255f,(v>>8&255)/255f,(v&255)/255f,1);
        static float Smooth(float a,float b,float x){x=Mathf.Clamp01((x-a)/(b-a));return x*x*(3-2*x);}

        // Metallic (red) and smoothness (alpha) for a plain, slightly uneven finish.
        public static Texture2D Finish(float smoothness)=>Paint("Finish",256,256,(u,v)=>new Color(0,1,0,smoothness*(.9f+.2f*Cloud(u,v,8,3,5))),true);
        public static void Plaster(out Texture2D colour,out Texture2D normal)
        {
            colour=Paint("Painted plaster",512,512,(u,v)=>{float n=Cloud(u,v,3,5,11);float c=.93f+.05f*n;return new Color(c,c,c,1);});
            normal=NormalFrom("Painted plaster relief",1024,Heights(1024,(u,v)=>.6f*Cloud(u,v,24,3,3)+.4f*Noise(u*180,v*180,180,180,9)),1.1f);
        }
        // Oak boards, 2 m per repeat: ten boards across, joints staggered.
        public static void Oak(out Texture2D colour,out Texture2D normal,out Texture2D finish)
        {
            const int boards=10;
            // x: grain, y: gap darkness, z: per-board tone
            Vector3 Sample(float u,float v)
            {
                int board=Mathf.Min(boards-1,(int)(u*boards));float across=u*boards-board;
                float joint=Hash(board,1,77),along=Mathf.Repeat(v+joint,1);int piece=along<.55f?0:1;float end=piece==0?Mathf.Min(along,.55f-along):Mathf.Min(along-.55f,1-along);
                float tone=Hash(board,piece+3,41),shift=Hash(board,piece,19)*50;
                float warp=Noise(v*4,across*2+shift,4,1000,23)*.55f;
                float rings=Mathf.Sin((across*2.4f+warp*1.7f+shift)*Mathf.PI*2)*.5f+.5f;
                float fibre=Noise(u*900,v*14,900,14,31)*.6f+Noise(u*420,v*5,420,5,37)*.4f;
                float gap=Mathf.Max(1-Smooth(0,.014f,Mathf.Min(across,1-across)),1-Smooth(0,.0016f,end));
                return new Vector3(rings*.42f+fibre*.58f,gap,tone);
            }
            Color light=Hex(0xC9A377),dark=Hex(0x94693F);
            colour=Paint("Light oak boards",2048,2048,(u,v)=>{var s=Sample(u,v);var c=Mix(light,dark,s.x*.75f+(s.z-.5f)*.38f);return Mix(c,Hex(0x3A2617),s.y*.85f);});
            normal=NormalFrom("Oak relief",1024,Heights(1024,(u,v)=>{var s=Sample(u,v);return -s.x*.10f-s.y*.8f;}),1.6f);
            finish=Paint("Oak finish",1024,1024,(u,v)=>{var s=Sample(u,v);return new Color(0,1,0,(.50f-.16f*s.x)*(1-.8f*s.y));},true);
        }
        // A flat-woven rug with a stepped-diamond pattern and two borders.
        public static void Rug(out Texture2D colour,out Texture2D normal)
        {
            // Close, muted tones keep the pattern in the background of a conversation.
            Color ivory=Hex(0xCFC4AE),clay=Hex(0xB08A74),teal=Hex(0x7E9490),ochre=Hex(0xC2AC84),ink=Hex(0x8A8071);
            const float cells=124;
            colour=Paint("Woven rug",2048,2048,(u,v)=>
            {
                // Steps of 25 mm give the pattern its woven, slightly blocky outline.
                float x=Mathf.Floor(u*cells)+.5f,y=Mathf.Floor(v*cells)+.5f;float edge=Mathf.Min(Mathf.Min(x,cells-x),Mathf.Min(y,cells-y));
                Color c;
                if(edge<3)c=ink;
                else if(edge<5)c=ivory;
                else if(edge<15)
                {
                    float along=(Mathf.Min(x,cells-x)<Mathf.Min(y,cells-y))?y:x;float t=Mathf.Repeat(along,12)-6,d=Mathf.Abs(t)+Mathf.Abs(edge-10);
                    c=d<1.6f?ochre:d<4?ivory:d<5.2f?ink:clay;
                }
                else if(edge<17)c=ivory;
                else if(edge<18)c=ink;
                else
                {
                    float px=Mathf.Repeat(x-62+11,22)-11,py=Mathf.Repeat(y-62+15,30)-15,d=Mathf.Abs(px)*1.36f+Mathf.Abs(py);
                    int column=(int)Mathf.Floor((x-62+11)/22),row=(int)Mathf.Floor((y-62+15)/30);bool odd=((column+row)&1)!=0;
                    c=d<2.6f?ivory:d<5?(odd?teal:clay):d<7?ivory:d<11.5f?(odd?clay:teal):d<13?ink:d<14.2f?ochre:ivory;
                }
                float yarn=Hash((int)(u*620),(int)(v*620),4)*.14f+Cloud(u,v,5,4,8)*.18f;
                float rib=Mathf.Sin(v*620*Mathf.PI*2)*.03f;c*=.80f+yarn+rib;c.a=1;return c;
            },false,TextureWrapMode.Clamp);
            normal=NormalFrom("Weave relief",512,Heights(512,(u,v)=>{float a=Mathf.Sin(u*64*Mathf.PI*2),b=Mathf.Sin(v*32*Mathf.PI*2);return (a*Mathf.Sign(b)*.5f+Mathf.Abs(b))*.25f+Noise(u*128,v*128,128,128,2)*.12f;}),1.5f);
        }
        static float Ridge(float x,float scale,int seed)=>Noise(x*scale,0,4096,4096,seed)*.6f+Noise(x*scale*2.3f,3,4096,4096,seed+1)*.27f+Noise(x*scale*6,7,4096,4096,seed+2)*.13f;
        // The garden and hills outside, slightly soft as if through glass.
        public static Texture2D WindowView()=>Paint("View from the window",2048,1024,(u,v)=>
        {
            float cloud=Smooth(.46f,.78f,Cloud(u*.5f,v,5,5,61));
            var c=Mix(Hex(0xDDE9EE),Hex(0x7FB0D8),(v-.45f)*1.9f);c=Mix(c,Hex(0xFBFAF6),cloud*.85f);
            void Hills(float level,float height,float scale,int seed,Color near,float haze,float soft)
            {
                float top=level+height*(Ridge(u*8,scale,seed)-.5f);float inside=Smooth(top+soft,top-soft,v);
                if(inside<=0)return;var hill=Mix(near,Hex(0xC9D9DF),haze);c=Mix(c,hill,inside);
            }
            Hills(.60f,.22f,.45f,101,Hex(0x5E7F92),.62f,.004f);
            Hills(.52f,.16f,.8f,131,Hex(0x4B6F66),.42f,.004f);
            Hills(.45f,.10f,1.5f,151,Hex(0x4A6B45),.22f,.005f);
            // Lawn, hedge and trees.
            float lawn=Smooth(.345f,.33f,v);c=Mix(c,Mix(Hex(0x8FA95F),Hex(0x5F7F3E),Cloud(u*4,v*8,16,4,71)+(.33f-v)),lawn);
            float leaves=Cloud(u*2,v,64,4,81);
            for(int i=0;i<11;i++)
            {
                float x=(i+.2f+.6f*Hash(i,0,91))/11,r=.028f+.035f*Hash(i,1,91),y=.36f+r*1.5f;
                float d=Mathf.Sqrt((u-x)*(u-x)*4+(v-y)*(v-y))/(r*2);
                if(Mathf.Abs(u-x)<.0022f&&v>.32f&&v<y)c=Hex(0x5B4736);
                float crown=Smooth(1.02f,.86f,d+(leaves-.5f)*.55f);
                float lit=Mathf.Clamp01(.45f+(v-y)*7+(u-x)*4+(leaves-.5f)*1.6f);
                c=Mix(c,Mix(Hex(0x35502F),Hex(0x9DB463),lit),crown);
            }
            float hedge=Smooth(.372f,.362f,v+(leaves-.5f)*.03f)*Smooth(.318f,.326f,v);c=Mix(c,Mix(Hex(0x2F4A2B),Hex(0x6E8C4A),leaves+(v-.345f)*8),hedge);
            return c;
        },false,TextureWrapMode.Clamp);
        public static Texture2D Painting(int which)=>Paint("Painting "+which,which==3?1200:768,which==3?800:1024,(u,v)=>
        {
            float canvas=(Noise(u*400,v*520,400,520,3)-.5f)*.045f,brush=(Cloud(u*2,v*.6f,20,3,13+which)-.5f);Color c;
            if(which==0)
            {
                // Quiet lake below layered hills.
                c=Mix(Hex(0xF0D9B8),Hex(0xA9C3C9),(v-.4f)*1.5f+brush*.3f);
                float sun=Mathf.Sqrt((u-.66f)*(u-.66f)*.5625f+(v-.76f)*(v-.76f));c=Mix(c,Hex(0xF3E6C4),Smooth(.075f,.066f,sun));
                for(int i=0;i<4;i++){float top=.63f-.075f*i+.17f*(Ridge(u*(1.4f+i*.5f)+i*9,1.6f,200+i)-.5f);c=Mix(c,Mix(Hex(0x8EA6A6),Hex(0x2F5052),i/3f+brush*.35f),Smooth(top+.006f,top-.006f,v));}
                if(v<.30f){float ripple=Noise(u*7,v*90,64,512,9);c=Mix(Hex(0x5F8286),Hex(0xE4CFAE),ripple*.55f+(v*1.2f)+brush*.3f);}
            }
            else if(which==1)
            {
                // Calm overlapping shapes.
                c=Mix(Hex(0xEBE1CF),Hex(0xE2D3BA),Cloud(u,v,4,4,7));
                float Disc(float x,float y,float r)=>Smooth(r+.004f,r-.004f,Mathf.Sqrt((u-x)*(u-x)*.5625f+(v-y)*(v-y))+brush*.012f);
                c=Mix(c,Mix(Hex(0xC27A55),Hex(0xA85C3F),.5f+brush),Disc(.40f,.66f,.20f));
                c=Mix(c,Mix(Hex(0x47696A),Hex(0x2F5052),.5f+brush),Disc(.66f,.40f,.23f));
                float both=Disc(.40f,.66f,.20f)*Disc(.66f,.40f,.23f);c=Mix(c,Hex(0x3B3533),both*.9f);
                float arc=Mathf.Abs(Mathf.Sqrt((u-.3f)*(u-.3f)*.5625f+(v-.2f)*(v-.2f))-.16f);c=Mix(c,Hex(0xC49A4E),Smooth(.013f,.009f,arc)*Smooth(.198f,.202f,v));
            }
            else if(which==2)
            {
                // One branch with paired leaves.
                c=Mix(Hex(0xF1EADB),Hex(0xE6DCC8),Cloud(u,v,3,4,17));
                float stem=.5f+.06f*Mathf.Sin(v*3.2f);if(v>.12f&&v<.90f)c=Mix(c,Hex(0x5A6B4A),Smooth(.006f,.003f,Mathf.Abs(u-stem)));
                for(int i=0;i<12;i++)
                {
                    float side=(i&1)==0?1:-1,y=.2f+i*.056f,l=.16f*(1.1f-i*.045f),x=(u-(.5f+.06f*Mathf.Sin(y*3.2f)))*side*.75f,h=v-y;
                    float a=x*.80f+h*.60f,b=-x*.60f+h*.80f;if(a<0||a>l)continue;float w=.034f*Mathf.Sin(Mathf.Pow(a/l,.75f)*Mathf.PI);
                    float leaf=Smooth(w+.002f,w-.002f,Mathf.Abs(b));c=Mix(c,Mix(Hex(0x40604A),Hex(0x8CA57C),.45f+b*12+brush*.8f),leaf);c=Mix(c,Hex(0xCBD5B5),leaf*Smooth(.0022f,.001f,Mathf.Abs(b))*.7f);
                }
            }
            else
            {
                // Large coastal landscape.
                float horizon=.46f;c=Mix(Hex(0xF2E3C9),Hex(0x86AEBE),(v-horizon)*1.9f+brush*.5f);c=Mix(c,Hex(0xFAF3E4),Smooth(.5f,.75f,Cloud(u*2,v,6,4,23))*.6f);
                for(int i=0;i<3;i++){float top=horizon+.24f-.075f*i-(.34f-.1f*i)*Smooth(.15f+.12f*i,.95f,i==1?1-u:u)+.09f*(Ridge(u*3+i*5,1.5f,300+i)-.5f);if(v>horizon)c=Mix(c,Mix(Hex(0x92A9B0),Hex(0x47646A),i/2f+brush*.4f),Smooth(top+.005f,top-.005f,v));}
                if(v<=horizon){float wave=Noise(u*12,v*150,128,512,29);c=Mix(Hex(0x3F7480),Hex(0xBFD3CD),wave*.35f+(v/horizon)*.5f+brush*.3f);}
                float shore=.14f+.12f*u+.03f*(Ridge(u*4,2,320)-.5f);c=Mix(c,Mix(Hex(0xD9BE92),Hex(0x9C8B5E),Cloud(u*2,v*2,24,3,31)),Smooth(shore+.012f,shore-.012f,v));
            }
            float k=1+canvas+brush*.12f;c=new Color(c.r*k,c.g*k,c.b*k,1);return c;
        },false,TextureWrapMode.Clamp);
        // Sixteen cloth-bound book spines.
        public static Texture2D BookSpines()
        {
            int[] cloth={0x7A3B2E,0x2F4F4F,0xC9B88F,0x39465C,0x8C6A3A,0x55663F,0xA9A294,0x5B2F3A,0xD6CDB8,0x24505A,0xB4694A,0x3B3A38,0x8A9A8B,0x6D4F6A,0xBFA05A,0x486A86};
            return Paint("Book spines",1024,512,(u,v)=>
            {
                float x=u*8,y=v*2;int i=(int)x+8*(int)y;x-=(int)x;y-=(int)y;var c=Hex(cloth[i]);bool pale=c.grayscale>.5f;var foil=pale?Hex(0x4A4034):Hex(0xD8BE86);
                float style=Hash(i,2,5);
                if(style<.6f&&(Mathf.Abs(y-.86f)<.008f||Mathf.Abs(y-.13f)<.008f||Mathf.Abs(y-.80f)<.004f))c=foil;
                // Short marks suggest a title without spelling one.
                if(Mathf.Abs(x-.5f)<.16f&&y>.36f&&y<.74f&&Hash((int)(y*60),i,8)>.34f&&Hash((int)(x*24),(int)(y*60)+i*7,9)>.25f)c=Mix(c,foil,.85f);
                if(style>.75f&&y>.2f&&y<.28f)c=Mix(c,foil,.5f);
                c*=.90f+.16f*Noise(u*500,v*300,500,300,6);c.a=1;return c;
            },false,TextureWrapMode.Clamp);
        }
        public static Texture2D ClockFace()=>Paint("Clock face",512,512,(u,v)=>
        {
            float x=u*2-1,y=v*2-1,r=Mathf.Sqrt(x*x+y*y),a=Mathf.Repeat(Mathf.Atan2(x,y)/(Mathf.PI*2),1);var c=Hex(0xF3EFE4);
            float minute=Mathf.Abs(Mathf.Repeat(a*60+.5f,1)-.5f)/60*r*Mathf.PI*2,hour=Mathf.Abs(Mathf.Repeat(a*12+.5f,1)-.5f)/12*r*Mathf.PI*2;
            if(r>.84f&&r<.90f)c=Mix(c,Hex(0x4A4A46),Smooth(.010f,.004f,minute));
            if(r>.70f&&r<.90f)c=Mix(c,Hex(0x2B2B29),Smooth(.026f,.018f,hour));
            return c;
        },false,TextureWrapMode.Clamp);
    }
}
