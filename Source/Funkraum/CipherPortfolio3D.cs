using System;
using System.Collections.Generic;
using System.IO;
using static EnigmaMod.UI.DeskPrint;
using UnityEngine;

namespace EnigmaMod.UI
{
    // All pages, covers and tabs are rendered on the desk in world space.
    internal sealed class CipherPortfolio3D : MonoBehaviour
    {
        private readonly List<UnityEngine.Object> owned = new List<UnityEngine.Object>();
        private readonly Collider[] selectors = new Collider[5];
        private readonly Vector3[] selectorRestPos = new Vector3[5];
        private readonly float[] selectorHover = new float[5];
        private readonly float[] slotHover = new float[2];
        private int hoveredDeskItem = -1;
        private Transform spread, stack;
        private int selected;
        private const int NetTabs = 10, MonthTabs = NetTabs + 8;
        private readonly BoxCollider[] tabs = new BoxCollider[MonthTabs + 12];
        private readonly Material[] tabInk = new Material[MonthTabs + 12];
        private static readonly int[] TabHits = { 0, 1, 2, 6, 7, 95, 3, 4, 190, 191 };
        private static int TabHit(int tab) => tab < NetTabs ? TabHits[tab] :
            tab < MonthTabs ? KeyEnvelope.NetworkTab + tab - NetTabs : KeyEnvelope.MonthTab + tab - MonthTabs;
        // The envelope tabs whose sheet is currently out.
        private int netTab = -1, monthTab = -1;
        private readonly int[] slotVolumes = { -1, -1 };
        private readonly GameObject[] slotRoots = new GameObject[2];
        private readonly GameObject[] slotPapers = new GameObject[2];
        private readonly BoxCollider[] slotColliders = new BoxCollider[2];
        private readonly Texture2D[] slotTextures = new Texture2D[2];
        private readonly Material[] slotMats = new Material[2];
        private readonly GameObject[] slotFrames = new GameObject[2];
        private readonly GameObject[] slotCreases = new GameObject[2];
        private Vector3 slot1Local, slot2Local;
        private static readonly Color[] SpineColors = {
            new Color(.65f, .49f, .29f), // 0: Keys
            new Color(.56f, .24f, .23f), // 1: Pairs
            new Color(.19f, .34f, .23f), // 2: Groups
            new Color(.42f, .18f, .12f), // 3: Manual
            new Color(.49f, .105f, .11f) // 4: Rules
        };
        private static string[] SpineLabels() => new[] {
            Localization.Tr("Ключи", "Schlüssel", "Keys"),
            Localization.Tr("Пары", "Paare", "Pairs"),
            Localization.Tr("Группы", "Gruppen", "Groups"),
            Localization.Tr("Пособие", "Handbuch", "Manual"),
            Localization.Tr("Правила", "Regeln", "Rules")
        };
        private Transform linkMark;
        private int hoveredControl = -1;
        private float zoomFactor = 1f;
        private float smoothZoom = 1f;
        private float pageFlipPulse;
        private static readonly Color TabIdle = new Color(.80f, .73f, .55f);
        private static readonly Color TabActive = new Color(.86f, .59f, .28f);
        private static readonly Color TabHover = new Color(1f, .92f, .70f);
        private static readonly Color CloseIdle = new Color(.56f, .22f, .18f);
        private static readonly Color CloseHover = new Color(.78f, .30f, .24f);
        private static readonly Color NavIdle = new Color(.84f, .76f, .58f);
        private static readonly Color NavHover = new Color(.98f, .92f, .74f);
        private static readonly Color[] Outer={new Color(.65f,.49f,.29f),new Color(.42f,.16f,.095f),new Color(.42f,.11f,.075f)};
        private static readonly Color[] Inner={new Color(.93f,.84f,.64f),new Color(.90f,.69f,.64f),new Color(.91f,.86f,.69f)};
        internal string PrintedLeft => selected==1?tafelPairs:"";
        internal bool TafelActive => tafelFace!=null && tafelFace.activeInHierarchy;
        internal bool HasOpenSlotBook => slotVolumes[0] >= 0 || slotVolumes[1] >= 0;
        internal void SetDeskHover(int hit) { hoveredDeskItem = hit; }
        private GameObject tafelFace;
        private Transform tafelRuler;
        private const float TafelW=.208f,TafelH=.1395f;
        private const int TafelTop=112,TafelRow=24;
        internal const int TafelCell=1000;
        private static int TafelColumn(int col)=>32+Mathf.RoundToInt(col*1101f/13f);
        private Texture2D tafelTexture;
        private Color32[] tafelTemplate;
        private string tafelPairs, tafelStamp;
        private int tafelSide;
        private static byte[] LoadDataBytes(string fileName)
        {
            string path = ModPaths.ModelsFile(Path.Combine("Data", fileName));
            if (!File.Exists(path))
            {
                Debug.LogError("[EnigmaMod] Missing embedded asset file: " + path);
                throw new FileNotFoundException("Missing mod data file", path);
            }
            return File.ReadAllBytes(path);
        }
        private Vector3 home;
        private Quaternion heading;
        private float lift;
        internal static readonly string[] Titles = { "Schlüsseltafeln M", "Doppelbuchstabentafeln", "Kenngruppenbuch", "Der Schlüssel M · Handbuch", "Der Schlüssel M · Allgemeine Bestimmungen" };

        internal static CipherPortfolio3D Create(Transform parent, Vector3 pos, Vector3 slot1, Vector3 slot2, Quaternion rotation, int layer, Shader shader, Color paperTint)
        {
            var go = new GameObject("Schlüsselmittel - desk volumes") { layer=layer, hideFlags=HideFlags.DontSave };
            go.transform.SetParent(parent,false);
            var result = go.AddComponent<CipherPortfolio3D>();
            result.paperTint = paperTint;
            try { result.Build(pos, slot1, slot2, rotation, shader); return result; }
            catch { Destroy(go); throw; }
        }

        // The light over the desk differs from boat to boat; the sheets that are read allow for it.
        private Color paperTint = Color.white;
        private readonly Material[] pageMats = new Material[5]; // by volume, for the copy laid on the desk
        private Material Paper(Shader shader, Color col) => Mat(shader, col * paperTint);

        private Material Mat(Shader shader, Color col)
        {
            var m=new Material(shader); owned.Add(m);
            if(m.HasProperty("_Color"))m.SetColor("_Color",col);
            if(m.HasProperty("_Glossiness"))m.SetFloat("_Glossiness",.12f);
            return m;
        }

        private GameObject Block(Transform p, string name, Vector3 point, Vector3 scale, Material mat, bool selectable=false)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name=name; go.layer=gameObject.layer;
            go.transform.SetParent(p,false);
            go.transform.localPosition=point; go.transform.localScale=scale;
            go.GetComponent<MeshRenderer>().sharedMaterial=mat;
            var box=go.GetComponent<BoxCollider>(); box.isTrigger=true;
            if(!selectable) { box.enabled=false; Destroy(box); }
            return go;
        }

        private GameObject Profile(Transform p,string label,Vector3 at,float[] xx,float[] yy,float bottom,float depth,Material mat)
        {
            var go=new GameObject(label){layer=gameObject.layer};
            go.transform.SetParent(p,false);go.transform.localPosition=at;
            int n=xx.Length;
            var v=new Vector3[n*4];var tris=new List<int>();
            for(int i=0;i<n;i++)
            {
                int k=i*4;
                v[k]=new Vector3(xx[i],bottom,-depth*.5f);v[k+1]=new Vector3(xx[i],yy[i],-depth*.5f);
                v[k+2]=new Vector3(xx[i],bottom,depth*.5f);v[k+3]=new Vector3(xx[i],yy[i],depth*.5f);
                if(i<n-1)
                {
                    tris.AddRange(new[]{k,k+1,k+4,k+4,k+1,k+5,k+2,k+6,k+3,k+6,k+7,k+3,
                        k+1,k+3,k+5,k+5,k+3,k+7,k,k+4,k+2,k+4,k+6,k+2});
                }
            }
            int e=(n-1)*4;tris.AddRange(new[]{0,2,1,1,2,3,e,e+1,e+2,e+2,e+1,e+3});
            var mesh=new Mesh{vertices=v,triangles=tris.ToArray()};
            mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=mat;
            return go;
        }

        private void Rule(Transform p,string label,Vector3 from,Vector3 to,float width,Material mat)
        {
            Vector3 delta=to-from;
            var edge=Block(p,label,(from+to)*.5f,new Vector3(delta.magnitude,width,.00014f),mat);
            edge.transform.localRotation=Quaternion.Euler(0,0,Mathf.Atan2(delta.y,delta.x)*Mathf.Rad2Deg);
        }

        private void Rivet(Transform p,Vector3 spot,float radius,Material mat)
        {
            var g=GameObject.CreatePrimitive(PrimitiveType.Cylinder);g.name="Brass eyelet";g.layer=gameObject.layer;
            g.transform.SetParent(p,false);g.transform.localPosition=spot;
            g.transform.localScale=new Vector3(radius*2,.00028f,radius*2);
            g.transform.localRotation=Quaternion.Euler(90f,0f,0f);
            g.GetComponent<MeshRenderer>().sharedMaterial=mat;
            var hit=g.GetComponent<Collider>();hit.enabled=false;Destroy(hit);
        }


