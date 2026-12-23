using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;
using UBOAT.Mods.EnigmaM4;
using Object=UnityEngine.Object;

namespace EnigmaMod.UI
{
    // Paper and lens graphics use the same scene-space rendering path as the game interior.
    internal sealed class EnigmaDeskMarkings : MonoBehaviour
    {
        private const string Alphabet="ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789:.- ";
        private EnigmaM4Controller machine;
        private Transform stationaryProps;
        internal Transform StationaryProps => stationaryProps;
        private readonly List<Object> assets=new List<Object>();
        private readonly Dictionary<char,Texture2D> lensCache=new Dictionary<char,Texture2D>();
        private Texture2D card;
        private Color32[] atlas, stock;
        private Material lampFace;
        private Material wheelPlate;
        private Material slotMarkerMat;
        private readonly Mesh[] wheelTags = new Mesh[7];
        private readonly Renderer[] wheelTagRenderers = new Renderer[7];
        private readonly Renderer[] boxMarkers = new Renderer[7];
        private readonly Renderer[] spindleMarkers = new Renderer[5];
        private readonly MaterialPropertyBlock tagBlock = new MaterialPropertyBlock();
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private static readonly Color TagBaseEmission = new Color(.18f,.15f,.11f);
        private static readonly Color SlotIdleEmission = new Color(.95f,.70f,.22f);
        private static readonly Color SlotHoverEmission = new Color(1.55f,1.25f,.45f);
        private static readonly Color TagCompatEmission = new Color(.70f,.52f,.18f);
        private static readonly Color TagHoverEmission = new Color(1.20f,.92f,.30f);
        private int[] glyphMinX, glyphMaxX;
        private int capTopY, capBotY;
        private GameObject litWindow;
        private Texture m4GlyphMask;
        private readonly Dictionary<char,LitGlyphPatch> glyphPatches=new Dictionary<char,LitGlyphPatch>();
        private readonly MaterialPropertyBlock glyphProperties=new MaterialPropertyBlock();
        private RenderTexture glyphAlbedo;
        private RenderTexture glyphEmission;
        private Renderer litGlyphLens;
        private Texture glyphBaseAlbedo;
        private static readonly int EmissionMapId = Shader.PropertyToID("_EmissionMap");
        private char activeLamp;
        private string lastPrint;
        private EnigmaKey lastPublished;
        private string installed;
        private GameObject m3UkwPlaque;
        private Texture2D m3UkwTexB, m3UkwTexC;
        private string lastM3Ukw;
        private const int AtlasWidth=512, AtlasHeight=320, Tile=64, CardHeight=256;

        internal static EnigmaDeskMarkings Attach(EnigmaM4Controller machine,Shader interiorShader,Vector3 keySlip,Quaternion heading,Texture glyphMask)
        {
            var view=machine.gameObject.AddComponent<EnigmaDeskMarkings>();
            view.machine=machine;
            view.m4GlyphMask=glyphMask;
            view.Build(interiorShader,keySlip,heading);
            return view;
        }

        private T Own<T>(T asset) where T:Object {assets.Add(asset);return asset;}
        private GameObject Part(string name,Transform parent)
        {
            var g=new GameObject(name);g.layer=gameObject.layer;
            g.transform.SetParent(parent,false);return g;
        }

        private Texture2D Read(string leaf)
        {
            var tex=Own(new Texture2D(2,2,TextureFormat.RGBA32,true,false));
            var file=ModPaths.ModelsFile(leaf);
            if(!tex.LoadImage(File.ReadAllBytes(file)))throw new IOException(file);
            tex.wrapMode=TextureWrapMode.Clamp;
            tex.anisoLevel=8;
            return tex;
        }

        private void Build(Shader interior,Vector3 keySlip,Quaternion heading)
        {
            var mask=Read("Walzen-Aktiv.png");
            card=Read("Walzenzettel.png");
            if(mask.width!=AtlasWidth||mask.height!=AtlasHeight||card.width!=AtlasWidth||card.height!=CardHeight)
                throw new IOException("Unexpected Enigma print dimensions");
            atlas=mask.GetPixels32();
            stock=card.GetPixels32();
            lampFace=Own(new Material(interior));
            lampFace.SetColor("_Color",Color.white);
            lampFace.SetFloat("_Glossiness",.12f);
            lampFace.EnableKeyword("_EMISSION");
            var paper=Own(new Material(interior));
            paper.SetTexture("_MainTex",card);
            paper.SetColor("_Color",Color.white);
            paper.SetFloat("_Glossiness",.08f);
            litWindow=Surface("Lit lamp window",transform,lampFace,.0145f,.0145f,true);
            litWindow.SetActive(false);

            stationaryProps=Part("Enigma desk fittings",transform.parent).transform;
            var slip=Surface("Walzenzettel",stationaryProps,paper,.119f,.0595f,false);
            slip.transform.position=transform.parent.TransformPoint(keySlip + Vector3.up * .0018f);
            slip.transform.rotation=transform.parent.rotation*heading*Quaternion.Euler(90f,180f,0f);
        }

