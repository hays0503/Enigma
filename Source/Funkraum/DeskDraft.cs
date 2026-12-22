using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Security.Cryptography;
using UBOAT.Game.Scene.Entities;
using UBOAT.Mods.EnigmaM4;
using UnityEngine;

namespace EnigmaMod.UI
{
    internal sealed partial class FunkraumEnigma
    {
        // A draft accompanies a local save. No game save fields or game files are written
        // by this code. The handwritten copy is never entered into the decryption registry.
        private byte[] pendingDraft, toSave;
        private Dictionary<string, DateTime> slotsBeforeSave;
        private const int DraftVersion = 5;
        private const int MaxDraftBytes = 4 * 1024 * 1024;

        private void CaptureDraft()
        {
            toSave = null;
            slotsBeforeSave = null;
            try
            {
                if (pendingDraft != null) toSave = pendingDraft;
                else
                {
                    if (key == null || machine == null) return;
                    // With no radiogram begun the machine still stands as the player has set it.
                    bool begun = deskMessage != null && !deskMessage.Filed && reception != null && setupDay == deskMessage.KeyDay &&
                        (deskMessage.Training || reception.Started || trafficPinned || keySheet.Confirmed || spindleHandled);
                    toSave = begun ? WriteDraft() : WriteIdleDesk();
                }
                // Saved(bool) has no slot name. A different file may have the newest timestamp.
                var slots = new Dictionary<string, DateTime>(StringComparer.OrdinalIgnoreCase);
                foreach (var slot in saves.GetSaves()) slots[slot.Path] = slot.WriteDate;
                slotsBeforeSave = slots;
            }
            catch (Exception error) { DraftWarning(error); }
        }

