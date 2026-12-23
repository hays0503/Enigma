using System;
using System.Collections.Generic;
using System.IO;
using static EnigmaMod.UI.DeskPrint;
using UnityEngine;

namespace EnigmaMod.UI
{
    internal sealed partial class CipherPortfolio3D
    {
        private PrintArea pairNote;
        private Material pocketCard, pocketEdge, pocketPaper, pocketFacsimile, pocketInsertMaterial;
        // Private working copy of the reference supplied by the player. Not for mod redistribution.
        // Quelle cover loaded from Models/Data/quelle-front-2499.jpg

        // 1942 Tauschtafelplan supplied by the player. Zero is the untouched Quelle facsimile.
        private static readonly int[] Kennwort1942={1,2,3,4,3,5,0,2,1,5,6,7};
        private static readonly string[] KennwortLabels={"Quelle","Meer","Teich","Fluss","Bach","Strom","Ufer","Mündung"};
        // Kennwort word patches loaded from Models/Data/kennwort-patch-<1..7>.png
        private readonly Texture2D[] kennwortTextures=new Texture2D[KennwortLabels.Length];
        private int kennwortIndex;
        private Material meerFacsimile;
        private readonly List<GameObject> standardPocketFronts=new List<GameObject>();
        private readonly List<GameObject> meerPocketFronts=new List<GameObject>();
        internal string KennwortCover => KennwortLabels[kennwortIndex];

        internal void SelectKennwort(DateTime date)
        {
            if(pocketFacsimile==null || kennwortTextures[0]==null)return;
            int next=date.Year==1942?Kennwort1942[date.Month-1]:0;
            if(next==kennwortIndex)return;
            if(kennwortTextures[next]==null)
            {
                const int width=117,height=32,x=290,top=368;
                var baseline=kennwortTextures[0];
                var word=new Texture2D(2,2,TextureFormat.RGBA32,false,false);
                try
                {
                    if(!word.LoadImage(LoadDataBytes("kennwort-patch-" + next + ".png"),false) ||
                       word.width!=width || word.height!=height)
                        throw new InvalidDataException("Kennwort patch");
                    var cover=new Texture2D(baseline.width,baseline.height,TextureFormat.RGBA32,true,false);
                    owned.Add(cover);
                    cover.SetPixels32(baseline.GetPixels32());
                    cover.SetPixels32(x,baseline.height-top-height,width,height,word.GetPixels32());
                    cover.wrapMode=TextureWrapMode.Clamp;
                    cover.filterMode=FilterMode.Trilinear;
                    cover.anisoLevel=8;
                    cover.Apply(true,true);
                    kennwortTextures[next]=cover;
                }
                finally { Destroy(word); }
            }
            bool archiveMeer=next==1 && meerFacsimile!=null;
            if(!archiveMeer)pocketFacsimile.SetTexture("_MainTex",kennwortTextures[next]);
            foreach(var panel in standardPocketFronts)panel.SetActive(!archiveMeer);
            foreach(var panel in meerPocketFronts)panel.SetActive(archiveMeer);
            kennwortIndex=next;
        }

