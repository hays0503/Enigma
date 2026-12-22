
using System;
using System.IO;
using System.Collections.Generic;
using UnityEngine;

namespace EnigmaMod.UI
{
    // A desk prop with a paper mesh and ink in scene space, never a screen overlay.
    internal sealed class CipherSheet3D : MonoBehaviour
    {
        const float W=.171f, H=.242f;
        internal const float NoteWidth=.125f, NoteOffset=(W+NoteWidth)*.5f+.005f;
        private readonly List<UnityEngine.Object> owned=new List<UnityEngine.Object>();
        private const int GlyphColumns = 16;
        private int glyphCell = 64;
        private int glyphRows = 12;
        private static readonly string ExtendedChars = "ÄÖÜäöüß"
            + "АБВГДЕЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ"
            + "абвгдежзийклмнопрстуфхцчшщъыьэюя"
            + "Ёё№—–·"
            + "°…«»„“”‚‘’•éíçðâØ³ėń";
        private Vector3 rest;
        private Quaternion restRot;
        private Texture2D pageTexture;
        private Color32[] undrawn, pagePixels, glyphs;
        private int[] advances, leftBearings;
        private Collider touch;
        private string cached;
        private int lastBodyRow, lastWrongRawIndex = -1;
        private bool lastWrongKeyLamp;
        private float pose;
        private DeskPrint.PrintArea note;
        private MeshRenderer signal;
        // The Morse alphabet as a card beside the form: 26 letters, eraser and check, all for the pencil.
        // A face lists what every cell writes, seven to a row; equal neighbours make one wide cell.
        internal const string Letters="ABCDEFGHIJKLMNOPQRSTUVWXYZ\b\r", CopyLetters=Letters+"rrrrsss",
            CopyMarks="...----nnnnnnn\b\b\b\r\r\r\rrrrrsss";
        private const int CardCell=5,CardColumns=7,CardLines=3;
        private const float CardHeight=.100f;
        private DeskPrint.PrintArea card;
        private string cardFace;
        // The log lies under the form and comes out beside it when the form is taken up.
        private const float FolderW=W+.008f,FolderH=H+.008f;
        private static readonly Vector3 FolderRest=new Vector3(0,0,.0021f),
            FolderOut=new Vector3((W+FolderW)*.5f+.006f,-.078f,.003f);
        private Transform folder;
        private DeskPrint.PrintArea folderLabel;
        // Written in the free margin under "Bemerkungen" and at the bottom corners of the leaf.
        internal string Folder="";
        internal string[] Actions={"",""};
        internal bool CanTurnBack,CanTurnOn;
        private const int ActionX=80,ActionY=1450,ActionW=306,ActionH=62,ActionStep=92,Ear=150;
        private Transform cardMark;
        private string lastTitle,lastText;
        private Material paper;
        private Color heldTint;
        internal bool Held {get;set;}
        internal bool Hit(Ray ray,float distance,out RaycastHit hit) => touch.Raycast(ray,out hit,distance);

        internal static CipherSheet3D Create(Transform parent,Vector3 pos,Quaternion heading,int layer,Shader shader,Color paperTint)
        {
            var go=new GameObject("Schluesselzettel - Blatt A");
            go.layer=layer; go.hideFlags=HideFlags.DontSave;
            go.transform.SetParent(parent,false);
            var result=go.AddComponent<CipherSheet3D>();
            try { result.Build(pos,heading,shader,paperTint); return result; }
            catch { Destroy(go); throw; }
        }

        private T Own<T>(T asset) where T:UnityEngine.Object { owned.Add(asset); return asset; }

