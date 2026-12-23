using System;
using System.Reflection;
using UnityEngine;

namespace EnigmaMod.UI
{
    /// <summary>
    /// Enigma's half of the contract with the RadioNavigation mod. The two mods
    /// are separate assemblies and never reference each other: every name below
    /// is matched by string, and RadioNavigation's members are reached through
    /// reflection. All of it lives here, so a rename on either side is one file
    /// to compare, not a hunt through the desk code.
    ///
    /// RadioNavigation's half is RadioNavigation/Source/Logic/EnigmaBridge.cs;
    /// its SourceCheck gate EnigmaContract_BothModsAgree compares the constants.
    ///
    /// Used from RadioNavigation:
    ///  * the stool seat (RadioDFSeat, RadioDirectionFinderController.IsEnigmaView):
    ///    the desk is worked only from it;
    ///  * the Morse notepad (RadioNav_MorseNotepad, DeskNotepadRig): radiograms
    ///    are received as finite Morse traffic and read back from it.
    /// Exposed to RadioNavigation: the seat focus under the machine model, which
    /// the seat turns the camera to (MachineModelPrefix + "M3"/"M4" / SeatFocusName).
    /// </summary>
    internal sealed class RadioNavigationBridge
    {
        internal const string SeatObjectName = "RadioDFSeat";
        internal const string SeatTypeName = "UBOAT.Mods.RadioNavigation.RadioDirectionFinderController";
        internal const string SeatEnigmaViewProperty = "IsEnigmaView";
        internal const string NotepadObjectName = "RadioNav_MorseNotepad";
        internal const string NotepadTypeName = "UBOAT.Mods.RadioNavigation.DeskNotepadRig";
        internal const string NotepadInHandsProperty = "IsFocusedInHands";
        internal const string NotepadOfferMethod = "OfferEnigmaRadioTraffic";
        internal const string NotepadReadMethod = "ReadEnigmaRadioTraffic";
        internal const string NotepadClearMethod = "ClearEnigmaRadioTraffic";
        internal const string NotepadCommandMethod = "TakeManualEnigmaCommand";
        internal const string NotepadWaveMethod = "SetManualEnigmaWave";
        internal const string MachineModelPrefix = "Funkraum Enigma ";
        internal const string SeatFocusName = "Enigma_SeatFocus";

        private const float PadLookupIntervalSeconds = .5f;

        private MonoBehaviour seat;
        private PropertyInfo seatView;
        private Transform seatEye;
        private Vector3 seatOrigin;
        private Quaternion seatFacing, lastFacing, lookOffset;
        private bool followingDesk;

        // RadioNavigation supplies the native stool camera and writes its own
        // yaw/pitch relative to the entry pose on mouse look. Retain that offset
        // as the operator leans over the desk, and release the anchor on exit.
        internal void FollowDesk(Vector3 position, Quaternion rotation, float lean)
        {
            if (seatEye == null) return;
            if (!followingDesk)
            {
                if (lean <= 0f) return;
                seatOrigin = seatEye.localPosition;
                seatFacing = lastFacing = seatEye.localRotation;
                lookOffset = Quaternion.identity;
                followingDesk = true;
            }
            if (seatEye.localRotation != lastFacing)
                lookOffset = Quaternion.Inverse(seatFacing) * seatEye.localRotation;
            var parent = seatEye.parent;
            seatEye.localPosition = Vector3.Lerp(seatOrigin, parent.InverseTransformPoint(position), lean);
            lastFacing = Quaternion.Slerp(seatFacing, Quaternion.Inverse(parent.rotation) * rotation, lean) * lookOffset;
            seatEye.localRotation = lastFacing;
            if (lean <= 0f) followingDesk = false;
        }

        internal void ReleaseDesk()
        {
            if (followingDesk && seatEye != null)
            {
                seatEye.localPosition = seatOrigin;
                seatEye.localRotation = seatFacing * lookOffset;
            }
            followingDesk = false;
        }

