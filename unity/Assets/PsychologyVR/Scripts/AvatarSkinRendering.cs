using System.Collections.Generic;
using UnityEngine;

namespace PsychologyVR
{
    // Swaps skin, teeth and eyes to the soft skin shader. The original materials are never changed.
    public class AvatarSkinRendering : MonoBehaviour
    {
        readonly Dictionary<Renderer,Material[]> originals=new Dictionary<Renderer,Material[]>();
        readonly Dictionary<Material,Material> natural=new Dictionary<Material,Material>();
        RoomSurfaceLibrary library;Material skin,eye;
        public int SkinBindings {get;private set;}
        public void Initialize(bool useNatural)
        {
            library=Resources.Load<RoomSurfaceLibrary>("Visuals/SkinSurfaces");
            skin=Resources.Load<Material>("Visuals/SkinLit");eye=Resources.Load<Material>("Visuals/EyeLit");
            foreach(var renderer in GetComponentsInChildren<SkinnedMeshRenderer>())originals[renderer]=renderer.sharedMaterials;
            Apply(useNatural);
        }
        public void Apply(bool useNatural)
        {
            SkinBindings=0;
            foreach(var pair in originals)
            {
                var materials=(Material[])pair.Value.Clone();
                for(int i=0;i<materials.Length;i++)
                {
                    bool known=false;
                    if(library)foreach(var entry in library.entries)
                        if(materials[i]==entry.original){SkinBindings++;known=true;if(useNatural)materials[i]=entry.enhanced;break;}
                    var soft=Natural(materials[i]);if(!soft)continue;
                    if(!known)SkinBindings++;if(useNatural)materials[i]=soft;
                }
                if(pair.Key)pair.Key.sharedMaterials=materials;
            }
        }
        Material Natural(Material source)
        {
            if(!source||!skin||!eye||!source.HasProperty("_BaseMap")||source.renderQueue>2400)return null;
            if(natural.TryGetValue(source,out var made))return made;
            string n=source.name;bool isEye=n.Contains("EyeL_")||n.Contains("EyeR_"),teeth=n.Contains("Teeth");
            if(!isEye&&!teeth&&!n.Contains("Skin")&&!n.Contains("Body_Baked"))return natural[source]=null;
            var template=isEye?eye:skin;
            // The name stays: other parts of the game find the face by it.
            made=new Material(source){shader=template.shader,name=n};
            made.SetColor("_SkinSpread",template.GetColor("_SkinSpread")*(teeth?.6f:1));made.SetFloat("_SkinEye",isEye?1:0);
            made.SetFloat("_Smoothness",teeth?.6f:template.GetFloat("_Smoothness"));
            if(made.IsKeywordEnabled("_NORMALMAP")&&!teeth)made.SetFloat("_BumpScale",template.GetFloat("_BumpScale"));
            return natural[source]=made;
        }
        void OnDestroy(){foreach(var material in natural.Values)if(material)Destroy(material);}
    }
}
