using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using UnityEngine;

namespace EnigmaMod.UI
{
    // The desk typewriter, shared by documents and operator notes (Tools/build_deskprint_atlas.py).
    internal static class DeskPrint
    {
        internal const int CellW=25, CellH=48;
        private const float PixelsPerMetre=6300f;
        private static readonly string Extra="—–←→";
        private static byte[] atlas;
        internal static int GlyphIndex(char c) =>
            c >= 32 && c < 256 ? c - 32 :
            c >= 0x400 && c < 0x460 ? 224 + c - 0x400 :
            Extra.IndexOf(c) >= 0 ? 320 + Extra.IndexOf(c) : '?' - 32;

        internal static byte[] GlyphAtlas()
        {
            if(atlas!=null)return atlas;
            string path = ModPaths.ModelsFile(Path.Combine("Data", "deskprint-atlas.bin.gz"));
            if(!File.Exists(path))
            {
                Debug.LogError("[EnigmaMod] Missing DeskPrint atlas at " + path);
                throw new FileNotFoundException("Missing DeskPrint atlas", path);
            }
            using(var source=File.OpenRead(path))
            using(var gz=new GZipStream(source,CompressionMode.Decompress))
            using(var data=new MemoryStream())
            { gz.CopyTo(data);return atlas=data.ToArray(); }
        }

        internal sealed class PrintArea
        {
            internal GameObject gameObject;
            internal Texture2D Texture;
            private string Value;
            internal Material stock;
            internal float Letter;   // metres; 0 fills the area
            private Color32[] pixels;
            internal void Write(string value,int columns=0)
            {
                if(Value==value)return;
                Value=value;
                string[] lines=(value??"").Replace("\r","").Split('\n');
                int cols=Mathf.Max(1,columns);
                foreach(var line in lines)cols=Mathf.Max(cols,line.Length);
                int w=Texture.width,h=Texture.height;
                float k=Mathf.Min(w*.88f/(cols*CellW),h*.78f/(lines.Length*CellH));
                if(Letter>0f)k=Mathf.Min(k,Letter*PixelsPerMetre/CellW);
                if(pixels==null)pixels=new Color32[w*h];
                for(int i=0;i<pixels.Length;i++)pixels[i]=new Color32(255,255,255,255);
                var glyphs=GlyphAtlas();
                int xmax=Mathf.CeilToInt(cols*CellW*k),ymax=Mathf.CeilToInt(lines.Length*CellH*k);
                int x0=(w-xmax)/2, y0=(h-ymax)/2;
                if(columns>0)
                {
                    // Crop the unused bottom of the note without stretching the print.
                    float used=Mathf.Min(1f,(ymax+2f*x0)/h);
                    stock.mainTextureScale=new Vector2(1f,used);
                    stock.mainTextureOffset=new Vector2(0f,1f-used);
                    gameObject.transform.localScale=new Vector3(1f,used,1f);
                    y0=Mathf.RoundToInt((used*h-ymax)*.5f);
                }
                for(int y=0;y<ymax;y++)
                {
                    int sy=(int)(y/k),row=sy/CellH;
                    if(row>=lines.Length)break;
                    string line=lines[row];
                    for(int x=0;x<xmax;x++)
                    {
                        int sx=(int)(x/k),col=sx/CellW;
                        if(col>=line.Length)break;
                        char c=line[col];
                        int g=GlyphIndex(c);
                        int opacity=glyphs[(g*CellH+sy%CellH)*CellW+sx%CellW];
                        var gray=(byte)(255-opacity*229/255);
                        pixels[(h-1-y0-y)*w+x0+x]=new Color32(gray,gray,gray,255);
                    }
                }
                Texture.SetPixels32(pixels);Texture.Apply(true,false);
                if(columns==0)pixels=null;
            }
        }

        internal static PrintArea Ink(List<UnityEngine.Object> owned,Transform p,string name,float x,float y,float z,float width,float height,Material stock,string value="",float letter=0f)
        {
            var go=new GameObject(name){ layer=p.gameObject.layer };
            go.transform.SetParent(p,false);go.transform.localPosition=new Vector3(x,y,z);
            var mesh=new Mesh();
            mesh.vertices=new[]{new Vector3(0,-height,0),new Vector3(width,-height,0),new Vector3(0,0,0),new Vector3(width,0,0)};
            mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};
            mesh.triangles=new[]{0,2,1,1,2,3};
            mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
            var tex=new Texture2D(Mathf.CeilToInt(width*PixelsPerMetre),Mathf.CeilToInt(height*PixelsPerMetre),TextureFormat.RGBA32,true,false);
            tex.wrapMode=TextureWrapMode.Clamp;tex.anisoLevel=4;owned.Add(tex);
            var mat=new Material(stock);mat.SetTexture("_MainTex",tex);owned.Add(mat);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;
            var area=new PrintArea{gameObject=go,Texture=tex,stock=mat,Letter=letter};
            if(value!=null)area.Write(value);
            return area;
        }
    }
}
