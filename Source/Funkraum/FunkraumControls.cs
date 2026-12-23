using System;
using System.Collections.Generic;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;
using Object = UnityEngine.Object;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        // Store ring settings with the individual wheels while they are in the box.
        private readonly int[] spareRings = new int[10];
        private readonly Transform[] spareSlots = new Transform[7];
        private readonly GameObject[] spares = new GameObject[7];
        private readonly Vector3[] rotorRestLocalPos = new Vector3[4];
        private bool rotorRestCached;
        private Vector3 reflectorRest;
        private Transform boxLid, serviceBox, dayCard;
        private float boxLidTarget, boxLidCurrent, boxOpenAngle;
        private LineRenderer powerLead;
        private int chosenSpare = -1;
        private bool leftFree => machine.LeftUnlocked;
        private bool rightFree => machine.RightUnlocked;
        private bool DeckUnlocked => !machine.DeckLocked;
        private Transform cordAttach;
        // The picked wheel is held before the eyes at full size; its place in the box stays free.
        private const string HeldWheel = "Held_Rotor";
        private static Vector3 handOffset = new Vector3(-.085f, -.045f, .23f);
        private static Vector3 handTilt = new Vector3(0f, -24f, 0f);
        private readonly Vector3[] spareRestPos = new Vector3[7];
        private readonly Quaternion[] spareRestRot = new Quaternion[7];
        private float heldAngle;
        private int seatingSlot = -1;
        private bool BoxOpen => boxLid != null && boxLidTarget >= 0.5f;
        private bool BoardOpen => interaction != null && interaction.DoorOpen;

        private void StepDeskControlAnimations()
        {
            float dt = Time.unscaledDeltaTime;
            if (machine != null && powerLead != null && cordAttach != null)
            {
                powerLead.enabled = machine.external4VPlug.activeSelf;
                if (powerLead.enabled)
                    powerLead.SetPosition(0, powerLead.transform.InverseTransformPoint(cordAttach.position));
            }
            if (boxLid != null && !Mathf.Approximately(boxLidCurrent, boxLidTarget))
            {
                boxLidCurrent = Mathf.MoveTowards(boxLidCurrent, boxLidTarget, dt / 0.24f);
                float s = boxLidCurrent * boxLidCurrent * (3f - 2f * boxLidCurrent);
                boxLid.localRotation = Quaternion.Euler(-boxOpenAngle * s, 0f, 0f);
            }
            StepSpares(dt);
            if (machine != null && machine.rotors != null)
            {
                if (!rotorRestCached)
                {
                    for (int i = 0; i < machine.rotors.Length && i < rotorRestLocalPos.Length; i++)
                        if (machine.rotors[i] != null) rotorRestLocalPos[i] = machine.rotors[i].localPosition;
                    if (machine.ukwReflectorMesh != null) reflectorRest = machine.ukwReflectorMesh.localPosition;
                    rotorRestCached = true;
                }
                if (machine.IsFourRotor && machine.ukwReflectorMesh != null)
                    SettleWheel(machine.ukwReflectorMesh, reflectorRest, dt);
                for (int i = 0; i < machine.rotors.Length && i < rotorRestLocalPos.Length; i++)
                {
                    if (machine.rotors[i] == null) continue;
                    Vector3 targetPos = rotorRestLocalPos[i] + ((machine.IsSpindleRaised && selectedRotor == i) ? Vector3.up * 0.010f : Vector3.zero);
                    SettleWheel(machine.rotors[i], targetPos, dt);
                }
                if (seatingSlot >= 0)
                {
                    Transform wheel = machine.rotors[seatingSlot];
                    Quaternion seated = machine.WheelRotation(seatingSlot);
                    wheel.localRotation = Quaternion.Slerp(wheel.localRotation, seated, Ease(dt));
                    if (Quaternion.Angle(wheel.localRotation, seated) < .5f)
                    {
                        wheel.localRotation = seated;
                        seatingSlot = -1;
                    }
                }
            }
            if (markings != null && rotorRestCached && serviceBox != null) UpdateSlotHighlights();
        }

        private static float Ease(float dt) => 1f - Mathf.Exp(-dt * 13f);

        // Papers in hand leave no hand for a wheel: it waits in the box and comes back afterwards.
        private bool WheelInHand => chosenSpare >= 0 && BoxOpen && !keyBookOpen && !radioNav.ReadingBook &&
            (cipherSheet == null || !cipherSheet.Held);

        private void StepSpares(float dt)
        {
            Camera camera = WheelInHand ? OperatingCamera() : null;
            for (int i = 0; i < spares.Length; i++)
            {
                if (spares[i] == null) continue;
                Transform wheel = spares[i].transform;
                if (camera != null && i == chosenSpare)
                {
                    // Axis across the view, the ring letter towards the eyes, turned aside to show the contacts.
                    heldAngle = Mathf.MoveTowardsAngle(heldAngle, HeldRingAngle, dt * 190f);
                    Transform eye = camera.transform;
                    Vector3 hand = eye.TransformPoint(handOffset);
                    Quaternion facing = Quaternion.LookRotation(hand - eye.position, eye.up) * Quaternion.Euler(handTilt) *
                        Quaternion.LookRotation(Vector3.down, Vector3.back) * Quaternion.Euler(heldAngle, 0f, 0f);
                    wheel.position = Vector3.Lerp(wheel.position, hand, Ease(dt));
                    wheel.rotation = Quaternion.Slerp(wheel.rotation, facing, Ease(dt));
                }
                else if (wheel.localPosition != spareRestPos[i] || wheel.localRotation != spareRestRot[i])
                {
                    SettleWheel(wheel, spareRestPos[i], dt);
                    wheel.localRotation = wheel.localPosition == spareRestPos[i] ? spareRestRot[i]
                        : Quaternion.Slerp(wheel.localRotation, spareRestRot[i], Ease(dt));
                }
            }
        }

        private NavalRotorType SpareRotorType(int slot) => (NavalRotorType)Enum.Parse(typeof(NavalRotorType),
            spares[slot].name.Substring("Rotor_".Length));
        private NavalRotorType HeldType => SpareRotorType(chosenSpare);
        // The machine shows its letter leaning three places towards the operator; in the hand it faces him.
        private float HeldRingAngle => EnigmaM4Controller.WheelAngle(spareRings[(int)HeldType] - 3);

        private bool TurnHeldRing(bool reverse)
        {
            int wheel = (int)HeldType;
            spareRings[wheel] = (spareRings[wheel] + (reverse ? 25 : 1)) % 26;
            FunkraumAudio.PlayRingClick(machine);
            return true;
        }

        private bool PointsAtHeldWheel(Ray ray)
        {
            if (!WheelInHand) return false;
            foreach (var mesh in spares[chosenSpare].GetComponentsInChildren<MeshFilter>())
            {
                Transform t = mesh.transform;
                if (mesh.sharedMesh != null && mesh.sharedMesh.bounds.IntersectRay(
                    new Ray(t.InverseTransformPoint(ray.origin), t.InverseTransformDirection(ray.direction)))) return true;
            }
            return false;
        }

        private static void SettleWheel(Transform wheel, Vector3 target, float dt)
        {
            // Quick across the desk, never slower than a hand sliding the wheel home.
            if (!wheel.localPosition.Equals(target))
                wheel.localPosition = Vector3.MoveTowards(wheel.localPosition, target,
                    Mathf.Max(dt * .12f, Vector3.Distance(wheel.localPosition, target) * Ease(dt)));
        }

        private void BindDeskControls(GameObject model)
        {
            rotorRestCached = false;
            seatingSlot = -1;
            // At 95 degrees the raised lid projects across the form on Type VII/IX desks
            // and clips the stock binders while covering the key slip on Type II.
            string sceneName = model.scene.name;
            boxOpenAngle = sceneName.StartsWith("Type VII", StringComparison.Ordinal) ? 56f
                : sceneName.StartsWith("Type IX", StringComparison.Ordinal) ? 68f
                : sceneName.StartsWith("Type II", StringComparison.Ordinal) ? 80f : 95f;
            boxLidTarget = boxLidCurrent = 0f;
            CancelSelection();
            Array.Clear(spareRings, 0, spareRings.Length);
            Array.Clear(spares, 0, spares.Length);
            if (!patch.TrySetPatchPairs("")) throw new InvalidOperationException("Cannot clear plugboard");
            var plug = machine.power4VSocket.Find("Stecker_4V_Power_Plug");
            machine.external4VPlug = plug.gameObject;
            machine.SetExternal4VPlugged(false);
            BindPowerLead(model, plug.Find("Cord_Attach"));

            // The original 22 mm deep trigger projects onto the row above it from the stool.
            // Keep the plug anchors fixed and put only their hit areas on the metal rims.
            Mesh fittedPlug = patch.singlePlugPrefab.transform.Find("Installed").GetComponent<MeshFilter>().sharedMesh;
            for (char letter = 'A'; letter <= 'Z'; letter++)
            {
                var socket = patch.GetSocket(letter).GetComponent<BoxCollider>();
                socket.center = new Vector3(0f, 0f, -.0019f);
                socket.size = new Vector3(.014f, .016f, .001f);
                // Occupied contacts project well in front of the metal rim.
                var fitted = socket.gameObject.AddComponent<MeshCollider>();
                fitted.enabled = false;
                fitted.convex = true;
                fitted.isTrigger = true;
                fitted.sharedMesh = fittedPlug;
            }
            SetSocketHits("");
            // The handles on the lid disappear with it. Its hinges stay on the case.
            AddHandle("Enigma_Lid_Hinge", model.transform, machine.lidPivot.position,
                new Vector3(.24f, .021f, .024f));
            var cover = machine.rotorCoverPivot;
            AddHandle("Enigma_Cover_Inside", cover, cover.TransformPoint(0f, .005f, .075f),
                new Vector3(.247f, .014f, .105f));

            // The outer handle swings below the default seated camera on all three desks.
            // Keep the visible part of the wooden flap clickable through its whole travel.
            var flap = machine.steckerDoorPivot;
            AddHandle("Enigma_Patch_Door", flap, flap.TransformPoint(0f,.053f,0f),
                new Vector3(.245f,.104f,.012f));

            // Use a handle on the chassis, so that it remains reachable when the panel is lifted off.
            AddHandle("Enigma_Lamp_Deck", model.transform,
                machine.lampDeckPivot.position, new Vector3(.196f,.006f,.058f));
            for (int i = 0; i < machine.lamps.Length; i++)
            {
                var lamp = machine.lamps[i];
                AddHandle("Lamp_" + EnigmaM4Controller.QwertzuOrder[i], lamp.transform, lamp.transform.position,
                    new Vector3(.016f,.012f,.016f));
            }
            // The box has its own hinge. A coarse collider across the entire box would hide the wheels.
            // Place it horizontally against the back wall above the form so its lid opens away from the paper.
            serviceBox = Object.Instantiate(Load("Enigma_M4_Walzenkasten"), model.transform, false).transform;
            serviceBox.localPosition = boxOffset;
            serviceBox.localRotation = Quaternion.Euler(0f, boxYaw, 0f);
            serviceBox.GetComponent<BoxCollider>().enabled = false;
            foreach (Transform part in serviceBox.GetComponentsInChildren<Transform>(true))
                part.gameObject.layer = model.layer;
            boxLid = serviceBox.Find("Walzenkasten_Lid_Pivot");
            AddHandle("Enigma_Spares", boxLid, boxLid.TransformPoint(0f,.022f,.0667f),
                new Vector3(.278f,.042f,.131f));
            var slots = serviceBox.Find("Walzenkasten_Slots_Group");
            for (int i = 0; i < spareSlots.Length; i++)
            {
                string suffix = i == 5 ? "_Greek" : i == 6 ? "_UKW" : "";
                Transform slot = spareSlots[i] = slots.Find("Spare_Slot_0" + (i + 1) + suffix);
                bool activeSlot = i < 5 || machine.IsFourRotor;
                if (slot.childCount != 0)
                {
                    if (activeSlot)
                    {
                        spares[i] = slot.GetChild(0).gameObject;
                        RememberRest(i);
                    }
                    else
                    {
                        for (int j = 0; j < slot.childCount; j++) slot.GetChild(j).gameObject.SetActive(false);
                        spares[i] = null;
                    }
                }
                for (int j = 0; j < slot.childCount; j++)
                    foreach (Collider col in slot.GetChild(j).GetComponentsInChildren<Collider>(true)) col.enabled = false;
                var hit = slot.gameObject.AddComponent<BoxCollider>();
                hit.isTrigger = true;
                hit.size = new Vector3(i < 5 ? .031f : .024f, .094f, .094f);
                hit.enabled = activeSlot;
                if (activeSlot)
                {
                    var card = slot.gameObject.AddComponent<BoxCollider>();
                    card.isTrigger = true;
                    card.center = new Vector3(0,.024f,.0595f);
                    card.size = new Vector3(.026f,.002f,.009f);
                }
            }
            LabelWalzenkasten(machine.IsFourRotor);
            UpdateSpares();
            dayCard = AddHandle("Enigma_Day_Card", model.transform, model.transform.position,
                new Vector3(.119f,.007f,.0595f)).transform;
            controls = model.GetComponentsInChildren<Collider>(true);
        }

        // Replace the Walzenkasten brass nameplate area of the shared atlas with the Fraktur
        // engraving from Tools/build_walzenkasten_plates.py (top-origin atlas pixels below).
        private const string M3PlateFile = "walzenkasten-m3-plate.png";
        private const string M4PlateFile = "walzenkasten-m4-plate.png";
        private const int BoxAtlasSize = 2048, PlateX = 1693, PlateTop = 1544, PlateWidth = 326, PlateHeight = 140;
        // Rows of the plate that carry no engraving in any map; they replace the engraved rows
        // (title and second line, with their bevel) in the normal/occlusion/etc. maps.
        private const int EngravedTop = 1572, EngravedBottom = 1649, BlankTop = 1650, BlankRows = 34;
        private readonly Dictionary<string, Texture2D> boxPlateMaps = new Dictionary<string, Texture2D>();
        private bool? boxPlateFourRotor;

        private void LabelWalzenkasten(bool fourRotor)
        {
            Material source = null;
            foreach (Renderer r in serviceBox.GetComponentsInChildren<Renderer>(true))
                foreach (Material m in r.sharedMaterials)
                    if (m != null && m.mainTexture != null && m.mainTexture.name == "Enigma_M4_Rotors_Albedo") source = m;
            if (source == null || source.mainTexture.width != BoxAtlasSize || source.mainTexture.height != BoxAtlasSize)
            {
                Debug.LogWarning("[EnigmaMod] Walzenkasten atlas not found; plate keeps bundle engraving");
                return;
            }
            var originals = new Dictionary<string, Texture>();
            foreach (string property in source.GetTexturePropertyNames())
            {
                Texture map = source.GetTexture(property);
                if (map != null && map.width == BoxAtlasSize && map.height == BoxAtlasSize) originals[property] = map;
            }
            if (boxPlateMaps.Count == 0 || boxPlateFourRotor != fourRotor)
            {
                foreach (Texture2D t in boxPlateMaps.Values) Object.Destroy(t);
                boxPlateMaps.Clear();
                boxPlateFourRotor = fourRotor;
                var plate = new Texture2D(2, 2, TextureFormat.RGBA32, false, false);
                try
                {
                    string file = ModPaths.ModelsFile(fourRotor ? M4PlateFile : M3PlateFile);
                    if (!plate.LoadImage(System.IO.File.ReadAllBytes(file)) || plate.width != PlateWidth || plate.height != PlateHeight)
                        throw new System.IO.IOException("Unexpected Walzenkasten plate image " + file);
                    foreach (var pair in originals)
                    {
                        bool color = pair.Key == "_MainTex" || pair.Key == "_EmissionMap";
                        Texture2D copy = ReadableCopy(pair.Value, color);
                        if (pair.Key == "_MainTex")
                            copy.SetPixels32(PlateX, BoxAtlasSize - PlateTop - PlateHeight, PlateWidth, PlateHeight, plate.GetPixels32());
                        else
                            for (int y = EngravedTop; y <= EngravedBottom; y++)
                            {
                                int blank = BlankTop + (y - EngravedTop) % BlankRows;
                                copy.SetPixels(PlateX, BoxAtlasSize - 1 - y, PlateWidth, 1,
                                    copy.GetPixels(PlateX, BoxAtlasSize - 1 - blank, PlateWidth, 1));
                            }
                        copy.Apply(true, true);
                        boxPlateMaps.Add(pair.Key, copy);
                    }
                }
                catch (Exception e)
                {
                    foreach (Texture2D t in boxPlateMaps.Values) Object.Destroy(t);
                    boxPlateMaps.Clear();
                    boxPlateFourRotor = null;
                    Debug.LogWarning("[EnigmaMod] Walzenkasten plate unavailable: " + e.Message);
                    return;
                }
                finally
                {
                    Object.Destroy(plate);
                }
            }
            var block = new MaterialPropertyBlock();
            foreach (Renderer r in serviceBox.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || mats[i].mainTexture != source.mainTexture) continue;
                    r.GetPropertyBlock(block, i);
                    foreach (var pair in boxPlateMaps)
                        if (mats[i].HasProperty(pair.Key) && mats[i].GetTexture(pair.Key) == originals[pair.Key])
                            block.SetTexture(pair.Key, pair.Value);
                    r.SetPropertyBlock(block, i);
                }
            }
        }

        // Bundle textures are not CPU-readable; copy one through the GPU, keeping its encoding.
        private static Texture2D ReadableCopy(Texture map, bool color)
        {
            var target = RenderTexture.GetTemporary(map.width, map.height, 0, RenderTextureFormat.ARGB32,
                color ? RenderTextureReadWrite.sRGB : RenderTextureReadWrite.Linear);
            var previous = RenderTexture.active;
            try
            {
                Graphics.Blit(map, target);
                RenderTexture.active = target;
                var copy = new Texture2D(map.width, map.height, TextureFormat.RGBA32, true, !color)
                {
                    name = map.name + " (M3)",
                    filterMode = map.filterMode,
                    wrapMode = map.wrapMode,
                    anisoLevel = map.anisoLevel
                };
                copy.ReadPixels(new Rect(0, 0, map.width, map.height), 0, 0, false);
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }

        private void PlaceDeskTools()
        {
            // Keep the box and key slip on the table while the machine moves.
            serviceBox.position = room.TransformPoint(caseWorkPosition + caseWorkRotation * boxOffset);
            serviceBox.rotation = room.rotation * caseWorkRotation * Quaternion.Euler(0f, boxYaw, 0f);
            dayCard.position = room.TransformPoint(keySlip);
            dayCard.rotation = room.rotation * caseWorkRotation;
        }

        internal static List<string> RemainingWheels(NavalRotorType[] installed, NavalReflectorType reflector)
        {
            var items = new List<string>(7);
            for (int i = 0; i < (installed.Length == 4 ? 10 : 8); i++)
                if (Array.IndexOf(installed, (NavalRotorType)i) == -1)
                    items.Add("Rotor_" + (NavalRotorType)i);
            if (installed.Length == 4)
                items.Add(reflector == NavalReflectorType.UKW_B_Dunn ? "UKW_C_Dunn" : "UKW_B_Dunn");
            return items;
        }

        private void RememberRest(int i)
        {
            spareRestPos[i] = spares[i].transform.localPosition;
            spareRestRot[i] = spares[i].transform.localRotation;
        }

        private void UpdateSpares()
        {
            var available = RemainingWheels(machine.installedRotorTypes, machine.installedReflectorType);
            // Keep unchanged wheels in their actual compartments. The removed wheel
            // fills the vacated place instead of shuffling the entire box.
            for (int i = 0; i < available.Count; i++)
            {
                if (spares[i] == null) continue;
                int j = available.IndexOf(spares[i].name);
                if (j < 0 || j == i) continue;
                string displaced = available[i];
                available[i] = available[j];
                available[j] = displaced;
            }
            for (int i = 0; i < available.Count; i++)
            {
                if (spares[i] != null && spares[i].name == available[i]) continue;
                var newWheel = Object.Instantiate(Load(available[i]), spareSlots[i], false);
                newWheel.name = available[i];
                foreach (Collider col in newWheel.GetComponentsInChildren<Collider>(true)) col.enabled = false;
                foreach (Transform part in newWheel.GetComponentsInChildren<Transform>(true))
                    part.gameObject.layer = machine.gameObject.layer;
                if (spares[i] != null)
                {
                    spares[i].SetActive(false);
                    Destroy(spares[i]);
                }
                spares[i] = newWheel;
                RememberRest(i);
            }
            if (markings != null && markings.gameObject == machine.gameObject) markings.LabelWheelBox(serviceBox,spareSlots,spares);
            for (int i = available.Count; i < spares.Length; i++)
            {
                if (spares[i] != null)
                {
                    spares[i].SetActive(false);
                    Destroy(spares[i]);
                    spares[i] = null;
                }
                if (spareSlots[i] != null)
                {
                    for (int j = 0; j < spareSlots[i].childCount; j++)
                        spareSlots[i].GetChild(j).gameObject.SetActive(false);
                }
            }
        }

        private bool ToggleWheelBox()
        {
            if (boxLid == null || patch.IsHoldingPlug) return false;
            CancelSelection();
            boxLidTarget = BoxOpen ? 0f : 1f;
            FunkraumAudio.PlayBoxLid(machine);
            return true;
        }

        private void SnapWheelBoxClosed()
        {
            CancelSelection();
            boxLidTarget = boxLidCurrent = 0f;
            if (boxLid != null) boxLid.localRotation = Quaternion.identity;
        }

        private void CancelSelection() { CancelWheelPress(); selectedRotor = chosenSpare = -1; }

        private bool ChooseSpare(string name)
        {
            if (!BoxOpen || boxLidCurrent != 1f || patch.IsHoldingPlug) return false;
            int slot = Array.FindIndex(spareSlots, t => t.name == name);
            if (slot < 0 || (!machine.IsFourRotor && slot >= 5) || spares[slot] == null) return false;
            if (slot == 6) return machine.SpindleReady && ExchangeReflector();
            selectedRotor = -1;
            chosenSpare = chosenSpare == slot ? -1 : slot;
            if (chosenSpare >= 0) heldAngle = HeldRingAngle;
            FunkraumAudio.PlaySwitch(machine);
            return true;
        }

        private bool ExchangeReflector()
        {
            if (!machine.SpindleReady) return false;
            if (machine.IsFourRotor)
            {
                var next = machine.installedReflectorType == NavalReflectorType.UKW_B_Dunn
                    ? NavalReflectorType.UKW_C_Dunn : NavalReflectorType.UKW_B_Dunn;
                if (!InstallReflector(next)) return false;
                if (rotorRestCached) machine.ukwReflectorMesh.localPosition = reflectorRest + Vector3.up * .012f;
            }
            else
            {
                // The current asset library supplies one full-width housing for both M3 wirings.
                key.Reflector = key.Reflector == "B" ? "C" : "B";
            }
            FunkraumAudio.PlayRotorSwap(machine);
            FinishExchange();
            return true;
        }

        private void FinishExchange()
        {
            CancelSelection();
            InvalidateMachineWork();
            ReadMachineSettings();
            UpdateSpares();
        }

        private bool AdjustRotor(int slot, bool reverse, bool ring)
        {
            if (!CaseReady || !machine.LidAccessible || patch.IsHoldingPlug || DeckUnlocked ||
                slot < 0 || slot >= machine.rotors.Length) return false;
            int delta = reverse ? 25 : 1;
            if (!machine.IsSpindleRaised)
            {
                if (!machine.CoverClosed) return false;
                WarnAboutWindows();
                if (ring) return false;
                int index = machine.rotors.Length - 1 - slot;
                cipher.Positions[index] = (cipher.Positions[index] + delta) % 26;
                machine.SetRotorStep(slot, cipher.Positions[index], true);
                // After a slip, turning the windows back resumes once any wrong lamp
                // on the sheet has also been erased.
                if (deskWork.TryResume(cipher.GetPositions()))
                {
                    FunkraumAudio.PlayConfirm(machine);
                }
                return true;
            }
            if (!machine.SpindleReady) return false;
            if (ring)
            {
                InvalidateMachineWork();
                machine.ringSettings[slot] = (machine.ringSettings[slot] + delta) % 26;
                machine.NudgeRing(slot, reverse);
                FunkraumAudio.PlayRingClick(machine);
                ReadMachineSettings();
                return true;
            }
            if (chosenSpare >= 0)
            {
                Transform held = spares[chosenSpare].transform;
                return ExchangeSpare(slot,chosenSpare,true,held.position,held.rotation);
            }
            else if (reverse && slot < 3)
            {
                if (selectedRotor < 0) { selectedRotor = slot; FunkraumAudio.PlaySwitch(machine); return true; }
                int from = selectedRotor;
                CancelSelection();
                if (from == slot) { FunkraumAudio.PlaySwitch(machine); return true; }
                if (!machine.TrySwapInstalledRotors(from, slot)) return false;
                if (rotorRestCached) machine.rotors[slot].localPosition = rotorRestLocalPos[slot] + Vector3.up * .012f;
                FunkraumAudio.PlayRotorSwap(machine);
            }
            else
            {
                var old = machine.installedRotorTypes[slot];
                NavalRotorType next = old == NavalRotorType.Beta ? NavalRotorType.Gamma : NavalRotorType.Beta;
                if (slot != 3)
                {
                    int value = (int)old;
                    do { value = (value + 1) % 8; }
                    while (Array.IndexOf(machine.installedRotorTypes, (NavalRotorType)value) >= 0);
                    next = (NavalRotorType)value;
                }
                if (!ReplaceWheel(slot, next)) return false;
                FunkraumAudio.PlayRotorSwap(machine);
            }
            FinishExchange();
            return true;
        }

        private bool ReplaceWheel(int slot, NavalRotorType replacement)
        {
            int old = (int)machine.installedRotorTypes[slot];
            if (!InstallRotor(slot, replacement)) return false;
            if (rotorRestCached) machine.rotors[slot].localPosition = rotorRestLocalPos[slot] + Vector3.up * .012f;
            spareRings[old] = machine.ringSettings[slot];
            machine.ringSettings[slot] = spareRings[(int)replacement];
            return true;
        }

        private bool ToggleDeckLock(bool right)
        {
            return machine.TrySetLampDeckKnob(right, !(right ? rightFree : leftFree), true);
        }

        private bool ToggleLampDeck()
        {
            if (!leftFree || !rightFree || !machine.TrySetLampDeckRemoved(!machine.IsLampDeckRemoved))
                return false;
            if (markings != null) markings.SetLit('\0');
            return true;
        }

        private void BindPowerLead(GameObject model, Transform start)
        {
            cordAttach = start;
            // Run up and over the wooden wall, then down beside the case.
            var lead = new GameObject("Enigma_4V_Lead");
            lead.layer = model.layer;
            lead.transform.SetParent(model.transform, false);
            powerLead = lead.AddComponent<LineRenderer>();
            powerLead.enabled = false;
            powerLead.sharedMaterial = patch.cableMaterial;
            powerLead.useWorldSpace = false;
            powerLead.generateLightingData = true;
            powerLead.widthMultiplier = .0048f;
            powerLead.numCornerVertices = 4;
            powerLead.numCapVertices = 4;
            Vector3[] route = {
                model.transform.InverseTransformPoint(start.position),
                new Vector3(-.064f,.153f,-.096f), new Vector3(-.075f,.159f,-.098f),
                new Vector3(-.110f,.149f,-.103f), new Vector3(-.144f,.135f,-.110f),
                new Vector3(-.153f,.125f,-.113f), new Vector3(-.155f,.024f,-.125f),
                new Vector3(-.163f,.006f,-.133f), new Vector3(-.19f,.003f,-.16f)
            };
            powerLead.positionCount = route.Length;
            powerLead.SetPositions(route);
        }

        private void SetSocketHits(string pairs)
        {
            for (char letter='A'; letter<='Z'; letter++)
            {
                var site = patch.GetSocket(letter);
                bool occupied = pairs.IndexOf(letter) >= 0;
                site.GetComponent<BoxCollider>().enabled = !occupied;
                site.GetComponent<MeshCollider>().enabled = occupied;
                site.Find("Stecker_Hover").localPosition = new Vector3(0f,0f,occupied ? .0165f : .0003f);
            }
        }

        private void PatchByLetter(char letter)
        {
            bool held = patch.IsHoldingPlug;
            if (!(held ? patch.SnapPatch(letter) : patch.BeginPatch(letter)))
            {
                FunkraumAudio.PlayReject(machine);
                return;
            }
            if (held) FunkraumAudio.PlayPlugIn(machine);
            else FunkraumAudio.PlayPlugOut(machine);
        }

        private bool TogglePower()
        {
            if (!machine.CoverClosed || DeckUnlocked || machine.external4VPlug == null) return false;
            machine.SetExternal4VPlugged(!machine.IsExternal4VPlugged);
            if (machine.IsExternal4VPlugged) FunkraumAudio.PlayPlugIn(machine);
            else FunkraumAudio.PlayPlugOut(machine);
            return true;
        }

        private string ControlAt(Ray ray)
        {
            bool lid = CaseReady && machine.LidAccessible;
            bool cover = IsOpen(machine.rotorCoverPivot);
            if (!draggingWheel && PointsAtHeldWheel(ray)) return HeldWheel;
            Collider closest = null;
            float distance = OperatingDistance;
            foreach (var control in controls)
            {
                if (control == null || !control.enabled || !control.gameObject.activeInHierarchy ||
                    !control.Raycast(ray, out RaycastHit hit, distance)) continue;
                string name = control.name;
                if (draggingWheel && (name == wheelPress || name == "Enigma_Spindle_Control" ||
                    name == "Rotor_Spindle_Mesh")) continue;
                if (name == "Enigma_Lid_Hinge" && !machine.IsLidDetached) continue;
                if (name.StartsWith("Spare_Slot_", StringComparison.Ordinal))
                {
                    if (!BoxOpen) continue;
                }
                else if (name != "Enigma_Lid_Control" && name != "Enigma_Spares" && name != "Enigma_Day_Card")
                {
                    if (!lid) continue;
                    if (name == "Enigma_Cover_Inside" && !cover) continue;
                    if (cover && (name.StartsWith("Switch_RotorCover", StringComparison.Ordinal) ||
                        name == "Power_4V_Socket")) continue;
                    if (name.StartsWith("Stecker_Socket_", StringComparison.Ordinal) && !BoardOpen) continue;
                    if ((name.StartsWith("UKW_", StringComparison.Ordinal) || name == "Rotor_Spindle_Mesh" ||
                         name == "Enigma_Spindle_Control") && !cover) continue;
                }
                distance = hit.distance;
                closest = control;
            }
            string target = closest != null ? closest.name : null;
            if (target == "Enigma_Patch_Door") target = "Stecker_Door_Handle";
            if (target == "Enigma_Cover_Inside") target = "Switch_RotorCover_Latch";
            if (target == "Enigma_Lid_Hinge") target = "Enigma_Lid_Control";
            return target;
        }

        private static Vector3 DeskPointerPosition => Cursor.lockState == CursorLockMode.Locked
            ? new Vector3(Screen.width / 2f, Screen.height / 2f, 0f) : Input.mousePosition;

        private int RotorSlotAt(string target)
        {
            if (target != null && !patch.IsHoldingPlug)
                for (int slot = 0; slot < machine.rotors.Length; slot++)
                    if (machine.rotors[slot].name == target) return slot;
            return -1;
        }

        // RadioNavigation zooms the seat camera with the wheel unless the desk uses it:
        // the open portfolio (including envelope tabs) zooms itself, the form in hand turns leaves, a hovered rotor steps.
        // It can update its camera before our Update, so test this frame's state and
        // pointer against the same controls as HandlePointer, even when F2 hides hints.
        public static bool IsWheelCaptured()
        {
            var desk = instance;
            if (desk == null || !desk.isActiveAndEnabled) return false;
            if (desk.keyBookOpen || desk.notebook || (desk.cipherSheet != null && desk.cipherSheet.Held)) return true;
            if (!desk.showSession) return false;
            if (desk.wheelPress != null) return true;
            var camera = desk.OperatingCamera();
            var point = DeskPointerPosition;
            if (camera == null || !camera.pixelRect.Contains(point) || desk.BlockingGraphic(point) != null)
                return false;
            string target = desk.ControlAt(camera.ScreenPointToRay(point));
            return target == HeldWheel || desk.RotorSlotAt(target) >= 0;
        }

        private void HandlePointer(Ray ray, bool click, bool shift)
        {
            string target = ControlAt(ray);
            bool socket = target != null && target.StartsWith("Stecker_Socket_", StringComparison.Ordinal);
            if (CaseReady && machine.LidAccessible && (BoardOpen || patch.IsHoldingPlug))
                interaction.HandlePointer(ray, click && socket);
            else
                interaction.ClearHover();
            if (target == null) { lastHoveredControl = null; return; }
            lastHoveredControl = target;
            hint = DescribeControl(target);
            // Pushed back through the flap, the held plug takes its whole cord along.
            if (click && patch.IsHoldingPlug && target == "Stecker_Door_Handle")
            {
                if (patch.RemoveHeldCable()) FunkraumAudio.PlayPlugOut(machine);
                return;
            }
            // Mouse scroll wheel adjusts rotor window step (or ring setting when spindle is raised).
            float wheel = Input.mouseScrollDelta.y;
            if (Mathf.Abs(wheel) > 0.01f)
            {
                if (target == HeldWheel)
                {
                    TurnHeldRing(wheel < 0f);
                    return;
                }
                int slot = RotorSlotAt(target);
                if (slot >= 0)
                {
                    if (!AdjustRotor(slot, wheel < 0f, machine.IsSpindleRaised)) FunkraumAudio.PlayReject(machine);
                    return;
                }
            }
            if (click && !socket && !patch.IsHoldingPlug)
            {
                if (shift || !BeginWheelPress(target, DeskPointerPosition)) Operate(target, shift);
            }
        }
    }
}