        // Proportions and hole layout traced from Quelle 2499, Crypto Museum, pp. 1–2.
        // Original photographs are reference only; no scanned artwork is shipped.
        private const float PocketW=.118f, PocketH=.164f;
        private Transform pocketInHand, looseTables;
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

        private Material registerCloth;
        private Material RegisterCoverMaterial(Shader shader,string side)
        {
            string path=ModPaths.ModelsFile("Kenngruppenbuch-992-"+side+".jpg");
            if(!File.Exists(path))return null;
            var scan=new Texture2D(2,2,TextureFormat.RGBA32,true,false);
            try
            {
                if(!scan.LoadImage(File.ReadAllBytes(path),true) || scan.width!=1178 || scan.height!=1594)
                    throw new InvalidDataException("K. Buch cover texture");
                scan.wrapMode=TextureWrapMode.Clamp;
                scan.filterMode=FilterMode.Trilinear;
                scan.anisoLevel=8;
                var face=Mat(shader,new Color(.76f,.87f,1.00f));
                ApplyQuellePixels(face,scan);
                owned.Add(scan);
                return face;
            }
            catch(Exception e)
            {
                Destroy(scan);
                Debug.LogWarning("[EnigmaMod] K. Buch "+side+" scan unavailable: "+e.Message);
                return null;
            }
        }

        private void BuildRegisterCover(Transform root,Shader shader,Material face,Material paper)
        {
            const float w=.106f,h=.1435f;
            registerCloth=Mat(shader,new Color(.34f,.087f,.076f));
            registerCloth.SetFloat("_Glossiness",.03f);
            var seam=Mat(shader,new Color(.24f,.058f,.052f));
            Block(root,"Bowed red cloth spine",new Vector3(-w*.5f+.0032f,0,0),
                new Vector3(.008f,h-.001f,.012f),registerCloth);
            Block(root,"Recessed binding hinge",new Vector3(-w*.5f+.007f,0,-.00535f),
                new Vector3(.0013f,h-.0016f,.00135f),seam);
            Block(root,"Red front board",new Vector3(0,0,-.0053f),new Vector3(w,h,.0017f),registerCloth);
            Block(root,"Red rear board",new Vector3(0,0,.0053f),new Vector3(w,h,.0017f),registerCloth);
            for(int n=0;n<9;n++)
                Block(root,"Sewn signature "+(n+1),new Vector3(.0026f,(n%3-1)*.00019f,(n-4)*.00102f),
                    new Vector3(w-.0067f-(n%3)*.00022f,h-.0044f,.00086f),paper);
            var front=new GameObject("K. Buch 992 scanned front"){layer=gameObject.layer};
            front.transform.SetParent(root,false);
            BookSurface(front.transform,face,w-.0003f,h-.0003f,0f,1f,-.00645f,false);
            var back=RegisterCoverMaterial(shader,"back");
            if(back==null)return;
            var reverse=new GameObject("K. Buch 992 scanned back"){layer=gameObject.layer};
            reverse.transform.SetParent(root,false);
            reverse.transform.localRotation=Quaternion.Euler(0,180,0);
            BookSurface(reverse.transform,back,w-.0003f,h-.0003f,0f,1f,-.00645f,false);
        }

        private void Closed(Shader shader,Material paper,Material buff)
        {
            stack=new GameObject("Documents on radio desk"){layer=gameObject.layer,hideFlags=HideFlags.DontSave}.transform;
            stack.SetParent(transform,false);
            var pink=Mat(shader,Inner[1]);var metal=Mat(shader,new Color(.47f,.34f,.18f));
            var edge=Mat(shader,new Color(.22f,.16f,.088f));
            var dark=Mat(shader,new Color(.24f,.18f,.12f));
            var ribbon=Mat(shader,new Color(.19f,.32f,.19f));
            var archive=RegisterCoverMaterial(shader,"front");
            for(int i=0;i<3;i++)
            {
                var doc=new GameObject(Titles[i]){layer=gameObject.layer};
                var root=doc.transform;
                root.SetParent(stack,false);
                var board=Mat(shader,Outer[i]);
                float w=i==1?PocketW:i==2?.132f:.152f;
                float h=i==1?PocketH:i==2?.112f:.086f;
                bool archival=i==2 && archive!=null;
                if(archival){w=.106f;h=.1435f;}
                var box=doc.AddComponent<BoxCollider>();box.size=new Vector3(w,h,archival?.014f:.007f);box.isTrigger=true;
                selectors[i]=box;
                if(i==1){BuildPocket(root);continue;}
                if(archival){BuildRegisterCover(root,shader,archive,paper);continue;}
                Block(root,"Rear cover",new Vector3(0,0,.0021f),new Vector3(w,h,.0011f),board);
                for(int j=0;j<6;j++)
                    Block(root,"Individual leaf "+j,new Vector3(j*.00018f,-j*.00018f,.0015f-j*.00064f),
                        new Vector3(w-.006f,h-(i==1?.001f:.004f),.00049f),i==1?pink:paper);
                float z=-.003f;
                Block(root,i==0?"Manila envelope":"Cloth front board",new Vector3(0,0,z),new Vector3(w,h,.0013f),board);
                if(i==0)
                {
                    var xx=new[]{-w*.49f,0f,w*.49f};
                    var top=new[]{h*.47f,h*.47f,h*.47f};
                    // These creases are real shallow edges, not part of the label.
                    Rule(root,"Envelope flap crease",new Vector3(xx[0],top[0],-.004f),new Vector3(0,-.003f,-.004f),.0007f,edge);
                    Rule(root,"Envelope flap crease",new Vector3(xx[2],top[2],-.004f),new Vector3(0,-.003f,-.004f),.0007f,edge);
                    Rivet(root,new Vector3(.051f,-.026f,-.004f),.008f,dark);
                }
                if(i==2)
                {
                    Rule(root,"Diagonal green classification band",new Vector3(-w*.42f,-h*.45f,-.0041f),new Vector3(w*.39f,h*.45f,-.0041f),.010f,ribbon);
                    Block(root,"Reinforced cloth spine",new Vector3(-w*.5f+.004f,0,-.0006f),new Vector3(.009f,h,.007f),dark);
                    for(int j=-2;j<=2;j++)
                        Block(root,"Sewn binding band",new Vector3(-w*.5f+.004f,j*.019f,-.0044f),new Vector3(.010f,.0011f,.0006f),metal);
                }
                float cy=i==2?-.012f:-.010f;
                float labelWidth=i==0?.085f:i==1?.105f:.091f;
                Block(root,"Pasted title label",new Vector3(0,cy,-.0044f),new Vector3(labelWidth,.030f,.00035f),buff);
                Ink(owned,root,"Period cover lettering",-labelWidth*.45f,cy+.011f,-.0047f,labelWidth*.90f,.023f,buff,
                    i==0?"Nur durch Kurier!\nSchlüsseltafeln M":i==1?"Geheim!\nDoppelbuchstabentauschtafel\nfür Kenngruppen":"Kenngruppenbuch\nTeil B");
            }
        }

        // Every bookmark is lettered in the same size; the row along the top edge
        // cuts its cards to their captions.
        private const float TabLetter=.004f;
        private static float TabWidth(string caption)=>Mathf.Max(.013f,caption.Length*TabLetter/.88f+.001f);

        private void Tab(Shader shader,int index,string caption)=>Tab(shader,index,caption,TabWidth(caption));

        // Only the card mesh is scaled. Print, ray target and edge offsets share
        // the same metre-based frame, including during pickup and page turns.
        private void Tab(Shader shader,int index,string caption,float width,float height=.013f)
        {
            var root=new GameObject("Bookmark "+index){layer=gameObject.layer}.transform;
            root.SetParent(spread,false);
            var card=Mat(shader,new Color(.46f,.29f,.14f));
            Block(root,"Card stock",Vector3.zero,new Vector3(width,height,.001f),card);
            var face=Ink(owned,root,"Printed tab",-width*.5f+.0004f,height*.5f-.0004f,-.0007f,
                width-.0008f,height-.0008f,card,caption,TabLetter);
            tabInk[index]=face.stock;
            var box=tabs[index]=root.gameObject.AddComponent<BoxCollider>();
            box.isTrigger=true;
            box.size=new Vector3(width,height,.0014f);
        }

