using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;

namespace PsychologyVR.Editor
{
    public static class BounceLightingSetup
    {
        public const string ScenePath="Assets/PsychologyVR/Scenes/ConsultationLighting.unity";
        const string DressingPath="Assets/PsychologyVR/Resources/Visuals/DressingLighting.asset";
        // The bake sees the room as the player does: new surfaces, furnishings, window and lamp.
        [MenuItem("Psychology VR/Bake room light")]
        public static void Bake()
        {
            var scene=EditorSceneManager.NewScene(NewSceneSetup.EmptyScene,NewSceneMode.Single);
            var room=(GameObject)PrefabUtility.InstantiatePrefab(AssetDatabase.LoadAssetAtPath<GameObject>("Assets/PsychologyVR/Prefabs/ConsultationRoom.prefab"));
            PrefabUtility.UnpackPrefabInstance(room,PrefabUnpackMode.Completely,InteractionMode.AutomatedAction);
            var library=Resources.Load<RoomSurfaceLibrary>("Visuals/RoomSurfaces");
            var originals=new Dictionary<Renderer,Material[]>();
            foreach(var renderer in room.GetComponentsInChildren<MeshRenderer>())originals[renderer]=renderer.sharedMaterials;
            var saved=room.GetComponentsInChildren<Light>().ToDictionary(l=>l,l=>(l.type,l.intensity,l.color,l.shadows,l.transform.localPosition,l.transform.localRotation));

            var dressing=room.AddComponent<RoomDressing>();dressing.Build(false);dressing.SetActive(true);
            var hidden=originals.Keys.Where(r=>!r.enabled).Select(r=>r.gameObject).ToArray();foreach(var o in hidden)o.SetActive(false);
            foreach(var pair in originals)
            {
                var materials=(Material[])pair.Value.Clone();
                for(int i=0;i<materials.Length;i++)
                {
                    foreach(var entry in library.entries)if(materials[i]==entry.original){materials[i]=entry.enhanced;break;}
                    materials[i]=dressing.SurfaceFor(pair.Key,pair.Value[i])??materials[i];
                }
                pair.Key.sharedMaterials=materials;
            }
            // The generated furnishings need their own places in the baked picture.
            var shapes=ScriptableObject.CreateInstance<DressingLighting>();var meshes=new Dictionary<MeshRenderer,int>();
            foreach(var renderer in dressing.Root.GetComponentsInChildren<MeshRenderer>())
            {
                var filter=renderer.GetComponent<MeshFilter>();bool light=renderer.sharedMaterial.IsKeywordEnabled("_EMISSION");
                if(light||renderer.name=="Side table backing"||renderer.name.StartsWith("Shelf plant")||renderer.name.EndsWith("hand")){Prepare(renderer,false);if(light)renderer.shadowCastingMode=ShadowCastingMode.Off;continue;}
                int before=filter.sharedMesh.vertexCount;var mesh=UnityEngine.Object.Instantiate(filter.sharedMesh);mesh.name=renderer.name;
                Unwrapping.GenerateSecondaryUVSet(mesh,new UnwrapParam{angleError=.08f,areaError=.15f,hardAngle=70,packMargin=.004f});
                filter.sharedMesh=mesh;meshes[renderer]=before;Prepare(renderer,true);
            }
            // Thin foliage/stems and the lamp have degenerate secondary UVs in the source meshes.
            // They still contribute to GI, but receive it from the baked probe field.
            foreach(var renderer in originals.Keys)if(renderer.gameObject.activeInHierarchy)
                Prepare(renderer,!(renderer.name.StartsWith("Botanical stem")||renderer.name.Contains("leaves")||renderer.name.Contains("dirt")||renderer.name=="modern_ceiling_lamp_01"));

            foreach(var light in room.GetComponentsInChildren<Light>())
            {
                light.lightmapBakeType=LightmapBakeType.Mixed;light.bounceIntensity=1;
                if(light.name=="Window soft fill")
                {
                    // These two match RoomRendering. They stay live for moving shadows; only their bounce is baked.
                    light.type=LightType.Spot;light.intensity=9;light.spotAngle=120;light.innerSpotAngle=85;light.transform.LookAt(new Vector3(0,.85f,.6f));light.shadows=LightShadows.Soft;
                }
                else if(light==dressing.Sun){light.intensity=3.2f;light.color=new Color(1,.90f,.74f);light.transform.localRotation=Quaternion.Euler(36,-118,0);}
                else if(light==dressing.FloorLamp)
                {
                    light.lightmapBakeType=LightmapBakeType.Baked;light.intensity=1.25f;light.range=6;light.color=new Color(1,.80f,.58f);light.shadows=LightShadows.Soft;light.shadowRadius=.10f;
                }
                else if(light.name=="Ceiling warm fill")
                {
                    // The furnished room hangs the lamp higher, so its light has to start below the shade.
                    light.lightmapBakeType=LightmapBakeType.Baked;light.transform.localPosition=new Vector3(0,2.18f,.45f);light.intensity=1.1f;light.color=new Color(1,.90f,.76f);light.shadows=LightShadows.Soft;light.shadowRadius=.2f;
                }
                else if(light.name.StartsWith("Daylight ")||light.name=="Reflected room light")
                {
                    // Sky light from a real window reaches every side of a room. These broad soft sources stand in for it.
                    light.lightmapBakeType=LightmapBakeType.Baked;light.intensity=light.name=="Reflected room light"?.8f:light.intensity*.6f;light.color=new Color(.86f,.93f,1);light.range=7;light.shadows=LightShadows.Soft;light.shadowRadius=.55f;
                }
                else light.enabled=false;
            }
            // A broad baked emitter supplies the soft daylight that the opaque window
            // artwork cannot transmit into the room. Realtime lights retain their shadows.
            var daylight=new GameObject("Baked window daylight").AddComponent<Light>();
            daylight.transform.SetParent(room.transform,false);
            daylight.transform.position=new Vector3(2.62f,1.85f,.85f);
            daylight.transform.LookAt(new Vector3(0,1.0f,.6f));
            daylight.type=LightType.Rectangle;daylight.lightmapBakeType=LightmapBakeType.Baked;
            daylight.areaSize=new Vector2(1.9f,1.5f);daylight.intensity=6.5f;
            daylight.color=new Color(.86f,.93f,1);daylight.shadows=LightShadows.Soft;daylight.range=12;

            var group=new GameObject("Room indirect light probes").AddComponent<LightProbeGroup>();group.transform.SetParent(room.transform,false);
            var solid=room.GetComponentsInChildren<MeshRenderer>().Where(r=>{var s=r.bounds.size;return Mathf.Min(s.x,Mathf.Min(s.y,s.z))>.12f&&s.magnitude<3.2f&&!r.name.Contains("leaves");}).Select(r=>r.bounds).ToArray();
            var points=new List<Vector3>();
            for(int x=-4;x<=4;x++)for(int z=-4;z<=4;z++)foreach(float y in new[]{.12f,.5f,.9f,1.3f,1.8f,2.5f})
            {
                var p=new Vector3(x*.68f,y,z*.68f);if(!solid.Any(b=>b.Contains(p)))points.Add(p);
            }
            // The space where the client sits and gestures.
            for(float x=-.45f;x<=.46f;x+=.3f)foreach(float z in new[]{.45f,.75f})foreach(float y in new[]{.35f,.7f,1.05f,1.4f})points.Add(new Vector3(x,y,z));
            group.probePositions=points.ToArray();
            foreach(var probe in room.GetComponentsInChildren<ReflectionProbe>())probe.enabled=false;
            RenderSettings.skybox=null;RenderSettings.ambientMode=AmbientMode.Flat;RenderSettings.ambientLight=new Color(.08f,.09f,.11f);
            var settings=new LightingSettings();settings.name="Consultation indirect lighting";
            settings.bakedGI=true;settings.realtimeGI=false;settings.mixedBakeMode=MixedLightingMode.IndirectOnly;
            settings.lightmapper=LightingSettings.Lightmapper.ProgressiveGPU;
            settings.lightmapResolution=80;settings.lightmapMaxSize=2048;settings.lightmapPadding=4;
            settings.directSampleCount=1024;settings.indirectSampleCount=2048;settings.environmentSampleCount=256;
            settings.maxBounces=6;settings.lightProbeSampleCountMultiplier=4;
            settings.ao=false; // The ray-traced light already darkens corners; more of it draws halos.
            settings.filteringMode=LightingSettings.FilterMode.Auto;
            const string settingsPath="Assets/PsychologyVR/Scenes/ConsultationBounceSettings.lighting";
            var existing=AssetDatabase.LoadAssetAtPath<LightingSettings>(settingsPath);
            if(existing){EditorUtility.CopySerialized(settings,existing);UnityEngine.Object.DestroyImmediate(settings);settings=existing;EditorUtility.SetDirty(settings);}
            else AssetDatabase.CreateAsset(settings,settingsPath);
            Lightmapping.lightingSettings=settings;
            EditorSceneManager.SaveScene(scene,ScenePath);AssetDatabase.SaveAssets();
            Debug.Log("BOUNCE_BAKE_START renderers="+originals.Count+" furnishings="+meshes.Count+" probes="+points.Count);
            if(!Lightmapping.Bake())throw new InvalidOperationException("Indirect lighting bake failed.");

            shapes.entries=meshes.Where(m=>m.Key.lightmapIndex>=0&&m.Key.lightmapIndex<LightmapSettings.lightmaps.Length).Select(m=>new DressingLighting.Entry{name=m.Key.name,mesh=m.Key.GetComponent<MeshFilter>().sharedMesh,vertices=m.Value,lightmap=m.Key.lightmapIndex,scaleOffset=m.Key.lightmapScaleOffset}).ToArray();
            AssetDatabase.DeleteAsset(DressingPath);AssetDatabase.CreateAsset(shapes,DressingPath);foreach(var entry in shapes.entries){entry.mesh.UploadMeshData(false);AssetDatabase.AddObjectToAsset(entry.mesh,shapes);}
            // Runtime RoomRendering starts from the original materials/light parameters and dresses the room again.
            dressing.SetActive(false);UnityEngine.Object.DestroyImmediate(dressing.Root.gameObject);UnityEngine.Object.DestroyImmediate(dressing);
            foreach(var o in hidden)o.SetActive(true);
            foreach(var pair in originals)pair.Key.sharedMaterials=pair.Value;
            foreach(var pair in saved)
            {
                var light=pair.Key;var v=pair.Value;light.enabled=true;light.type=v.type;light.intensity=v.intensity;light.color=v.color;light.shadows=v.shadows;light.transform.localPosition=v.localPosition;light.transform.localRotation=v.localRotation;
                // Live at runtime when the bake is switched off.
                if(light.lightmapBakeType==LightmapBakeType.Baked)light.lightmapBakeType=LightmapBakeType.Realtime;
            }
            foreach(var probe in room.GetComponentsInChildren<ReflectionProbe>())probe.enabled=true;
            EditorSceneManager.SaveScene(scene);AssetDatabase.SaveAssets();
            int mapped=0;foreach(var renderer in originals.Keys)if(renderer.lightmapIndex>=0&&renderer.lightmapIndex<LightmapSettings.lightmaps.Length)mapped++;
            if(mapped<10||shapes.entries.Length<10||LightmapSettings.lightmaps.Length==0||LightmapSettings.lightProbes==null||LightmapSettings.lightProbes.count==0)
                throw new InvalidOperationException("Bake did not produce usable room lightmaps and probes.");
            EditorBuildSettings.scenes=new[]{new EditorBuildSettingsScene("Assets/PsychologyVR/Scenes/Consultation.unity",true),new EditorBuildSettingsScene(ScenePath,true)};
            Debug.Log("BOUNCE_BAKE_OK lightmaps="+LightmapSettings.lightmaps.Length+" size="+LightmapSettings.lightmaps[0].lightmapColor.width+" mappedRenderers="+mapped+" furnishings="+shapes.entries.Length+" probes="+LightmapSettings.lightProbes.count);
        }
        static void Prepare(Renderer renderer,bool lightmap)
        {
            GameObjectUtility.SetStaticEditorFlags(renderer.gameObject,StaticEditorFlags.ContributeGI|StaticEditorFlags.ReflectionProbeStatic);
            var mesh=(MeshRenderer)renderer;mesh.receiveGI=lightmap?ReceiveGI.Lightmaps:ReceiveGI.LightProbes;mesh.scaleInLightmap=1;
        }
    }
}