        // All compartments share the same printed plate atlas. Only UVs change on a swap.
        internal void LabelWheelBox(Transform box, Transform[] slots, GameObject[] wheels)
        {
            if (wheelPlate == null)
            {
                var labels = Read("walzenkasten-labels.png");
                wheelPlate = Own(new Material(lampFace));
                wheelPlate.SetTexture("_MainTex",labels);
                wheelPlate.SetTexture(EmissionMapId,labels);
                wheelPlate.SetColor("_EmissionColor",new Color(.18f,.15f,.11f));
            }
            for (int i=0; i<wheels.Length; i++)
            {
                if (wheels[i] == null) continue;
                if (wheelTags[i] == null)
                {
                    float x = box.InverseTransformPoint(slots[i].position).x;
                    var tag = Surface("Walzenschild "+(i+1),box,wheelPlate,.025f,.008f,false);
                    tag.transform.localPosition = new Vector3(x,.08025f,.0595f);
                    tag.transform.localRotation = Quaternion.Euler(90,180,0);
                    wheelTags[i] = tag.GetComponent<MeshFilter>().sharedMesh;
                    wheelTagRenderers[i] = tag.GetComponent<MeshRenderer>();
                }
                // build_walzenkasten_labels.py lays out four columns from the top left.
                string part = wheels[i].name;
                int index = part.StartsWith("UKW_",StringComparison.Ordinal)
                    ? 10 + (int)(NavalReflectorType)Enum.Parse(typeof(NavalReflectorType),part)
                    : (int)(NavalRotorType)Enum.Parse(typeof(NavalRotorType),part.Substring("Rotor_".Length));
                float u = (index%4)*.25f, v = (2-index/4)/3f;
                wheelTags[i].uv = new[] { new Vector2(u,v), new Vector2(u,v+1f/3f),
                    new Vector2(u+.25f,v+1f/3f), new Vector2(u+.25f,v) };
            }
        }

        private GameObject Surface(string name,Transform parent,Material mat,float w,float h,bool circle)
        {
            var g=Part(name,parent);
            var mesh=Own(new Mesh{name=name});
            Vector3[] v;
            if(circle)
            {
                v=new Vector3[33];
                var t=new int[96];
                for(int i=0;i<32;i++)
                {
                    float a=2f*Mathf.PI*i/32f;
                    v[i+1]=new Vector3(Mathf.Cos(a)*w*.5f,Mathf.Sin(a)*h*.5f,0f);
                    t[i*3]=0;t[i*3+1]=(i+1)%32+1;t[i*3+2]=i+1;
                }
                mesh.vertices=v;mesh.triangles=t;
            }
            else
            {
                v=new[]{new Vector3(-w/2,-h/2,0),new Vector3(-w/2,h/2,0),
                    new Vector3(w/2,h/2,0),new Vector3(w/2,-h/2,0)};
                mesh.vertices=v;mesh.triangles=new[]{0,1,2,0,2,3};
            }
            var uv=new Vector2[v.Length];
            for(int n=0;n<v.Length;n++)uv[n]=new Vector2(v[n].x/w+.5f,v[n].y/h+.5f);
            mesh.uv=uv;
            mesh.RecalculateNormals();mesh.RecalculateBounds();
            g.AddComponent<MeshFilter>().sharedMesh=mesh;
            g.AddComponent<MeshRenderer>().sharedMaterial=mat;
            return g;
        }

        private byte Mask(char c,int x,int y)
        {
            int glyph=Alphabet.IndexOf(c);
            if(glyph<0)return 0;
            int tx=(glyph%8)*Tile+x;
            int ty=AtlasHeight-1-(glyph/8)*Tile-y;
            return atlas[ty*AtlasWidth+tx].a;
        }

        private static byte Blend(byte baseCh, int ink, byte amount) =>
            (byte)((baseCh*(255-amount)+ink*amount+127)/255);

        // Bilinear glyph coverage at a fractional tile position (0 outside the tile).
        private float MaskAt(char c,float x,float y)
        {
            int x0=Mathf.FloorToInt(x),y0=Mathf.FloorToInt(y);
            float fx=x-x0,fy=y-y0,sum=0f;
            for(int j=0;j<2;j++)for(int i=0;i<2;i++)
            {
                int sx=x0+i,sy=y0+j;
                if(sx<0||sy<0||sx>=Tile||sy>=Tile)continue;
                sum+=Mask(c,sx,sy)/255f*(i==0?1f-fx:fx)*(j==0?1f-fy:fy);
            }
            return sum;
        }