        private void BindTabs(Shader shader)
        {
            Tab(shader,0,Localization.Tr("Ключи","Schlüssel","Keys"));
            Tab(shader,1,Localization.Tr("Пары","Paare","Pairs"));
            Tab(shader,2,Localization.Tr("Группы","Gruppen","Groups"));
            if(HasManual)Tab(shader,3,Localization.Tr("Пособие","Handbuch","Manual"));
            if(HasRegulations)Tab(shader,4,Localization.Tr("Правила","Regeln","Rules"));
            Tab(shader,5,"X");
            Tab(shader,6,Localization.Tr("← Назад","← Zurück","← Back"),.046f);
            Tab(shader,7,Localization.Tr("Далее →","Weiter →","Next →"),.046f);
            Tab(shader,8,Localization.Tr("На стол I","Tisch I","Desk I"),.043f);
            Tab(shader,9,Localization.Tr("На стол II","Tisch II","Desk II"),.0465f);
            // Envelope sheets: networks stick out on the left, months on the right.
            const float edge=.0822f;
            for(int i=NetTabs;i<MonthTabs;i++)
            {
                // Short tab caption; the sheet heading prints the full name.
                var net=(Network)(i-NetTabs);
                Tab(shader,i,net==Network.Front?"Front-U":NavalSchedule.Name(net),.036f);
                tabs[i].transform.localPosition=new Vector3(-edge-.018f,.0742f-(i-NetTabs)*.0145f,.001f);
            }
            for(int i=MonthTabs;i<tabs.Length;i++)
            {
                Tab(shader,i,German.DateTimeFormat.GetMonthName(i-MonthTabs+1).Substring(0,3),.020f,.0125f);
                tabs[i].transform.localPosition=new Vector3(edge+.010f,.0742f-(i-MonthTabs)*.0135f,.001f);
            }
            linkMark=Block(registerBook.transform,"Reading mark",Vector3.zero,Vector3.one,
                Mat(shader,new Color(.50f,.085f,.04f))).transform;
            linkMark.gameObject.SetActive(false);
        }

