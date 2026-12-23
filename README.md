# Enigma for UBOAT

An interactive 3D Kriegsmarine Enigma M3/M4 cipher station installed on the radio-room desk of UBOAT submarines, paired with physical 3D key books, cipher sheets, spare-rotor box (`Walzenkasten`), plugboard (`Steckerbrett`), and manual Morse decryption workflow.

## Requirements

- **UBOAT** `2026.1`
- **RadioNavigation** mod (required): provides the radio-room operator seat (`RadioDFSeat`) and the manual Morse notepad (`RadioNav_MorseNotepad`). Without `RadioNavigation`, the desk cannot be operated or receive radiograms.

## Supported Boats

- **Type IIA / IID** (listening-room desk; clears boat desk clutter for the `Walzenkasten`)
- **Type VIIB / VIIC / VIIC41**
- **Type IXA / IXC / IXC40**

## Controls & 3D Workflow

All desk interactions use the mouse in 3D space (no extra 2D settings windows):

- **Machine & Rotors**: click keys or type `A–Z` to encipher/decipher. Open the wooden case lid, rotor cover, and lift the spindle to swap rotors or reflectors (`UKW B/C`).
- **Rotor Drag-and-Drop**: hold LMB on any rotor or reflector to drag between the `Walzenkasten` and the raised spindle, or swap two rotors on the spindle. Scroll the mouse wheel during selection or drag to adjust `Ringstellung`. RMB or `Esc` cancels a drag. Click-to-swap still works.
- **Pre-Spindle Prep**: spare rotors in the `Walzenkasten` can be picked up and ring-adjusted even before raising the spindle or opening the Enigma case.
- **Documents & Books**: five books sit on the oak rack (`Schlüsseltafeln M`, `Doppelbuchstabentafeln`, `Kenngruppenbuch`, `Handbuch`, `Allgemeine Bestimmungen`). Each book moves between rack, hands, and two open tabletop slots.
- **Keyboard**: `A–Z` (letters), `Space` / `.` / `/` / `-` (marks), `Backspace` (erase), `Esc` (put down / cancel / leave seat), `F2` (toggle HUD hints).

## Configuration (`config.json`)

Generated automatically on first load inside the mod folder:

- `SoundEnabled` (`true`): enable/disable procedural mechanical and paper audio.
- `TickSoundEnabled` (`true`): enable/disable cipher tick sounds.
- `PerCharAnimation` (`true`): animate per-letter output.
- `DecryptSpeedMultiplier` (`1.0`): speed multiplier for legacy timed saves.
- `ReceptionLevel` (`0`): who copies Morse traffic (`0` = crew operator, higher = manual player reception).
- `LanguageOverride` (`""`): force `"russian"`, `"german"`, or `"english"` (empty = auto-detect from game locale).
- `HudFont` (`"fraktur"`): `"fraktur"` (`KriegsmarineFraktur1939`) or `"sans"` (system sans-serif fallback for 2D HUD hints).
- `VerboseLog` (`false`): enable detailed per-frame informational logs.

## Custom Translations

Built-in localization covers Russian, German, and English. Optional community translations can be placed at `Models/Languages/<language>.txt` (UTF-8, one `English key<TAB>Translated text` entry per line; `#` starts a comment). Keys correspond to the third argument of `Localization.Tr(ru, de, en)`.

## Tests & Asset Builders

- **Unit tests & key/hint linter**:
  ```powershell
  powershell -ExecutionPolicy Bypass -File Tests\run-tests.ps1
  ```
- **Asset builders** (`Tools/`): Python scripts for regenerating `DeskPrint` atlas (`build_deskprint_atlas.py`), `Schlüsselzettel`, `Walzenzettel`, `Walzenkasten` brass plates and plaques using `Tools/KriegsmarineFraktur1939.ttf`.
