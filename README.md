# Sound Tuner (BETA)

**Sound Tuner** allows you to customize and replace building, train arrival, and vehicle sounds in Cities: Skylines II with external `.ogg` audio files.

Create your own soundpacks, replace individual sounds, and bring a richer audio experience to your city.

### Example Video

- [Sound Tuner Mod changes Transportation Sounds like this!](https://youtu.be/4PqfGdQRTN8)

## BETA Version Notice

Sound Tuner is currently in **BETA (v0.9+)**.

Core audio interception and custom audio clip loading have been implemented and tested, though some features may still have edge cases or unexpected audio behavior.

**Note:** Muted sounds may occur on certain vehicle assets. Please allocate them manually in `manifest.json` (refer to `AssetOverrides.json`).

Feedback and bug reports are welcome, especially regarding missing sounds, incorrect mappings, or audio clipping.

## What's New?

- Added Flight Category including plane and helicopter.
- Added electric motor patterns so users can customize vehicles' motor effects. Two patterns are included in this mod.
- Updated basic customized vehicle sounds: electric train, subway, bullet train motor and rolling sounds.
- **Major Change — Building Category:** You can now assign your audio files to buildings according to their categories (police, low residential, high office, etc.) or to original loop files!

## Features

- **Runtime Audio Interception:** Hooks into the game's `AudioManager` to replace selected vanilla audio clips without modifying savegames.
- **Custom Soundpacks:** Load external soundpacks through manifest-based audio mapping.
- **In-Game Settings:** Adjust volume and pitch multipliers for supported sound categories in **Options > Mod Settings > Sound Tuner**.
- **Automatic Soundpack Discovery:** Detect and load available soundpacks from the designated directory.
- **Soundpack Framework:** Other creators can develop and distribute their own soundpacks using Sound Tuner as a framework.
- **Vanilla Sound Fallback:** Missing custom audio files are ignored, allowing original game sounds to remain in use.
- **Electric Motor Patterns Customization:** Customize vehicles' motor effects (pitch change by vehicle speed).

### Supported Sound Categories

Sound Tuner supports sound replacement in eight categories.

- **Subway**
- **Train**
- **Bullet Train**
- **Tram**
- **Car**
- **Flight**
- **Building**
- **Effects**

The **Bullet Train** category works specifically when you write mapping rules in `manifest.json` that assign specific assets to the Bullet Train category, reflecting distinct wheel-track sounds.

**Attention:** The `Effects` category has not yet been fully tested except for Train Arrival Jingles. Additional vehicle types and sound categories will be added in future updates.

## How to Apply Custom Audio

Place your custom soundpacks in the following directory:

`%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods\Sound Tuner\Soundpacks\`

### Example Soundpack Folder Structure

Each soundpack must contain a `manifest.json` file that defines its sound mappings. You can create multiple soundpacks and organize their `.ogg` audio files into the supported category folders; each soundpack is discovered and loaded separately.

```text
Soundpacks/
└── Soundpack Name/
    ├── Car/
    ├── Subway/
    ├── Train/
    ├── Bullet Train/
    ├── Tram/
    ├── Flight/
    └── manifest.json
```

## How to Apply Custom Motor Patterns

- Find the subscribed mod in `%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods\`.
- Find the `VVVFPatterns.json` file in the `Soundpacks` folder, or create your own pattern inside each soundpack's folder.


### Example Soundpack Folder Structure

A soundpack should follow this folder structure:


**Required File**

*   manifest.json — Defines the sound mappings for the soundpack.

Local Folder Structure:

\----------Soundpacks

\---------------------------Soundpack Name

\---------------------------------------------------Car

\---------------------------------------------------Subway

\---------------------------------------------------Train

\---------------------------------------------------Bullet Train

\---------------------------------------------------Tram

\---------------------------------------------------manifest.json


Modpack Subscription Structure:

\-123456\_1

\----------Soundpack Name

\---------------------------Mod.cs and other stuffs

\---------------------------------------------------Car

\---------------------------------------------------Subway

\---------------------------------------------------Train

\---------------------------------------------------manifest.json

**Important** Each soundpack must contain a manifest.json file that defines its sound mappings.

You can create multiple soundpacks and organize their audio files into the supported category folders. Each soundpack is discovered and loaded separately by Sound Tuner.

Each soundpack must contain a manifest.json file that defines its sound mappings.

You can create multiple soundpacks and organize their audio files into the supported category folders.

Each soundpack should contain a manifest.json file that defines its sound mappings.

You can create multiple soundpacks and organize their audio files into the supported category folders.

### Important

*   Soundpacks must contain valid mappings in their manifest.json file.
*   Missing or invalid audio files are skipped.
*   When a custom sound is unavailable, the game keeps using the original vanilla sound.
*   Custom audio files must use the .ogg format.

## 🔧 Soundpack Creators

Sound Tuner is designed to make custom audio content easier to create and share.

The mod can identify audio-related prefabs and loaded AudioClip names, then generate a file named Available\_Sound\_Keys.txt after the required prefab data has been prepared.

This file is saved in the mod installation directory and on your desktop, making it easier to identify available vanilla sound identifiers when creating soundpacks.

The mod also includes demonstration audios including manifest mappings for specific assets:


Use these samples as a starting point for creating your own custom audio packs!


## manifest.json

This mod reads manifest.json to apply sounds into game.

Therefore, there's no any additional requirement to make code files except required file to upload on pdx mods platform.

The example of manifest.json is like this, and this will keep change after update.

So, Please check the mod files in "C:\Users\Administrator\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods\

Each soundpack must contain a manifest.json file that defines its sound mappings.

You can create multiple soundpacks and organize their audio files into the supported category folders. Each soundpack is discovered and loaded separately by Sound Tuner.

Each soundpack must contain a manifest.json file that defines its sound mappings.

You can create multiple soundpacks and organize their audio files into the supported category folders.

Each soundpack should contain a manifest.json file that defines its sound mappings.

You can create multiple soundpacks and organize their audio files into the supported category folders.


Here is short example of manifest.json code..
```
{
  "name": "Realistic Train Soundpack No.2",
  "version": "1",
  "mappings": [
    {
      "category": "Train",
      "audioKey": "public_transportation_train_engine_loop1",
      "file": "Train/train-passenger-engine.ogg"
},
{
      "enabled": false,
      "category": "Siren",
      "target": "COPY_EXACT_TARGET_FROM_AssetOverrides_Effects",
      "file": "sirens/police-siren.ogg",
      "audioKey": "COPY_EXACT_audioKey_FROM_AssetOverrides_Effects"
    },
    {
      "category": "TrainArrival",
      "scope": "TrainStations",
      "event": "Approaching",
      "file": "jingles-train-approach.ogg"
    },
    {
      "enabled": false,
      "category": "Building",
      "target": "COPY_EXACT_TARGET_FROM_AssetOverrides_Effects",
      "file": "buildings/building-effect.ogg",
      "audioKey": "COPY_EXACT_audioKey_FROM_AssetOverrides_Effects"
    },
    {
      "enabled": false,
      "category": "StationAmbient",
      "target": "COPY_EXACT_TARGET_FROM_AssetOverrides_Effects",
      "file": "stations/station-ambient.ogg",
      "audioKey": "COPY_EXACT_audioKey_FROM_AssetOverrides_Effects"
    },
],
  "assetRules": [
    { "sourceKind": "Subscribed", "subscriptionId": "133250", "assetId": "6bb1bef08d9c485e428e0afc2720a91d", "prefabName": "DMU 2x2 Car", "audioCategory": "Subway" }
],
  "sharedFiles": {}
}
```

##VVVFPatterns.json file example

```
{
  "version": 1,
  "patterns": [
    {
      "id": "hyundai-rotem-igbt",
      "displayName": "Hyundai Rotem IGBT",
      "pitchBands": [
        {
          "startKmh": 0,
          "endKmh": 45,
          "startMultiplier": 1.0,
          "endMultiplier": 1.0
        },
        {
          "startKmh": 45,
          "endKmh": 65,
          "startMultiplier": 1.0,
          "endMultiplier": 1.2
        },
        {
          "startKmh": 65,
          "endKmh": 85,
          "startMultiplier": 1.2,
          "endMultiplier": 1.2
        },
        {
          "startKmh": 85,
          "endKmh": 205,
          "startMultiplier": 1.0,
          "endMultiplier": 1.7
        },
        {
          "startKmh": 205,
          "startMultiplier": 1.7,
          "endMultiplier": 1.7
        }
      ]
    },
    {
      "id": "toshiba-igbt",
      "displayName": "Toshiba IGBT",
      "pitchBands": [
        {
          "startKmh": 0,
          "endKmh": 35,
          "startMultiplier": 0.4,
          "endMultiplier": 0.4
        },
        {
          "startKmh": 35,
          "endKmh": 65,
          "startMultiplier": 0.4,
          "endMultiplier": 0.7
        },
        {
          "startKmh": 65,
          "endKmh": 125,
          "startMultiplier": 0.65,
          "endMultiplier": 1.2
        },
        {
          "startKmh": 125,
          "endKmh": 205,
          "startMultiplier": 1.2,
          "endMultiplier": 1.7
        },
        {
          "startKmh": 205,
          "startMultiplier": 1.7,
          "endMultiplier": 1.7
        }
      ]
    }
  ]
}
```

Attention: Kmh should be doubled as the in-game km/h is actually halved.

## ❤️ Support Development

Enjoying Sound Tuner?

Your feedback, suggestions, and support help me improve this mod and expand its audio capabilities.

**Help me upgrade Sound Tuner and make our cities sound richer!**

[☕ Support me on Ko-fi](https://ko-fi.com/tuchangi)
