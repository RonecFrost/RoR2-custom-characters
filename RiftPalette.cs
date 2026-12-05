using System;
using System.Collections.Generic;
using UnityEngine;
using RoR2;

namespace RiftwalkerMod
{
    // Only attached to Riftwalker's own body and selection display.
    public sealed class RiftPalette : MonoBehaviour
    {
        private static readonly Dictionary<Material, Material> materials = new Dictionary<Material, Material>();
        private static readonly HashSet<Material> generated = new HashSet<Material>();
        private static readonly Dictionary<Texture, Texture> textures = new Dictionary<Texture, Texture>();
        private float next;
        private bool warned;

        private void LateUpdate()
        {
            if (Time.unscaledTime < next) return;
            next = Time.unscaledTime + .75f;
            try
            {
                foreach (var model in GetComponentsInChildren<CharacterModel>(true))
                {
                    var infos = model.baseRendererInfos;
                    if (infos == null) continue;
                    for (int i=0;i<infos.Length;i++)
                    {
                        if (infos[i].defaultMaterial)
                            infos[i].defaultMaterial = PurpleMaterial(infos[i].defaultMaterial);
                    }
                    model.baseRendererInfos = infos;
                }
                foreach (var renderer in GetComponentsInChildren<Renderer>(true))
                {
                    if (!(renderer is MeshRenderer) && !(renderer is SkinnedMeshRenderer)) continue;
                    var originals = renderer.sharedMaterials;
                    bool changed = false;
                    for (int i=0;i<originals.Length;i++)
                    {
                        if (!originals[i]) continue;
                        var replacement = PurpleMaterial(originals[i]);
                        if (replacement != originals[i]) { originals[i]=replacement; changed=true; }
                    }
                    if (changed) renderer.sharedMaterials=originals;
                }
            }
            catch (Exception e)
            {
                if (!warned) { warned=true; Debug.LogWarning("[Riftwalker] Palette: " + e); }
            }
        }

        private static Color Shift(Color c, bool emissive)
        {
            Color.RGBToHSV(c,out var h,out var s,out var v);
            if (h < .43f || h > .72f || s < .18f) return c;
            float strength = Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.18f,.42f,s));
            var shifted=Color.HSVToRGB(emissive ? .79f : .76f, emissive ? Mathf.Max(s,.62f) : Mathf.Clamp(s*.72f,.24f,.62f), emissive ? v : Mathf.Min(1f,v*1.16f),true);
            shifted.a=c.a;
            return Color.Lerp(c,shifted,strength);
        }

        private static Material PurpleMaterial(Material source)
        {
            if (!source || generated.Contains(source)) return source;
            if (materials.TryGetValue(source,out var saved)) return saved ? saved : source;
            // Do not recolor transient damage overlays or unrelated equipment.
            string n = source.name.ToLowerInvariant();
            if (!(n.Contains("merc") || n.Contains("sword"))) return source;
            var mat = new Material(source) { name = "RiftwalkerPurple_" + source.name };
            generated.Add(mat); materials[source]=mat;
            foreach (string prop in new[]{"_MainTex","_BaseMap","_EmTex","_EmissionMap"})
            {
                if (!source.HasProperty(prop)) continue;
                var tex=source.GetTexture(prop);
                if (tex is Texture2D && tex.width>4 && tex.height>4)
                    mat.SetTexture(prop, PurpleTexture(tex));
            }
            foreach(string prop in new[]{"_Color","_BaseColor","_TintColor"})
                if(mat.HasProperty(prop)) mat.SetColor(prop,Shift(mat.GetColor(prop),false));
            foreach(string prop in new[]{"_EmColor","_EmissionColor"})
            {
                if(!mat.HasProperty(prop)) continue;
                var c=mat.GetColor(prop);
                float v=Mathf.Max(c.r,Mathf.Max(c.g,c.b));
                // Mercenary's emissive mask controls which parts glow.
                if (v>.015f) mat.SetColor(prop,new Color(.76f*v,.17f*v,1f*v,c.a));
            }
            return mat;
        }

        private static Texture PurpleTexture(Texture source)
        {
            if(textures.TryGetValue(source,out var cached)) return cached ? cached : source;
            RenderTexture rt=null; var previous=RenderTexture.active;
            try
            {
                rt=RenderTexture.GetTemporary(source.width,source.height,0,RenderTextureFormat.ARGB32,RenderTextureReadWrite.sRGB);
                Graphics.Blit(source,rt); RenderTexture.active=rt;
                var tex=new Texture2D(source.width,source.height,TextureFormat.RGBA32,true,false) { name="RiftwalkerPurple_"+source.name, filterMode=source.filterMode, wrapMode=source.wrapMode, anisoLevel=source.anisoLevel };
                tex.ReadPixels(new Rect(0,0,source.width,source.height),0,0);
                var pixels=tex.GetPixels();
                for(int i=0;i<pixels.Length;i++) pixels[i]=Shift(pixels[i],false);
                tex.SetPixels(pixels);tex.Apply(true,true);
                textures[source]=tex;
                return tex;
            }
            catch { textures[source]=source; return source; }
            finally { RenderTexture.active=previous; if(rt) RenderTexture.ReleaseTemporary(rt); }
        }
    }
}
