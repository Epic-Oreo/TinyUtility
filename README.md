> [!CAUTION]
> **This project uses AI! You can read more about it [HERE](https://github.com/Epic-Oreo/TinyLib/blob/main/AI_DISCLOSURE.md)**
# TinyUtility

Cheats and debug tools for **Tiny Terraces**, built on [TinyLib](https://github.com/Epic-Oreo/TinyLib)'s in-game menu and console. Needs `TinyLib.dll` in the game's `Mods` folder.

- **Cheats** (main menu): gold, clear inventory, unlock all land (forest removed), milestones, recipes, CSV export of items/plants/recipes. In multiplayer only the host can use cheats.
- **Windows**: Add Item (search + amount), Dev Tools (UI sprite/font dump, spawn and level up little guys, plant/grow plants).
- **Commands**: `/gold`, `/give`, `/find`, `/time`, `/unlock`, `/grow`, `/plant`, `/guy`, `/hiveframes`, `/clearinv`, `/export`, `/dumpui` (`/help` lists them).
- **Keys**: `[` `]` time scale, `F7` plant the selected plant under the mouse, `F8` grow the plant under the mouse. Change them in TinyLib's Settings → Controls (or `UserData/TinyLib/Controls.cfg`).

## Building
Clone next to TinyLib (`../TinyLib`) to build both together; otherwise it references `TinyLib.dll` from the game's `Mods` folder. Game paths are in `TinyT.Shared.props`.

Unity version used: 6000.3.8. The IMGUI and Tilemap modules are referenced from the game's `missingLibs/` folder (copied from that Unity version).
