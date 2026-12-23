using UnityEngine;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        // A press remains a normal click until the pointer leaves the click tolerance.
        // Only the physical wheel moves. The machine and the draft change on a valid drop.
        private Transform draggedWheel;
        private string wheelPress;
        private Vector2 pressPoint;
        private bool draggingWheel;
        private Vector3 wheelStart;
        private Quaternion wheelTurn;
        private float dragRingAngle;
        private string dragHoverTarget;
        private string lastHoveredControl;
        private readonly int[] boxHighlightStates = new int[7];
        private readonly int[] spindleHighlightStates = new int[5];

        private int BoxSlotAt(string name)
        {
            if (name == null || !BoxOpen || boxLidCurrent < 1f) return -1;
            for (int i = 0; i < spareSlots.Length; i++)
                if (spares[i] != null && spareSlots[i].name == name) return i;
            return -1;
        }

        private bool CanMoveWheels => machine != null && machine.SpindleReady && machine.LidAccessible &&
            CaseReady && rotorRestCached && seatingSlot < 0 && !DeckUnlocked && !patch.IsHoldingPlug &&
            cipher != null && !keyBookOpen && !radioNav.ReadingBook && (cipherSheet == null || !cipherSheet.Held);

        // The ray can hit UKW_Reflector_Slot, the parent of the visible UKW mesh.
        private bool IsThinReflector(string target) => machine.IsFourRotor && machine.ukwReflectorMesh != null &&
            target != null && target.StartsWith("UKW_", System.StringComparison.Ordinal);

        private bool BeginWheelPress(string target, Vector2 point)
        {
            if (!CanMoveWheels || chosenSpare >= 0 || selectedRotor >= 0) return false;
            int box = BoxSlotAt(target), seat = RotorSlotAt(target);
            if (seat >= 0) draggedWheel = machine.rotors[seat];
            else if (box >= 0) draggedWheel = spares[box].transform;
            else if (IsThinReflector(target))
                draggedWheel = machine.ukwReflectorMesh;
            else return false;
            wheelPress = target;
            pressPoint = point;
            return true;
        }

        private void CancelWheelPress()
        {
            if (draggingWheel && draggedWheel != null)
            {
                draggedWheel.localPosition = wheelStart;
                draggedWheel.localRotation = wheelTurn;
            }
            draggingWheel = false;
            draggedWheel = null;
            wheelPress = null;
            dragHoverTarget = null;
        }

        private bool TryGetDraggedRing(out int ring, out string wheelName)
        {
            int box = BoxSlotAt(wheelPress);
            if (box >= 0 && box < 6 && spares[box] != null)
            {
                var rt = SpareRotorType(box);
                ring = spareRings[(int)rt];
                wheelName = Localization.Tr("Ротор ", "Walze ", "Rotor ") + rt;
                return true;
            }
            int seat = RotorSlotAt(wheelPress);
            if (seat >= 0)
            {
                ring = machine.ringSettings[seat];
                wheelName = Localization.Tr("Ротор ", "Walze ", "Rotor ") + machine.installedRotorTypes[seat];
                return true;
            }
            ring = 0;
            wheelName = null;
            return false;
        }

        private bool TurnDraggedRing(bool reverse)
        {
            int delta = reverse ? 25 : 1;
            int box = BoxSlotAt(wheelPress);
            if (box >= 0 && box < 6 && spares[box] != null)
            {
                int wheel = (int)SpareRotorType(box);
                spareRings[wheel] = (spareRings[wheel] + delta) % 26;
                FunkraumAudio.PlayRingClick(machine);
                return true;
            }
            int seat = RotorSlotAt(wheelPress);
            if (seat >= 0)
            {
                InvalidateMachineWork();
                machine.ringSettings[seat] = (machine.ringSettings[seat] + delta) % 26;
                ReadMachineSettings();
                FunkraumAudio.PlayRingClick(machine);
                return true;
            }
            return false;
        }

        private void UpdateSlotHighlights()
        {
            for (int i = 0; i < boxHighlightStates.Length; i++) boxHighlightStates[i] = 0;
            for (int i = 0; i < spindleHighlightStates.Length; i++) spindleHighlightStates[i] = 0;
            if (machine.SpindleReady)
            {
                string source = null, hovered = null;
                if (draggingWheel)
                {
                    source = wheelPress;
                    hovered = dragHoverTarget;
                }
                else if (chosenSpare >= 0 && WheelInHand)
                {
                    source = spareSlots[chosenSpare].name;
                    hovered = lastHoveredControl;
                }
                else if (selectedRotor >= 0 && selectedRotor < machine.rotors.Length)
                {
                    source = machine.rotors[selectedRotor].name;
                    hovered = lastHoveredControl;
                }
                if (source != null)
                {
                    if (draggingWheel)
                        for (int i = 0; i < spareSlots.Length; i++)
                            if (spareSlots[i] != null && spares[i] != null && CompatibleDrop(source, spareSlots[i].name))
                                boxHighlightStates[i] = spareSlots[i].name == hovered ? 2 : 1;
                    for (int i = 0; i < machine.rotors.Length && i < 4; i++)
                    {
                        if (machine.rotors[i] == null) continue;
                        string name = machine.rotors[i].name;
                        if (CompatibleDrop(source, name))
                            spindleHighlightStates[i] = name == hovered ? 2 : 1;
                    }
                    if (machine.IsFourRotor && machine.ukwReflectorMesh != null && CompatibleDrop(source, "UKW_Reflector_Slot"))
                    {
                        bool isHover = hovered != null && hovered.StartsWith("UKW_", System.StringComparison.Ordinal);
                        spindleHighlightStates[4] = isHover ? 2 : 1;
                    }
                }
            }
            markings.SetWheelSlotHighlights(serviceBox, spareSlots, rotorRestLocalPos, reflectorRest, boxHighlightStates, spindleHighlightStates);
        }

        private void FollowWheel(Camera camera)
        {
            if (!draggingWheel || camera == null || draggedWheel == null) return;
            // Leave the actual drop point visible just below the lifted rim.
            Vector3 p = DeskPointerPosition;
            p.z = Mathf.Max(camera.nearClipPlane + .065f, .34f);
            Vector3 hand = camera.ScreenToWorldPoint(p) + camera.transform.up * .049f;
            Quaternion facing = camera.transform.rotation * Quaternion.Euler(0f,-21f,0f) *
                Quaternion.LookRotation(Vector3.down, Vector3.back);
            if (TryGetDraggedRing(out int curRing, out _))
            {
                dragRingAngle = Mathf.MoveTowardsAngle(dragRingAngle,
                    UBOAT.Mods.EnigmaM4.EnigmaM4Controller.WheelAngle(curRing - 3), Time.unscaledDeltaTime * 220f);
                facing *= Quaternion.Euler(dragRingAngle, 0f, 0f);
            }
            draggedWheel.SetPositionAndRotation(hand, facing);
        }

        private bool CompatibleDrop(string first, string second)
        {
            if (first == second || second == null) return false;
            int a = RotorSlotAt(first), b = RotorSlotAt(second);
            if (a >= 0 && b >= 0) return a < 3 && b < 3;
            int box = BoxSlotAt(first);
            if (box < 0) { box = BoxSlotAt(second); second = first; b = a; }
            if (box < 0) return false;
            if (box == 6) return IsThinReflector(second);
            return b >= 0 && (box == 5) == (b == 3);
        }

        private bool DropWheel(string first, string second, Vector3 hand, Quaternion turn)
        {
            if (!CanMoveWheels || !CompatibleDrop(first, second)) return false;
            int a = RotorSlotAt(first), b = RotorSlotAt(second);
            if (a >= 0 && b >= 0)
            {
                if (!machine.TrySwapInstalledRotors(a,b)) return false;
                machine.rotors[a].position = machine.rotors[b].position;
                machine.rotors[b].SetPositionAndRotation(hand,turn);
                seatingSlot = b;
                FunkraumAudio.PlayRotorSwap(machine);
                FinishExchange();
                return true;
            }
            int spare = BoxSlotAt(first);
            bool fromBox = spare >= 0;
            if (!fromBox) spare = BoxSlotAt(second);
            if (spare == 6) return ExchangeReflector();
            int slot = fromBox ? b : a;
            return ExchangeSpare(slot,spare,fromBox,hand,turn);
        }

        private bool ExchangeSpare(int slot, int spare, bool fromBox, Vector3 hand, Quaternion turn)
        {
            if ((spare == 5) != (slot == 3)) return false;
            Transform seat = machine.rotors[slot], loose = spares[spare].transform;
            Vector3 seatPoint = seat.position;
            Quaternion seatTurn = seat.rotation;
            chosenSpare = spare;
            if (!ReplaceWheel(slot,HeldType)) { CancelSelection(); return false; }
            seat.SetPositionAndRotation(fromBox ? hand : loose.position, fromBox ? turn : loose.rotation);
            seatingSlot = slot;
            FunkraumAudio.PlayRotorSwap(machine);
            FinishExchange();
            spares[spare].transform.SetPositionAndRotation(fromBox ? seatPoint : hand, fromBox ? seatTurn : turn);
            return true;
        }

        private void ContinueWheelPress(Camera camera, Vector2 point, bool held, bool released)
        {
            if (!CanMoveWheels || draggedWheel == null || (!held && !released))
            {
                CancelWheelPress();
                return;
            }
            if (!draggingWheel && (point - pressPoint).magnitude >= Mathf.Max(5f,Screen.height * .006f))
            {
                wheelStart = draggedWheel.localPosition;
                wheelTurn = draggedWheel.localRotation;
                draggingWheel = true;
                dragRingAngle = TryGetDraggedRing(out int r0, out _)
                    ? UBOAT.Mods.EnigmaM4.EnigmaM4Controller.WheelAngle(r0 - 3) : 0f;
                FunkraumAudio.PlaySwitch(machine);
            }
            string target = ControlAt(camera.ScreenPointToRay(point));
            if (released)
            {
                string first = wheelPress;
                bool moved = draggingWheel;
                Vector3 hand = draggedWheel.position;
                Quaternion turn = draggedWheel.rotation;
                CancelWheelPress();
                if (!moved)
                {
                    if (first == target) Operate(first, false);
                }
                else if (!DropWheel(first,target,hand,turn)) FunkraumAudio.PlaySwitch(machine);
                return;
            }
            if (!draggingWheel) return;
            dragHoverTarget = target;
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f)
                TurnDraggedRing(wheel < 0f);
            bool compat = CompatibleDrop(wheelPress, target);
            if (TryGetDraggedRing(out int curRing, out string wName))
            {
                string prefix = wName + Localization.Tr(" · Кольцо ", " · Ring ", " · Ring ") + (char)('A' + curRing);
                hint = compat
                    ? prefix + Localization.Tr(" · Отпустите ЛКМ для обмена (колесо — кольцо).",
                        " · LMT zum Tauschen loslassen (Rad — Ring).",
                        " · Release LMB to swap (wheel — ring).")
                    : prefix + Localization.Tr(" · Перенесите на подсвеченное место. Колесо — кольцо, ПКМ — вернуть.",
                        " · Auf markierten Platz ziehen. Rad — Ring, RMT — zurück.",
                        " · Drag onto a highlighted slot. Wheel — ring, RMB — return.");
            }
            else
            {
                hint = compat
                    ? Localization.Tr("Отпустите ЛКМ для обмена.", "LMT zum Tauschen loslassen.", "Release LMB to swap.")
                    : Localization.Tr("Перенесите на подходящее колесо. ПКМ — вернуть.",
                        "Auf eine passende Walze ziehen. RMT zum Zurücklegen.",
                        "Drag onto a matching wheel. RMB to return.");
            }
            SetPointerHint(hint,point);
        }
    }
}
