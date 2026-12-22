using System;
using System.Globalization;
using System.Text;
using UnityEngine;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        private CipherPortfolio3D portfolio;
        private bool portfolioFailed;
        // Keep reports, subtitles and notification counts updating while the table covers them.
        private struct TableOverlay
        {
            internal CanvasGroup Group;
            private float alpha;
            private bool blocksRaycasts, added;

            internal void Hide<T>() where T : Component
            {
                if (Group == null)
                {
                    var owner = FindObjectOfType<T>(true);
                    if (owner == null) return;
                    Group = owner.GetComponent<CanvasGroup>();
                    added = Group == null;
                    if (added) Group = owner.gameObject.AddComponent<CanvasGroup>();
                    if (Group == null) return;
                    alpha = Group.alpha;
                    blocksRaycasts = Group.blocksRaycasts;
                }
                if (Group.alpha != 0f) Group.alpha = 0f;
                if (Group.blocksRaycasts) Group.blocksRaycasts = false;
            }

            internal void Restore()
            {
                if (Group == null) return;
                Group.alpha = alpha;
                Group.blocksRaycasts = blocksRaycasts;
                if (added) Destroy(Group);
                Group = null;
            }
        }

        private TableOverlay tableLog, tableSpeech, tableIcons;
        private float nextOverlayLookup;

        private bool ShouldHideGameOverlays() => SeatedAtEnigma();

        private void UpdateTableOverlays()
        {
            if (!ShouldHideGameOverlays())
            {
                RestoreTableOverlays();
                return;
            }
            bool lookup = Time.unscaledTime >= nextOverlayLookup;
            if (lookup) nextOverlayLookup = Time.unscaledTime + 1f;
            if (lookup || tableLog.Group != null) tableLog.Hide<UBOAT.Game.UI.ReportLogUI>();
            if (lookup || tableSpeech.Group != null) tableSpeech.Hide<UBOAT.Game.UI.SubtitlesUI>();
            if (lookup || tableIcons.Group != null) tableIcons.Hide<UBOAT.Game.UI.Notifications.NotificationsList>();
        }

        private void RestoreTableOverlays()
        {
            nextOverlayLookup = 0f;
            tableLog.Restore();
            tableSpeech.Restore();
            tableIcons.Restore();
        }

        private int volume, pairLeaf, manualLeaf, regulationsLeaf;
        private struct DeskSlotState
        {
            internal KeyEnvelope Sheet;
            internal int Volume, PairLeaf, ManualLeaf, RegulationsLeaf, RegisterSection, RegisterLetter, RegisterLeaf;
        }
        private readonly DeskSlotState[] slotStates = { new DeskSlotState { Volume = -1 }, new DeskSlotState { Volume = -1 } };


        private int registerSection, registerLetter, registerLeaf;

        private bool TurnRegister(int hit)
        {
            if(hit==98||hit==99)
            {
                if(registerSection!=2 && registerSection!=4)return false;
                return TurnLeaf(ref registerLeaf,hit==98?-1:1,0,registerSection==2?104:3);
            }
            if(hit==96)registerSection=0;
            else if(hit==97)registerSection=3;
            else if(hit>=100&&hit<=104){registerSection=hit-99; if(registerSection>=4)registerSection++;}
            else if(hit>=110&&hit<=135){registerLetter=hit-110;registerSection=4;}
            else return false;
            registerLeaf=0;
            return true;
        }

        // This German printed column uses the reflector designation, not the localized UI label.
        private static string PrintedReflector(EnigmaKey key)
        { return key.IsFourRotor ? key.ThinReflector : key.Reflector; }

        private void ReadMonthlyKeys(EnigmaKey selectedKey,string selectedGround)
        {
            string[] rows=null;
            if(keySheet.Section!=KeyEnvelope.Cover)
            {
                int top=keySheet.TopDay;
                rows=new string[top-keySheet.BottomDay+1];
                for(int n=0;n<rows.Length;n++)
                {
                    int d=top-n;
                    EnigmaKey k;string g;
                    if(d==keySheet.Date.Day){k=selectedKey;g=selectedGround;}
                    else if(deskMessage!=null&&!deskMessage.Filed&&keySheet.Net==deskMessage.Net && deskMessage.KeyDay==new DateTime(keySheet.Date.Year,keySheet.Date.Month,d))
                    {k=deskMessage.Key;g=deskMessage.Indicator!=null?deskMessage.Indicator.Ground:DailyKey.ForDate(keySheet.Date.Year,keySheet.Date.Month,d).WindowPositions;}
                    else {var daily=DailyKey.ForSheet(keySheet.Net,new DateTime(keySheet.Date.Year,keySheet.Date.Month,d),machine.IsFourRotor);k=daily.ToEnigmaKey();g=daily.WindowPositions;}
                    var plugs=new StringBuilder();
                    foreach(string pair in (k.Plugboard??"").Split(new[]{' '},StringSplitOptions.RemoveEmptyEntries))
                        if(pair.Length==2&&pair[0]>='A'&&pair[0]<='Z'&&pair[1]>='A'&&pair[1]<='Z')
                        { if(plugs.Length>0)plugs.Append(' ');plugs.AppendFormat(CultureInfo.InvariantCulture,"{0:00}/{1:00}",pair[0]-'A'+1,pair[1]-'A'+1); }
                    string line=keySheet.Section==KeyEnvelope.Inner?PrintedReflector(k)+"  "+k.WalzenlageText()+" / "+k.RingSettings:plugs+"|"+g;
                    rows[n]=d.ToString("00",CultureInfo.InvariantCulture)+(d==keySheet.Date.Day?"*":" ")+"|"+line;
                }
            }
            portfolio.ReadRegister(keySheet.Section,0,keySheet.Half,rows,keySheet,null);
        }

        private void DestroyPortfolio()
        {
            if(portfolio!=null)Destroy(portfolio.gameObject);
            portfolio=null;portfolioFailed=false;
            for(int s=0;s<slotStates.Length;s++)slotStates[s]=new DeskSlotState{Volume=-1};
        }

        private void EnsurePortfolio()
        {
            if(portfolio!=null||portfolioFailed)return;
            try
            {
                portfolio=CipherPortfolio3D.Create(room,portfolioRest,slot1Rest,slot2Rest,caseWorkRotation,machine.gameObject.layer,dwsShader,paperTint);
                portfolio.SelectKennwort(keySheet.Date);
            }
            catch(Exception ex)
            {
                portfolioFailed=true;
                Debug.LogWarning("[EnigmaMod] Desk portfolios unavailable: "+ex);
            }
        }

        private bool PointPortfolio(Camera camera,Vector3 screen,bool click)
        {
            if(portfolio==null || patch.IsHoldingPlug || radioNav.ReadingBook)return false;
            int hit=portfolio.Point(camera.ScreenPointToRay(screen),camera,false);
            if(hit<0)return false;
            if(hit>=200)
            {
                int slot=hit-200;
                int sv=portfolio.SlotVolume(slot);
                if(sv<0||sv>=CipherPortfolio3D.Titles.Length)return false;
                portfolio.SetDeskHover(hit);
                SetPointerHint(CipherPortfolio3D.Titles[sv]+Localization.Tr(" (на столе) · ЛКМ — взять"," (auf Tisch) · LMT — nehmen"," (on desk) · LMB — pick up"),screen);
                if(click)PickUpFromSlot(slot);
                return true;
            }
            portfolio.SetDeskHover(hit);
            SetPointerHint(CipherPortfolio3D.Titles[hit]+" · "+Localization.Tr("ЛКМ — открыть","LMT — öffnen","LMB — open"),screen);
            if(click)OpenPortfolio(hit);
            return true;
        }

        private void PlaceCurrentInSlot(int slot)
        {
            if(portfolio==null||slot<0||slot>1)return;
            // Ensure texture reflects the latest active page before snapshotting it onto the desk.
            ReadBookPage();
            if(!portfolio.PlaceActiveInSlot(slot))return;
            // If this book was previously in the other slot, clear its saved state too.
            for(int s=0;s<2;s++)
                if(s!=slot&&slotStates[s].Volume==volume)
                    slotStates[s].Volume=-1;
            slotStates[slot]=new DeskSlotState
            {
                Volume=volume, PairLeaf=pairLeaf, ManualLeaf=manualLeaf, RegulationsLeaf=regulationsLeaf,
                RegisterSection=registerSection, RegisterLetter=registerLetter, RegisterLeaf=registerLeaf,
                Sheet=keySheet
            };
            keyBookOpen=false;
            FunkraumAudio.PlayPaper(machine);
        }

        private void PickUpFromSlot(int slot)
        {
            if(portfolio==null||slot<0||slot>1||patch.IsHoldingPlug)return;
            var st=slotStates[slot];
            if(st.Volume<0)return;
            portfolio.ClearSlot(slot);
            slotStates[slot].Volume=-1;
            volume=st.Volume;
            if(volume==0)
            {
                // Recover a bookmarked page without reviving an old confirmation.
                bool confirmed=keySheet.Confirmed && keySheet.Date==st.Sheet.Date && keySheet.Net==st.Sheet.Net;
                keySheet=st.Sheet;
                keySheet.Confirmed=confirmed;
            }
            else if(volume==1)pairLeaf=st.PairLeaf;
            else if(volume==2)
            {
                registerSection=st.RegisterSection;
                registerLetter=st.RegisterLetter;
                registerLeaf=st.RegisterLeaf;
            }
            else if(volume==3)manualLeaf=st.ManualLeaf;
            else if(volume==4)regulationsLeaf=st.RegulationsLeaf;
            keyBookOpen=true;showSession=showReception=false;
            FunkraumAudio.PlayPaper(machine);
            ReadBookPage();
        }

        private void OpenPortfolio(int item)
        {
            if(patch.IsHoldingPlug)return;
            if(portfolio==null)
            {
                hint=Tr("Не удалось открыть документы на столе.","Unterlagen nicht verfügbar.","Desk documents unavailable.");
                FunkraumAudio.PlayReject(machine);
                return;
            }
            int existingSlot=portfolio.FindVolumeInSlot(item);
            if(existingSlot>=0){PickUpFromSlot(existingSlot);return;}
            if(item==2){registerSection=0;registerLeaf=0;}
            if(item==0)keySheet.ShowCover();
            if(item==3){if(portfolio==null||!portfolio.HasManual)return;manualLeaf=0;}
            if(item==4){if(portfolio==null||!portfolio.HasRegulations)return;regulationsLeaf=1;}
            if(item==1)pairLeaf=0;
            volume=item; keyBookOpen=true;showSession=showReception=false;
            FunkraumAudio.PlayPaper(machine);
            ReadBookPage();
        }

        // The open table is the one this message was enciphered with.
        private bool TafelFitsMessage => deskMessage != null && !deskMessage.Filed && deskWork.TransferDone &&
            deskMessage.Notes.HasTable && (deskMessage.Net != Network.Legacy ||
                keySheet.Net == Network.Legacy && keySheet.Date == deskMessage.KeyDay);

        private void TickPair(int cell)
        {
            string pair = new string(new[] { (char)('A' + cell / 26), (char)('A' + cell % 26) });
            BookFeedback(TafelFitsMessage && deskMessage.Notes.MarkCell(pair)
                ? KeyEnvelope.Action.Mark : KeyEnvelope.Action.Reject);
        }

        private void PopulatePortfolio(EnigmaKey page,string ground)
        {
            if(portfolio==null)return;
            var job=deskMessage;
            bool networkCard=job!=null && !job.Filed && job.Net!=Network.Legacy;
            DateTime cardDay=networkCard ? job.ReceivedAt.Date : keySheet.Date;
            portfolio.SelectKennwort(cardDay);
            var day=cardDay.ToString("dd.MM.yyyy",CultureInfo.InvariantCulture);
            if(volume==0)
            {
                ReadMonthlyKeys(page,ground);
            }
            else if(volume==1)
            {
                // Two visual sides of the same campaign table. No archival pairs are substituted.
                string instructions = null;
                bool ownTable = TafelFitsMessage;
                if (!guideHidden && ownTable && !job.IndicatorReady)
                {
                    // Until the key sheet is chosen all four pairs matter: they name the network.
                    int count = job.Notes.Named && !keySheet.Confirmed ? 4 : job.PairCount;
                    int next = job.Notes.Next(count);
                    instructions = next < 0 ? PairGuide.TableDone(job.Indicator.Header, job.Notes) :
                        PairGuide.OnTable(job.Indicator.Header, count, next, pairLeaf);
                }
                if(networkCard)
                {
                    day+="  DGZ  /  "+NavalSchedule.CardLetter(cardDay);
                    if(job.Net==Network.South) instructions=Tr("Süd: без таблицы","Süd: ohne Tafel","Süd: no table");
                }
                portfolio.ReadTafel(networkCard?NavalIndicator.DisplayCard(cardDay):NavalIndicator.BuildDisplayTable(page,ground),pairLeaf,day,instructions,networkCard?NavalSchedule.CardLetter(cardDay):'C',ownTable?job.Notes.Ticked:"");
            }
            else if(volume==3)portfolio.ReadManual(manualLeaf);
            else if(volume==4)portfolio.ReadRegulations(regulationsLeaf);
            else
            {
                // The lookup itself is the action: opening the right page notes the result on the form.
                var notes=job!=null && !job.Filed ? job.Notes : null;
                if(notes!=null && (registerSection==4 ? notes.ReadGroups(registerLetter,registerLeaf) :
                    registerSection==5 && notes.ReadAllocations())) FunkraumAudio.PlayPencil(machine);
                portfolio.ReadRegister(registerSection,registerLetter,registerLeaf,null,default(KeyEnvelope),notes);
            }
        }
    }
}
