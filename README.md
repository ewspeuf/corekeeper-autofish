# Simple AutoFish

An automatic fishing mod for **Core Keeper**.

- **Steam Workshop:** https://steamcommunity.com/sharedfiles/filedetails/?id=3854933738
- **Latest Release:** https://github.com/Fuepswei/corekeeper-autofish/releases/latest

## Features
- Automatically hooks, reels in, and recasts your fishing rod.
- Works with your map open, and while the game is in the background.
- AutoFish stops working while the inventory is open. I don't know why.
## Controls
- Cast your fishing rod normally to start.
- Press **F8** to toggle on/off.
- Move or right-click while waiting for a bite to stop fishing.

## Installation
### Steam Workshop
Subscribe on the [Steam Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3854933738) and enable it in the in-game **Mods** menu.

### Manual
1. Download `SimpleAutoFish-v1.3.1.2-1.0.zip` from [Releases](https://github.com/Fuepswei/corekeeper-autofish/releases/latest).
2. Extract the `SimpleAutoFish` folder into `<Core Keeper>\CoreKeeper_Data\StreamingAssets\Mods\`.

## Configuration
Config files are created automatically after launching the game once.
%USERPROFILE%\AppData\LocalLow\Pugstorm\Core Keeper\Steam\<SteamID>\mods\SimpleAutoFish\

| Section | Option | Default | Description |
| --- | --- | --- | --- |
| `General` | `EnabledByDefault` | `true` | Start with AutoFish enabled on launch |
| `General` | `ToggleKey` | `F8` | Key to toggle AutoFish on/off (e.g. `F8`, `F9`, `K`) |
| `General` | `AutoRecast` | `true` | Automatically recast after catching a fish or item |
| `General` | `ShowChatMessages` | `true` | Show a chat message when toggling on/off |
| `General` | `KeepFishingInBackground` | `true` | Keep fishing when the game is in the background |
| `Casting` | `MatchManualCastDistance` | `true` | Reuse the throw distance from your last manual cast |
| `Casting` | `DefaultCastPower` | `0.55` | Fallback cast power (`0.15`–`0.95`) when `MatchManualCastDistance` is `false` |

## License
[MIT](LICENSE)
