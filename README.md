# Sound Tuner (BETA)

**Sound Tuner** allows you to customize and replace the buildings, Train Arrival and vehicle sounds in Cities Skylines II with external .ogg audio files.

Create your own soundpacks, replace individual sounds, and bring a richer audio experience to your city!

## ⚠️ BETA Version Notice

Sound Tuner is currently in **BETA (v0.9+)**.

Core audio interception and custom audio clip loading have been implemented and tested. Some features may still have edge cases or unexpected audio behavior.

Especially muted sounds can be found in some vehicle assets. Please try to allocate them manually in manifest.json. (You can refer to AssetOverrides.json)

Feedback and bug reports are welcome, especially regarding missing sounds, incorrect mappings, or audio clipping.


## ⚙️ Features

*   **Runtime Audio Interception:** Hooks into the game's AudioManager to replace selected vanilla audio clips without modifying savegames.
*   **Custom Soundpacks:** Load external soundpacks through manifest-based audio mapping.
*   **In-Game Settings:** Adjust volume and pitch multipliers for supported sound categories in **Options > Mod Settings > Sound Tuner**.
*   **Automatic Soundpack Discovery:** Detect and load available soundpacks from the designated directory.
*   **Soundpack Framework:** Other creators can develop and distribute their own soundpacks using Sound Tuner as a framework.
*   **Vanilla Sound Fallback:** Missing custom audio files are ignored, allowing the original game sounds to remain in use.

### Supported Sound Categories

Sound Tuner currently supports sound replacement in these three categories:

*   **Subway**
*   **Train**
*   **Bullet Train**
*   **Tram**
*   **Car**
*   **Effects**

Here, the Bullet Train main category works specifically only when user writes mapping codes in manifest.json by allocating specific assets to bullet train category. This is for realistic sound visualization as bullet trains in real world makes different wheel track sounds.


Attention: Effects Category is not yet tested except Train Arrival Jingles.

More vehicle types and sound categories could be added in future updates.


## 📁 How to Install Custom Audio

Place your custom soundpacks in the following directory:

%USERPROFILE%\\AppData\\LocalLow\\Colossal Order\\Cities Skylines II.cache\\Mods\\pdx\_mods\\Sound Tuner\\Soundpacks\\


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

## ❤️ Support Development

Enjoying Sound Tuner?

Your feedback, suggestions, and support help me improve this mod and expand its audio capabilities.

**Help me upgrade Sound Tuner and make our cities sound richer!**

[☕ Support me on Ko-fi](https://ko-fi.com/tuchangi)
