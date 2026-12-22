#ifndef PSYCHOLOGYVR_SKIN_LIGHTING
#define PSYCHOLOGYVR_SKIN_LIGHTING

// Light enters skin and leaves a little further on, mostly as red. This spreads each light past
// the shadow edge by a different amount per colour, which is far cheaper than a blur per eye.
// With _SkinEye the same pass draws a wet eye that mirrors the window and the ceiling lamp.
float4 _EyeWindow;   // x: window plane, yz: window centre (y, z), w: brightness
float4 _EyeWindowSize; // xy: half height, half width
float4 _EyeLamp;     // xyz: lamp position, w: brightness

half3 SkinDirect(BRDFData brdf, Light light, half3 normal, half3 view, half3 spread)
{
    half facing=dot(normal,light.direction);
    half3 wrapped=saturate((facing+spread)/((1+spread)*(1+spread)));
    // Shadow edges on skin turn warm instead of grey.
    half3 shadow=lerp(light.shadowAttenuation.xxx,sqrt(light.shadowAttenuation).xxx,spread*1.6);
    half3 diffuse=brdf.diffuse*wrapped*shadow;
    half3 shine=brdf.specular*DirectBRDFSpecular(brdf,normal,light.direction,view)*saturate(facing)*light.shadowAttenuation;
    return (diffuse+shine)*light.color*light.distanceAttenuation;
}

half3 EyeMirror(float3 position, half3 normal, half3 view)
{
    half3 ray=reflect(-view,normal);half fresnel=.035+.6*pow(1-saturate(dot(normal,view)),5);
    half3 seen=0;
    float reach=(_EyeWindow.x-position.x)/max(ray.x,.001);
    float2 at=position.yz+ray.yz*reach-_EyeWindow.yz;
    float2 pane=smoothstep(_EyeWindowSize.xy,_EyeWindowSize.xy*.86,abs(at));
    seen+=step(.001,ray.x)*pane.x*pane.y*smoothstep(.02,.07,abs(at.y))*_EyeWindow.w*half3(.86,.94,1);
    float3 lamp=normalize(_EyeLamp.xyz-position);
    seen+=smoothstep(.972,.988,dot(ray,lamp))*_EyeLamp.w*half3(1,.92,.80);
    return seen*fresnel;
}

void SkinFragment(Varyings input, out half4 outColor : SV_Target0
#ifdef _WRITE_RENDERING_LAYERS
    , out uint outRenderingLayers : SV_Target1
#endif
)
{
    UNITY_SETUP_INSTANCE_ID(input);
    UNITY_SETUP_STEREO_EYE_INDEX_POST_VERTEX(input);
    SurfaceData surface;InitializeStandardLitSurfaceData(input.uv,surface);
    // Brighter parts of the face carry a little more oil; pores stay matt.
    half tone=dot(surface.albedo,half3(.3,.59,.11));
    surface.smoothness=_SkinEye>.5?surface.smoothness:saturate(surface.smoothness*(.82+.5*tone));
    InputData data;InitializeInputData(input,surface.normalTS,data);
    InitializeBakedGIData(input,data);
    BRDFData brdf;InitializeBRDFData(surface,brdf);
    half3 spread=_SkinSpread.rgb*(1-_SkinEye*.6);
    half3 base=normalize(input.normalWS);
#if !defined(LIGHTMAP_ON) && !defined(PROBE_VOLUMES_L1) && !defined(PROBE_VOLUMES_L2)
    // Soft light from the room is spread the same way: colours that travel far ignore the fine relief.
    half3 broad=SampleSH(base);data.bakedGI=lerp(data.bakedGI,max(broad,0),saturate(spread*1.5));
#endif
    half4 mask=CalculateShadowMask(data);
    AmbientOcclusionFactor ao=CreateAmbientOcclusionFactor(data,surface);
    Light main=GetMainLight(data,mask,ao);
    MixRealtimeAndBakedGI(main,data.normalWS,data.bakedGI);
    BRDFData none=(BRDFData)0;
    // Occlusion inside skin keeps some red, so creases do not look dirty.
    half3 crease=pow(max(ao.indirectAmbientOcclusion,.01),1-spread);
    half3 colour=GlobalIllumination(brdf,none,0,data.bakedGI,1,data.positionWS,data.normalWS,data.viewDirectionWS,data.normalizedScreenSpaceUV)*crease;
    uint layers=GetMeshRenderingLayer();
#ifdef _LIGHT_LAYERS
    if(IsMatchingLightLayer(main.layerMask,layers))
#endif
    colour+=SkinDirect(brdf,main,data.normalWS,data.viewDirectionWS,spread);
#if defined(_ADDITIONAL_LIGHTS)
    uint pixelLightCount=GetAdditionalLightsCount();
    #if USE_CLUSTER_LIGHT_LOOP
    [loop] for(uint lightIndex=0;lightIndex<min(URP_FP_DIRECTIONAL_LIGHTS_COUNT,MAX_VISIBLE_LIGHTS);lightIndex++)
    {
        CLUSTER_LIGHT_LOOP_SUBTRACTIVE_LIGHT_CHECK
        Light light=GetAdditionalLight(lightIndex,data,mask,ao);
        colour+=SkinDirect(brdf,light,data.normalWS,data.viewDirectionWS,spread);
    }
    #endif
    InputData inputData=data;
    LIGHT_LOOP_BEGIN(pixelLightCount)
        Light light=GetAdditionalLight(lightIndex,inputData,mask,ao);
#ifdef _LIGHT_LAYERS
        if(IsMatchingLightLayer(light.layerMask,layers))
#endif
        colour+=SkinDirect(brdf,light,data.normalWS,data.viewDirectionWS,spread);
    LIGHT_LOOP_END
#endif
    if(_SkinEye>.5)colour+=EyeMirror(data.positionWS,base,data.viewDirectionWS)*ao.indirectAmbientOcclusion;
    outColor=half4(MixFog(colour,data.fogCoord),1);
#ifdef _WRITE_RENDERING_LAYERS
    outRenderingLayers=EncodeMeshRenderingLayer();
#endif
}
#endif
