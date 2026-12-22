using System;
using System.Linq;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering.Universal;

namespace PsychologyVR.Editor
{
    // Makes the assets behind the graphics settings: skin and eye materials, and one renderer per contact-shading choice.
    public static class GraphicsSetup
    {
        const string Settings="Assets/Settings/",Visuals="Assets/PsychologyVR/Resources/Visuals/";
        [MenuItem("Psychology VR/Set up graphics settings")]
        public static void Apply()
        {
            var shader=Shader.Find("PsychologyVR/Skin Lit");if(!shader||ShaderUtil.ShaderHasError(shader))throw new InvalidOperationException("Skin shader does not compile.");
            Surface("SkinLit",shader,new Color(.32f,.11f,.06f,0),false,.42f,1);Surface("EyeLit",shader,new Color(.10f,.06f,.05f,0),true,.9f,1);
            var pipeline=AssetDatabase.LoadAssetAtPath<UniversalRenderPipelineAsset>(Settings+"PC_RPAsset.asset");
            var full=AssetDatabase.LoadAssetAtPath<UniversalRendererData>(Settings+"PC_Renderer.asset");
            // The baked light already holds the wide, soft shadows. Contact shading only adds the narrow ones, in a pattern
            // that stays still from frame to frame; the earlier pattern left grain on plain walls.
            foreach(var feature in full.rendererFeatures.Where(f=>f&&f.GetType().Name=="ScreenSpaceAmbientOcclusion"))
            {
                var data=new SerializedObject(feature);data.FindProperty("m_Settings.AOMethod").intValue=1;data.FindProperty("m_Settings.Samples").intValue=0;data.FindProperty("m_Settings.BlurQuality").intValue=0;
                data.FindProperty("m_Settings.Radius").floatValue=.12f;data.FindProperty("m_Settings.Intensity").floatValue=.5f;data.ApplyModifiedPropertiesWithoutUndo();EditorUtility.SetDirty(feature);
            }
            EditorUtility.SetDirty(full);AssetDatabase.SaveAssets();
            var light=Copy("PC_Renderer_LightContact");var none=Copy("PC_Renderer_NoContact");
            foreach(var feature in light.rendererFeatures)
            {
                var data=new SerializedObject(feature);data.FindProperty("m_Settings.Downsample").boolValue=true;data.ApplyModifiedPropertiesWithoutUndo();
            }
            var renderer=new SerializedObject(none);renderer.FindProperty("m_RendererFeatures").ClearArray();renderer.FindProperty("m_RendererFeatureMap").ClearArray();renderer.ApplyModifiedPropertiesWithoutUndo();
            foreach(var part in AssetDatabase.LoadAllAssetsAtPath(AssetDatabase.GetAssetPath(none)).Where(a=>a is ScriptableRendererFeature))UnityEngine.Object.DestroyImmediate(part,true);
            EditorUtility.SetDirty(none);
            var asset=new SerializedObject(pipeline);var list=asset.FindProperty("m_RendererDataList");list.arraySize=3;
            list.GetArrayElementAtIndex(0).objectReferenceValue=full;list.GetArrayElementAtIndex(1).objectReferenceValue=light;list.GetArrayElementAtIndex(2).objectReferenceValue=none;
            // Nothing in the game reads the copied picture, and the copy costs a full-size texture per eye.
            asset.FindProperty("m_RequireOpaqueTexture").boolValue=false;
            // No light here uses a cookie or a layer; leaving them on makes four times as many shader variants to build and load.
            asset.FindProperty("m_SupportsLightCookies").boolValue=false;asset.FindProperty("m_SupportsLightLayers").boolValue=false;asset.ApplyModifiedPropertiesWithoutUndo();
            StoreOldCharacters();Shirts();
            AssetDatabase.SaveAssets();Debug.Log("GRAPHICS_SETUP_OK renderers="+list.arraySize);
        }
        // The clients' shirts came with a relief of their folds and seams that was never connected.
        static void Shirts()
        {
            const string people="Assets/PsychologyVR/Art/MetaHumans/";
            foreach(var id in new[]{"alex","ivan","nikola","stefan"})
            {
                string shape=id=="alex"||id=="ivan"?"DE_Shirt_Normal_bdaf994b":"A_Shirt_Normal_e42dd7bb";
                var shirt=AssetDatabase.LoadAssetAtPath<Material>(people+id+"/Casual_shirt.mat");var relief=AssetDatabase.LoadAssetAtPath<Texture2D>(people+"textures/DG_bodyShape"+shape+".png");
                if(!shirt||!relief)throw new InvalidOperationException("Shirt material or relief missing: "+id);
                if(shirt.GetTexture("_BaseMap")){shirt.SetTexture("_BaseMap",null);shirt.SetColor("_BaseColor",shirt.GetColor("_BaseColor")*new Color(.92f,.92f,.92f,1));}
                shirt.SetTextureScale("_BaseMap",Vector2.one);shirt.SetTexture("_BumpMap",relief);shirt.SetFloat("_BumpScale",1.2f);shirt.EnableKeyword("_NORMALMAP");shirt.SetFloat("_Smoothness",.16f);EditorUtility.SetDirty(shirt);
            }
        }
        // Characters named directly in the scene stay in memory all the time. These two are only for comparison.
        static void StoreOldCharacters()
        {
            const string folder="Assets/PsychologyVR/Resources/Characters";if(!AssetDatabase.IsValidFolder(folder))AssetDatabase.CreateFolder("Assets/PsychologyVR/Resources","Characters");
            var scene=EditorSceneManager.OpenScene("Assets/PsychologyVR/Scenes/Consultation.unity");var session=UnityEngine.Object.FindFirstObjectByType<PrototypeSession>();bool changed=false;
            foreach(var appearance in session.appearances)
            {
                if(!appearance.prefab)continue;
                string path=folder+"/"+appearance.id+".asset";var stored=AssetDatabase.LoadAssetAtPath<StoredCharacter>(path);
                if(!stored){stored=ScriptableObject.CreateInstance<StoredCharacter>();AssetDatabase.CreateAsset(stored,path);}
                stored.prefab=appearance.prefab;stored.seatedClip=appearance.seatedClip;EditorUtility.SetDirty(stored);
                appearance.resourcePath="Characters/"+appearance.id;appearance.prefab=null;appearance.seatedClip=null;changed=true;
            }
            if(session.characterPrefab&&session.HasAppearance("metahuman-alex")){session.characterPrefab=null;session.seatedClip=null;changed=true;}
            if(changed){EditorUtility.SetDirty(session);EditorSceneManager.SaveScene(scene);}
        }
        static UniversalRendererData Copy(string name)
        {
            string path=Settings+name+".asset";AssetDatabase.DeleteAsset(path);
            if(!AssetDatabase.CopyAsset(Settings+"PC_Renderer.asset",path))throw new InvalidOperationException("Could not create "+path);
            return AssetDatabase.LoadAssetAtPath<UniversalRendererData>(path);
        }
        static void Surface(string name,Shader shader,Color spread,bool eye,float smoothness,float relief)
        {
            string path=Visuals+name+".mat";var material=AssetDatabase.LoadAssetAtPath<Material>(path);
            if(!material){material=new Material(shader);AssetDatabase.CreateAsset(material,path);}
            material.shader=shader;material.SetColor("_SkinSpread",spread);material.SetFloat("_SkinEye",eye?1:0);material.SetFloat("_Smoothness",smoothness);material.SetFloat("_BumpScale",relief);
            if(eye)material.DisableKeyword("_NORMALMAP");else material.EnableKeyword("_NORMALMAP");EditorUtility.SetDirty(material);
        }
    }
}