        private byte[] WriteDraft()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(deskMessage.Id);
                writer.Write(deskMessage.ReceivedAt.Ticks);
                writer.Write(deskMessage.Wire);
                reception.WriteDraft(writer);
                writer.Write(keySheet.Date.Ticks);
                writer.Write(keySheet.Confirmed);
                writer.Write(spindleHandled);
                writer.Write(deskWork.MachineWork);
                writer.Write(deskMessage.Failed);
                writer.Write(deskMessage.IndicatorLamps);
                writer.Write(deskMessage.Transcript);
                writer.Write(deskWork.PlainLine);
                CurrentSetup().Write(writer);
                writer.Write((byte)deskMessage.Net);
                writer.Write((byte)keySheet.Net);
                writer.Write(deskMessage.Notes.Bits);
                return stream.ToArray();
            }
        }

        // The empty name stands where a draft names its radiogram.
        private byte[] WriteIdleDesk()
        {
            using (var stream = new MemoryStream())
            using (var writer = new BinaryWriter(stream))
            {
                writer.Write("");
                writer.Write(keySheet.Date.Ticks);
                writer.Write(keySheet.Confirmed);
                writer.Write(spindleHandled);
                writer.Write((byte)keySheet.Net);
                CurrentSetup().Write(writer);
                return stream.ToArray();
            }
        }

        private bool ReadIdleDesk(BinaryReader reader)
        {
            var sheetDay = new DateTime(reader.ReadInt64());
            bool confirmed = reader.ReadBoolean(), spindle = reader.ReadBoolean();
            var net = (Network)reader.ReadByte();
            if (sheetDay.TimeOfDay != TimeSpan.Zero || !Enum.IsDefined(typeof(Network), net)) return false;
            var setup = MachineSetup.Read(reader, machine.rotors.Length, spareRings.Length);
            if (setup == null || reader.BaseStream.Position != reader.BaseStream.Length || !ApplySetup(setup)) return false;
            keySheet.Date = sheetDay;
            keySheet.Net = net;
            keySheet.Confirmed = confirmed;
            keySheet.ShowCover();
            spindleHandled = spindle;
            return true;
        }

        private MachineSetup CurrentSetup() => new MachineSetup
        {
            Windows = Positions, Reflector = key.Reflector, Rings = key.RingSettings, Plugs = Plugboard,
            Wheels = Array.ConvertAll(machine.installedRotorTypes, rotor => (byte)rotor),
            SpareRings = Array.ConvertAll(spareRings, ring => (byte)ring)
        };

        private bool ApplySetup(MachineSetup setup)
        {
            if (!patch.TrySetPatchPairs(setup.Plugs)) return false;
            int count = setup.Wheels.Length;
            for (int i=0; i<count; i++)
            {
                var wheel = (NavalRotorType)setup.Wheels[i];
                int current = Array.IndexOf(machine.installedRotorTypes, wheel);
                if (current == i) continue;
                if (current < 0 ? !InstallRotor(i, wheel) : !machine.TrySwapInstalledRotors(current,i))
                    return false;
            }
            if (machine.IsFourRotor && !InstallReflector(setup.Reflector == "B" ?
                NavalReflectorType.UKW_B_Dunn : NavalReflectorType.UKW_C_Dunn)) return false;
            for (int i=0; i<count; i++) machine.ringSettings[i] = setup.Rings[count-1-i] - 'A';
            for (int i=0; i<spareRings.Length; i++) spareRings[i] = setup.SpareRings[i];
            key.Reflector = setup.Reflector;
            cipher.SetPositions(setup.Windows);
            ReadMachineSettings();
            UpdateSpares();
            return true;
        }

        private void SaveDraft(bool succeeded)
        {
            byte[] data = toSave;
            var before = slotsBeforeSave;
            toSave = null;
            slotsBeforeSave = null;
            if (!succeeded || data == null || before == null) return;
            try
            {
                FileInfo target = null;
                foreach (var slot in saves.GetSaves())
                {
                    if (before.TryGetValue(slot.Path, out var time) && time == slot.WriteDate) continue;
                    if (target != null) throw new IOException("Multiple save slots changed.");
                    target = new FileInfo(slot.Path);
                }
                if (target == null) throw new IOException("No changed save slot.");
                WriteSlot(DecryptionRegistry.DeskFolder, target, data);
            }
            catch (Exception error) { DraftWarning(error); }
        }

        internal static void WriteSlot(string folder, FileInfo save, byte[] data)
        {
            save.Refresh();
            if (!save.Exists || data == null || data.Length == 0 || data.Length > MaxDraftBytes)
                throw new InvalidDataException("Missing save or invalid desk data.");
            Directory.CreateDirectory(folder);
            string destination = Path.Combine(folder, save.Name + ".cw");
            string temp = destination + ".tmp";
            try
            {
                using (var output = new BinaryWriter(File.Create(temp)))
                {
                    output.Write(DraftVersion);
                    output.Write(save.LastWriteTimeUtc.Ticks);
                    output.Write(save.Length);
                    output.Write(data.Length);
                    output.Write(save.Name);
                    using (var sha = SHA256.Create()) output.Write(sha.ComputeHash(data));
                    output.Write(data);
                }
                if (File.Exists(destination))
                {
                    try
                    {
                        File.Replace(temp, destination, null);
                    }
                    catch (IOException)
                    {
                        File.Copy(temp, destination, true);
                        File.Delete(temp);
                    }
                    catch (UnauthorizedAccessException)
                    {
                        File.Copy(temp, destination, true);
                        File.Delete(temp);
                    }
                }
                else
                {
                    File.Move(temp, destination);
                }
            }
            catch
            {
                try { if (File.Exists(temp)) File.Delete(temp); } catch { }
                throw;
            }
        }

        internal static byte[] ReadSlot(string folder, FileInfo save)
        {
            save.Refresh();
            string path = Path.Combine(folder, save.Name + ".cw");
            if (!File.Exists(path) || !save.Exists) return null;
            using (var input = new BinaryReader(File.OpenRead(path)))
            {
                if (input.BaseStream.Length < 24) return null;
                int version=input.ReadInt32();
                if (version<2 || version>DraftVersion ||
                    input.ReadInt64() != save.LastWriteTimeUtc.Ticks || input.ReadInt64() != save.Length)
                    return null;
                int count = input.ReadInt32();
                if (count <= 0 || count > MaxDraftBytes || input.BaseStream.Length > MaxDraftBytes + 2048) return null;
                try
                {
                    if (!string.Equals(input.ReadString(), save.Name, StringComparison.OrdinalIgnoreCase) ||
                        input.BaseStream.Length - input.BaseStream.Position != count + 32) return null;
                }
                catch (EndOfStreamException) { return null; }
                catch (FormatException) { return null; }
                byte[] expected = input.ReadBytes(32);
                byte[] data = input.ReadBytes(count);
                using (var sha = SHA256.Create())
                {
                    byte[] actual = sha.ComputeHash(data);
                    for (int i = 0; i < actual.Length; i++) if (actual[i] != expected[i]) return null;
                }
                // Each version appends to the payload: v3 two network bytes, v4 the header record.
                Array.Resize(ref data,data.Length+(version==2?3:version==3?1:0));
                return data;
            }
        }

        private void LoadDraft(Queue<Action> queue)
        {
            global::EnigmaMod.Patches.NativeRadioArrivalPatch.OnSaveLoaded();
            try
            {
                // Loaded supplies a work queue only. 'path' is the actual file used by LoadCoroutine.
                string location = typeof(UBOAT.Game.Core.Serialization.SavesManager)
                    .GetField("path", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(saves) as string;
                if (!string.IsNullOrEmpty(location))
                    pendingDraft = ReadSlot(DecryptionRegistry.DeskFolder, new FileInfo(location));
                nextInstallAttempt = 0f;
            }
            catch (Exception error) { DraftWarning(error); }
        }

        private void ResumeDraft(PlayerShip ship)
        {
            try
            {
                using (var reader = new BinaryReader(new MemoryStream(pendingDraft, false)))
                {
                    string id = reader.ReadString();
                    if (id.Length == 0)
                    {
                        pendingDraft = null;
                        if (!ReadIdleDesk(reader)) throw new InvalidDataException("Incomplete or invalid machine setting.");
                        Debug.Log("[EnigmaMod] Machine setting restored");
                        return;
                    }
                    DateTime when = new DateTime(reader.ReadInt64());
                    var saved=DecryptionRegistry.GetState(id);
                    if (when.Date > scheduledDate || (saved!=null && !saved.AwaitingOperator))
                    {
                        pendingDraft = null;
                        return;
                    }
                    if (!deskWork.Contains(id))
                    {
                        if (id.StartsWith("FUNKSCHULE:", StringComparison.Ordinal))
                            OfferTraining(id, when);
                        else
                            global::EnigmaMod.Patches.NativeRadioArrivalPatch.Reopen(ship, id);
                    }
                    DeskRadiogram existing;
                    if (!deskWork.TryGet(id, out existing) || existing.ReceivedAt != when ||
                        existing.Wire != reader.ReadString()) throw new InvalidDataException("Traffic has changed.");
                    if (deskMessage != existing) SelectRadiogram(existing);
                    trafficPinned = true;
                    if (setupDay != existing.KeyDay || machine.IsFourRotor != existing.Key.IsFourRotor)
                    {
                        nextInstallAttempt = 0f;
                        return;
                    }
                    pendingDraft = null;
                    if (!ReadDraft(reader, existing)) throw new InvalidDataException("Incomplete or invalid draft.");
                    draftNotice = true;
                    Debug.Log("[EnigmaMod] Desk draft restored, groups=" + reception.ReceivedGroups +
                        ", lamp count=" + deskMessage.Count + ", written=" + deskWork.PlainLength);
                }
            }
            catch (Exception error) { pendingDraft = null; DraftWarning(error); }
        }

        private static void DraftWarning(Exception error)
        {
            Debug.LogWarning("[EnigmaMod] Could not preserve desk draft: " + error.Message);
        }

        private bool ReadDraft(BinaryReader reader, DeskRadiogram original)
        {
            // Work on a fresh copy until all written letters and lamp outputs have been checked.
            var job = original.FreshCopy();
            var notes = new ManualReception(job);
            if (!notes.ReadDraft(reader)) return false;
            var selectedDay = new DateTime(reader.ReadInt64());
            bool confirmed = reader.ReadBoolean(), spindle = reader.ReadBoolean();
            if (selectedDay.TimeOfDay!=TimeSpan.Zero) return false;
            bool active = reader.ReadBoolean(), failed = reader.ReadBoolean();
            string header = reader.ReadString(), lamps = reader.ReadString(), ink = reader.ReadString();
            int count = machine.rotors.Length;
            var setup = MachineSetup.Read(reader, count, spareRings.Length);
            if (setup == null || count != job.Key.RotorCount ||
                ink.Length > job.Ciphertext.Length || (!notes.Done && ink.Length > 0)) return false;
            foreach (char c in ink) if (c < 'A' || c > 'Z') return false;
            if (active)
            {
                if (!spindle || !notes.Done || !job.RestoreLamps(header, lamps, failed)) return false;
            }
            else if (failed || header.Length + lamps.Length != 0) return false;

            if ((Network)reader.ReadByte()!=job.Net) return false;
            Network selectedNet=(Network)reader.ReadByte();
            if (!Enum.IsDefined(typeof(Network),selectedNet)) return false;
            job.Notes.Restore((byte)(job.Notes.Bits | reader.ReadByte()));
            if (reader.BaseStream.Position != reader.BaseStream.Length) return false;

            string Wheel(int slot) => ((NavalRotorType)setup.Wheels[slot]).ToString();
            // Only put back settings explicitly recorded from the player's machine.
            if (active && !job.Completed)
            {
                var restored = new EnigmaKey
                {
                    ThinRotor = count == 4 ? Wheel(3) : null,
                    Rotors = new[] { Wheel(2), Wheel(1), Wheel(0) },
                    RingSettings = setup.Rings, Plugboard = setup.Plugs, Reflector = setup.Reflector, ThinReflector = setup.Reflector
                };
                if (confirmed && selectedDay==job.KeyDay && selectedNet==job.Net && !SameAssembly(restored,job.Key)) return false;
            }
            if (!ApplySetup(setup)) return false;
            deskWork.Restore(job, notes.WrittenLetters(), notes.Done, ink, active);
            reception = notes;
            keySheet.Date = selectedDay;
            keySheet.Net=selectedNet;
            keySheet.Confirmed = confirmed;
            keySheet.ShowCover();
            spindleHandled = spindle;
            int indicatorOffset = job.Indicator != null ? DeskWorkflow.IndicatorLetters : 0;
            deskWork.FormLeaf = (active ? Math.Max(0, ink.Length - 1 + indicatorOffset) : notes.Index) / DeskWorkflow.LettersPerForm;
            trafficPinned = true;
            return true;
        }
    }
}