        // M3 lamp window (its lens mesh is not readable, so the painted glyph cannot be lit
        // in place as on M4): the unlit dark lens with only the stencilled letter glowing.
        // The glyph is shrunk to the size of the letter painted on the M3 lens.
        private const float LitGlyphScale=.8f;
        private Texture2D LensTexture(char ch)
        {
            if(lensCache.TryGetValue(ch,out Texture2D cached))return cached;
            var pixels=new Color32[Tile*Tile];
            for(int y=0;y<Tile;y++)for(int x=0;x<Tile;x++)
            {
                float ink=MaskAt(ch,31.5f+(x-31.5f)/LitGlyphScale,31.5f+(y-31.5f)/LitGlyphScale);
                float rad=new Vector2(x-31.5f,y-31.5f).magnitude/32;
                float hot=.86f+.14f*(1f-Mathf.Min(1f,rad*1.6f));
                byte a=(byte)Mathf.RoundToInt(Mathf.Clamp01(ink)*255f);
                pixels[(63-y)*64+x]=new Color32(
                    Blend(24,(int)(255*hot),a),
                    Blend(22,(int)(204*hot),a),
                    Blend(20,(int)(116*hot),a),255);
            }
            var tex=Own(new Texture2D(Tile,Tile,TextureFormat.RGBA32,true,false));
            tex.wrapMode=TextureWrapMode.Clamp;tex.SetPixels32(pixels);tex.Apply();
            lensCache[ch]=tex;return tex;
        }

        private Vector3 LampCrown(Renderer lamp)
        {
            MeshFilter mesh=lamp.GetComponent<MeshFilter>();
            if(mesh==null||mesh.sharedMesh==null)
                return transform.InverseTransformPoint(lamp.bounds.center)+Vector3.up*.007f;
            Bounds bounds=mesh.sharedMesh.bounds;
            Vector3 center=transform.InverseTransformPoint(lamp.transform.TransformPoint(bounds.center));
            float top=float.MinValue;
            for(int i=0;i<8;i++)
            {
                var corner=new Vector3((i&1)==0?bounds.min.x:bounds.max.x,
                    (i&2)==0?bounds.min.y:bounds.max.y,(i&4)==0?bounds.min.z:bounds.max.z);
                top=Mathf.Max(top,transform.InverseTransformPoint(lamp.transform.TransformPoint(corner)).y);
            }
            return new Vector3(center.x,top+.0007f,center.z);
        }

        private sealed class LitGlyphPatch
        {
            public RectInt Rect;
            public Texture2D Texture;
            public Texture2D Emission;
        }