        private void Build(Vector3 pos,Quaternion heading,Shader shader,Color tint)
        {
            // Four leaves, 0.43 mm apart, on the cardboard of the log.
            rest=pos+Vector3.up*.0032f; restRot=heading*Quaternion.Euler(90f,180f,0f);
            transform.localPosition=rest; transform.localRotation=restRot;
            var press=gameObject.AddComponent<BoxCollider>();
            press.size=new Vector3(W,H,.009f); touch=press;

            var dir=ModPaths.ModelsDir;
            pageTexture=Own(new Texture2D(2,2,TextureFormat.RGBA32,true,false));
            if(!pageTexture.LoadImage(File.ReadAllBytes(Path.Combine(dir,"Schluesselzettel.png"))) ||
                pageTexture.width!=1536 || pageTexture.height!=2176)
                throw new IOException("Unexpected Schluesselzettel.png layout");
            pageTexture.anisoLevel=8;pageTexture.mipMapBias=-.65f;pageTexture.wrapMode=TextureWrapMode.Clamp;
            undrawn=pageTexture.GetPixels32();
            pagePixels=new Color32[undrawn.Length];
            ReadAtlas(Path.Combine(dir,"Schluesselzettel-Graphite.png"));
            heldTint=tint;
            paper=Own(new Material(shader));paper.SetTexture("_MainTex",pageTexture);paper.SetColor("_Color",RadioDeskLayout.OnDesk(tint));paper.SetFloat("_Glossiness",.12f);
            var edging=Own(new Material(shader));edging.SetColor("_Color",new Color(.52f,.47f,.35f));edging.SetFloat("_Glossiness",.10f);
            for(int n=3;n>=0;n--) AddLeaf(n,n==0?paper:edging);

            note=DeskPrint.Ink(owned,transform,"Operator notes",-NoteOffset-NoteWidth*.5f,.104f,0,
                NoteWidth,.205f,edging,null);
            note.stock.color=new Color(.94f,.88f,.71f)*tint;
            note.gameObject.SetActive(false);
            card=DeskPrint.Ink(owned,transform,"Morse alphabet card",-NoteOffset-NoteWidth*.5f,-.030f,0,
                NoteWidth,CardHeight,edging,null);
            card.stock.color=new Color(.90f,.86f,.76f)*tint;
            card.gameObject.SetActive(false);
            var cardboard=Own(new Material(shader));cardboard.SetColor("_Color",new Color(.33f,.23f,.13f));cardboard.SetFloat("_Glossiness",.10f);
            folder=new GameObject("Funkkladde"){layer=gameObject.layer}.transform;
            folder.SetParent(transform,false);folder.localPosition=FolderRest;
            Cube(folder,"Cover",Vector3.zero,new Vector3(FolderW,FolderH,.0012f),cardboard);
            folderLabel=DeskPrint.Ink(owned,folder,"Label",-FolderW*.5f+.007f,FolderH*.5f-.012f,-.0008f,.084f,.036f,edging,null);
            folderLabel.stock.color=new Color(.88f,.82f,.66f)*tint;
            var pointer=GameObject.CreatePrimitive(PrimitiveType.Cube);
            pointer.name="Pencil point";pointer.layer=gameObject.layer;
            pointer.GetComponent<Collider>().enabled=false;Destroy(pointer.GetComponent<Collider>());
            pointer.transform.SetParent(card.gameObject.transform,false);
            var red=Own(new Material(shader));red.SetColor("_Color",new Color(.50f,.085f,.04f));red.SetFloat("_Glossiness",.12f);
            pointer.GetComponent<MeshRenderer>().sharedMaterial=red;
            cardMark=pointer.transform;pointer.SetActive(false);
            var lamp=GameObject.CreatePrimitive(PrimitiveType.Sphere);
            lamp.name="CW signal";
            lamp.layer=gameObject.layer;
            lamp.transform.SetParent(transform,false);
            lamp.transform.localPosition=new Vector3(-W*.5f-.013f,.096f,-.001f);
            lamp.transform.localScale=new Vector3(.007f,.007f,.002f);
            lamp.GetComponent<Collider>().enabled=false;
            Destroy(lamp.GetComponent<Collider>());
            signal=lamp.GetComponent<MeshRenderer>();
            signal.sharedMaterial=Own(new Material(shader));
            signal.enabled=false;
        }


        private static void Cube(Transform parent,string name,Vector3 at,Vector3 size,Material material)
        {
            var go=GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name=name;go.layer=parent.gameObject.layer;
            go.GetComponent<Collider>().enabled=false;Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent,false);go.transform.localPosition=at;go.transform.localScale=size;
            go.GetComponent<MeshRenderer>().sharedMaterial=material;
        }