        private void MakePocketStock(Shader shader)
        {
            pocketCard=Mat(shader,new Color(.64f,.305f,.237f));
            pocketEdge=Mat(shader,new Color(.42f,.185f,.142f));
            pocketFacsimile=Mat(shader,new Color(.71f,.85f,1.00f));
            var frontTex=new Texture2D(2,2,TextureFormat.RGBA32,true,false);
            owned.Add(frontTex);
            if(!frontTex.LoadImage(LoadDataBytes("quelle-front-2499.jpg"),false))
                throw new InvalidDataException("Quelle cover texture");
            frontTex.wrapMode=TextureWrapMode.Clamp;
            frontTex.filterMode=FilterMode.Trilinear;
            frontTex.anisoLevel=8;
            kennwortTextures[0]=frontTex;
            ApplyQuellePixels(pocketFacsimile,frontTex);
            MakeMeerStock(shader);
            pocketPaper=Paper(shader,Inner[1]);
            var pocketInsert=Mat(shader,new Color(.77f,.89f,1.04f));
            var slipTex=new Texture2D(128,176,TextureFormat.RGBA32,true,false);
            owned.Add(slipTex);
            slipTex.wrapMode=TextureWrapMode.Clamp;
            var slipPixels=new Color32[128*176];
            for(int y=0;y<176;y++)
            for(int x=0;x<128;x++)
            {
                float grain=(Mathf.PerlinNoise(x*1.751f,y*1.419f)-.5f)*13f;
                float tip=Mathf.SmoothStep(0,1,Mathf.InverseLerp(.94f,1f,y/175f));
                slipPixels[y*128+x]=new Color32(
                    (byte)(207+10*tip+grain),(byte)(145+14*tip+grain),(byte)(131+4*tip+grain),255);
            }
            slipTex.SetPixels32(slipPixels);slipTex.Apply(true,true);
            ApplyQuellePixels(pocketInsert,slipTex);
            pocketInsertMaterial=pocketInsert;
            var fiber=new Texture2D(256,256,TextureFormat.RGBA32,true,false);
            fiber.wrapMode=TextureWrapMode.Clamp; fiber.anisoLevel=4; owned.Add(fiber);
            var pixels=new Color32[256*256];
            for(int y=0;y<256;y++)
            for(int x=0;x<256;x++)
            {
                float fray=Mathf.Clamp01((9f-Mathf.Min(Mathf.Min(x,255-x),Mathf.Min(y,255-y)))/9f);
                float cloud=Mathf.PerlinNoise(x*.071f,y*.071f)*.15f+Mathf.PerlinNoise(x*.025f,y*.025f)*.13f;
                int grain=unchecked(x*73856093 ^ y*19349663);
                byte shade=(byte)Mathf.Clamp(160f+255f*(cloud+fray*.075f)+(grain&15)-8f,0f,255f);
                pixels[y*256+x]=new Color32(shade,shade,shade,255);
            }
            fiber.SetPixels32(pixels); fiber.Apply(true,true);
            if(pocketCard.HasProperty("_MainTex"))pocketCard.SetTexture("_MainTex",fiber);
            if(pocketCard.HasProperty("_Glossiness"))pocketCard.SetFloat("_Glossiness",.025f);
        }

        private static void ApplyQuellePixels(Material material,Texture2D texture)
        {
            material.SetTexture("_MainTex",texture);
            if(material.HasProperty("_Glossiness"))material.SetFloat("_Glossiness",0f);
            if(material.HasProperty("_Metallic"))material.SetFloat("_Metallic",0f);

        }

        private void MakeMeerStock(Shader shader)
        {
            string path=ModPaths.ModelsFile("Meer-992.jpg");
            if(!File.Exists(path))return; // Keep the previous cover if the optional scan is absent.
            Texture2D scan=null;
            try
            {
                scan=new Texture2D(2,2,TextureFormat.RGBA32,true,false);
                if(!scan.LoadImage(File.ReadAllBytes(path),true) || scan.width!=1160 || scan.height!=1594)
                    throw new InvalidDataException("Meer cover texture");
                scan.wrapMode=TextureWrapMode.Clamp;
                scan.filterMode=FilterMode.Trilinear;
                scan.anisoLevel=8;
                meerFacsimile=Mat(shader,new Color(.71f,.85f,1f));
                ApplyQuellePixels(meerFacsimile,scan);
                owned.Add(scan);
                kennwortTextures[1]=scan;
            }
            catch(Exception e)
            {
                if(scan!=null)Destroy(scan);
                meerFacsimile=null;
                Debug.LogWarning("[EnigmaMod] Meer front cover unavailable: "+e.Message);
            }
        }