        // Draw the filament into the very same albedo pixels as the painted character.
        // The active window uses the original mesh, UVs, normal map, and material.
        private LitGlyphPatch MakeLitGlyphPatch(Renderer lens,Texture albedo)
        {
            var filter=lens.GetComponent<MeshFilter>();
            Mesh mesh=filter!=null?filter.sharedMesh:null;
            if(mesh==null||!mesh.isReadable||mesh.subMeshCount==0||m4GlyphMask==null)return null;
            Vector2[] uv=mesh.uv;
            int[] tris=mesh.GetTriangles(0);
            if(uv.Length!=mesh.vertexCount||tris.Length==0)return null;
            Vector2 lo=Vector2.one,hi=Vector2.zero;
            foreach(int i in tris){lo=Vector2.Min(lo,uv[i]);hi=Vector2.Max(hi,uv[i]);}
            int x=Mathf.Clamp(Mathf.FloorToInt(lo.x*albedo.width)-3,0,albedo.width-1);
            int y=Mathf.Clamp(Mathf.FloorToInt(lo.y*albedo.height)-3,0,albedo.height-1);
            int w=Mathf.Clamp(Mathf.CeilToInt(hi.x*albedo.width)+3-x,1,albedo.width-x);
            int h=Mathf.Clamp(Mathf.CeilToInt(hi.y*albedo.height)+3-y,1,albedo.height-y);
            var offset=new Vector2((float)x/albedo.width,(float)y/albedo.height);
            var scale=new Vector2((float)w/albedo.width,(float)h/albedo.height);
            Color[] baseMap=ReadPatch(albedo,w,h,offset,scale);
            Color[] mask=ReadPatch(m4GlyphMask,w,h,offset,scale);
            Color[] emissive=new Color[w*h];
            bool painted=false;
            for(int j=1;j<h-1;j++)for(int i=1;i<w-1;i++)
            {
                int k=j*w+i;
                var p=baseMap[k];
                float brightness=.2126f*p.r+.7152f*p.g+.0722f*p.b;
                float ink=Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.085f,.38f,brightness));
                if(ink<.001f)continue;
                // The mask locates the glyph; the original anti-aliased albedo edge
                // sets coverage. A one-texel neighbourhood keeps the soft edge intact.
                float coverage=0f;
                for(int oy=-1;oy<=1;oy++)for(int ox=-1;ox<=1;ox++)
                    coverage=Mathf.Max(coverage,mask[k+oy*w+ox].r);
                float light=ink*Mathf.SmoothStep(0f,1f,Mathf.InverseLerp(.05f,.52f,coverage));
                if(light<.001f)continue;
                painted=true;
                p.r+=.85f*light;
                p.g+=.55f*light;
                p.b+=.15f*light;
                baseMap[k]=p;
                emissive[k]=new Color(1.0f*light,0.72f*light,0.24f*light,1f);
            }
            if(!painted)return null;
            var patch=Own(new Texture2D(w,h,TextureFormat.RGBAHalf,false,true));
            patch.wrapMode=TextureWrapMode.Clamp;
            patch.SetPixels(baseMap);
            patch.Apply(false,true);
            var emTex=Own(new Texture2D(w,h,TextureFormat.RGBAHalf,false,true));
            emTex.wrapMode=TextureWrapMode.Clamp;
            emTex.SetPixels(emissive);
            emTex.Apply(false,true);
            return new LitGlyphPatch{Rect=new RectInt(x,y,w,h),Texture=patch,Emission=emTex};
        }

        private static Color[] ReadPatch(Texture source,int width,int height,Vector2 offset,Vector2 scale)
        {
            var tex=new Texture2D(width,height,TextureFormat.RGBAHalf,false,true);
            var previous=RenderTexture.active;
            var target=RenderTexture.GetTemporary(width,height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            try
            {
                Graphics.Blit(source,target,scale,offset);
                RenderTexture.active=target;
                tex.ReadPixels(new Rect(0,0,width,height),0,0,false);
                return tex.GetPixels();
            }
            finally
            {
                RenderTexture.active=previous;
                RenderTexture.ReleaseTemporary(target);
                Object.Destroy(tex);
            }
        }

        private bool PaintM4Glyph(char letter,Renderer lens)
        {
            if(litGlyphLens!=null)
            {
                litGlyphLens.GetPropertyBlock(glyphProperties,0);
                glyphProperties.SetTexture("_MainTex",glyphBaseAlbedo);
                litGlyphLens.SetPropertyBlock(glyphProperties,0);
                litGlyphLens=null;
            }
            Material material=lens!=null?lens.sharedMaterial:null;
            if(!machine.IsFourRotor||material==null||material.name!="RvI_LampLegend")return false;

            Texture original=material.mainTexture;
            if(original==null||m4GlyphMask==null)return false;
            if(!glyphPatches.TryGetValue(letter,out LitGlyphPatch patch))
            {
                patch=MakeLitGlyphPatch(lens,original);
                glyphPatches.Add(letter,patch);
            }
            if(patch==null){Debug.LogWarning("[EnigmaMod] No filament stroke for "+letter);return false;}

            if(glyphAlbedo==null)
            {
                glyphAlbedo=Own(new RenderTexture(original.width,original.height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear));
                glyphAlbedo.name="M4 active lamp atlas";
                glyphAlbedo.useMipMap=true;
                glyphAlbedo.autoGenerateMips=false;
                glyphAlbedo.filterMode=original.filterMode;
                glyphAlbedo.wrapMode=original.wrapMode;
                glyphAlbedo.anisoLevel=original.anisoLevel;
                glyphAlbedo.Create();
            }
            if(glyphEmission==null)
            {
                glyphEmission=Own(new RenderTexture(original.width,original.height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear));
                glyphEmission.name="M4 active lamp emission";
                glyphEmission.useMipMap=true;
                glyphEmission.autoGenerateMips=false;
                glyphEmission.filterMode=original.filterMode;
                glyphEmission.wrapMode=original.wrapMode;
                glyphEmission.anisoLevel=original.anisoLevel;
                glyphEmission.Create();
            }
            var saved=RenderTexture.active;
            var tile=RenderTexture.GetTemporary(patch.Rect.width,patch.Rect.height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            var emTile=RenderTexture.GetTemporary(patch.Rect.width,patch.Rect.height,0,RenderTextureFormat.ARGBHalf,RenderTextureReadWrite.Linear);
            try
            {
                Graphics.Blit(original,glyphAlbedo);
                Graphics.Blit(patch.Texture,tile);
                Graphics.CopyTexture(tile,0,0,0,0,patch.Rect.width,patch.Rect.height,glyphAlbedo,0,0,patch.Rect.x,patch.Rect.y);
                glyphAlbedo.GenerateMips();

                RenderTexture.active=glyphEmission;
                GL.Clear(false,true,Color.black);
                Graphics.Blit(patch.Emission,emTile);
                Graphics.CopyTexture(emTile,0,0,0,0,patch.Rect.width,patch.Rect.height,glyphEmission,0,0,patch.Rect.x,patch.Rect.y);
                glyphEmission.GenerateMips();
            }
            finally
            {
                RenderTexture.active=saved;
                RenderTexture.ReleaseTemporary(tile);
                RenderTexture.ReleaseTemporary(emTile);
            }

            lens.GetPropertyBlock(glyphProperties,0);
            glyphProperties.SetTexture("_MainTex",glyphAlbedo);
            glyphProperties.SetTexture(EmissionMapId,glyphEmission);
            lens.SetPropertyBlock(glyphProperties,0);
            glyphBaseAlbedo=original;
            litGlyphLens=lens;
            return true;
        }

        internal void SetLit(char letter)
        {
            if(litWindow==null)return;
            int i=EnigmaM4Controller.QwertzuOrder.IndexOf(letter);
            Renderer lens=i>=0?machine.lamps[i]:null;
            activeLamp=letter;
            bool useM4Glyph=PaintM4Glyph(letter,lens);
            litWindow.SetActive(lens!=null&&!useM4Glyph);
            if(lens==null||useM4Glyph)return;
            litWindow.transform.localPosition=LampCrown(lens);
            litWindow.transform.localRotation=Quaternion.Euler(90f,180f,0f);
            var tex=LensTexture(letter);
            lampFace.SetTexture("_MainTex",tex);
            lampFace.SetTexture("_EmissionMap",tex);
            // Only the letter carries emission. Brighter values bloom into a white letter with
            // a brown halo over the whole lens under the Type IX lighting.
            lampFace.SetColor("_EmissionColor",new Color(2.1f,1.85f,1.37f));
        }

        private void EnsureSlotMarkers(Transform box, Transform[] slots, Vector3[] rotorRest, Vector3 ukwRest)
        {
            if (slotMarkerMat == null)
            {
                slotMarkerMat = Own(new Material(lampFace));
                slotMarkerMat.SetColor("_Color", new Color(.95f,.78f,.36f));
                slotMarkerMat.SetFloat("_Glossiness", .10f);
                slotMarkerMat.EnableKeyword("_EMISSION");
            }
            for (int i = 0; i < boxMarkers.Length && i < slots.Length; i++)
            {
                if (boxMarkers[i] != null || slots[i] == null) continue;
                float x = box.InverseTransformPoint(slots[i].position).x;
                var bar = Surface("Walzenmarke " + (i + 1), box, slotMarkerMat, .025f, .0016f, false);
                bar.transform.localPosition = new Vector3(x, .08055f, .0561f);
                bar.transform.localRotation = Quaternion.Euler(90f, 180f, 0f);
                bar.SetActive(false);
                boxMarkers[i] = bar.GetComponent<MeshRenderer>();
            }
            for (int i = 0; i < 4 && i < machine.rotors.Length && i < rotorRest.Length; i++)
            {
                if (spindleMarkers[i] != null || machine.rotors[i] == null || machine.rotors[i].parent == null) continue;
                float w = i == 3 ? .012f : .018f;
                var bar = Surface("Spindelmarke " + (i + 1), machine.rotors[i].parent, slotMarkerMat, w, .0045f, false);
                bar.transform.localPosition = rotorRest[i] + new Vector3(0f, .022f, .0535f);
                bar.transform.localRotation = Quaternion.Euler(80f, 180f, 0f);
                bar.SetActive(false);
                spindleMarkers[i] = bar.GetComponent<MeshRenderer>();
            }
            if (spindleMarkers[4] == null && machine.IsFourRotor && machine.ukwReflectorMesh != null && machine.ukwReflectorMesh.parent != null)
            {
                var bar = Surface("Spindelmarke UKW", machine.ukwReflectorMesh.parent, slotMarkerMat, .010f, .0045f, false);
                bar.transform.localPosition = ukwRest + new Vector3(0f, .022f, .0535f);
                bar.transform.localRotation = Quaternion.Euler(80f, 180f, 0f);
                bar.SetActive(false);
                spindleMarkers[4] = bar.GetComponent<MeshRenderer>();
            }
        }

        internal void SetWheelSlotHighlights(Transform box, Transform[] slots, Vector3[] rotorRest, Vector3 ukwRest, int[] boxStates, int[] spindleStates)
        {
            if (box == null || slots == null) return;
            EnsureSlotMarkers(box, slots, rotorRest, ukwRest);
            for (int i = 0; i < boxMarkers.Length; i++)
            {
                int state = i < boxStates.Length ? boxStates[i] : 0;
                var mr = boxMarkers[i];
                if (mr != null)
                {
                    bool active = state > 0;
                    if (mr.gameObject.activeSelf != active) mr.gameObject.SetActive(active);
                    if (active)
                    {
                        mr.GetPropertyBlock(tagBlock);
                        tagBlock.SetColor(EmissionColorId, state == 2 ? SlotHoverEmission : SlotIdleEmission);
                        mr.SetPropertyBlock(tagBlock);
                    }
                }
                var tag = wheelTagRenderers[i];
                if (tag != null)
                {
                    tag.GetPropertyBlock(tagBlock);
                    tagBlock.SetColor(EmissionColorId, state == 2 ? TagHoverEmission : state == 1 ? TagCompatEmission : TagBaseEmission);
                    tag.SetPropertyBlock(tagBlock);
                }
            }
            for (int i = 0; i < spindleMarkers.Length; i++)
            {
                int state = i < spindleStates.Length ? spindleStates[i] : 0;
                var mr = spindleMarkers[i];
                if (mr == null) continue;
                bool active = state > 0;
                if (mr.gameObject.activeSelf != active) mr.gameObject.SetActive(active);
                if (active)
                {
                    mr.GetPropertyBlock(tagBlock);
                    tagBlock.SetColor(EmissionColorId, state == 2 ? SlotHoverEmission : SlotIdleEmission);
                    mr.SetPropertyBlock(tagBlock);
                }
            }
        }

        private void EnsureGlyphMetrics(byte[] type)
        {
            if (glyphMinX != null) return;
            int count = type.Length / (DeskPrint.CellW * DeskPrint.CellH);
            glyphMinX = new int[count];
            glyphMaxX = new int[count];
            int minYAll = DeskPrint.CellH, maxYAll = 0;
            for (int g = 0; g < count; g++)
            {
                int minX = DeskPrint.CellW, maxX = -1;
                int offset = g * DeskPrint.CellW * DeskPrint.CellH;
                for (int y = 0; y < DeskPrint.CellH; y++)
                    for (int x = 0; x < DeskPrint.CellW; x++)
                    {
                        if (type[offset + y * DeskPrint.CellW + x] <= 24) continue;
                        if (x < minX) minX = x;
                        if (x > maxX) maxX = x;
                        if (g >= 'A' - 32 && g <= 'Z' - 32)
                        {
                            if (y < minYAll) minYAll = y;
                            if (y > maxYAll) maxYAll = y;
                        }
                    }
                glyphMinX[g] = minX;
                glyphMaxX[g] = maxX;
            }
            capTopY = minYAll < maxYAll ? minYAll : 10;
            capBotY = minYAll < maxYAll ? maxYAll : 35;
        }

        private float MeasureProportional(byte[] type, string text)
        {
            if (string.IsNullOrEmpty(text)) return 0f;
            float w = 0f;
            const float letterGap = 3.2f, spaceGap = 13.5f;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ') { w += spaceGap; continue; }
                int g = DeskPrint.GlyphIndex(ch);
                if (g < glyphMaxX.Length && glyphMaxX[g] >= glyphMinX[g])
                    w += (glyphMaxX[g] - glyphMinX[g] + 1);
                if (i < text.Length - 1 && text[i + 1] != ' ') w += letterGap;
            }
            return w;
        }

        private static float SampleGlyph(byte[] type, int g, float sx, float sy)
        {
            int x0 = Mathf.FloorToInt(sx), y0 = Mathf.FloorToInt(sy);
            float fx = sx - x0, fy = sy - y0, sum = 0f;
            int baseOff = g * DeskPrint.CellW * DeskPrint.CellH;
            for (int j = 0; j < 2; j++) for (int i = 0; i < 2; i++)
            {
                int px = x0 + i, py = y0 + j;
                if (px < 0 || py < 0 || px >= DeskPrint.CellW || py >= DeskPrint.CellH) continue;
                sum += type[baseOff + py * DeskPrint.CellW + px] * (i == 0 ? 1f - fx : fx) * (j == 0 ? 1f - fy : fy);
            }
            return sum;
        }

        private void StampProportional(Color32[] pixels, byte[] type, string text, float startX, float middle, float scale)
        {
            if (string.IsNullOrEmpty(text)) return;
            const float letterGap = 3.2f, spaceGap = 13.5f;
            float capH = Mathf.Max(1f, capBotY - capTopY + 1);
            float topDst = middle - capH * scale * .5f;
            float cursor = startX;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (ch == ' ') { cursor += spaceGap * scale; continue; }
                int g = DeskPrint.GlyphIndex(ch);
                if (g >= glyphMaxX.Length || glyphMaxX[g] < glyphMinX[g]) continue;
                int minX = glyphMinX[g], maxX = glyphMaxX[g];
                int gw = maxX - minX + 1;
                int dw = Mathf.Max(1, Mathf.CeilToInt(gw * scale));
                int dh = Mathf.Max(1, Mathf.CeilToInt(DeskPrint.CellH * scale));
                int left = Mathf.RoundToInt(cursor);
                float srcTop = capTopY;
                for (int y = 0; y < dh; y++)
                {
                    float sy = srcTop - 4f + y / scale;
                    if (sy < 0f || sy >= DeskPrint.CellH - 1f) continue;
                    int dstY = Mathf.RoundToInt(topDst - 4f * scale + y);
                    if (dstY < 0 || dstY >= CardHeight) continue;
                    for (int x = 0; x < dw; x++)
                    {
                        int dstX = left + x;
                        if (dstX < 0 || dstX >= AtlasWidth - 12) continue;
                        float sx = minX + x / scale;
                        if (sx < 0f || sx >= DeskPrint.CellW - 1f) continue;
                        byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(SampleGlyph(type, g, sx, sy) / 255f) * 255f);
                        if (a == 0) continue;
                        int p = (CardHeight - 1 - dstY) * AtlasWidth + dstX;
                        var c = pixels[p];
                        pixels[p] = new Color32(Blend(c.r, 28, a), Blend(c.g, 22, a), Blend(c.b, 14, a), 255);
                    }
                }
                cursor += gw * scale;
                if (i < text.Length - 1 && text[i + 1] != ' ') cursor += letterGap * scale;
            }
        }

        private Texture2D BuildM3ReflectorTexture(string label)
        {
            const int tw = 160, th = 56;
            var pixels = new Color32[tw * th];
            for (int y = 0; y < th; y++)
            {
                for (int x = 0; x < tw; x++)
                {
                    bool edge = x < 3 || x >= tw - 3 || y < 3 || y >= th - 3;
                    int shade = edge ? -42 : ((y * 10 / th) - 5);
                    byte r = (byte)Mathf.Clamp(168 + shade, 0, 255);
                    byte g = (byte)Mathf.Clamp(136 + shade, 0, 255);
                    byte b = (byte)Mathf.Clamp(78 + shade, 0, 255);
                    pixels[(th - 1 - y) * tw + x] = new Color32(r, g, b, 255);
                }
            }
            var type = DeskPrint.GlyphAtlas();
            EnsureGlyphMetrics(type);
            float scale = 0.88f;
            float textW = MeasureProportional(type, label) * scale;
            float startX = (tw - textW) * 0.5f;
            float midY = th * 0.5f;
            float capH = Mathf.Max(1f, capBotY - capTopY + 1);
            float topDst = midY - capH * scale * 0.5f;
            float cursor = startX;
            for (int i = 0; i < label.Length; i++)
            {
                char ch = label[i];
                if (ch == ' ') { cursor += 13.5f * scale; continue; }
                int g = DeskPrint.GlyphIndex(ch);
                if (g >= glyphMaxX.Length || glyphMaxX[g] < glyphMinX[g]) continue;
                int minX = glyphMinX[g], maxX = glyphMaxX[g];
                int gw = maxX - minX + 1;
                int dw = Mathf.Max(1, Mathf.CeilToInt(gw * scale));
                int dh = Mathf.Max(1, Mathf.CeilToInt(DeskPrint.CellH * scale));
                int left = Mathf.RoundToInt(cursor);
                for (int y = 0; y < dh; y++)
                {
                    float sy = capTopY - 4f + y / scale;
                    if (sy < 0f || sy >= DeskPrint.CellH - 1f) continue;
                    int dstY = Mathf.RoundToInt(topDst - 4f * scale + y);
                    if (dstY < 3 || dstY >= th - 3) continue;
                    for (int x = 0; x < dw; x++)
                    {
                        int dstX = left + x;
                        if (dstX < 3 || dstX >= tw - 3) continue;
                        float sx = minX + x / scale;
                        if (sx < 0f || sx >= DeskPrint.CellW - 1f) continue;
                        byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(SampleGlyph(type, g, sx, sy) / 255f) * 255f);
                        if (a == 0) continue;
                        int p = (th - 1 - dstY) * tw + dstX;
                        var c = pixels[p];
                        pixels[p] = new Color32(Blend(c.r, 22, a), Blend(c.g, 18, a), Blend(c.b, 12, a), 255);
                    }
                }
                cursor += gw * scale;
                if (i < label.Length - 1 && label[i + 1] != ' ') cursor += 3.2f * scale;
            }
            var tex = Own(new Texture2D(tw, th, TextureFormat.RGBA32, true, false));
            tex.wrapMode = TextureWrapMode.Clamp;
            tex.anisoLevel = 8;
            tex.SetPixels32(pixels);
            tex.Apply(true, false);
            return tex;
        }

        private void UpdateM3ReflectorPlaque(string reflector, bool visible)
        {
            if (machine == null || machine.IsFourRotor || machine.ukwReflectorMesh == null) return;
            string norm = reflector == "C" ? "C" : "B";
            if (m3UkwPlaque == null)
            {
                m3UkwTexB = BuildM3ReflectorTexture("UKW B");
                m3UkwTexC = BuildM3ReflectorTexture("UKW C");
                var mat = Own(new Material(lampFace));
                mat.SetTexture("_MainTex", norm == "C" ? m3UkwTexC : m3UkwTexB);
                mat.SetTexture(EmissionMapId, norm == "C" ? m3UkwTexC : m3UkwTexB);
                mat.SetColor(EmissionColorId, new Color(.14f, .12f, .08f));
                mat.SetFloat("_Glossiness", .38f);
                m3UkwPlaque = Surface("M3_UKW_Plaque", transform, mat, .024f, .0084f, false);
                var meshFilter = machine.ukwReflectorMesh.GetComponentInChildren<MeshFilter>();
                if (meshFilter != null && meshFilter.sharedMesh != null)
                {
                    Bounds b = meshFilter.sharedMesh.bounds;
                    Vector3 center = transform.InverseTransformPoint(meshFilter.transform.TransformPoint(b.center));
                    float top = float.MinValue;
                    for (int i = 0; i < 8; i++)
                    {
                        var corner = new Vector3(
                            (i & 1) == 0 ? b.min.x : b.max.x,
                            (i & 2) == 0 ? b.min.y : b.max.y,
                            (i & 4) == 0 ? b.min.z : b.max.z);
                        top = Mathf.Max(top, transform.InverseTransformPoint(meshFilter.transform.TransformPoint(corner)).y);
                    }
                    m3UkwPlaque.transform.localPosition = new Vector3(center.x, top + .0009f, center.z);
                }
                else
                {
                    Vector3 fallback = transform.InverseTransformPoint(machine.ukwReflectorMesh.position);
                    m3UkwPlaque.transform.localPosition = fallback + new Vector3(0f, .052f, 0f);
                }
                m3UkwPlaque.transform.localRotation = Quaternion.Euler(90f, 180f, 0f);
                m3UkwPlaque.transform.SetParent(machine.ukwReflectorMesh, true);
                lastM3Ukw = norm;
                if (m3UkwPlaque.activeSelf != visible) m3UkwPlaque.SetActive(visible);
                return;
            }
            if (m3UkwPlaque.activeSelf != visible) m3UkwPlaque.SetActive(visible);
            if (lastM3Ukw == norm) return;
            var r = m3UkwPlaque.GetComponent<MeshRenderer>();
            if (r != null && r.sharedMaterial != null)
            {
                Texture2D next = norm == "C" ? m3UkwTexC : m3UkwTexB;
                r.sharedMaterial.SetTexture("_MainTex", next);
                r.sharedMaterial.SetTexture(EmissionMapId, next);
            }
            lastM3Ukw = norm;
        }

        internal void Step(bool lidOpen,EnigmaKey requested,string order,string m3Reflector=null)
        {
            if(!lidOpen&&activeLamp!='\0')SetLit('\0');
            if(machine!=null&&!machine.IsFourRotor&&!string.IsNullOrEmpty(m3Reflector))
                UpdateM3ReflectorPlaque(m3Reflector,lidOpen&&!machine.CoverClosed);
            if(requested==null||card==null||ReferenceEquals(lastPublished,requested)&&installed==order)return;
            lastPublished=requested;
            installed=order;
            string desired=(requested.IsFourRotor?(requested.ThinRotor.ToUpperInvariant()+" "):"")+string.Join(" ",requested.Rotors);
            string current=order.ToUpperInvariant();
            if(lastPrint==desired+"/"+current)return;
            lastPrint=desired+"/"+current;
            var pixels=(Color32[])stock.Clone();
            var type=DeskPrint.GlyphAtlas();
            EnsureGlyphMetrics(type);
            float wDesired=MeasureProportional(type,desired);
            float wCurrent=MeasureProportional(type,current);
            float scale=Mathf.Min(1.38f,356f/Mathf.Max(1f,Mathf.Max(wDesired,wCurrent)));
            StampProportional(pixels,type,desired,122f,111f,scale);
            StampProportional(pixels,type,current,122f,187f,scale);
            card.SetPixels32(pixels);card.Apply();
        }

        private void OnDestroy()
        {
            if(stationaryProps!=null)Destroy(stationaryProps.gameObject);
            foreach(var asset in assets)if(asset!=null)Destroy(asset);
        }
    }
}
