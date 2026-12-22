using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace PsychologyVR
{
    // One graphics choice for the player; the technical values stay here.
    public static class RenderQuality
    {
        public static readonly string[] Names={"Smooth","Balanced","Sharp"};
        public static int Level {get;private set;}=1;
        public static void Load()=>Set(PlayerPrefs.GetInt("GraphicsQuality",2),false);
        public static void Set(int level,bool save=true)
        {
            Level=Mathf.Clamp(level,0,2);
            if(GraphicsSettings.currentRenderPipeline is UniversalRenderPipelineAsset pipeline)
            {
                // Anti-aliasing removes the crawling edges that are most visible in a headset.
                pipeline.msaaSampleCount=Level==0?2:4;
                // The room is six metres wide; short shadow distance gives much crisper shadows.
                pipeline.shadowDistance=12;pipeline.shadowCascadeCount=2;pipeline.cascade2Split=.3f;
            }
            UnityEngine.XR.XRSettings.eyeTextureResolutionScale=Level==0?.9f:Level==1?1:1.2f;
            if(save){PlayerPrefs.SetInt("GraphicsQuality",Level);PlayerPrefs.Save();}
        }
    }
}