        private MonoBehaviour pad;
        private PropertyInfo padInHands;
        private MethodInfo padOffer, padRead, padClear, padHover, padBar, fileMarks, padWave;
        private float waveKHz;
        private string[] place;
        private PropertyInfo heardMarks;
        private PropertyInfo writing, retry, tone, noAudio, book, recordingOther;
        private Action<string, Func<int, string>, int, int, int> preview;
        private Func<char> draftCommand;
        private Func<Ray, bool, string> pointBook;
        private Func<bool, bool> openBook;
        private bool missingWarned;
        private float firstMissingAt = -1f;
        private float nextSeatProbe;

        private bool PadActive => pad != null && pad.isActiveAndEnabled;

        internal bool Incompatible { get; private set; }
        internal bool Missing { get; private set; }
        internal bool Unavailable => Incompatible || Missing;
        internal bool Writing => PadActive && writing != null && (bool)writing.GetValue(pad, null);
        internal bool RecordingOther => PadActive && recordingOther != null && (bool)recordingOther.GetValue(pad, null);
        internal void Preview(string date, ManualReception notes)
        {
            if (PadActive && preview != null && notes != null)
                preview(date, notes.WrittenGroup, notes.Group, notes.Groups, notes.PenColumn);
        }
        /// <summary>What was pressed under the pad: '&lt;' '&gt;' previous and next group, '\b' erase, '\0' nothing.
        /// Asked every frame while the player writes: that is what lends the pad's page buttons to the draft.</summary>
        internal char DraftCommand() => PadActive && draftCommand != null ? draftCommand() : '\0';
        internal bool Retry => PadActive && retry != null && (bool)retry.GetValue(pad, null);
        internal bool Tone => PadActive && tone != null && (bool)tone.GetValue(pad, null);
        internal bool AudioUnavailable => PadActive && noAudio != null && (bool)noAudio.GetValue(pad, null);
        internal bool ReadingBook => seat != null && seat.isActiveAndEnabled && book != null && (bool)book.GetValue(seat, null);
        internal bool OpenBook(bool receiver) => seat != null && seat.isActiveAndEnabled && openBook != null && openBook(receiver);
        internal string PointBook(Ray ray, bool click) => seat != null && seat.isActiveAndEnabled ? pointBook?.Invoke(ray, click) : null;
        internal bool FileMarks(string marks, string date) =>
            PadActive && fileMarks != null && (bool)fileMarks.Invoke(pad, new object[] { marks, date });
        private float nextPadLookup;

        /// <summary>Drops every cached seat/notepad (boat or interior changed).</summary>
        internal void Forget()
        {
            ReleaseDesk();
            seatEye = null;
            seat = null;
            seatView = null;
            book = null;
            openBook = null;
            pointBook = null;
            pad = null;
            padInHands = null;
            padOffer = null;
            padRead = null;
            padClear = null;
            fileMarks = null;
            writing = null;
            recordingOther = null;
            retry = null;
            tone = null;
            noAudio = null;
            preview = null;
            draftCommand = null;
            Incompatible = false;
            Missing = false;
            missingWarned = false;
            firstMissingAt = -1f;
            nextSeatProbe = 0f;
            nextPadLookup = 0f;
        }

        private bool TryBindSeat(Transform deskStool)
        {
            if (seat != null) return true;
            if (deskStool == null) return false;
            seatView = null;
            Transform node = deskStool.Find(SeatObjectName);
            if (node == null) return false;
            foreach (var component in node.GetComponents<MonoBehaviour>())
            {
                if (component == null || component.GetType().FullName != SeatTypeName) continue;
                seat = component;
                seatEye = node.Find("RadioDFCamAnchor");
                followingDesk = false;
                var type = component.GetType();
                seatView = type.GetProperty(SeatEnigmaViewProperty);
                book = type.GetProperty("ReadingEnigmaBook");
                try
                {
                    pointBook = type.GetMethod("PointEnigmaBook")?.CreateDelegate(
                        typeof(Func<Ray, bool, string>), component) as Func<Ray, bool, string>;
                }
                catch (Exception ex)
                {
                    pointBook = null;
                    Debug.LogWarning("[EnigmaMod] PointEnigmaBook signature mismatch: " + ex.Message);
                }
                try
                {
                    openBook = type.GetMethod("OpenEnigmaBook")?.CreateDelegate(
                        typeof(Func<bool, bool>), component) as Func<bool, bool>;
                }
                catch (Exception ex)
                {
                    openBook = null;
                    Debug.LogWarning("[EnigmaMod] OpenEnigmaBook signature mismatch: " + ex.Message);
                }
                return true;
            }
            return false;
        }

