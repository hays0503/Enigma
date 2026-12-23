using System;
using System.Collections.Generic;
using System.IO;
using static EnigmaMod.UI.DeskPrint;
using UnityEngine;

namespace EnigmaMod.UI
{
    // All pages, covers and tabs are rendered on the desk in world space.
    internal sealed partial class CipherPortfolio3D : MonoBehaviour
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
