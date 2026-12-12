# Simple AutoFish

A lightweight, client-side AutoFish mod for **Core Keeper** (`1.3.0+`) built with Core Keeper's native `PugMod` loader.

- **Steam Workshop:** https://steamcommunity.com/sharedfiles/filedetails/?id=3854933738

## Features
- **Auto-Hook & Auto-Reel:** Automatically hooks bites, plays the fishing mini-game (with line-tension safety), and works with the mini-game turned off.
- **Auto-Recast:** Automatically recasts using your last manual throw distance.
- **Works in Background & Over UI:** Keeps fishing when your inventory/map is open, when hovering over UI (such as the health bar), or while the game is in the background.
- **Client-Side Only:** Works in singleplayer and multiplayer without requiring the server to install it.

## Controls
- Cast your fishing rod normally; AutoFish handles the rest.
- Press **`F8`** in-game to toggle AutoFish **ON / OFF**.
- Walk (`WASD`) or right-click while waiting for a bite to cancel at any time.

## Manual Installation
Copy this folder into your Core Keeper mods directory:
```text
<Core Keeper Install Folder>/CoreKeeper_Data/StreamingAssets/Mods/SimpleAutoFish/
├── ModManifest.json
└── Scripts/
    └── AutoFishMod.cs
```

## Configuration
After launching the game once, config entries are registered under Core Keeper's mod config storage for `SimpleAutoFish`:
- `General / EnabledByDefault` (default: `true`)
- `General / ToggleKey` (default: `F8`)
- `General / AutoRecast` (default: `true`)
- `General / ShowChatMessages` (default: `true`)
- `General / KeepFishingInBackground` (default: `true`)
- `Casting / MatchManualCastDistance` (default: `true`)
- `Casting / DefaultCastPower` (default: `0.55`, range `0.15`–`0.95`)

## License
[MIT](LICENSE)