        private void PocketPanel(Transform parent,string name,float z,bool front,bool meer=false)
        {
            float w=PocketW,h=PocketH,hw=w*.5f,hh=h*.5f;
            const float thickness=.00068f;
            float radius=meer?.00157f:.00134f, notch=meer?w*(35f/568f):.00757f;
            float[] centers=meer?new[]{MY(667),MY(546),MY(243),MY(120)}:new[]{Y(683),Y(559),Y(256),Y(133)};
            float MY(float pixel)=>h*(.5f-pixel/780f);
            float MX(float pixel)=>w*(pixel/568f-.5f);
            float Y(float pixel)=>h*(.5f-(pixel-9)/797f);
            float X(float pixel)=>w*((pixel-7)/580f-.5f);
            float Corner(float x,float rx,float ry)
            {
                float t=Mathf.Clamp01((Mathf.Abs(x)-hw+rx)/rx);
                return ry*(1-Mathf.Sqrt(1-t*t));
            }
            var v=new List<Vector3>();var uv=new List<Vector2>();var face=new List<int>();var rim=new List<int>();var inside=new List<int>();
            void Quad(List<int> indices,Vector3 a,Vector3 b,Vector3 c,Vector3 d)
            {
                int n=v.Count;v.Add(a);v.Add(b);v.Add(c);v.Add(d);
                foreach(var p in new[]{a,b,c,d})uv.Add(new Vector2(.5f+p.x/w,.5f+p.y/h));
                indices.AddRange(indices==rim?new[]{n,n+2,n+1,n+2,n+3,n+1}:new[]{n,n+1,n+2,n+2,n+1,n+3});
            }
            void Wall(float x0,float y0,float x1,float y1)
            {
                Quad(rim,new Vector3(x0,y0,z-thickness*.5f),new Vector3(x0,y0,z+thickness*.5f),
                    new Vector3(x1,y1,z-thickness*.5f),new Vector3(x1,y1,z+thickness*.5f));
            }
            void Face(float x0,float x1,float lo0,float lo1,float hi0,float hi1)
            {
                float f=z-thickness*.5f,b=z+thickness*.5f;
                Quad(face,new Vector3(x0,lo0,f),new Vector3(x0,hi0,f),new Vector3(x1,lo1,f),new Vector3(x1,hi1,f));
                Quad(inside,new Vector3(x0,hi0,b),new Vector3(x0,lo0,b),new Vector3(x1,hi1,b),new Vector3(x1,lo1,b));
            }
            float Opening(float x)=>Mathf.Sqrt(Mathf.Max(0,notch*notch-x*x))*
                (meer?(h*(42f/780f)/notch):(front?1.25f:.72f));
            // A–J packet: three holes near each outer edge and two near each label edge.
            for(int row=0;row<4;row++)
            {
                float y=centers[row];
                float[] xs=meer?
                    (row==0?new[]{MX(109),MX(284),MX(461)}:row==3?new[]{MX(107),MX(284),MX(460)}:new[]{MX(200),MX(367)}):
                    (row==0?new[]{X(115),X(295),X(475)}:row==3?new[]{X(117),X(297),X(475)}:new[]{X(212),X(381)});
                var cuts=new SortedSet<float>{-hw,hw};
                foreach(float x in xs)
                    for(int k=0;k<=16;k++)cuts.Add(x-radius*Mathf.Cos(k*Mathf.PI/16f));
                if(row==3)
                    for(int k=0;k<=24;k++)cuts.Add(-notch*Mathf.Cos(k*Mathf.PI/24f));
                if(row==0 || row==3)
                    for(int k=0;k<=10;k++)
                    {
                        float t=(row==3?.0055f:.003f)*(1-Mathf.Cos(k*Mathf.PI/20f));
                        cuts.Add(-hw+t);cuts.Add(hw-t);
                    }
                float last=-hw;
                foreach(float x in cuts)
                {
                    if(x-last<.0000001f)continue;
                    float lo=row==0?-hh:(centers[row-1]+y)*.5f;
                    float hi=row==3?hh:(centers[row+1]+y)*.5f;
                    float lo0=lo,lo1=lo,hi0=hi,hi1=hi;

                    if(row==3)
                    {
                        hi0-=Opening(last)+Corner(last,.0055f,.0059f);
                        hi1-=Opening(x)+Corner(x,.0055f,.0059f);
                    }
                    if(row==0)
                    {
                        lo0+=Corner(last,.003f,.0032f);
                        lo1+=Corner(x,.003f,.0032f);
                    }
                    bool hole=false;
                    foreach(float cx in xs)
                    {
                        if(Mathf.Abs((last+x)*.5f-cx)>=radius)continue;
                        float Arc(float t)=>Mathf.Sqrt(Mathf.Max(0,radius*radius-(t-cx)*(t-cx)));
                        float a=Arc(last),b=Arc(x);
                        Face(last,x,lo0,lo1,y-a,y-b);Face(last,x,y+a,y+b,hi0,hi1);
                        Wall(last,y+a,x,y+b);Wall(x,y-b,last,y-a);
                        hole=true;break;
                    }
                    if(!hole)Face(last,x,lo0,lo1,hi0,hi1);
                    if(row==0)Wall(last,lo0,x,lo1);
                    if(row==3)Wall(x,hi1,last,hi0);
                    last=x;
                }
            }
            Wall(-hw,hh-.0059f,-hw,-hh+.0032f);Wall(hw,-hh+.0032f,hw,hh-.0059f);
            var go=new GameObject(name){layer=gameObject.layer};go.transform.SetParent(parent,false);
            var mesh=new Mesh{vertices=v.ToArray(),uv=uv.ToArray(),subMeshCount=3};
            mesh.SetTriangles(face.ToArray(),0);mesh.SetTriangles(rim.ToArray(),1);mesh.SetTriangles(inside.ToArray(),2);
            mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;
            go.AddComponent<MeshRenderer>().sharedMaterials=new[]{meer?meerFacsimile:front?pocketFacsimile:pocketCard,pocketEdge,pocketCard};
            if(front)
            {
                (meer?meerPocketFronts:standardPocketFronts).Add(go);
                go.SetActive(meer==(kennwortIndex==1 && meerFacsimile!=null));
            }
        }

