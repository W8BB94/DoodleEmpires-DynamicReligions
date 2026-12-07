# Dynamic Religions (Doodle Empires Mod)

A MelonLoader mod for **Doodle Empires** that transforms religions from instant full-border fills into dynamic territorial entities on their own map layer—complete with sectarian splits, religious leaders with doctrine traits, Monotheistic vs. Polytheistic mechanics, and Political Religious Leaders (theocracies).

## Features

- **Territorial Religion Layer:**
  - Founding a religion spawns a small starter blob inside the drawing nation (preferring unfaith'd cities) rather than filling 100% of national borders.
  - Political conquest and expansion preserve existing tile religions (`TileData.faithIndex`), allowing multiple religions to coexist inside a single empire.
  - `"Adopt Religion"` is removed from the card deck, and `Found Religion` is disabled when a nation already has ~100% faith coverage or an active theocracy.
- **New Religion Deck Cards:**
  - **Expand Religion:** Automatically selects a religion inside the nation using `TileCount^1.5` weighted by leader traits and Monotheistic/Polytheistic pressure (locked to the PRL faith during a theocracy, or boosted `3x` if pinned in the `F8` panel), growing outward along frontiers and across borders via `Missionary Zeal`.
  - **Religious Split & Small Religious Split:** Fractures a contiguous sub-blob of an existing religion into a new parent/child offshoot sect (blocked in PRL nations).
  - **New Religious Leader:** Assigns a named leader and doctrine trait (`Conversion`, `Ecumenism`, `Missionary Zeal`, `Shared Faith Bonus`, `Schismatic`, `Dogmatic`, `Syncretic`, `Patron of Cities`, `Martyr`, `Theocratic`), with natural aging and succession.
  - **Religious Coup:** Unlocks when one religion holds `>50%` of a nation (with an exact 50/50 tie-breaker going to the faith with the highest global pixel count). Installs that faith's leader as the nation's **Political Religious Leader (PRL)**, converts 100% of minorities, and blocks splits.
  - **Religious Unification:** Unlocks for PRL nations to peacefully unite with foreign nations sharing `>50%` of the same religion (or same Polytheistic pantheon).
- **PRL Theocracy & Deposition Rules:**
  - **Crusade / Jihad:** PRL nations expand politically much faster into rival-religion territory and much slower into co-religionists.
  - **Deposition Triggers:** PRLs fall (preserving 100% religious unity while re-enabling splits) if foreign spillover pushes the PRL faith below 50%, if the PRL leader dies, if the nation loses `>40%` of its peak territory, or if `New Leader` triggers Secular Restoration.
- **Non-Destructive Saves:** Vanilla `.de` saves remain untouched; mod metadata is stored in a `.de.religions.json` sidecar file next to your save.

## Installation (Players)

1. Install **MelonLoader** (v0.7.x, Mono) for *Doodle Empires*.
2. Launch *Doodle Empires* once so MelonLoader creates the `Mods` folder, then close it.
3. Download `DynamicReligions.dll` from [Releases](../../releases) and place it in:
   `Doodle Empires\Mods\DynamicReligions.dll`
4. Launch the game and press **`F8`** (or click **`Religions [F8]`** in the top-right) to open the inspector, pin favored faiths, tune card weights, and view religious history.

## Building from Source

Requires the **.NET SDK** and a local installation of *Doodle Empires* with MelonLoader installed:

```powershell
dotnet build DynamicReligions.csproj -c Release
```

If your game is installed outside the default Steam path, pass `-p:GameDir`:

```powershell
dotnet build DynamicReligions.csproj -c Release -p:GameDir="D:\SteamLibrary\steamapps\common\Doodle Empires"
```
