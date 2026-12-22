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

        private void Stamp(Color32[] pixels,string text,int startX,int middle,int advance)
        {
            var type=DeskPrint.GlyphAtlas();
            int height=advance*DeskPrint.CellH/DeskPrint.CellW,fromTop=middle-height*23/48;
            for(int i=0;i<text.Length;i++)
            {
                int left=startX+i*advance;
                if(left+advance>=AtlasWidth)break;
                int glyph=DeskPrint.GlyphIndex(text[i]);
                for(int y=0;y<height;y++)for(int x=0;x<advance;x++)
                {
                    byte a=type[(glyph*DeskPrint.CellH+y*DeskPrint.CellH/height)*DeskPrint.CellW+x*DeskPrint.CellW/advance];
                    if(a==0)continue;
                    int p=(CardHeight-1-fromTop-y)*AtlasWidth+left+x;
                    var c=pixels[p];
                    pixels[p]=new Color32(Blend(c.r,39,a),Blend(c.g,31,a),Blend(c.b,20,a),255);
                }
            }
        }

        internal void Step(bool lidOpen,EnigmaKey requested,string order)
        {
            if(!lidOpen&&activeLamp!='\0')SetLit('\0');
            if(requested==null||card==null||ReferenceEquals(lastPublished,requested)&&installed==order)return;
            lastPublished=requested;
            installed=order;
            string desired=(requested.IsFourRotor?(requested.ThinRotor.ToUpperInvariant()+" "):"")+string.Join(" ",requested.Rotors);
            string current=order.ToUpperInvariant();
            if(lastPrint==desired+"/"+current)return;
            lastPrint=desired+"/"+current;
            var pixels=(Color32[])stock.Clone();
            int maxLen = Math.Max(1, Math.Max(desired.Length, current.Length));
            int advance = Mathf.Min(25, 360 / maxLen);
            Stamp(pixels, desired, 122, 111, advance);
            Stamp(pixels, current, 122, 187, advance);
            card.SetPixels32(pixels);card.Apply();
        }

        private void OnDestroy()
        {
            if(stationaryProps!=null)Destroy(stationaryProps.gameObject);
            foreach(var asset in assets)if(asset!=null)Destroy(asset);
        }
    }
}