        private void BuildPocket(Transform parent)
        {
            PocketPanel(parent,"Quelle rear card",.00235f,false);
            PocketPanel(parent,"Quelle front card",-.00235f,true);
            if(meerFacsimile!=null)PocketPanel(parent,"Meer 992 front card",-.00235f,true,true);
            for(int side=-1;side<=1;side+=2)
                Block(parent,"Folded closed side seam",new Vector3(side*(PocketW*.5f-.00085f),-.00135f,0),
                    new Vector3(.0015f,PocketH-.0091f,.0045f),pocketEdge);
            Block(parent,"Folded closed bottom seam",new Vector3(0,-PocketH*.5f+.0008f,.0f),
                new Vector3(PocketW-.002f,.0015f,.0045f),pocketEdge);
            for(int i=0;i<6;i++)
                Block(parent,"Unbound pink insert "+(i+1),new Vector3((i-2)*.00018f,.0031f-i*.00065f,.0015f-i*.00058f),
                    new Vector3(PocketW-.005f,PocketH-.0043f,.00037f),pocketInsertMaterial);

        }


        private void MakeTafel(Shader shader)
        {
            const float w=TafelW,h=TafelH;
            // Landscape loose sheet; backings carry no printed cipher payload.
            for(int i=0;i<2;i++)
                Block(looseTables,"Loose sheet backing "+i,
                    new Vector3(-.0205f+i*.0014f,.0070f-i*.0014f,.0011f+i*.00038f),
                    new Vector3(w,h,.00035f),pocketPaper);
            tafelFace=new GameObject("Tafel C landscape printed face"){layer=gameObject.layer};
            tafelFace.transform.SetParent(looseTables,false);
            tafelFace.transform.localPosition=new Vector3(-.0215f,.0087f,-.0006f);
            var mesh=new Mesh();
            mesh.vertices=new[]{new Vector3(-w/2,-h/2,0),new Vector3(w/2,-h/2,0),
                new Vector3(-w/2,h/2,0),new Vector3(w/2,h/2,0)};
            mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};
            mesh.triangles=new[]{0,2,1,1,2,3};
            mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
            tafelFace.AddComponent<MeshFilter>().sharedMesh=mesh;
            tafelTexture=new Texture2D(2,2,TextureFormat.RGBA32,true,false);
            owned.Add(tafelTexture);
            if(!tafelTexture.LoadImage(LoadDataBytes("tafel-template.jpg"),false))
                throw new InvalidDataException("Tafel template");
            tafelTemplate=tafelTexture.GetPixels32();
            tafelTexture.wrapMode=TextureWrapMode.Clamp;tafelTexture.anisoLevel=8;
            tafelTexture.filterMode=FilterMode.Trilinear;
            var mat=Paper(shader,new Color(.75f,.84f,1.00f));
            ApplyQuellePixels(mat,tafelTexture);
            tafelFace.AddComponent<MeshRenderer>().sharedMaterial=pageMats[1]=mat;
            // A brass rule laid under the row being read. It stays where it was left.
            var brass=Mat(shader,new Color(.62f,.46f,.20f));brass.SetFloat("_Glossiness",.55f);
            tafelRuler=Block(tafelFace.transform,"Brass reading rule",Vector3.zero,new Vector3(w+.010f,.0095f,.0012f),brass).transform;
            Block(tafelRuler,"Bevelled edge",new Vector3(0,.44f,-.55f),new Vector3(1f,.10f,.12f),Mat(shader,new Color(.80f,.65f,.36f)));
            tafelRuler.gameObject.SetActive(false);
        }