        private void ReadAtlas(string path)
        {
            var atlas=new Texture2D(2,2,TextureFormat.RGBA32,false,false);
            try
            {
                if (!atlas.LoadImage(File.ReadAllBytes(path)))
                    throw new IOException("Invalid Schluesselzettel graphite atlas: "+path);
                if (atlas.width == 16 * 64 && atlas.height == 12 * 64)
                {
                    glyphCell = 64; glyphRows = 12;
                }
                else if (atlas.width == 16 * 48 && atlas.height == 6 * 48)
                {
                    glyphCell = 48; glyphRows = 6;
                }
                else
                    throw new IOException("Invalid Schluesselzettel graphite atlas dimensions: "+atlas.width+"x"+atlas.height);
                int count = glyphRows == 12 ? 95 + ExtendedChars.Length : 95;
                advances = new int[count];
                leftBearings = new int[count];
                glyphs = atlas.GetPixels32();
                advances[0] = glyphCell == 64 ? 14 : 11;
                leftBearings[0] = 0;
                for(int i=1;i<count;++i)
                {
                    int gx = (i % GlyphColumns) * glyphCell;
                    int gy = (i / GlyphColumns) * glyphCell;
                    int left = glyphCell, right = 0;
                    for(int yy=0;yy<glyphCell;++yy)
                    {
                        int row = (atlas.height - 1 - gy - yy) * atlas.width + gx;
                        for(int xx=0;xx<glyphCell;++xx)
                        {
                            if(glyphs[row+xx].a > 12)
                            {
                                if (xx < left) left = xx;
                                if (xx > right) right = xx;
                            }
                        }
                    }
                    if (left > right)
                    {
                        leftBearings[i] = 0;
                        advances[i] = glyphCell / 4;
                    }
                    else
                    {
                        leftBearings[i] = left;
                        advances[i] = Mathf.Clamp((right - left) + 4, 8, glyphCell);
                    }
                }
            }
            finally {Destroy(atlas);}
        }

        private int MapGlyph(char letter)
        {
            if (char.IsWhiteSpace(letter)) return 0; // no-break spaces too
            if (letter >= ' ' && letter <= '~') return letter - ' ';
            if (glyphRows == 12)
            {
                int ext = ExtendedChars.IndexOf(letter);
                if (ext >= 0) return 95 + ext;
            }
            return '?' - ' ';
        }


        private void AddLeaf(int page,Material material)
        {
            var go=new GameObject(page==0?"Printed leaf":"Paper edge "+page);
            go.layer=gameObject.layer;go.transform.SetParent(transform,false);
            go.transform.localPosition=new Vector3(page*.0002f,-page*.00017f,page*.00043f);
            var vertices=new Vector3[36];var uv=new Vector2[36];var t=new int[150];int k=0;
            for(int row=0;row<6;row++) for(int col=0;col<6;col++)
            {
                float x=col/5f,y=row/5f;int i=row*6+col;
                float lift=page==0?-.00030f*Mathf.Pow(x*y,3):0f;
                vertices[i]=new Vector3((x-.5f)*W,(y-.5f)*H,lift);uv[i]=new Vector2(x,y);
                if(row<5&&col<5){t[k++]=i;t[k++]=i+6;t[k++]=i+1;t[k++]=i+1;t[k++]=i+6;t[k++]=i+7;}
            }
            var mesh=Own(new Mesh());mesh.name="Schluesselzettel leaf "+page;
            mesh.vertices=vertices;mesh.uv=uv;mesh.triangles=t;mesh.RecalculateNormals();mesh.RecalculateBounds();
            go.AddComponent<MeshFilter>().sharedMesh=mesh;go.AddComponent<MeshRenderer>().sharedMaterial=material;
        }

        internal void ShowNote(string title,string text,bool showSignal,bool lit)
        {
            note.gameObject.SetActive(true);
            signal.enabled=showSignal;
            if(showSignal)signal.sharedMaterial.color=lit?new Color(1f,.65f,.09f):new Color(.12f,.12f,.09f);
            if(lastTitle==title&&lastText==text)return;
            const int columns=33;
            var lines=new System.Text.StringBuilder(title).Append("\n---------------------------------");
            foreach(string paragraph in text.Replace("↑","^").Replace("↓","v").Split('\n'))
            {
                int start=0;
                while(paragraph.Length-start>columns)
                {
                    int end=paragraph.LastIndexOf(' ',start+columns,columns);
                    if(end<=start)end=start+columns;
                    lines.Append('\n').Append(paragraph,start,end-start);
                    start=end;
                    while(start<paragraph.Length&&paragraph[start]==' ')start++;
                }
                lines.Append('\n').Append(paragraph.Substring(start));
            }
            note.Write(lines.ToString(),columns);
            lastTitle=title;lastText=text;
        }

