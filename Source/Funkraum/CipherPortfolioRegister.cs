using System;
using System.Collections.Generic;
using System.IO;
using static EnigmaMod.UI.DeskPrint;
using UnityEngine;

namespace EnigmaMod.UI
{
    internal sealed partial class CipherPortfolio3D
    {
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


    }
}