        // The printed cell under the ray as TafelCell + 26 * first letter + second letter.
        private int TafelPoint(Ray ray)
        {
            if(!TafelActive)return -1;
            Transform t=tafelFace.transform;
            Vector3 p=t.InverseTransformPoint(ray.origin),v=t.InverseTransformVector(ray.direction);
            if(Mathf.Abs(v.z)<.00001f)return -1;
            float d=-p.z/v.z;if(d<0)return -1;
            Vector3 hit=p+d*v;
            int x=Mathf.FloorToInt((hit.x/TafelW+.5f)*tafelTexture.width);
            int row=Mathf.FloorToInt(((.5f-hit.y/TafelH)*tafelTexture.height-TafelTop)/TafelRow);
            int col=Mathf.FloorToInt((x-TafelColumn(0)+4)*13f/1101f);
            if(row<0||row>25||col<0||col>12)return -1;
            return TafelCell+(tafelSide*13+col)*26+row;
        }

        private void StepRuler()
        {
            if(!TafelActive){tafelRuler.gameObject.SetActive(false);return;}
            if(hoveredControl<TafelCell)return;
            // Top edge on the lower line of the row, so that the rows below stay covered.
            float line=TafelTop+(((hoveredControl-TafelCell)%26)+1)*TafelRow+1;
            var target=new Vector3(0,(.5f-line/tafelTexture.height)*TafelH-.00475f,-.0008f);
            tafelRuler.localPosition=tafelRuler.gameObject.activeSelf
                ? Vector3.Lerp(tafelRuler.localPosition,target,1f-Mathf.Exp(-Time.unscaledDeltaTime*22f)) : target;
            tafelRuler.gameObject.SetActive(true);
        }