        private static string CardCaption(char value,bool upper)
        {
            switch(value)
            {
                case '\b': return upper?"←":Localization.Tr("стир.","weg","del");
                case '\r': return upper?"OK":"";
                case 'r': return upper?Localization.Tr("слушать группу","Gruppe hören","hear the group"):"";
                case 's': return upper?Localization.Tr("медленно","langsam","slowly"):"";
                case 'n': return upper?Localization.Tr("следующий знак →","nächstes Zeichen →","next character →"):"";
                case '.': return upper?Localization.Tr("точка","Punkt","dot")+"  .":"";
                case '-': return upper?Localization.Tr("тире","Strich","dash")+"  —":"";
                default: return upper?value.ToString():Radiotelegraph.Morse[value-'A'];
            }
        }

        private static void Run(string face,int cell,out int from,out int to)
        {
            int row=cell/CardColumns*CardColumns;
            from=to=cell;
            while(from>row&&face[from-1]==face[cell])from--;
            while(to+1<row+CardColumns&&face[to+1]==face[cell])to++;
        }

        private static string CardText(string face)
        {
            var text=new System.Text.StringBuilder();
            for(int row=0;row<face.Length;row+=CardColumns)for(int line=0;line<CardLines;line++)
            {
                if(text.Length>0)text.Append('\n');
                if(line<2)for(int i=row;i<row+CardColumns;i++)
                {
                    Run(face,i,out int from,out i);
                    int width=(i-from+1)*CardCell;
                    string value=CardCaption(face[i],line==0);
                    text.Append(value.PadLeft((width+value.Length)/2).PadRight(width));
                }
            }
            return text.ToString();
        }

        /// <summary>What the card writes under the ray, '\0' for nothing.</summary>
        internal char PointCard(Ray ray)
        {
            int cell=-1,rows=cardFace==null?0:cardFace.Length/CardColumns;
            float wide=0,high=0;
            if(Held&&card.gameObject.activeInHierarchy&&OnPlane(card.gameObject.transform,ray,out Vector3 p))
            {
                // The same fit as PrintArea.Write.
                float tw=card.Texture.width,th=card.Texture.height;
                float k=Mathf.Min(tw*.88f/(CardColumns*CardCell*DeskPrint.CellW),th*.78f/(rows*CardLines*DeskPrint.CellH));
                wide=CardCell*DeskPrint.CellW*k/tw*NoteWidth;high=CardLines*DeskPrint.CellH*k/th*CardHeight;
                int col=Mathf.FloorToInt((p.x-(NoteWidth-wide*CardColumns)*.5f)/wide);
                int row=Mathf.FloorToInt((-p.y-(CardHeight-high*rows)*.5f)/high);
                if(col>=0&&col<CardColumns&&row>=0&&row<rows)cell=row*CardColumns+col;
            }
            cardMark.gameObject.SetActive(cell>=0);
            if(cell<0)return '\0';
            Run(cardFace,cell,out int from,out int to);
            cardMark.localPosition=new Vector3((NoteWidth-wide*CardColumns)*.5f+((from+to)*.5f%CardColumns+.5f)*wide,
                -(CardHeight-high*rows)*.5f-(cell/CardColumns+.72f)*high,-.0003f);
            cardMark.localScale=new Vector3(wide*(to-from+.8f),.0006f,.0002f);
            return cardFace[cell];
        }

        /// <summary>The folded corner under the ray: -1 back, 1 onwards, 0 none.</summary>
        internal int PointCorner(Ray ray)
        {
            if(!LeafPixel(ray,out float x,out float y))return 0;
            float up=pageTexture.height-y;
            return CanTurnBack&&x+up<Ear?-1:CanTurnOn&&pageTexture.width-x+up<Ear?1:0;
        }

        /// <summary>The margin entry under the ray, or -1.</summary>
        internal int PointAction(Ray ray)
        {
            if(!LeafPixel(ray,out float x,out float y)||x<ActionX||x>ActionX+ActionW)return -1;
            for(int i=0;i<Actions.Length;i++)
                if(Actions[i].Length>0&&y>=ActionY+i*ActionStep&&y<=ActionY+i*ActionStep+ActionH)return i;
            return -1;
        }

        internal bool PointFolder(Ray ray) => Held&&OnPlane(folder,ray,out Vector3 p)&&
            Mathf.Abs(p.x)<=FolderW*.5f&&Mathf.Abs(p.y)<=FolderH*.5f;

        private bool LeafPixel(Ray ray,out float x,out float y)
        {
            x=y=0;
            if(!Held||!OnPlane(transform,ray,out Vector3 p)||Mathf.Abs(p.x)>W*.5f||Mathf.Abs(p.y)>H*.5f)return false;
            x=(p.x/W+.5f)*pageTexture.width;y=(.5f-p.y/H)*pageTexture.height;
            return true;
        }

