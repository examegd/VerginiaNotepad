# VirginiaNotepad

Gives Virginia a **native notepad** so you can finally give her orders in **Singleplayer** — using the game's own notepad model, handwriting animation, and ShoulderTap UI.

## Features
- **Native 1:1 3D Notepad & Animation:** Reuses the game's own tactipad, pen, handwriting, and note-showing animation without affecting Kelvin's notepad.
- **Seamless ShoulderTap Integration:** Walk up to a friendly Virginia and toggle between **Backpack** and **Notepad** with **`Q` / `R`** (your choice is remembered). Press **`E` (Interact)** to open whichever is selected.
- **Trust Gate:** Unlocks only after Virginia trusts you (uses the game's built-in `Sentiment` threshold).
- **Feedback:** Virginia gives a thumbs up when accepting an order and smiles (`Happy`) when released to rest.
- **Orders:**
  - **GO** → `FOLLOW ME` / `STAY HERE` / `TO CAMPFIRE` / `TO SHELTER`
  - **GUARD** → `BASE` *(auto-detects your built base cluster & patrol radius)* / `WIDE` / `ME` *(bodyguard)*
  - **REST** *(returns Virginia to normal vanilla AI)*
- **Fearless Guard Combat:** While actively engaging enemies in Guard/Bodyguard modes, Virginia's fear drops to 0 and anger ramps up so she fights instead of fleeing.
- **No Random Distractions:** Blocks random leisure behaviors (washing, eating corpses, dancing, sitting, sleeping) while an active order is running, and restores full vanilla behavior on **REST**.
- **Auto Localization (EN / RU):** Automatically matches the language selected in the game settings (live switch supported).

## Requirements
- **RedLoader** (0.8.6)
- **Singleplayer only** (not tested / not synced for multiplayer)

## Installation
1. Install **RedLoader** into your *Sons Of The Forest* folder.
2. Extract `VirginiaNotepad.zip` into your *Sons Of The Forest* root folder (so `Mods/VirginiaNotepad.dll` and `Mods/VirginiaNotepad/manifest.json` are in place).
3. Launch the game.

## Controls
- **`Q` / `R`** (near friendly Virginia): Toggle between **Backpack** and **Notepad**
- **`E` (Interact)**: Open the selected option
- **`W` / `S`** or **Arrows / Scroll**: Navigate the notepad
- **`E` / `Enter`**: Confirm order
- **`Esc` / Cancel**: Close notepad

## Other projects
### Mods
**AnarchyBox for R.E.P.O** - https://github.com/examegd/AnarchyBox-R.E.P.O
### Other
**EXisQuant** - https://github.com/examegd/EXisQuant