        private void Display(int volume,bool previous,bool following)
        {
            selected=volume;
            bool register=volume==0||volume==2;
            registerBook.SetActive(register);
            if(manualOpen!=null)manualOpen.SetActive(volume==3);
            if(regulationsOpen!=null)regulationsOpen.SetActive(volume==4);
            pocketInHand.gameObject.SetActive(volume==1);
            looseTables.gameObject.SetActive(volume==1);
            for(int i=NetTabs;i<tabs.Length;i++)tabs[i].gameObject.SetActive(volume==0);
            tabs[6].gameObject.SetActive(previous);
            tabs[7].gameObject.SetActive(following);
            float top=register?.085f:volume==1?.077f:.087f;
            float bottom=volume==1?-.064f:register?-.0868f:-.080f;
            float end=volume==1?.096f:.108f;
            float width=0f;
            for(int i=0;i<6;i++)if(tabs[i]!=null)width+=tabs[i].size.x+.001f;
            float x=-(width-.001f)*.5f;
            for(int i=0;i<6;i++)
            {
                var tab=tabs[i];
                if(tab==null)continue;
                float w=tab.size.x;
                tab.transform.localPosition=new Vector3(x+w*.5f,top+(volume==i?.0053f:.0045f),.001f);
                x+=w+.001f;
            }
            tabs[6].transform.localPosition=new Vector3(.023f-end,bottom-.0055f,.001f);
            tabs[7].transform.localPosition=new Vector3(end-.023f,bottom-.0055f,.001f);
            if(tabs[8]!=null){tabs[8].gameObject.SetActive(true);tabs[8].transform.localPosition=new Vector3(-.026f,bottom-.0055f,.001f);}
            if(tabs[9]!=null){tabs[9].gameObject.SetActive(true);tabs[9].transform.localPosition=new Vector3(.0262f,bottom-.0055f,.001f);}
            hoveredControl=-1;
            RefreshTabVisuals();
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
        private Texture2D registerTex;
        private Color32[] registerPaper;
        private MeshRenderer registerBinding;
        private GameObject registerHinge;
        private Material registerGameBacking;
        private Rect[] registerLinks;
        private string registerStamp;
        private const int RW=768,RH=936;
        private static readonly string[] RegisterTitles={"Inhaltsverzeichnis","Gebrauchsanweisung","Spaltenliste","Gruppenliste","Gruppenliste","Zuteilungsliste für Kenngruppen","Schlüsselbereiche","Schlüssel M","Innere Einstellung","Äußere Einstellung"};
        private void MakeRegister(Shader shader)
        {
            registerBook=new GameObject("Kenngruppenbuch and Schlüssel leaves"){layer=gameObject.layer};
            registerBook.transform.SetParent(spread,false);
            registerBook.transform.localPosition=Vector3.zero;
            const float w=.156f,h=.164f;
            var backing=Mat(shader,new Color(.27f,.20f,.11f));
            var stock=Paper(shader,new Color(.76f,.68f,.52f));
            registerGameBacking=backing;
            registerBinding=Block(registerBook.transform,"Cardboard binding",new Vector3(0,0,.004f),
                new Vector3(w+.007f,h+.007f,.003f),backing).GetComponent<MeshRenderer>();
            if(registerCloth!=null)
            {
                registerHinge=Block(registerBook.transform,"K. Buch exposed cloth spine",new Vector3(-w*.5f-.0031f,0,.0021f),
                    new Vector3(.0055f,h+.006f,.0046f),registerCloth);
                registerHinge.SetActive(false);
            }
            for(int a=0;a<6;a++)
                Block(registerBook.transform,"Cut sheet edge "+a,new Vector3(-a*.00017f,-a*.00019f,.0027f-a*.00043f),new Vector3(w,h,.00040f),stock);
            var print=new GameObject("Printed register surface"){layer=gameObject.layer};
            print.transform.SetParent(registerBook.transform,false);
            print.transform.localPosition=new Vector3(0,0,-.001f);
            var mesh=new Mesh();
            mesh.vertices=new[]{new Vector3(-w/2,-h/2,0),new Vector3(w/2,-h/2,0),new Vector3(-w/2,h/2,0),new Vector3(w/2,h/2,0)};
            mesh.uv=new[]{Vector2.zero,Vector2.right,Vector2.up,Vector2.one};
            mesh.triangles=new[]{0,2,1,1,2,3};
            mesh.RecalculateNormals();mesh.RecalculateBounds();owned.Add(mesh);
            print.AddComponent<MeshFilter>().sharedMesh=mesh;
            registerTex=new Texture2D(2,2,TextureFormat.RGBA32,true,false);owned.Add(registerTex);
            if(!registerTex.LoadImage(LoadDataBytes("register-page.jpg"),false)||registerTex.width!=RW||registerTex.height!=RH)
                throw new InvalidDataException("Register paper");
            registerPaper=registerTex.GetPixels32();registerTex.wrapMode=TextureWrapMode.Clamp;
            registerTex.filterMode=FilterMode.Trilinear;registerTex.anisoLevel=8;
            var mat=Paper(shader,new Color(.80f,.91f,1.10f));
            ApplyQuellePixels(mat,registerTex);print.AddComponent<MeshRenderer>().sharedMaterial=pageMats[0]=pageMats[2]=mat;
            registerBook.SetActive(false);
        }

        private static readonly System.Globalization.CultureInfo German=System.Globalization.CultureInfo.GetCultureInfo("de-DE");

        internal void ReadRegister(int section,int letter,int leaf,string[] rows,KeyEnvelope sheet,IndicatorNotes notes)
        {
            bool keys=section>=7;
            netTab=NetTabs+(int)sheet.Net;monthTab=MonthTabs+sheet.Date.Month-1;
            Display(keys?0:2,false,false);
            if(registerHinge!=null)
            {
                registerHinge.SetActive(!keys);
                registerBinding.sharedMaterial=keys?registerGameBacking:registerCloth;
            }
            string stamp=section+"|"+letter+"|"+leaf+"|"+sheet.Net+"|"+sheet.Date.Ticks+"|"+(notes==null?0:notes.Bits)+"|"+(rows==null?"":string.Join("\n",rows));
            if(registerStamp==stamp)return;
            var pixels=(Color32[])registerPaper.Clone();
            var atlas=GlyphAtlas();
            var links=new Rect[172];
            var ink=new Color32(40,32,23,255);var soft=new Color32(96,73,52,255);var red=new Color32(109,44,32,255);
            void Put(int x,int y,Color32 color,int a=255)
            {
                if(x<0||x>=RW||y<0||y>=RH)return;
                int n=(RH-1-y)*RW+x;Color32 p=pixels[n];
                pixels[n]=new Color32((byte)(p.r+(color.r-p.r)*a/255),(byte)(p.g+(color.g-p.g)*a/255),(byte)(p.b+(color.b-p.b)*a/255),255);
            }
            void Line(int x,int y,int w,int h,Color32 c)
            { for(int j=y;j<y+h;j++) for(int i=x;i<x+w;i++) Put(i,j,c); }
            void Word(string s,int x,int y,int cw,int ch,Color32 c)
            {
                for(int i=0;i<s.Length;i++)
                {
                    int g=GlyphIndex(s[i]);
                    for(int j=0;j<ch;j++)for(int k=0;k<cw;k++)
                    {
                        int a=atlas[(g*CellH+j*CellH/ch)*CellW+k*CellW/cw];
                        if(a!=0)Put(x+i*cw+k,y+j,c,a);
                    }
                }
            }
            void Center(string s,int y,int cw,int ch,Color32 c){ Word(s,(RW-s.Length*cw)/2,y,cw,ch,c); }
            void Link(int id,int x,int y,int w,int h){ links[id]=new Rect(x,y,w,h); }
            void Pencil(int x,int y,int w)
            { var lead=new Color32(48,47,52,255);for(int i=0;i<w;i++)for(int j=0;j<3;j++)Put(x+i,y+j+Mathf.RoundToInt(Mathf.Sin(i*.045f)*1.4f),lead,j==1?225:120); }
            string titleText=RegisterTitles[section];
            if(section==0||section==3||section==4||section==5||section==7)
                ImprintHeading(section,Put);
            else Center(titleText,38,Mathf.Min(20,690/titleText.Length),43,ink);
            if(section!=0)Line(30,94,708,2,soft);
            if(section==0)
            {
                string[] labels={"Gebrauchsanweisung","Spaltenliste","Gruppenliste","Zuteilungsliste für Kenngruppen","Schlüsselbereiche"};
                string[] sub={
                    Localization.Tr("ПОРЯДОК РАДИОСВЯЗИ","FUNKVERFAHREN","RADIO PROCEDURE"),
                    Localization.Tr("СПИСОК СТОЛБЦОВ","SPALTENÜBERSICHT","COLUMN LIST"),
                    Localization.Tr("АЛФАВИТНЫЙ УКАЗАТЕЛЬ","ALPHABETISCHES VERZEICHNIS","ALPHABETICAL INDEX"),
                    Localization.Tr("РАСПРЕДЕЛЕНИЕ КЕННГРУПП","ZUTEILUNGSLISTE","ALLOCATION LIST"),
                    Localization.Tr("СЕТИ КЛЮЧЕЙ","SCHLÜSSELBEREICHE","CIPHER AREAS")
                };
                for(int i=0;i<labels.Length;i++){
                    int y=190+i*112;
                    ImprintContents(i,y,Put);Word(sub[i],63,y+50,12,25,soft);
                    Link(100+i,46,y-6,670,88);
                }
                Center("Oberkommando der Kriegsmarine",837,13,26,ink);
            }
            if(section==1)
            {
                string[] guide={"1. Kopf und Ende vergleichen.","2. Tauschtafel vom Sendetag (00 Uhr).","   Vier Paare nachschlagen.","   Erste Buchstaben oben, zweite unten.","3. Oben: Buchstaben 2-4 in Gruppenliste.","   Spalte in Zuteilungsliste: Bereich.","4. Schlüsselblatt ab 12 Uhr DGZ.","   Vor 12 Uhr: Vortag!","5. Maschine auf Grundstellung.","   Unten: 3 bzw. 4 Buchstaben tippen.","   Bei M4 (3) bleibt Beta auf A.","6. Lampen als Fenster einstellen.","   Ab Gruppe 3 den Text tippen.","","Süd: erste 3 Zeichen direkt tasten.","Legacy: Blatt vom Kalendertag."};
                for(int i=0;i<guide.Length;i++)Word(guide[i],46,139+i*37,14,27,i>=15?red:ink);
            }
            if(section==2)
            {
                Center("Teil A   /   Seite "+(leaf+1)+" von 105",114,13,28,soft);
                for(int col=0;col<7;col++){
                    int n=leaf*7+col;if(n>=733)break;
                    int x=26+col*103;
                    Line(x,155,1,617,soft);
                    Word((n+1).ToString("000"),x+25,156,15,28,red);
                    for(int r=0;r<NavalBook.Rows(n+1);r++){
                        string tri=NavalBook.Group(n+1,r);
                        Word(tri,x+24,191+r*22,17,22,ink);
                    }
                }
            }
            if(section==3)
            {
                Center("Teil B",108,16,31,soft);
                for(int a=0;a<26;a++)
                {
                    int x=a<13?207:540,y=167+(a%13)*48;
                    Word(((char)('A'+a)).ToString(),x,y,23,42,ink);
                    Link(110+a,x-36,y,95,44);
                }
            }
            if(section==4)
            {
                Center(((char)('A'+letter)).ToString()+"   /   "+(leaf+1)+" von 4",112,16,33,ink);
                Line(22,159,724,2,ink);Line(22,811,724,2,ink);
                for(int col=0;col<7;col++)
                {
                    int b=leaf*7+col;if(b>=26)break;
                    int x=22+col*103;Line(x,159,1,652,soft);
                    for(int r=0;r<26;r++){
                        int value=NavalBook.Column(letter,b,r);
                        string group=r==0?new string(new[]{(char)('A'+letter),(char)('A'+b)}):"  ";
                        Word(group,x+5,166+r*24,13,24,red);
                        Word(((char)('A'+r)).ToString()+"="+value.ToString().PadLeft(3),x+31,166+r*24,13,24,ink);
                        if(notes!=null&&notes.ReadGroup==(letter*26+b)*26+r)Pencil(x+28,187+r*24,72);
                    }
                }
                Line(746,159,1,652,ink);
            }
            if(section==5)
            {
                Center("Teil B",106,15,31,soft);
                Line(28,163,712,2,ink);Line(28,219,712,2,ink);Line(404,163,2,650,ink);Line(28,812,712,2,ink);
                Word("Schlüsselkenngruppe",49,169,15,35,ink);
                Word("Verfahrenskenngruppe",424,169,14,35,ink);
                int line=0;
                foreach(var range in NavalBook.Allocations)
                {
                    bool procedure=range.Net==Network.Legacy;
                    if(!procedure&&notes!=null&&notes.ReadNetwork(range.Net))Pencil(46,264+line*32,(11+NavalSchedule.Name(range.Net).Length)*14+4);
                    Word(range.First.ToString("000")+" - "+range.Last.ToString("000")+"  "+
                        (procedure?"Allgemein":NavalSchedule.Name(range.Net)),
                        procedure?425:48,procedure?237:237+line++*32,14,28,ink);
                }
                Word("Füllbuchstaben",425,358,15,28,ink);
                Word("oben 1 / unten 4",425,396,15,28,ink);
                Word("M4 (4): unten alle",425,430,15,28,ink);
                Word("Süd: ohne K-Buch",425,500,15,28,ink);
            }
            if(section==6)
            {
                int line=0;
                foreach(var rule in NavalSchedule.Rules)
                    Word(rule.Print(),42,160+line++*42,14,30,ink);
            }
            if(keys)
            {
                Word(NavalSchedule.Name(sheet.Net)+"  /  "+sheet.Date.ToString("dd. MMMM",German),36,106,15,32,soft);
                // Only the year is turned here; networks and months have their own tabs.
                Word("<",556,104,20,34,red);Link(136,540,95,54,48);
                Word(sheet.Date.Year.ToString("0000"),606,106,15,32,ink);
                Word(">",694,104,20,34,red);Link(137,678,95,54,48);
                if(section==7)
                {
                    Imprint(9,280,182,Put);
                    Imprint(10,207,265,Put);
                    Imprint(11,95,364,Put);
                    Word("Innere Einstellung",74,492,19,42,ink);
                    Word("Äußere Einstellung",74,584,19,42,ink);
                    Word(Localization.Tr("РОТОРЫ И КОЛЬЦА","WALZEN UND RINGE","ROTORS AND RINGS"),75,532,12,24,soft);
                    Word(Localization.Tr("КОММУТАТОР И ОКНА","STECKER UND GRUNDSTELLUNG","PLUGBOARD AND WINDOWS"),75,624,12,24,soft);
                    Link(103,54,478,659,82);Link(104,54,570,659,82);
                    Word("Vorsicht! Wasserlösliche Druckfarbe.",54,760,15,26,soft);
                }
                else if(rows!=null)
                {
                    bool inner=section==KeyEnvelope.Inner;
                    Word("Tag",30,149,13,27,ink);
                    Word(inner?"UKW   Walzen   /   Ringstellung":"Steckerverbindungen",91,149,15,27,ink);
                    if(!inner)Word("Grund",676,149,12,25,ink);
                    Line(25,180,715,2,ink);Line(71,180,1,618,soft);
                    if(!inner)Line(672,180,1,618,soft);
                    const int step=38;
                    for(int r=0;r<rows.Length;r++){
                        int y=186+r*step;
                        Link(KeyEnvelope.Row+r,25,y,715,step);
                        if(sheet.TopDay-r==sheet.Date.Day)
                            for(int j=y;j<y+step-2;j++)for(int i=25;i<740;i++)Put(i,j,red,j<y+2||j>=y+step-4||i<27||i>=738?255:34);
                        if(r%2==0)Line(25,y+step-2,715,1,soft);
                        string[] fields=rows[r].Split('|');
                        Word(fields[0],28,y+2,13,33,ink);
                        if(inner)Word(fields[1],82,y+2,17,33,ink);
                        else {Word(fields[1],78,y+5,10,27,ink);Word(fields[2],681,y+2,13,33,ink);}
                    }
                    Word(inner?Localization.Tr("К коммутатору >","Außen >","Outer >"):Localization.Tr("< К роторам","< Innen","< Inner"),32,812,14,28,ink);
                    Link(inner?93:92,23,804,218,40);
                    // Rubber stamp. It only takes on a day that is visible on this half.
                    var stampInk=sheet.DayVisible?red:new Color32(168,152,130,255);
                    string stampText=Localization.Tr("ВЫБРАТЬ","WÄHLEN","SELECT");
                    foreach(int inset in new[]{0,6})
                    {
                        int x=286+inset,y=822+inset,w=196-inset*2,h=76-inset*2,t=inset==0?3:1;
                        Line(x,y,w,t,stampInk);Line(x,y+h-t,w,t,stampInk);
                        Line(x,y,t,h,stampInk);Line(x+w-t,y,t,h,stampInk);
                    }
                    Word(stampText,384-stampText.Length*11,839,22,42,stampInk);
                    Link(94,286,822,196,76);
                    // Folded corner: the other half of the month is on the back.
                    bool back=sheet.Half==1;
                    const int fold=92;
                    for(int j=0;j<fold;j++)for(int i=0;i<fold;i++)
                    {
                        int x=back?i:RW-1-i;
                        if(i+j<fold)Put(x,RH-1-j,i+j>fold-3?ink:new Color32(150,126,92,255),i+j>fold-3?255:150);
                    }
                    if(back){Word("<",20,888,20,38,red);Word("1-15",104,884,16,34,ink);Link(98,0,844,200,92);}
                    else
                    {
                        string rest="16-"+DateTime.DaysInMonth(sheet.Date.Year,sheet.Date.Month);
                        Word(rest,664-rest.Length*16,884,16,34,ink);Word(">",728,888,20,38,red);Link(99,568,844,200,92);
                    }
                }
            }
            if(section!=0&&section!=7){
                if(keys){Word(Localization.Tr("< Обложка","< Deckblatt","< Cover"),540,812,14,28,ink);Link(96,530,804,210,40);}
                else {Word(Localization.Tr("< Содержание","< Inhalt","< Contents"),32,856,14,32,ink);Link(96,23,843,205,58);}
            }
            if(section==4){Word("A-Z",351,856,17,32,ink);Link(97,327,843,112,58);}
            bool previous=(section==2||section==4)&&leaf>0;
            bool following=(section==2&&leaf<104)||(section==4&&leaf<3);
            if(previous){Word("<<",540,856,17,32,ink);Link(98,524,843,66,58);}
            if(following){Word(">>",665,856,17,32,ink);Link(99,651,843,72,58);}
            if(!keys&&section!=0){Word(Localization.Tr("Группы → столбец → сеть. Смена ключа в 12:00 DGZ.","Gruppe > Spalte > Bereich. Wechsel 12 Uhr DGZ.","Group > column > network. Change at 12:00 DGZ."),28,902,11,21,red);}
            registerTex.SetPixels32(pixels);registerTex.Apply(true,false);
            registerLinks=links;registerStamp=stamp;
        }
        private static byte[] registerInk;
        private static byte[] RegisterInk => registerInk ?? (registerInk = LoadDataBytes("register-ink.bin"));
        private static readonly int[] RegisterInkOffsets={0,18672,32689,65032,80386,89333,98452,121890,135051,146716,154079,164610};
        private static void Imprint(int n,int x,int y,Action<int,int,Color32,int> put)
        {
            int i=RegisterInkOffsets[n];
            int w=RegisterInk[i]|(RegisterInk[i+1]<<8),h=RegisterInk[i+2];i+=3;
            var ink=new Color32(39,31,23,255);
            for(int j=0;j<h;j++)for(int k=0;k<w;k++){
                int a=RegisterInk[i++];if(a>8)put(x+k,y+j,ink,a);
            }
        }
        private static void ImprintHeading(int section,Action<int,int,Color32,int> put)
        {
            int n=section==0?0:section==5?2:section==7?8:1;
            int i=RegisterInkOffsets[n];int w=RegisterInk[i]|(RegisterInk[i+1]<<8);
            Imprint(n,(RW-w)/2,33,put);
        }
        private static void ImprintContents(int i,int y,Action<int,int,Color32,int> put){Imprint(i+3,60,y,put);}
        private int RegisterPoint(Ray ray)
        {
            if(registerBook==null||!registerBook.activeSelf||registerLinks==null)return -1;
            Transform t=registerBook.transform;
            var p=t.InverseTransformPoint(ray.origin);var v=t.InverseTransformDirection(ray.direction);
            if(Mathf.Abs(v.z)<.00001f)return -1;
            float d=(-.001f-p.z)/v.z;if(d<0)return -1;
            var h=p+v*d;
            var pixel=new Vector2((h.x/.156f+.5f)*RW,(.5f-h.y/.164f)*RH);
            for(int i=92;i<registerLinks.Length;i++)if(registerLinks[i].Contains(pixel))return i;
            return -1;
        }


        private GameObject manualOpen;
        private Texture2D manualScan;
        private string manualPath;
        private int manualPage=-1;
        internal int ManualPage => manualPage;
        internal const int ManualSpreads=17;

        private byte[] ReadManualSpread(int i) => ReadArchiveSpread(manualPath,ManualSpreads,i);
        private static byte[] ReadArchiveSpread(string path,int spreadCount,int i)
        {
            if(i<0||i>=spreadCount)throw new ArgumentOutOfRangeException(nameof(i));
            using(var file=File.OpenRead(path))
            using(var reader=new BinaryReader(file))
            {
                if(reader.ReadUInt32()!=0x314D5345u||reader.ReadInt32()!=spreadCount)
                    throw new InvalidDataException("Schluessel M archive header");
                file.Position=8+i*8;
                int at=reader.ReadInt32(),len=reader.ReadInt32();
                if(at<8+spreadCount*8||len<64||len>1000000||(long)at+len>file.Length)
                    throw new InvalidDataException("Schluessel M spread index");
                file.Position=at;
                byte[] bytes=reader.ReadBytes(len);
                if(bytes.Length!=len)throw new EndOfStreamException();
                return bytes;
            }
        }
        private void BookSurface(Transform target,Material mat,float width,float height,float u0,float u1,float z,bool valley)
        {
            var m=new Mesh();owned.Add(m);
            var v=new Vector3[18];var uv=new Vector2[18];var triangles=new int[48];
            for(int i=0;i<9;i++){
                float u=i/8f;
                float bow=valley?.0028f*Mathf.Pow(1f-Mathf.Abs(u*2-1),3):0f;
                v[i]=new Vector3((u-.5f)*width,-height*.5f,z+bow);
                v[9+i]=new Vector3(v[i].x,height*.5f,z+bow);
                uv[i]=new Vector2(Mathf.Lerp(u0,u1,u),0);uv[9+i]=new Vector2(uv[i].x,1);
                if(i==8)continue;
                int k=i*6;triangles[k]=i;triangles[k+1]=i+9;triangles[k+2]=i+1;
                triangles[k+3]=i+1;triangles[k+4]=i+9;triangles[k+5]=i+10;
            }
            m.vertices=v;m.uv=uv;m.triangles=triangles;m.RecalculateNormals();m.RecalculateBounds();
            var node=new GameObject("Printed archival paper"){layer=gameObject.layer};
            node.transform.SetParent(target,false);
            node.AddComponent<MeshFilter>().sharedMesh=m;node.AddComponent<MeshRenderer>().sharedMaterial=mat;
        }
        private void MakeManual(Shader shader,Material buff)
        {
            manualPath=ModPaths.ModelsFile("SchluesselM-1940.book");
            if(!File.Exists(manualPath))return;

            byte[] cover;
            try {cover=ReadManualSpread(0);}
            catch(Exception e){Debug.LogWarning("[EnigmaMod] Archival manual unavailable: "+e.Message);return;}
            var coverImage=new Texture2D(2,2,TextureFormat.RGBA32,true,false);owned.Add(coverImage);
            if(!coverImage.LoadImage(cover,true))return;
            coverImage.wrapMode=TextureWrapMode.Clamp;coverImage.anisoLevel=8;
            var redBoard=Mat(shader,new Color(.38f,.16f,.10f));
            var pages=Mat(shader,new Color(.71f,.58f,.40f));
            var material=Mat(shader,new Color(.79f,.90f,1.00f));ApplyQuellePixels(material,coverImage);
            var item=new GameObject(Titles[3]){layer=gameObject.layer};
            item.transform.SetParent(stack,false);
            var box=item.AddComponent<BoxCollider>();box.size=new Vector3(.085f,.121f,.007f);box.isTrigger=true;
            selectors[3]=box;
            Block(item.transform,"Cloth cover",new Vector3(0,0,0f),new Vector3(.086f,.123f,.0062f),redBoard);
            Block(item.transform,"Bound signatures",new Vector3(.0015f,0,0f),new Vector3(.082f,.117f,.0044f),pages);
            BookSurface(item.transform,material,.085f,.121f,.5f,1f,-.0034f,false);
            var manualReverse=new GameObject("Rear cover print"){layer=gameObject.layer};
            manualReverse.transform.SetParent(item.transform,false);
            manualReverse.transform.localRotation=Quaternion.Euler(0,180,0);
            BookSurface(manualReverse.transform,material,.085f,.121f,0f,.5f,-.0034f,false);

            manualOpen=new GameObject("Der Schlüssel M - physical open book"){layer=gameObject.layer};manualOpen.transform.SetParent(spread,false);
            manualOpen.transform.localPosition=new Vector3(0f,.004f,0);
            const float w=.232f,h=.162f;
            for(int i=-1;i<=1;i+=2)
            {
                Block(manualOpen.transform,"Cloth board",new Vector3(i*w*.251f,0,.0062f),new Vector3(w*.506f,h+.006f,.002f),redBoard);
                for(int j=0;j<5;j++)
                    Block(manualOpen.transform,"Folded signatures",new Vector3(i*(w*.25f+j*.00032f),j*.00016f,.0048f-j*.00044f),
                        new Vector3(w*.499f,h,.00050f),pages);
            }
            var scanMat=Paper(shader,new Color(.83f,.94f,1.00f));
            manualScan=new Texture2D(2,2,TextureFormat.RGBA32,true,false);owned.Add(manualScan);
            manualScan.LoadImage(cover,false);manualScan.wrapMode=TextureWrapMode.Clamp;manualScan.anisoLevel=8;
            ApplyQuellePixels(scanMat,manualScan);pageMats[3]=scanMat;
            BookSurface(manualOpen.transform,scanMat,w,h,0,1,-.001f,true);
            manualOpen.SetActive(false);
        }
        internal bool HasManual => manualOpen!=null;
        internal void ReadManual(int index)
        {
            if(!HasManual)return;
            index=Mathf.Clamp(index,0,ManualSpreads-1);
            if(index!=manualPage)
            {
                if(!manualScan.LoadImage(ReadManualSpread(index),false))throw new InvalidDataException("Schluessel M scan");
                manualPage=index;
            }
            Display(3,index>0,index<ManualSpreads-1);
        }

        private GameObject regulationsOpen;
        private Texture2D regulationsScan;
        private string regulationsPath;
        private int regulationsPage=-1;
        internal int RegulationsPage => regulationsPage;
        private const int RegulationTextureCount=20;
        internal int LastRegulationsPage => RegulationTextureCount-1;
        private void MakeRegulations(Shader shader,Material buff)
        {
            regulationsPath=ModPaths.ModelsFile("SchluesselM-1941.book");
            if(!File.Exists(regulationsPath))return;

            byte[] cover;
            try {cover=ReadArchiveSpread(regulationsPath,RegulationTextureCount,0);}
            catch(Exception e){Debug.LogWarning("[EnigmaMod] Allgemeine Bestimmungen unavailable: "+e.Message);return;}
            var coverImage=new Texture2D(2,2,TextureFormat.RGBA32,true,false);owned.Add(coverImage);
            if(!coverImage.LoadImage(cover,true))return;
            coverImage.wrapMode=TextureWrapMode.Clamp;coverImage.anisoLevel=8;
            var redBoard=Mat(shader,new Color(.49f,.105f,.11f));
            var pages=Mat(shader,new Color(.71f,.58f,.40f));
            var material=Mat(shader,new Color(.79f,.90f,1.00f));ApplyQuellePixels(material,coverImage);
            var item=new GameObject(Titles[4]){layer=gameObject.layer};
            item.transform.SetParent(stack,false);
            var box=item.AddComponent<BoxCollider>();box.size=new Vector3(.085f,.121f,.007f);box.isTrigger=true;
            selectors[4]=box;
            Block(item.transform,"Cloth cover",new Vector3(0,0,0f),new Vector3(.086f,.123f,.0062f),redBoard);
            Block(item.transform,"Bound signatures",new Vector3(.0015f,0,0f),new Vector3(.082f,.117f,.0044f),pages);
            BookSurface(item.transform,material,.085f,.121f,.5f,1f,-.0034f,false);
            var reverse=new GameObject("Rear cover print"){layer=gameObject.layer};
            reverse.transform.SetParent(item.transform,false);
            reverse.transform.localRotation=Quaternion.Euler(0,180,0);
            BookSurface(reverse.transform,material,.085f,.121f,0f,.5f,-.0034f,false);

            regulationsOpen=new GameObject("Allgemeine Bestimmungen - physical open book"){layer=gameObject.layer};regulationsOpen.transform.SetParent(spread,false);
            regulationsOpen.transform.localPosition=new Vector3(0f,.004f,0);
            const float w=.232f,h=.162f;
            for(int i=-1;i<=1;i+=2)
            {
                Block(regulationsOpen.transform,"Cloth board",new Vector3(i*w*.251f,0,.0062f),new Vector3(w*.506f,h+.006f,.002f),redBoard);
                for(int j=0;j<5;j++)
                    Block(regulationsOpen.transform,"Folded signatures",new Vector3(i*(w*.25f+j*.00032f),j*.00016f,.0048f-j*.00044f),
                        new Vector3(w*.499f,h,.00050f),pages);
            }
            var scanMat=Paper(shader,new Color(.83f,.94f,1.00f));
            regulationsScan=new Texture2D(2,2,TextureFormat.RGBA32,true,false);owned.Add(regulationsScan);
            regulationsScan.LoadImage(cover,false);regulationsScan.wrapMode=TextureWrapMode.Clamp;regulationsScan.anisoLevel=8;
            ApplyQuellePixels(scanMat,regulationsScan);pageMats[4]=scanMat;
            BookSurface(regulationsOpen.transform,scanMat,w,h,0,1,-.001f,true);
            regulationsOpen.SetActive(false);
        }
        internal bool HasRegulations => regulationsOpen!=null;
        internal void ReadRegulations(int index)
        {
            if(!HasRegulations)return;
            index=Mathf.Clamp(index,1,RegulationTextureCount-1);
            if(index!=regulationsPage)
            {
                if(!regulationsScan.LoadImage(ReadArchiveSpread(regulationsPath,RegulationTextureCount,index),false))throw new InvalidDataException("Schluessel M scan");
                regulationsPage=index;
            }
            Display(4,index>1,index<RegulationTextureCount-1);
        }

        private void Build(Vector3 pos,Vector3 slot1World,Vector3 slot2World,Quaternion rotation,Shader shader)
        {
            home=pos;heading=rotation*Quaternion.Euler(90f,180f,0f);
            transform.localPosition=home;transform.localRotation=heading;
            // Convert desk slot centers into the rack's local frame (where +X=right/starboard? Compute via inverse).
            slot1Local = Quaternion.Inverse(heading) * (slot1World - home);
            slot2Local = Quaternion.Inverse(heading) * (slot2World - home);
            var pages=Mat(shader,new Color(.81f,.73f,.53f));
            var buff=Mat(shader,new Color(.83f,.70f,.45f));
            MakePocketStock(shader);
            Closed(shader,pages,buff);
            spread=new GameObject("Open paper spread") { layer=gameObject.layer }.transform;
            spread.SetParent(transform,false);spread.localPosition=new Vector3(0,0,-.03f);
            pocketInHand=new GameObject("Quelle pocket in hand"){layer=gameObject.layer}.transform;
            pocketInHand.SetParent(spread,false);
            pocketInHand.localScale=Vector3.one*.79f;
            BuildPocket(pocketInHand);
            pairNote=Ink(owned,pocketInHand,"Pair instructions",-.056f,.071f,-.0033f,.112f,.146f,pages,null);
            pairNote.stock.color*=paperTint;
            pairNote.gameObject.SetActive(false);
            looseTables=new GameObject("Withdrawn unbound tables"){layer=gameObject.layer}.transform;
            looseTables.SetParent(spread,false);
            MakeTafel(shader);
            MakeRegister(shader);
            MakeManual(shader,buff);
            MakeRegulations(shader,buff);
            BindTabs(shader);
            BuildRackAndSlots(shader, buff);
            RestVolumes(-1);
            pocketInHand.gameObject.SetActive(false);looseTables.gameObject.SetActive(false);
            spread.gameObject.SetActive(false);
        }

        private void BuildRackAndSlots(Shader shader, Material buff)
        {
            var wood = Mat(shader, new Color(.28f, .19f, .11f));
            var woodDark = Mat(shader, new Color(.19f, .12f, .07f));
            var rackBase = new GameObject("Stepped book rack"){layer=gameObject.layer}.transform;
            rackBase.SetParent(stack, false);
            // Frame local axes on `stack` (heading = rot * Euler(90, 180, 0)):
            //   local +X = starboard (right of operator)
            //   local +Y = away from operator (-Z_room)
            //   local -Z = UP from tabletop
            // Keep ALL 5 real scanned book models in their original, undeformed dimensions (scale = 1,1,1),
            // resting upright-tilted in a stepped oak desk organizer so every cover & title faces the operator.
            const float tiltDeg = 22f;
            float tiltRad = tiltDeg * Mathf.Deg2Rad;
            float ct = Mathf.Cos(tiltRad), st = Mathf.Sin(tiltRad);
            Quaternion bookTilt = Quaternion.Euler(-tiltDeg, 0f, 0f);

            // Back-to-front order (tallest at back, shortest widest manila envelope at front):
            //   1 Pairs (11.8x16.4), 2 Groups (10.6x14.35), 3 Manual (8.6x12.3), 4 Rules (8.6x12.3), 0 Keys (15.2x8.6)
            int[] order = { 1, 2, 3, 4, 0 };
            float[] baseYs = { .056f, .024f, -.008f, -.036f, -.066f };
            float[] baseXs = { -.010f, .012f, -.024f, .020f, 0f };
            float[] widths = new float[5];
            float[] heights = new float[5];
            float[] thicks = new float[5];
            for (int i = 0; i < 5; i++)
            {
                if (selectors[i] is BoxCollider bc)
                {
                    widths[i] = bc.size.x;
                    heights[i] = bc.size.y;
                    thicks[i] = bc.size.z;
                }
            }

            const float rackW = .166f;
            const float rackD = .148f;
            const float baseT = .006f;
            Block(rackBase, "Rack base", new Vector3(0f, .001f, -baseT * .5f), new Vector3(rackW, rackD, baseT), woodDark);
            Block(rackBase, "Rack left rail", new Vector3(-rackW * .5f + .003f, .001f, -baseT - .007f), new Vector3(.006f, rackD, .014f), wood);
            Block(rackBase, "Rack right rail", new Vector3(rackW * .5f - .003f, .001f, -baseT - .007f), new Vector3(.006f, rackD, .014f), wood);
            // Slanted oak backrest behind the tallest book (1 Pairs).
            var backSupport = new GameObject("Rack backrest"){layer=gameObject.layer}.transform;
            backSupport.SetParent(rackBase, false);
            backSupport.localRotation = bookTilt;
            float backH = .105f;
            float backOffset = thicks[1] * .5f + .004f;
            backSupport.localPosition = new Vector3(0f, baseYs[0] + backH * .5f * ct + backOffset * st, -baseT - backH * .5f * st + backOffset * ct);
            Block(backSupport, "Backrest board", Vector3.zero, new Vector3(.146f, backH, .006f), wood);

            for (int slotIdx = 0; slotIdx < order.Length; slotIdx++)
            {
                int i = order[slotIdx];
                if (selectors[i] == null) continue;
                bool available = (i < 3) || (i == 3 && HasManual) || (i == 4 && HasRegulations);
                float baseY = baseYs[slotIdx];
                float baseX = baseXs[slotIdx];
                float w = widths[i], h = heights[i], th = thicks[i];
                var t = selectors[i].transform;
                t.SetParent(rackBase, false);
                t.localScale = Vector3.one;
                t.localRotation = bookTilt;
                Vector3 rest = new Vector3(baseX, baseY + h * .5f * ct, -baseT - h * .5f * st - th * .5f * ct);
                t.localPosition = rest;
                selectorRestPos[i] = rest;
                // Low wooden retainer ridge in front of each book's bottom edge.
                float lipW = Mathf.Min(w + .004f, rackW - .014f);
                float maxLipX = rackW * .5f - .007f - lipW * .5f;
                float lipX = Mathf.Clamp(baseX, -maxLipX, maxLipX);
                Block(rackBase, "Slot lip " + (slotIdx + 1),
                    new Vector3(lipX, baseY - th * .5f * st - .003f, -baseT - .0025f),
                    new Vector3(lipW, .004f, .005f), wood);
                t.gameObject.SetActive(available);
            }

            // Two flat open-on-desk reading slots right of the Enigma.
            var frameMat = Mat(shader, new Color(.22f, .16f, .10f));
            var markerMat = Mat(shader, new Color(.82f, .76f, .60f));
            var slotCoords = new[] { slot1Local, slot2Local };
            const float sw = .184f, sh = .136f;
            for (int s = 0; s < 2; s++)
            {
                var root = new GameObject("Open desk slot " + (s + 1)){layer=gameObject.layer};
                root.transform.SetParent(stack, false);
                root.transform.localPosition = new Vector3(slotCoords[s].x, slotCoords[s].y, -.0012f);
                root.transform.localRotation = Quaternion.identity;
                slotRoots[s] = root;

                // Subtle resting placeholder (visible only when empty)
                var marker = new GameObject("Empty slot marker"){layer=gameObject.layer};
                marker.transform.SetParent(root.transform, false);
                Rule(marker.transform, "Top", new Vector3(-sw*.5f, sh*.5f, 0), new Vector3(sw*.5f, sh*.5f, 0), .0018f, markerMat);
                Rule(marker.transform, "Bottom", new Vector3(-sw*.5f, -sh*.5f, 0), new Vector3(sw*.5f, -sh*.5f, 0), .0018f, markerMat);
                Rule(marker.transform, "Left", new Vector3(-sw*.5f, -sh*.5f, 0), new Vector3(-sw*.5f, sh*.5f, 0), .0018f, markerMat);
                Rule(marker.transform, "Right", new Vector3(sw*.5f, -sh*.5f, 0), new Vector3(sw*.5f, sh*.5f, 0), .0018f, markerMat);
                slotFrames[s] = marker;

                // Open spread board + printed texture face (visible when occupied)
                var bookObj = new GameObject("Open book on desk " + (s + 1)){layer=gameObject.layer};
                bookObj.transform.SetParent(root.transform, false);
                Block(bookObj.transform, "Board backing", new Vector3(0, 0, .0015f), new Vector3(sw + .006f, sh + .005f, .003f), frameMat);
                slotCreases[s] = Block(bookObj.transform, "Spine crease", new Vector3(0, 0, -.0007f), new Vector3(.0016f, sh, .0006f), woodDark);
                var tex = new Texture2D(2, 2, TextureFormat.RGBA32, true, false);
                tex.wrapMode = TextureWrapMode.Clamp;
                tex.filterMode = FilterMode.Trilinear;
                tex.anisoLevel = 8;
                owned.Add(tex);
                slotTextures[s] = tex;
                var mat = Mat(shader, Color.white);
                ApplyQuellePixels(mat, tex);
                slotMats[s] = mat;
                var face = new GameObject("Spread print"){layer=gameObject.layer};
                face.transform.SetParent(bookObj.transform, false);
                face.transform.localPosition = new Vector3(0, 0, -.0004f);
                var mesh = new Mesh();
                mesh.vertices = new[] { new Vector3(-sw/2,-sh/2,0), new Vector3(sw/2,-sh/2,0), new Vector3(-sw/2,sh/2,0), new Vector3(sw/2,sh/2,0) };
                mesh.uv = new[] { Vector2.zero, Vector2.right, Vector2.up, Vector2.one };
                mesh.triangles = new[] { 0, 2, 1, 1, 2, 3 };
                mesh.RecalculateNormals(); mesh.RecalculateBounds();
                owned.Add(mesh);
                face.AddComponent<MeshFilter>().sharedMesh = mesh;
                face.AddComponent<MeshRenderer>().sharedMaterial = mat;
                var box = bookObj.AddComponent<BoxCollider>();
                box.size = new Vector3(sw + .006f, sh + .005f, .008f);
                box.isTrigger = true;
                slotColliders[s] = box;
                bookObj.SetActive(false);
                slotPapers[s] = bookObj;
            }
        }

        internal int SlotVolume(int slot) => slot >= 0 && slot < 2 ? slotVolumes[slot] : -1;

        internal int FindVolumeInSlot(int volume)
        {
            for (int s = 0; s < 2; s++) if (slotVolumes[s] == volume) return s;
            return -1;
        }

        internal bool PlaceActiveInSlot(int slot)
        {
            if (slot < 0 || slot > 1) return false;
            Texture2D src = selected == 1 ? tafelTexture : selected == 3 ? manualScan : selected == 4 ? regulationsScan : registerTex;
            if (src == null) return false;
            var dest = slotTextures[slot];
            if (dest.width != src.width || dest.height != src.height)
                dest.Reinitialize(src.width, src.height, TextureFormat.RGBA32, true);
            dest.SetPixels32(src.GetPixels32());
            dest.Apply(true, false);
            slotMats[slot].SetTexture("_MainTex", dest);
            Color held = pageMats[selected].GetColor("_Color"), desk = RadioDeskLayout.OnDesk(paperTint);
            slotMats[slot].SetColor("_Color", new Color(held.r / paperTint.r * desk.r, held.g / paperTint.g * desk.g, held.b / paperTint.b * desk.b, held.a));
            // If this volume was already sitting in the other slot, vacate it.
            for (int s = 0; s < 2; s++)
            {
                if (s != slot && slotVolumes[s] == selected)
                {
                    slotVolumes[s] = -1;
                    slotPapers[s].SetActive(false);
                    slotFrames[s].SetActive(true);
                }
            }
            slotVolumes[slot] = selected;
            slotPapers[slot].SetActive(true);
            slotFrames[slot].SetActive(false);
            // Draw center crease only for two-page spreads (Handbuch / Regeln), never across single-sheet tables.
            if (slotCreases[slot] != null) slotCreases[slot].SetActive(selected == 3 || selected == 4);
            liftedVolume = -2;
            RestVolumes(-1);
            return true;
        }

        internal void ClearSlot(int slot)
        {
            if (slot < 0 || slot > 1) return;
            slotVolumes[slot] = -1;
            if (slotPapers[slot] != null) slotPapers[slot].SetActive(false);
            if (slotFrames[slot] != null) slotFrames[slot].SetActive(true);
            liftedVolume = -2;
        }

        internal void PulsePageTurn() { pageFlipPulse = 1f; }
        internal void Zoom(float scrollDelta)
        {
            if (Mathf.Abs(scrollDelta) < 0.001f) return;
            zoomFactor = Mathf.Clamp(zoomFactor - scrollDelta * 0.14f, 0.62f, 1.35f);
        }
        internal void ResetZoom() { zoomFactor = 1f; }
        internal void SetHover(int hit)
        {
            if (hoveredControl == hit) return;
            hoveredControl = hit;
            RefreshTabVisuals();
        }
        private void RefreshTabVisuals()
        {
            for(int i=0;i<tabs.Length;i++)
            {
                if(tabs[i]==null)continue;
                bool hover=hoveredControl==TabHit(i);
                tabInk[i].SetColor("_Color",paperTint*(i==5?(hover?CloseHover:CloseIdle):
                    i>=6&&i<NetTabs?(hover?NavHover:NavIdle):hover?TabHover:
                    selected==i||i==netTab||i==monthTab?TabActive:TabIdle));
            }
            bool link=registerBook.activeSelf && registerLinks!=null &&
                hoveredControl>=92 && hoveredControl<registerLinks.Length && registerLinks[hoveredControl].width>0;
            linkMark.gameObject.SetActive(link);
            if(!link)return;
            var r=registerLinks[hoveredControl];
            linkMark.localPosition=new Vector3((r.center.x/RW-.5f)*.156f,(.5f-r.yMax/RH)*.164f,-.0013f);
            linkMark.localScale=new Vector3(r.width/RW*.156f,.00042f,.0001f);
        }
        // Vertical rack: hide whichever book is currently in hand OR laid open on the desk.
        private int liftedVolume=-2;
        private void RestVolumes(int held)
        {
            if(liftedVolume==held)return;
            liftedVolume=held;
            for(int i=0;i<selectors.Length;i++)
            {
                if(selectors[i]==null)continue;
                bool available = (i < 3) || (i == 3 && HasManual) || (i == 4 && HasRegulations);
                bool onDesk = slotVolumes[0] == i || slotVolumes[1] == i;
                selectors[i].gameObject.SetActive(available && i != held && !onDesk);
            }
        }

        internal int Point(Ray ray,Camera camera,bool open)
        {
            if(open)
            {
                if(lift<.92f) return -1;
                for(int i=0;i<tabs.Length;i++)
                {
                    var tab=tabs[i];
                    if(tab==null||!tab.gameObject.activeInHierarchy)continue;
                    var t=tab.transform;
                    Vector3 p=t.InverseTransformPoint(ray.origin),v=t.InverseTransformDirection(ray.direction);
                    if(Mathf.Abs(v.z)<.00001f)continue;
                    float d=(-tab.size.z*.5f-p.z)/v.z;
                    if(d<0)continue;
                    Vector3 h=p+d*v;
                    if(Mathf.Abs(h.x)<=tab.size.x*.5f && Mathf.Abs(h.y)<=tab.size.y*.5f)return TabHit(i);
                }
                return selected==1?TafelPoint(ray):RegisterPoint(ray);
            }
            int best=-1;float reach=1.15f;
            for(int i=0;i<selectors.Length;i++)if(selectors[i]!=null&&selectors[i].gameObject.activeInHierarchy&&selectors[i].Raycast(ray,out RaycastHit hit,reach)){best=i;reach=hit.distance;}
            for(int s=0;s<2;s++)if(slotColliders[s]!=null&&slotPapers[s]!=null&&slotPapers[s].activeInHierarchy&&slotColliders[s].Raycast(ray,out RaycastHit shit,reach)){best=200+s;reach=shit.distance;}
            if(best>=0 && reach>.003f && Physics.Raycast(ray,reach-.003f,camera.cullingMask,QueryTriggerInteraction.Ignore))return -1;
            return best;
        }

        private void StepDeskHover(int hovered)
        {
            const float tiltRad = 22f * Mathf.Deg2Rad;
            float ct = Mathf.Cos(tiltRad), st = Mathf.Sin(tiltRad);
            float step = Time.unscaledDeltaTime * 11f;
            for (int i = 0; i < selectors.Length; i++)
            {
                if (selectors[i] == null) continue;
                float h = Mathf.MoveTowards(selectorHover[i], hovered == i ? 1f : 0f, step);
                selectorHover[i] = h;
                float s = h * h * (3f - 2f * h);
                selectors[i].transform.localPosition = selectorRestPos[i] + new Vector3(0f, .0035f * ct * s, -.0035f * st * s);
            }
            for (int s = 0; s < 2; s++)
            {
                if (slotPapers[s] == null) continue;
                float target = (hovered == 200 + s && slotVolumes[s] >= 0) ? 1f : 0f;
                float h = Mathf.MoveTowards(slotHover[s], target, step);
                slotHover[s] = h;
                float e = h * h * (3f - 2f * h);
                slotPapers[s].transform.localPosition = new Vector3(0f, 0f, -.003f * e);
            }
        }

        internal void Step(Camera camera,bool open)
        {
            open=open&&camera!=null;
            StepDeskHover(open || camera == null ? -1 : hoveredDeskItem);
            if (!open && lift <= 0.001f)
            {
                zoomFactor = 1f;
                smoothZoom = 1f;
            }
            lift=Mathf.MoveTowards(lift,open?1f:0f,Time.unscaledDeltaTime*(selected==1?3.2f:6.2f));
            smoothZoom = Mathf.Lerp(smoothZoom, zoomFactor, 1f - Mathf.Exp(-Time.unscaledDeltaTime * 14f));
            pageFlipPulse = Mathf.MoveTowards(pageFlipPulse, 0f, Time.unscaledDeltaTime * 5.5f);
            if(camera==null)lift=0f;
            spread.gameObject.SetActive(lift>.02f);
            RestVolumes(lift>.02f?selected:-1);
            if(camera==null||lift<=0f)
            {
                hoveredControl = -1;
                transform.localPosition=home;transform.localRotation=heading;
                stack.localPosition=Vector3.zero;stack.localRotation=Quaternion.identity;
                return;
            }
            float t=lift*lift*(3f-2f*lift);
            var c=camera.transform;
            float halfSpan=selected==1?.111f:.114f;
            float halfWidth=selected==1?.168f:.126f;
            float fit=Mathf.Max(halfSpan,halfWidth/camera.aspect);
            float slope=Mathf.Tan(camera.fieldOfView*.5f*Mathf.Deg2Rad);
            float dist=Mathf.Max(camera.nearClipPlane+.055f,fit/slope*smoothZoom);
            // Pan the magnified paper toward the pointer, keeping both edges reachable.
            Vector3 cursor=camera.ScreenToViewportPoint(Input.mousePosition);
            float dx=Mathf.Max(0f,halfWidth-dist*slope*camera.aspect);
            float dy=Mathf.Max(0f,halfSpan-dist*slope);
            float panX=dx*Mathf.Clamp((.5f-cursor.x)*2.5f,-1f,1f);
            float panY=dy*Mathf.Clamp((.5f-cursor.y)*2.5f,-1f,1f);
            var world=c.position+c.forward*(dist+.03f)+c.right*(panX+(selected==1?.052f:0f))+c.up*(panY-.006f);
            var origin=transform.parent.InverseTransformPoint(selectors[selected].transform.position);
            transform.localPosition=Vector3.Lerp(origin,transform.parent.InverseTransformPoint(world),t);
            transform.localRotation=Quaternion.Slerp(heading,Quaternion.Inverse(transform.parent.rotation)*Quaternion.LookRotation(c.forward,c.up),t);
            stack.position=transform.parent.TransformPoint(home);
            stack.rotation=transform.parent.rotation*heading;
            float flipTilt = Mathf.Sin(pageFlipPulse * Mathf.PI) * 7.5f;
            spread.localRotation=Quaternion.Euler(Mathf.Sin(t*Mathf.PI)*-6f,Mathf.Sin(t*Mathf.PI)*8f+flipTilt,0);
            if(selected==1)
            {
                // Pull the paper up through the mouth, then unfold the view into separate sheets.
                float drawn=Mathf.SmoothStep(0,1,Mathf.Clamp01((lift-.10f)/.72f));
                pocketInHand.localPosition=new Vector3(Mathf.Lerp(0,-.164f,drawn),-.004f,.002f);
                pocketInHand.localRotation=Quaternion.Euler(0,8f*drawn,-4f*drawn);
                looseTables.localPosition=new Vector3(Mathf.Lerp(-.012f,.0215f,drawn),
                    Mathf.Lerp(-.018f,0,drawn)+Mathf.Sin(drawn*Mathf.PI)*.042f,
                    Mathf.Lerp(.009f,0,drawn));
                looseTables.localScale=Vector3.one*Mathf.Lerp(.33f,1,drawn);
                looseTables.gameObject.SetActive(lift>.17f);
                StepRuler();
            }
        }
        private void OnDestroy(){foreach(var m in owned)if(m!=null)Destroy(m);}
    }
}
