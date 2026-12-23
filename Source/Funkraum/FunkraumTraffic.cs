using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using DWS.Common.InjectionFramework;
using UBOAT.Game.Core.Input;
using UBOAT.Game.Core.Time;
using UBOAT.Game.Scene.Camera;
using UBOAT.Game.Scene.Entities;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        public bool EnsureDeskLidOpen()
        {
            return machine != null && CaseReady &&
                (IsOpen(machine.lidPivot) || machine.TrySetLidOpen(1f, true));
        }
        public string DeskStage => deskMessage==null?"idle":deskMessage.Filed?"filed":deskMessage.Completed?"decoded":
            !deskMessage.Copy.Accepted?"receive":!deskWork.MachineWork?"setup":deskMessage.Failed?"error":
            deskMessage.IndicatorReady?"body":"indicator";
        public string DeskWireForReceiver => deskMessage==null?null:deskMessage.Wire;
        public string DeskPaper => deskMessage==null?null:deskMessage.Copy.Text;
        public string DeskGround => deskMessage==null||deskMessage.Indicator==null?null:deskMessage.Indicator.Ground;
        public string DeskKeyLamps => deskMessage==null?null:deskMessage.IndicatorLamps;
        public string DeskTable => deskMessage==null||deskMessage.Indicator==null?null:deskMessage.Indicator.LookupCard;
        public string DeskDecoded => deskMessage==null?null:deskMessage.Transcript;
        public int DeskNotebookCount => notebookRows.Count;

        private bool TrainingOffered => machine != null && scheduledKey != null && cipherSheet != null &&
            SeatedAtEnigma() && CanChangeTraffic() && !(deskMessage != null && deskMessage.Training && !deskMessage.Filed);

        public bool StartTrainingRadiogram()
        {
            if (!TrainingOffered || keyBookOpen || !ResolveRadioPad()) return false;
            var practice = deskWork.Training;
            if (practice != null)
            {
                if (practice != deskMessage) SelectRadiogram(practice);
                return true;
            }
            return OfferTraining("FUNKSCHULE:"+Guid.NewGuid().ToString("N"),scheduledDate);
        }

        private bool OfferTraining(string id, DateTime day)
        {
            var daily=DailyKey.ForDate(day.Year,day.Month,day.Day);
            var trainingKey=daily.ToEnigmaKey();
            const string plain="FUNKTEST";
            string windows=DailyKey.PositionsForMessage("FUNKSCHULE",trainingKey.RotorCount);
            string cipher=EnigmaCipherEngine.Process(plain,EnigmaCipherEngine.CreateState(trainingKey,windows));
            if (!OfferRadiogram(id,cipher,plain,plain,trainingKey,windows,daily.WindowPositions,day)) return false;
            if (!deskWork.IsCurrent(id) && deskWork.TryGet(id, out var job)) SelectRadiogram(job);
            return true;
        }

        private void StepNativeCw()
        {
            var job=deskMessage;
            if(job==null||job.Copy.Accepted||reception==null||!ResolveRadioPad()) return;
            // Also for a take already heard: the pad heads its pages with the wave, and after a
            // load it is a new pad.
            radioNav.Tune(global::EnigmaMod.Patches.NativeRadioArrivalPatch.WaveAt(job.ReceivedAt, job.Net));
            if(reception.Heard) return;
            if(announcedRadioId!=job.Id)
            {
                if (!radioNav.OfferTraffic(job.Id, DeskWorkflow.RadioPattern(reception.NextTake), job.Training)) return;
                announcedRadioId=job.Id;
            }
            var received=radioNav.ReadTraffic(job.Id);
            retryReception = radioNav.Retry;
            if (received == null) return;
            if (received.Length != 2 || !reception.Receive(received[0],received[1]))
            {
                retryReception = true;
                return;
            }
            retryReception = false;
            receptionNote = null;
            radioNav.ClearTraffic();
            announcedRadioId = null;
            deskWork.Mark="CW";
        }

        public bool FileRadiogram()
        {
            if (!DeskWorkflow.CanFile(deskMessage, deskWork.TransferDone, deskWork.PlainLine))
            {
                if (deskMessage != null && deskMessage.Completed && !deskMessage.Filed)
                    deskWork.Mark = "Klartext prüfen";
                FunkraumAudio.PlayReject(machine);
                return false;
            }
            DecryptionRegistry.CompleteAtDesk(deskMessage,DeskDate(deskMessage));
            notebookRows=DecryptionRegistry.DeskNotebook();
            deskMessage.Filed=notebookRows.Exists(s=>s.MessageId==deskMessage.Id);
            if(deskMessage.Filed)
            {
                deskWork.RemoveFiled();
                keyboardAtMachine=false;SetDeskPointer(false);
                FunkraumAudio.PlayConfirm(machine);
                string dispatch=Transmission.Dispatch(deskMessage.Id),part=PartOfDispatch();
                global::EnigmaMod.Patches.PatchHelper.ShowNotification(part.Length==0||DecryptionRegistry.IsDecrypted(dispatch)
                    ? Localization.GetDecryptionCompleteMessage()
                    : Tr("Расшифрована часть ","Entschlüsselt: Teil ","Decoded: part ")+part);
            }
            else
            {
                FunkraumAudio.PlayReject(machine);
            }
            notebookPage=0;
            return deskMessage.Filed;
        }

        private int workLeaf;
        private void ToggleNotebook()
        {
            notebook=!notebook;
            FunkraumAudio.PlayPaper(machine);
            if(!notebook){deskWork.FormLeaf=workLeaf;return;}
            workLeaf=deskWork.FormLeaf;
            notebookRows=DecryptionRegistry.DeskNotebook();notebookPage=archiveGroup=deskWork.FormLeaf=0;
        }

        // The finished form goes into the log; at any other time the log is there to be read.
        private bool FormFinished => !notebook && deskWork.ReadyToFile;

        private void UseFolder()
        {
            if(!FormFinished){ToggleNotebook();return;}
            if(deskWork.CheckHandwriting())FileRadiogram();
            else FunkraumAudio.PlayReject(machine);
        }

        // The journal opens an actual received message. No automatic completion or input injection.
        internal static bool OfferRadiogram(Transmission dispatch)
        {
            for(var t=dispatch;t!=null;t=t.Next)
            {
                var saved=DecryptionRegistry.GetState(t.Id);
                if(saved!=null&&saved.IsDecrypted)continue; // This part is in the log already.
                if(!OfferRadiogram(t.Id,t.Ciphertext,t.Raw,t.Text,t.Key,t.Positions,t.Ground,t.Sent,t.Net,t.Indicator,dispatch.Sent))return false;
            }
            return true;
        }

        internal static bool OfferRadiogram(string id,string cipherText,string rawText,string normalized,
            EnigmaKey messageKey,string positions,string ground,DateTime keyDate,Network net=Network.Legacy,NavalIndicator issued=null,
            DateTime dispatched=default(DateTime))
        {
            var owner=instance;
            if(owner==null||owner.machine==null||string.IsNullOrEmpty(id)||messageKey==null||
                owner.cipherSheet==null||!owner.ResolveRadioPad())return false;
            if(owner.deskWork.Contains(id))return true; // Radio and journal may both offer the same message.
            var job=DeskRadiogram.Create(id,cipherText,rawText,normalized,messageKey,positions,ground,net,issued);
            if(job==null)return false;
            // That traffic's dated key, not the date the journal happens to be opened.
            job.ReceivedAt=keyDate;
            job.DispatchedAt=dispatched;
            owner.deskWork.Enqueue(job);
            if (owner.deskMessage == null) owner.SelectNextRadiogram();
            return true;
        }

        internal static bool IsCurrentDeskMessage(string id) =>
            instance!=null && instance.deskWork.HasOpenRadiogram && Transmission.Dispatch(instance.deskMessage.Id)==id;

        private void SelectNextRadiogram()
        {
            if (deskWork.Count == 0 || keyBookOpen || (cipherSheet != null && cipherSheet.Held)) return;
            var newest = deskWork.Latest;
            // A time skip can deliver months of reports together. Prepare audio only for the
            // last one, and never replace a manual choice, an exercise or a reception in progress.
            if (newest == deskMessage || global::EnigmaMod.Patches.NativeRadioArrivalPatch.HasPending) return;
            if (deskMessage != null && !deskMessage.Filed &&
                (trafficPinned || deskMessage.Training || retryReception || !CanChangeTraffic() ||
                 PadInHands() || radioNav.ReadingBook)) return;
            trafficPinned = false;
            SelectRadiogram(newest);
        }

        private bool CanChangeTraffic()
        {
            if (patch == null || patch.IsHoldingPlug) return false;
            if (deskMessage == null || deskMessage.Filed) return true;
            return reception != null && !reception.Started && !radioNav.Writing;
        }

        /// <summary>One sheet back or on: the leaves of this paper first, then the next entry of the
        /// log or the next radiogram waiting. Without <paramref name="turn"/> only tells whether there is one.</summary>
        private bool TurnPaper(int step,bool turn)
        {
            int leaf=deskWork.FormLeaf+step;
            if(leaf>=0&&leaf<=LastLeaf)
            {
                if(turn){deskWork.FormLeaf=leaf;archiveGroup=0;}
                return true;
            }
            if(notebook)
            {
                int page=notebookPage+step;
                if(page<0||page>=notebookRows.Count)return false;
                if(!turn)return true;
                notebookPage=page;archiveGroup=0;
                deskWork.FormLeaf=step<0?LastLeaf:0;
                return true;
            }
            int index=deskWork.Index+step;
            if(index<0||index>=deskWork.Count||!SeatedAtEnigma()||!CanChangeTraffic())return false;
            if(!turn)return true;
            // Back at the newest one the desk follows new traffic again.
            trafficPinned=deskWork.At(index)!=deskWork.Latest;
            SelectRadiogram(deskWork.At(index));
            return true;
        }

        private int LastLeaf => Math.Max(0,(VisibleWireLength()-1)/DeskWorkflow.LettersPerForm);

        private void SelectRadiogram(DeskRadiogram job)
        {
            if (announcedRadioId != null) radioNav.ClearTraffic();
            announcedRadioId=null;
            reception=new ManualReception(job);
            keySheet.Net=job.Net==Network.Legacy ? Network.Legacy :
                global::EnigmaMod.Patches.NativeRadioArrivalPatch.CurrentNetwork;
            receptionNote=null;
            retryReception = padCopySkipped = false;
            keySheet.Confirmed=false;
            StopReplay();
            keyBookOpen=false;
            deskWork.Select(job);
            keyboardAtMachine=false;SetDeskPointer(false);
            notebook=false;
            // A different dated key can require the other machine. Run the existing installer before decoding.
            nextInstallAttempt=0f;
        }


        internal static string DeskHeader(string id)
        {
            var owner=instance;
            if(owner==null || !owner.deskWork.TryGet(id,out var job) || job.Indicator==null) return "";
            return Groups(job.Indicator.Header);
        }

        private void WriteMargin()
        {
            if (!cipherSheet.Held || !RestartOffered) restartAsked = false;
            cipherSheet.Actions[0] = !cipherSheet.Held || notebook ? "" :
                RestartOffered ? (restartAsked ? Tr("Стереть запись? Да", "Alles streichen? Ja", "Erase it all? Yes")
                    : Tr("Начать заново", "Von vorn beginnen", "Start again")) :
                TrainingOffered ? Tr("Учебная радиограмма", "Übungsspruch", "Training message") : "";
            cipherSheet.Actions[1] = cipherSheet.Held && LevelOffered
                ? Tr("Приём: ", "Aufnahme: ", "Copying: ") + LevelName(Level) : "";
            cipherSheet.CanTurnBack = cipherSheet.Held && TurnPaper(-1, false);
            cipherSheet.CanTurnOn = cipherSheet.Held && TurnPaper(1, false);
            cipherSheet.Folder = FormFinished ? Tr("Подшить бланк", "Blatt abheften", "File the form") :
                notebook ? Tr("Закрыть архив", "Archiv schließen", "Close the archive") : Tr("Архив", "Archiv", "Archive");
        }

        private static string FormMark(string mark)
        {
            switch (mark)
            {
                case "Funkgruppen": return Tr("Впишите группы", "Funkgruppen", "Copy the groups");
                case "Funkgruppen pruefen": return Tr("Проверьте группы", "Funkgruppen prüfen", "Check groups");
                case "Klartext prüfen":
                case "Klartext pruefen": return Tr("Проверьте текст", "Klartext prüfen", "Check text");
                case "Kenngruppen pruefen": return Tr("Проверьте индикатор", "Kenngruppen prüfen", "Check indicator");
                case "Walzen einstellen": return Tr("Настройте роторы", mark, "Set rotors");
                case "Uebertragen": return Tr("Перенесено", "Übertragen", "Transferred");
                case "Abgelegt": return Tr("В архиве", mark, "Filed");
                default: return mark;
            }
        }

        private int VisibleWireLength()
        {
            // Blank squares after a short last group take room on the paper as well.
            if(notebook)
            {
                if(notebookRows.Count==0)return 0;
                var row=notebookRows[notebookPage];
                int wire=(Radiotelegraph.Flatten(row.DeskCopy)??"").Length;
                return wire==row.TotalChars+16?wire+(4-row.TotalChars%4)%4:wire;
            }
            return deskMessage!=null?deskMessage.Copy.Length+DeskWorkflow.PaperPad(deskMessage):0;
        }

        private static string Cut(string text,int offset,int span)
        {
            return offset>=text.Length||span<=0?"":text.Substring(offset,Math.Min(span,text.Length-offset));
        }

        private void WriteFormLeaf(string coded,string ink,string clear,string date,string key,string note,int initialRows,int expected,int bodyLetters,string wireTime="",int wrongBodyIndex=-1,bool wrongKeyLamp=false,
            IndicatorNotes notes=null,int cipherCursor=-1,int plainCursor=-1)
        {
            // A short final body group must not borrow letters from the repeated
            // closing indicator. These are graph-paper spacer cells, not wire data.
            int bodyEnd=initialRows*4+bodyLetters;
            int spacer=initialRows>0?(4-bodyLetters%4)%4:0;
            if(spacer>0 && coded.Length>bodyEnd)
                coded=coded.Insert(bodyEnd,new string(' ',spacer));
            expected+=spacer;
            int leaves=Math.Max(1,(expected+DeskWorkflow.LettersPerForm-1)/DeskWorkflow.LettersPerForm);
            int index=Mathf.Clamp(deskWork.FormLeaf,0,leaves-1);
            int offset=index*DeskWorkflow.LettersPerForm;
            int rows=index==0?initialRows:0;
            int outAt=Math.Max(0,offset-initialRows*4);
            int outSize=DeskWorkflow.LettersPerForm-rows*4;
            if(leaves>1)
                note=Tr("Лист ","Blatt ","Leaf ")+(index+1)+"/"+leaves+"   "+note;
            int clearOffset=index==0?0:index*40-initialRows;
            cipherCursor=cipherCursor>=offset&&cipherCursor<offset+DeskWorkflow.LettersPerForm?cipherCursor-offset:-1;
            plainCursor=plainCursor>=outAt&&plainCursor<outAt+outSize?plainCursor-outAt:-1;
            int leafWrongRaw = wrongBodyIndex>=outAt&&wrongBodyIndex<outAt+outSize ? wrongBodyIndex-outAt : -1;
            bool leafWrongKey = wrongKeyLamp && index==0;
            cipherSheet.Write(Cut(coded,offset,DeskWorkflow.LettersPerForm),Cut(ink,outAt,outSize),
                clear,date,key,note,rows,expected,offset/4,initialRows>0?(bodyEnd+spacer)/4:-1,wireTime,clearOffset,leafWrongRaw,leafWrongKey,
                notes==null||!notes.HasTable?"":notes.KeyLine,notes==null||!notes.HasTable?"":notes.ProcedureLine,cipherCursor,plainCursor);
        }

        private static IEnumerable<char> PaperLetters()
        {
            // Preserve the order of rapid keystrokes in the same frame. Fall back to
            // physical A-Z keys on a non-Latin layout. A key combination is not writing.
            if (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) yield break;
            bool found = false;
            foreach (char ch in Input.inputString)
            {
                char upper = char.ToUpperInvariant(ch);
                if (upper < 'A' || upper > 'Z') continue;
                found = true;
                yield return upper;
            }
            if (found) yield break;
            for(int i=0;i<26;i++)
                if(Input.GetKeyDown((KeyCode)((int)KeyCode.A+i)))yield return (char)('A'+i);
        }

        private void JumpToFailedLeaf()
        {
            if (deskMessage == null || !deskMessage.Failed || !deskWork.MachineWork || !deskMessage.WrongLampOnSheet) return;
            if (!deskMessage.IndicatorReady)
            {
                deskWork.FormLeaf = 0;
                return;
            }
            if (deskMessage.Count > 0)
            {
                int offset = deskMessage.Indicator != null ? DeskWorkflow.IndicatorLetters : 0;
                deskWork.FormLeaf = (deskMessage.Count - 1 + offset) / DeskWorkflow.LettersPerForm;
            }
        }

        private void EditCipherSheet(Camera camera)
        {
            if (deskMessage == null || deskMessage.Filed) return;
            char pick = '\0';
            int cell = -1;
            Vector3 pen = DeskPointerPosition;
            if (camera != null && camera.pixelRect.Contains(pen) && BlockingGraphic(pen) == null)
            {
                Ray ray = camera.ScreenPointToRay(pen);
                char offered = cipherSheet.PointCard(ray);
                if (Input.GetMouseButtonDown(0))
                {
                    pick = offered;
                    cell = cipherSheet.PointCipherCell(ray);
                }
            }
            if (!deskWork.TransferDone)
            {
                if (PenOnCopy) EditReception(true, pick, cell);
                return;
            }
            if (deskMessage.Failed)
            {
                bool clickErase = false;
                if (deskMessage.WrongLampOnSheet && camera != null)
                {
                    Vector3 screen = DeskPointerPosition;
                    if (camera.pixelRect.Contains(screen) && BlockingGraphic(screen) == null &&
                        cipherSheet.HitWrongLetter(camera.ScreenPointToRay(screen), 1.5f))
                    {
                        SetPointerHint(Tr("Неверная буква · ЛКМ — стереть",
                            "Falscher Buchstabe · LMT — streichen",
                            "Wrong letter · LMB — erase"), screen);
                        if (Input.GetMouseButtonDown(0)) clickErase = true;
                    }
                }
                bool keyErase = Input.GetKeyDown(KeyCode.Backspace);
                if (clickErase || keyErase)
                {
                    if (deskWork.EraseWrongLamp(Positions, out bool resumed))
                    {
                        FunkraumAudio.PlayPencil(machine);
                        if (resumed) FunkraumAudio.PlayConfirm(machine);
                    }
                    else
                    {
                        FunkraumAudio.PlayReject(machine);
                    }
                }
                return;
            }
            bool tried = false, wrote = false;
            if (Input.GetKeyDown(KeyCode.Backspace) || pick == '\b') { tried = true; wrote |= deskWork.Backspace(); }
            foreach (char letter in PaperLetters()) { tried = true; wrote |= deskWork.Type(letter); }
            if (pick >= 'A' && pick <= 'Z') { tried = true; wrote |= deskWork.Type(pick); }
            if (wrote) FunkraumAudio.PlayPencil(machine);
            else if (tried) FunkraumAudio.PlayReject(machine);
            if (pick == '\r' && !deskWork.CheckHandwriting()) FunkraumAudio.PlayReject(machine);
        }

        private static string Groups(string text)
        {
            var s = new System.Text.StringBuilder();
            for (int i = 0; i < text.Length; i++)
            {
                if (i != 0 && i % 4 == 0) s.Append(' ');
                s.Append(text[i]);
            }
            return s.ToString();
        }

        private readonly DeskSetup setup = new DeskSetup();
    }
}