        private static bool OnPlane(Transform sheet,Ray ray,out Vector3 point)
        {
            Vector3 p=sheet.InverseTransformPoint(ray.origin),v=sheet.InverseTransformVector(ray.direction);
            float d=Mathf.Abs(v.z)<1e-5f?-1f:-p.z/v.z;
            point=p+d*v;
            return d>=0f;
        }

        // Cells of one leaf: 40 rows of four; the drawing in Write uses the same grid.
        private const int CipherX=508,CipherStep=62,PlainX=756,PlainStep=59,RowY=179,RowStep=47;

        /// <summary>The ciphertext cell of the open leaf under the ray, or -1.</summary>
        internal int PointCipherCell(Ray ray)
        {
            if(!LeafPixel(ray,out float x,out float y))return -1;
            int col=Mathf.FloorToInt((x-CipherX+14f)/CipherStep);
            int row=Mathf.FloorToInt((y-RowY+4f)/RowStep);
            return col<0||col>3||row<0||row>39?-1:row*4+col;
        }

        internal void Step(Camera camera,bool withNote,string face)
        {
            if(camera==null) Held=false;
            bool withCard=Held&&face!=null;
            cardFace=face;
            if(withCard)card.Write(CardText(face));
            card.gameObject.SetActive(withCard);
            if(Held)folderLabel.Write("FUNKKLADDE\n"+Folder);
            if(!Held||!withNote)
            {
                note.gameObject.SetActive(false);
                signal.enabled=false;
            }
            pose=Mathf.MoveTowards(pose,Held?1f:0f,Time.unscaledDeltaTime*5f);
            if(pose==0f||camera==null)
            {
                transform.localPosition=rest;transform.localRotation=restRot;folder.localPosition=FolderRest;
                paper.SetColor("_Color",RadioDeskLayout.OnDesk(heldTint));return;
            }
            float p=pose*pose*(3-2*pose);
            paper.SetColor("_Color",Color.Lerp(RadioDeskLayout.OnDesk(heldTint),heldTint,p));
            folder.localPosition=Vector3.Lerp(FolderRest,FolderOut,p);
            var c=camera.transform;
            float halfTan = Mathf.Tan(camera.fieldOfView * 0.5f * Mathf.Deg2Rad);
            float extra=withNote||withCard?NoteWidth+.005f:0f;
            float span=Mathf.Max(H*.60f,(W+extra)*.56f/camera.aspect);
            float dist=Mathf.Max(camera.nearClipPlane+.09f,span/halfTan);
            var world=c.position+c.forward*dist+c.right*(extra*.5f);
            transform.localPosition=Vector3.Lerp(rest,transform.parent.InverseTransformPoint(world),p);
            transform.localRotation=Quaternion.Slerp(restRot,Quaternion.Inverse(transform.parent.rotation)*
                Quaternion.LookRotation(c.forward,c.up)*Quaternion.Euler(-3f,0f,-.5f),p);
        }


        private void LetterLine(float x,float y,float available,string value,float size=31)
        {
            if (string.IsNullOrEmpty(value)) return;
            float scale = (size / 31f) * (48f / glyphCell);
            int dx = Mathf.RoundToInt(x), start = dx, dy = Mathf.RoundToInt(y);
            int edge = Mathf.Min(pageTexture.width, start + Mathf.RoundToInt(available));
            int tileHeight = Mathf.CeilToInt(glyphCell * scale);
            int atlasWidth = GlyphColumns * glyphCell;
            int atlasHeight = glyphRows * glyphCell;

            foreach (char letter in value)
            {
                int glyph = MapGlyph(letter);
                int width = advances[glyph];
                int trimLeft = leftBearings[glyph];
                int sx0 = (glyph % GlyphColumns) * glyphCell;
                int sy0 = (glyph / GlyphColumns) * glyphCell;
                int drawWidth = Mathf.CeilToInt(width * scale);
                if (dx + drawWidth > edge) break;
                for (int ty = 0; ty < tileHeight && dy + ty < pageTexture.height; ++ty)
                {
                    int atlasY = sy0 + Mathf.Min(glyphCell - 1, Mathf.FloorToInt(ty / scale));
                    int src = (atlasHeight - 1 - atlasY) * atlasWidth + sx0;
                    int dest = (pageTexture.height - 1 - dy - ty) * pageTexture.width + dx;
                    for (int tx = 0; tx < drawWidth; ++tx)
                    {
                        int sampleX = trimLeft + Mathf.FloorToInt(tx / scale);
                        if (sampleX >= glyphCell) continue;
                        int a = glyphs[src + sampleX].a;
                        if (a == 0) continue;
                        Color32 p = pagePixels[dest + tx];
                        // Graphite stays on the same shaded surface as the printed form.
                        pagePixels[dest + tx] = new Color32(
                            (byte)((p.r * (255 - a) + 26 * a) / 255),
                            (byte)((p.g * (255 - a) + 22 * a) / 255),
                            (byte)((p.b * (255 - a) + 19 * a) / 255), p.a);
                    }
                }
                dx += drawWidth;
            }
        }


