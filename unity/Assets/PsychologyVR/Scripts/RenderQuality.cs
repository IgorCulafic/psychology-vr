using System;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PsychologyVR
{
    // Four presets for most people, and the separate choices behind them for anyone who wants to tune.
    // The technical values stay here; the room and the menu only see the choices.
    public static class RenderQuality
    {
        public static readonly string[] Names={"Low","Medium","High","Ultra"};
        public static readonly string[] Descriptions={
            "For slower graphics cards, or when the headset picture is not fluid.",
            "A clean picture with some room to spare.",
            "Sharp picture and soft shadows. Recommended for an RTX 4090.",
            "Everything at its finest. Uses more graphics memory next to the AI models.",
            "Your own mix of the choices below."
        };
        public static readonly string[] SmoothingNames={"Off","2x","4x","8x"};
        public static readonly string[] ShadowNames={"Off","Low","Medium","High"};
        public static readonly string[] ContactNames={"Off","Light","Full"};
        public static readonly string[] ReflectionNames={"Low","Medium","High"};
        public const int MinResolution=70,MaxResolution=150;

        // Resolution in percent of the headset's own size, edge smoothing, shadows, contact shading, reflections.
        static readonly int[][] presets={new[]{85,1,1,0,0},new[]{100,2,2,1,1},new[]{120,2,2,2,1},new[]{140,3,3,2,2}};
        static readonly string[] keys={"GfxResolution","GfxSmoothing","GfxShadows","GfxContact","GfxReflections"};
        static readonly int[] value=(int[])presets[2].Clone();
        static UniversalAdditionalCameraData view;
        public static event Action Changed;

        public static int Resolution=>value[0];
        public static int Smoothing=>value[1];
        public static int Shadows=>value[2];
        public static int Contact=>value[3];
        public static int Reflections=>value[4];
        // The preset these choices add up to, or one past the last for the player's own mix.
        public static int Level {get{for(int i=0;i<presets.Length;i++){bool same=true;for(int j=0;j<value.Length;j++)same&=presets[i][j]==value[j];if(same)return i;}return presets.Length;}}
        public static bool Custom=>Level==presets.Length;
        public static int ShadowMap=>Shadows>=3?4096:Shadows==2?2048:1024;
        public static SoftShadowQuality ShadowSoftness=>Shadows>=3?SoftShadowQuality.High:Shadows==2?SoftShadowQuality.Medium:SoftShadowQuality.Low;
        public static int ReflectionSize=>Reflections==2?512:Reflections==1?256:128;

        public static void Load()
        {
            // Earlier versions saved one of three levels; they match the first three presets.
            var start=presets[Mathf.Clamp(PlayerPrefs.GetInt("GraphicsQuality",2),0,presets.Length-1)];
            for(int i=0;i<value.Length;i++)value[i]=PlayerPrefs.GetInt(keys[i],start[i]);
            // Checks can name their own choices, for example --graphics 100,2,2,0,1, without touching saved ones.
            var args=Environment.GetCommandLineArgs();int at=Array.IndexOf(args,"--graphics");
            if(at>=0&&at+1<args.Length){var given=args[at+1].Split(',');for(int i=0;i<value.Length&&i<given.Length;i++)if(int.TryParse(given[i],out int v))value[i]=v;}
            Apply();
        }
        public static void Attach(Camera camera){view=camera?camera.GetUniversalAdditionalCameraData():null;Apply();}
        public static void Set(int preset,bool save=true){Array.Copy(presets[Mathf.Clamp(preset,0,presets.Length-1)],value,value.Length);Commit(save);}
        public static void SetResolution(int percent,bool save=true){value[0]=percent;Commit(save);}
        public static void SetSmoothing(int choice,bool save=true){value[1]=choice;Commit(save);}
        public static void SetShadows(int choice,bool save=true){value[2]=choice;Commit(save);}
        public static void SetContact(int choice,bool save=true){value[3]=choice;Commit(save);}
        public static void SetReflections(int choice,bool save=true){value[4]=choice;Commit(save);}
        static void Commit(bool save)
        {
            Apply();if(!save)return;
            if(!Custom)PlayerPrefs.SetInt("GraphicsQuality",Level);
            for(int i=0;i<value.Length;i++)PlayerPrefs.SetInt(keys[i],value[i]);PlayerPrefs.Save();
        }
        static void Apply()
        {
            value[0]=Mathf.Clamp(value[0],MinResolution,MaxResolution);value[1]=Mathf.Clamp(value[1],0,3);value[2]=Mathf.Clamp(value[2],0,3);value[3]=Mathf.Clamp(value[3],0,2);value[4]=Mathf.Clamp(value[4],0,2);
            bool headset=UnityEngine.XR.XRSettings.isDeviceActive;
            if(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
            {
                // Anti-aliasing removes the crawling edges that are most visible in a headset.
                pipeline.msaaSampleCount=1<<Smoothing;
                // The room is six metres wide; short shadow distance gives much crisper shadows.
                pipeline.shadowDistance=12;pipeline.shadowCascadeCount=2;pipeline.cascade2Split=.3f;
                pipeline.mainLightShadowmapResolution=ShadowMap;pipeline.additionalLightsShadowmapResolution=ShadowMap;
                // Without a headset the same choice sharpens the picture on the screen.
                pipeline.renderScale=headset?1:Resolution/100f;
                // Contact shading lives in the renderer: 0 full, 1 half size, 2 none.
                if(view&&pipeline.rendererDataList.Length>2)view.SetRenderer(2-Contact);
            }
            UnityEngine.XR.XRSettings.eyeTextureResolutionScale=Resolution/100f;
            Changed?.Invoke();
        }
    }
}