        /// <summary>Probes both RadioNavigation endpoints after the desk is installed and flags
        /// <see cref="Missing"/> once the short startup grace period expires.</summary>
        internal void ProbeAvailability(Transform deskStool, Transform room, float graceSeconds = 3f)
        {
            if (deskStool != null && seat == null && Time.unscaledTime >= nextSeatProbe)
            {
                nextSeatProbe = Time.unscaledTime + PadLookupIntervalSeconds;
                TryBindSeat(deskStool);
            }
            bool rebound;
            ResolvePad(room, out rebound);
            bool ok = !Incompatible && seat != null && PadActive;
            if (ok)
            {
                firstMissingAt = -1f;
                Missing = false;
                return;
            }
            if (firstMissingAt < 0f) firstMissingAt = Time.unscaledTime;
            if (Incompatible || Time.unscaledTime - firstMissingAt >= graceSeconds)
            {
                if (!Incompatible) Missing = true;
                if (!missingWarned)
                {
                    missingWarned = true;
                    Debug.LogWarning(
                        "[EnigmaMod] RadioNavigation mod is missing or incompatible " +
                        $"(seat={seat != null}, pad={PadActive}, incompatible={Incompatible}). " +
                        "The Enigma desk requires RadioNavigation to seat the operator and copy Morse traffic.");
                }
            }
        }

        /// <summary>True while RadioNavigation's stool seat under
        /// <paramref name="deskStool"/> is in its Enigma view.</summary>
        internal bool IsSeatInEnigmaView(Transform deskStool)
        {
            if (seat == null) TryBindSeat(deskStool);
            return seat != null && seatView != null && (bool)seatView.GetValue(seat, null);
        }

        /// <summary>
        /// Finds RadioNavigation's active notepad on the boat of <paramref name="room"/>
        /// (scene scan at most every half second while missing).
        /// <paramref name="rebound"/> is true when a different notepad than before
        /// was bound: a rebuilt notepad starts with an empty feed, so the current
        /// radiogram must be offered to it again.
        /// </summary>
        internal bool ResolvePad(Transform room, out bool rebound)
        {
            rebound = false;
            if (pad != null && pad.isActiveAndEnabled) return true;
            if (room == null || Time.unscaledTime < nextPadLookup) return false;
            nextPadLookup = Time.unscaledTime + PadLookupIntervalSeconds;
            foreach (var part in room.root.GetComponentsInChildren<MonoBehaviour>(false))
            {
                if (part == null || part.gameObject.name != NotepadObjectName) continue;
                var type = part.GetType();
                if (type.FullName != NotepadTypeName) continue;
                var inHands = type.GetProperty(NotepadInHandsProperty, BindingFlags.Instance | BindingFlags.NonPublic);
                var offer = type.GetMethod("OfferManualEnigmaRadioTraffic");
                var saveMarks = type.GetMethod("FileManualEnigmaMarks");
                var active = type.GetProperty("WritingManualEnigma");
                var other = type.GetProperty("RecordingOtherTraffic");
                var draw = type.GetMethod("PreviewManualEnigmaMarks");
                var failed = type.GetProperty("RetryManualEnigma");
                var signal = type.GetProperty("ManualTone");
                var silent = type.GetProperty("ManualAudioUnavailable");
                var read = type.GetMethod(NotepadReadMethod);
                var clear = type.GetMethod(NotepadClearMethod);
                var heard = type.GetProperty("ManualHeardMarks");
                var command = type.GetMethod(NotepadCommandMethod);
                var onBar = type.GetMethod("PointerOnActionBar", new[] { typeof(Vector2) });
                var hover = type.GetMethod("TryHover", BindingFlags.Instance | BindingFlags.NonPublic, null,
                    new[] { typeof(Ray), typeof(string), typeof(string).MakeByRefType() }, null);
                if (inHands == null || offer == null || read == null || clear == null || saveMarks == null ||
                    active == null || failed == null || signal == null || silent == null || draw == null || other == null)
                {
                    if (!Incompatible) Debug.LogWarning("[EnigmaMod] Install the matching RadioNavigation manual recorder.");
                    Incompatible = true;
                    return false;
                }
                Action<string, Func<int, string>, int, int, int> boundPreview;
                try
                {
                    boundPreview = (Action<string, Func<int, string>, int, int, int>)draw.CreateDelegate(
                        typeof(Action<string, Func<int, string>, int, int, int>), part);
                }
                catch (Exception ex)
                {
                    if (!Incompatible)
                        Debug.LogWarning("[EnigmaMod] Incompatible RadioNavigation manual recorder (" + ex.Message + ").");
                    Incompatible = true;
                    return false;
                }
                Incompatible = false;
                fileMarks = saveMarks;
                writing = active;
                recordingOther = other;
                preview = boundPreview;
                draftCommand = command == null ? null
                    : Delegate.CreateDelegate(typeof(Func<char>), part, command, false) as Func<char>;
                retry = failed;
                tone = signal;
                noAudio = silent;
                rebound = !ReferenceEquals(pad, part);
                pad = part;
                padInHands = inHands;
                padOffer = offer;
                padRead = read;
                padClear = clear;
                padHover = hover;
                heardMarks = heard;
                padBar = onBar;
                padWave = type.GetMethod(NotepadWaveMethod, new[] { typeof(float) });
                if (rebound) waveKHz = 0f;
                return true;
            }
            return false;
        }

