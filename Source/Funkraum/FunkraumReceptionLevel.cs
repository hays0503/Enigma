using UnityEngine;

namespace EnigmaMod.UI
{
    // Three ways to copy the Morse at the radio desk. The crew operator (default) copies the signal for
    // the player, who still tunes the receiver and then works the Enigma; the other two leave the Morse
    // to the player, with or without help.
    internal sealed partial class FunkraumEnigma
    {
        // One group of four letters per beat: quick enough not to stall the player, slow enough to watch.
        private const float CrewGroupSeconds = .35f;
        private float crewNextGroup;

        private static global::EnigmaMod.ReceptionLevel Level
        {
            get
            {
                int value = EnigmaConfig.Current.ReceptionLevel;
                return value < 0 || value > 2 ? global::EnigmaMod.ReceptionLevel.Crew : (global::EnigmaMod.ReceptionLevel)value;
            }
        }

        private static bool CrewCopies => Level == global::EnigmaMod.ReceptionLevel.Crew;
        private static bool AssistedCopy => Level == global::EnigmaMod.ReceptionLevel.Assisted;

        private static string LevelName(global::EnigmaMod.ReceptionLevel level)
        {
            switch (level)
            {
                case global::EnigmaMod.ReceptionLevel.Assisted: return Tr("с подсказкой", "mit Hilfe", "assisted");
                case global::EnigmaMod.ReceptionLevel.Operator: return Tr("на слух", "nach Gehör", "by ear");
                default: return Tr("радист экипажа", "Funker der Besatzung", "crew operator");
            }
        }

        private void CycleReceptionLevel()
        {
            EnigmaConfig.Current.ReceptionLevel = ((int)Level + 1) % 3;
            EnigmaConfig.Save();
            receptionNote = null;
            ResetMorseKey();
            if (machine != null) FunkraumAudio.PlayConfirm(machine);
            global::EnigmaMod.Patches.PatchHelper.ShowNotification(
                Tr("Приём Морзе: ", "Morse-Empfang: ", "Morse reception: ") + LevelName(Level));
        }

        // Crew level: the operator writes each letter as soon as it has been heard, while the signal
        // plays. When the take is complete he reads the marks back into letters and hands the copy
        // to the cipher form. Groups missing from the live feed (an older RadioNavigation, a draft
        // restored mid-take) are written one per beat after the take.
        private void StepCrewReception()
        {
            if (!CrewCopies || reception == null || reception.Done || deskMessage == null) return;
            if (!reception.Heard)
            {
                int heard = radioNav.Writing ? radioNav.HeardLetters() : -1;
                if (heard > 0 && reception.CrewHear(heard))
                {
                    if (machine != null && reception.Column == 0) FunkraumAudio.PlayPencil(machine);
                    PreviewCrewCopy();
                }
                return;
            }
            if (Time.unscaledTime < crewNextGroup) return;
            if (reception.CrewWriteGroup())
            {
                crewNextGroup = Time.unscaledTime + CrewGroupSeconds;
                if (machine != null) FunkraumAudio.PlayPencil(machine);
                PreviewCrewCopy();
                return;
            }
            if (!reception.Heard) return;
            if (!reception.Translating)
            {
                if (!reception.Submit()) return;
                padCopySkipped = !ResolveRadioPad() || !radioNav.FileMarks(deskMessage.RecordedMorse, DeskDate(deskMessage));
            }
            if (!reception.CrewTranslate()) return;
            deskWork.UpdateTransfer(reception.WrittenLetters(), true);
            deskWork.FormLeaf = 0;
            showReception = false;
            receptionNote = null;
            StopReplay();
            if (machine != null) FunkraumAudio.PlayPaper(machine);
        }

        private void PreviewCrewCopy()
        {
            if (!ResolveRadioPad() || radioNav.RecordingOther) return;
            radioNav.Preview(DeskDate(deskMessage), reception);
            padPreviewShown = true;
        }
    }
}