        internal void ReadTafel(string[] pairs,int side,string day,string hint,char card,string ticked)
        {
            Display(1,side!=0,side==0);
            if(pairs==null||pairs.Length!=676)throw new InvalidDataException("Tafel requires all 676 pairs");
            // Cache by both data and visible metadata; do not rerasterize on ordinary desk updates.
            pairNote.gameObject.SetActive(hint != null);
            if (hint != null) pairNote.Write(hint, 20);
            int start=side==0?0:13;
            string stamp=day+"|"+KennwortCover+"|"+side+"|"+card+"|"+ticked;
            var printed=new System.Text.StringBuilder(338*6);
            for(int col=0;col<13;col++)for(int row=0;row<26;row++)
            {
                int index=(start+col)*26+row;
                printed.Append((char)('A'+start+col)).Append((char)('A'+row))
                    .Append('=').Append(pairs[index]).Append('\n');
            }
            string payload=printed.ToString();
            tafelSide=side;
            if(tafelStamp==stamp && tafelPairs==payload)return;
            var pixels=(Color32[])tafelTemplate.Clone();
            var glyphs=GlyphAtlas();
            int w=tafelTexture.width,h=tafelTexture.height;
            void Word(string text,int left,int top,int cw,int ch,Color32 ink)
            {
                for(int i=0;i<text.Length;i++)
                {
                    char c=text[i];int g=GlyphIndex(c);
                    for(int y=0;y<ch;y++)for(int x=0;x<cw;x++)
                    {
                        int xx=left+i*cw+x,yy=top+y;
                        if(xx<0||xx>=w||yy<0||yy>=h)continue;
                        int a=glyphs[(g*CellH+y*CellH/ch)*CellW+x*CellW/cw];
                        if(a==0)continue;
                        int n=(h-1-yy)*w+xx;Color32 old=pixels[n];
                        pixels[n]=new Color32((byte)(old.r+(ink.r-old.r)*a/255),
                            (byte)(old.g+(ink.g-old.g)*a/255),(byte)(old.b+(ink.b-old.b)*a/255),255);
                    }
                }
            }
            var textInk=new Color32(102,29,29,255);
            var noteInk=new Color32(120,41,35,255);
            Word(KennwortCover,123,69,14,28,noteInk);
            // The supplied blank is headed Tafel C. Typeset the actual campaign card here.
            if(card!='C')
            {
                for(int y=56;y<94;y++) for(int x=787;x<812;x++)
                    pixels[(h-1-y)*w+x]=tafelTemplate[(h-1-y)*w+x+32];
                Word(card.ToString(),787,58,23,44,new Color32(166,80,73,255));
            }
            for(int col=0;col<13;col++)for(int row=0;row<26;row++)
            {
                int index=(start+col)*26+row;
                // Like the source: full pair at the top; the lead character is implied below.
                string entry=(row==0?((char)('A'+start+col)).ToString():" ")+
                    ((char)('A'+row)).ToString()+"="+pairs[index];
                Word(entry,TafelColumn(col),TafelTop+row*TafelRow,15,TafelRow,textInk);
            }
            for(int i=0;i+1<ticked.Length;i+=2)
            {
                int col=ticked[i]-'A'-start;
                if(col<0||col>12)continue;
                // One loose turn of the pencil, not a perfect ellipse.
                float cx=TafelColumn(col)+37,cy=TafelTop+(ticked[i+1]-'A')*TafelRow+12;
                for(int step=0;step<760;step++)
                {
                    float a=step*.0091f-2.2f,wide=43f+step*.004f,high=14.5f+Mathf.Sin(a*.5f)*1.5f;
                    float px=cx+Mathf.Cos(a)*wide,py=cy+Mathf.Sin(a)*high;
                    for(int y=-1;y<=1;y++)for(int x=-1;x<=1;x++)
                    {
                        int xx=Mathf.RoundToInt(px)+x,yy=Mathf.RoundToInt(py)+y;
                        if(xx<0||xx>=w||yy<0||yy>=h||x!=0&&y!=0)continue;
                        int n=(h-1-yy)*w+xx;Color32 old=pixels[n];
                        pixels[n]=Color32.Lerp(old,new Color32(48,47,52,255),.34f);
                    }
                }
            }
            Word(day+"  /  UBOAT Spieltafel",27,754,12,26,noteInk);
            Word(side==0?"A-M  /  siehe Rückseite":"N-Z  /  Rückseite",847,754,12,26,noteInk);
            tafelTexture.SetPixels32(pixels);tafelTexture.Apply(true,false);
            tafelPairs=payload;tafelStamp=stamp;
        }


        private GameObject registerBook;
    }
}