        /// <summary>The ray hits the notepad sheet (not its action bar or the desk around it).
        /// False on an older RadioNavigation without the hover probe.</summary>
        internal bool PointerOnPad(Ray ray, Vector2 screenPoint)
        {
            if (!PadActive || padHover == null) return false;
            if (padBar != null && (bool)padBar.Invoke(pad, new object[] { screenPoint })) return false;
            var args = new object[] { ray, "en", null };
            return (bool)padHover.Invoke(pad, args);
        }

        /// <summary>Letters fully heard so far in the running radiogram copy; -1 when unknown
        /// (no copy running, or an older RadioNavigation without the live feed).</summary>
        internal int HeardLetters()
        {
            if (!PadActive || heardMarks == null) return -1;
            var marks = heardMarks.GetValue(pad, null) as string;
            if (marks == null) return -1;
            int letters = 0;
            bool inLetter = false;
            foreach (char c in marks)
            {
                if (c == '.' || c == '-') inLetter = true;
                else if (c == ' ' || c == '/') { if (inLetter) letters++; inLetter = false; }
            }
            return letters;
        }

        internal bool ResolvePad(Transform room)
        {
            bool rebound;
            return ResolvePad(room, out rebound);
        }

        /// <summary>The player holds the notepad (its own REC/page controls own the keys).</summary>
        internal bool PadInHands(Transform room)
        {
            return ResolvePad(room) && PadActive && padInHands != null && (bool)padInHands.GetValue(pad, null);
        }

        /// <summary>Keys the traffic on this frequency. Returns the receiver band and the degree of its
        /// Grad circle, or null when the receiver keeps its own channel (an older RadioNavigation).</summary>
        internal string[] Tune(float kHz)
        {
            if (!PadActive || padWave == null) return null;
            if (waveKHz != kHz)
            {
                place = padWave.Invoke(pad, new object[] { kHz }) as string[];
                waveKHz = kHz;
            }
            return place;
        }

        /// <summary>Offers a finite Morse unit pattern under <paramref name="id"/>;
        /// false when the notepad refused it or is not available.</summary>
        internal bool OfferTraffic(string id, byte[] pattern, bool training)
        {
            return PadActive && padOffer != null && (bool)padOffer.Invoke(pad, new object[] { id, pattern, training });
        }

        /// <summary>{decoded text, recorded Morse} once the notepad completed
        /// <paramref name="id"/>; otherwise null.</summary>
        internal string[] ReadTraffic(string id)
        {
            return PadActive && padRead != null ? padRead.Invoke(pad, new object[] { id }) as string[] : null;
        }

        internal void ClearTraffic()
        {
            if (PadActive && padClear != null) padClear.Invoke(pad, null);
        }
    }
}