        private int Measure(string value,float size)
        {
            int width=0;
            float scale = (size / 31f) * (48f / glyphCell);
            foreach(char c in value)
                width += Mathf.CeilToInt(advances[MapGlyph(c)] * scale);
            return width;
        }

        private void Remarks(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return;
            const int x=83, width=298;
            int y=741;
            string line="";
            foreach(string word in status.Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries))
            {
                string candidate=line.Length==0?word:line+" "+word;
                if(line.Length>0&&Measure(candidate,26)>width)
                {
                    LetterLine(x,y,width,line,26);
                    line=word;y+=38;
                }
                else line=candidate;
                if(y>1121) return;
            }
            LetterLine(x,y,width,line,26);
        }

        private void Cells(int x,int y,string value,int stride)
        {
            for(int i=0;i<value.Length;i++)LetterLine(x+i*stride,y+(i%2==0?0:2),stride,value[i].ToString(),32);
        }

        private static string CleanPlaintext(string text)
        {
            if (string.IsNullOrEmpty(text)) return "";
            var sb = new System.Text.StringBuilder(text.Length);
            for (int i = 0; i < text.Length; i++)
            {
                char c = text[i];
                if (c == '<')
                {
                    int close = text.IndexOf('>', i + 1);
                    if (close > i + 1 && close - i <= 24)
                    {
                        string tag = text.Substring(i + 1, close - i - 1);
                        if (tag.Equals("br", StringComparison.OrdinalIgnoreCase) ||
                            tag.Equals("br/", StringComparison.OrdinalIgnoreCase))
                        {
                            sb.Append('\n');
                            i = close;
                            continue;
                        }
                        if (tag[0] == '/' || tag.StartsWith("color=", StringComparison.OrdinalIgnoreCase) ||
                            tag.StartsWith("size=", StringComparison.OrdinalIgnoreCase) ||
                            tag.Equals("b", StringComparison.OrdinalIgnoreCase) ||
                            tag.Equals("i", StringComparison.OrdinalIgnoreCase) ||
                            tag.Equals("u", StringComparison.OrdinalIgnoreCase))
                        {
                            i = close;
                            continue;
                        }
                    }
                }
                if (c == '\r')
                {
                    if (i + 1 < text.Length && text[i + 1] == '\n') i++;
                    sb.Append('\n');
                }
                else if (c == '«' || c == '»' || c == '„' || c == '“' || c == '”') sb.Append('"');
                else if (c == '’') sb.Append('\'');
                else if (c == '…') sb.Append("...");
                else if (c == '\u00A0' || c == '\t') sb.Append(' ');
                else sb.Append(c);
            }
            return sb.ToString();
        }

        private List<string> WrapPlainLines(string text, int maxWidth, float fontSize)
        {
            var lines = new List<string>();
            string clean = CleanPlaintext(text);
            if (clean.Length == 0) return lines;
            foreach (string rawParagraph in clean.Split('\n'))
            {
                string paragraph = rawParagraph.Trim();
                if (paragraph.Length == 0)
                {
                    if (lines.Count > 0 && lines[lines.Count - 1].Length > 0) lines.Add("");
                    continue;
                }
                string current = "";
                foreach (string word in paragraph.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string candidate = current.Length == 0 ? word : current + " " + word;
                    if (Measure(candidate, fontSize) <= maxWidth)
                    {
                        current = candidate;
                        continue;
                    }
                    if (current.Length > 0)
                    {
                        lines.Add(current);
                        current = "";
                    }
                    if (Measure(word, fontSize) <= maxWidth)
                    {
                        current = word;
                        continue;
                    }
                    // Break an oversized token (e.g. raw ciphertext or long word) at glyph width.
                    string chunk = "";
                    foreach (char ch in word)
                    {
                        string next = chunk + ch;
                        if (chunk.Length > 0 && Measure(next, fontSize) > maxWidth)
                        {
                            lines.Add(chunk);
                            chunk = ch.ToString();
                        }
                        else chunk = next;
                    }
                    current = chunk;
                }
                if (current.Length > 0) lines.Add(current);
            }
            return lines;
        }

        // A corner folded over the leaf, with the direction it turns.
        private void DrawEar(bool right)
        {
            int w=pageTexture.width,h=pageTexture.height;
            for(int up=0;up<Ear;up++)for(int x=0;x<Ear-up;x++)
            {
                int i=up*w+(right?w-1-x:x);
                float fold=(x+up)/(float)Ear;
                Color32 p=undrawn[i];
                float shade=fold>.97f?.35f:.62f+.30f*fold;
                pagePixels[i]=new Color32((byte)(p.r*shade),(byte)(p.g*shade),(byte)(p.b*shade),255);
            }
            LetterLine(right?w-58:22,h-66,60,right?">":"<",42);
        }

        private void DrawBar(int x0, int y0, int width, int height, Color32 color)
        {
            int texW = pageTexture.width, texH = pageTexture.height;
            int xStart = Mathf.Clamp(x0, 0, texW);
            int xEnd = Mathf.Clamp(x0 + width, 0, texW);
            int yStart = Mathf.Clamp(y0, 0, texH);
            int yEnd = Mathf.Clamp(y0 + height, 0, texH);
            for (int yy = yStart; yy < yEnd; yy++)
            {
                int row = (texH - 1 - yy) * texW;
                for (int xx = xStart; xx < xEnd; xx++)
                    pagePixels[row + xx] = color;
            }
        }

        internal bool HitWrongLetter(Ray ray, float distance)
        {
            if (!Held || (!lastWrongKeyLamp && lastWrongRawIndex < 0)) return false;
            Vector3 p = transform.InverseTransformPoint(ray.origin);
            Vector3 v = transform.InverseTransformVector(ray.direction);
            if (Mathf.Abs(v.z) < 1e-5f) return false;
            float d = -p.z / v.z;
            if (d < 0f) return false;
            Vector3 local = p + d * v;
            if ((transform.TransformPoint(local) - ray.origin).sqrMagnitude > distance * distance) return false;
            if (Mathf.Abs(local.x) > W * 0.5f || Mathf.Abs(local.y) > H * 0.5f) return false;
            float px = (local.x / W + 0.5f) * pageTexture.width;
            float py = (0.5f - local.y / H) * pageTexture.height;
            if (lastWrongKeyLamp)
                return px >= 70f && px <= 390f && py >= 555f && py <= 655f;
            int row = lastBodyRow + lastWrongRawIndex / 4;
            int col = lastWrongRawIndex % 4;
            return px >= 746f + col * 59f && px <= 766f + (col + 1) * 59f &&
                   py >= 170f + 47f * row && py <= 188f + 47f * (row + 1);
        }

        internal Vector3 WrongLetterWorldPoint()
        {
            float px, py;
            if (lastWrongKeyLamp)
            {
                px = 230f;
                py = 610f;
            }
            else if (lastWrongRawIndex >= 0)
            {
                int row = lastBodyRow + lastWrongRawIndex / 4;
                int col = lastWrongRawIndex % 4;
                px = 756f + col * 59f + 22f;
                py = 179f + 47f * row + 20f;
            }
            else
            {
                return transform.position;
            }
            Vector3 local = new Vector3((px / pageTexture.width - 0.5f) * W, (0.5f - py / pageTexture.height) * H, 0f);
            return transform.TransformPoint(local);
        }

        internal void Write(string cipher,string raw,string clear,string leftDate,string key,string status,int bodyRow=0,int expectedLetters=0,int groupOffset=0,int closingRow=-1,string wireTime="",int clearRowOffset=0,int wrongRawIndex=-1,bool wrongKeyLamp=false,string keyGroup="",string procedure="",int cipherCursor=-1,int plainCursor=-1)
        {
            string keyCache = string.Join("|",new[]{Actions[0],Actions[1],CanTurnBack?"b":"",CanTurnOn?"n":"",cipher,raw,clear,leftDate,key,status,bodyRow.ToString(),expectedLetters.ToString(),groupOffset.ToString(),closingRow.ToString(),wireTime,clearRowOffset.ToString(),wrongRawIndex.ToString(),wrongKeyLamp?"1":"0",keyGroup,procedure,cipherCursor.ToString(),plainCursor.ToString()});
            if(cached==keyCache)return;
            cached=keyCache;
            lastBodyRow=bodyRow;
            lastWrongRawIndex=wrongRawIndex;
            lastWrongKeyLamp=wrongKeyLamp;
            Array.Copy(undrawn,pagePixels,undrawn.Length);
            LetterLine(151,239,200,wireTime,29);
            LetterLine(128,429,240,leftDate,29);
            int keySize=31;
            if(!string.IsNullOrEmpty(key))
                while(keySize>16&&Measure(key,keySize)>295)--keySize;
            LetterLine(88,593,290,key,keySize);
            LetterLine(193,336,170,expectedLetters==0?"":((expectedLetters+3)/4).ToString(),29);
            Remarks(status);
            List<string> clearLines = WrapPlainLines(clear, 463, 27);
            for(int row=0;row<40;row++)
            {
                int offset=4*row,y=RowY+RowStep*row;
                if(offset<cipher.Length)Cells(CipherX,y,cipher.Substring(offset,Math.Min(4,cipher.Length-offset)),CipherStep);
                int rawOffset=offset-bodyRow*4;
                if(rawOffset>=0&&rawOffset<raw.Length)Cells(PlainX,y,raw.Substring(rawOffset,Math.Min(4,raw.Length-rawOffset)),PlainStep);
                if(bodyRow>0&&row==0)LetterLine(82,158,300,"Anfangskenngruppen",19);
                if(closingRow>=0&&groupOffset+row==closingRow)
                    LetterLine(994,y,463,"Endkenngruppen",23);
                if(bodyRow>0&&groupOffset+row<2)
                {
                    string line=row==0
                        ? (keyGroup.Length==0?"Schlüsselkenngruppe":"Schl.-Kgr. "+keyGroup)
                        : (procedure.Length==0?"Verfahrenskenngruppe":"Verf.-Kgr. "+procedure);
                    int size=24;
                    while(size>16&&Measure(line,size)>466)--size;
                    LetterLine(994,y,468,line,size);
                }
                int lineIndex = clearRowOffset + (row - bodyRow);
                if(row>=bodyRow&&lineIndex>=0&&lineIndex<clearLines.Count&&(closingRow<0||groupOffset+row<closingRow))
                {
                    string line=clearLines[lineIndex];
                    int size=27;
                    while(size>16&&Measure(line,size)>463)--size;
                    LetterLine(994,y,463,line,size);
                }
            }
            for(int i=0;i<Actions.Length;i++)
            {
                if(Actions[i].Length==0)continue;
                int top=ActionY+i*ActionStep,size=28;
                var rule=new Color32(112,58,34,255);
                DrawBar(ActionX,top,ActionW,3,rule);DrawBar(ActionX,top+ActionH-3,ActionW,3,rule);
                DrawBar(ActionX,top,3,ActionH,rule);DrawBar(ActionX+ActionW-3,top,3,ActionH,rule);
                while(size>16&&Measure(Actions[i],size)>ActionW-24)--size;
                LetterLine(ActionX+(ActionW-Measure(Actions[i],size))/2,top+14,ActionW,Actions[i],size);
            }
            if(CanTurnBack)DrawEar(false);
            if(CanTurnOn)DrawEar(true);
            // The pencil rests under the cell to be written next.
            var lead = new Color32(70, 64, 58, 255);
            if (cipherCursor >= 0) DrawBar(CipherX - 4 + cipherCursor % 4 * CipherStep, RowY + RowStep * (cipherCursor / 4) + 36, 46, 4, lead);
            if (plainCursor >= 0) DrawBar(PlainX - 4 + plainCursor % 4 * PlainStep, RowY + RowStep * (bodyRow + plainCursor / 4) + 36, 46, 4, lead);
            Color32 mark = new Color32(158, 42, 34, 255);
            if (wrongKeyLamp)
                DrawBar(88, 632, 282, 4, mark);
            if (wrongRawIndex >= 0 && wrongRawIndex < raw.Length)
            {
                int row = bodyRow + wrongRawIndex / 4;
                int col = wrongRawIndex % 4;
                if (row >= 0 && row < 40)
                    DrawBar(754 + col * 59, 179 + 47 * row + 36, 50, 4, mark);
            }
            pageTexture.SetPixels32(pagePixels);
            pageTexture.Apply(true,false);
        }
        private void OnDestroy(){foreach(var item in owned)if(item!=null)Destroy(item);}
    }
}

