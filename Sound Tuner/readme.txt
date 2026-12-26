Sound Tuner

The top button row contains "open local folder" (left) and "refresh" (right), above the category controls.

"open local folder" opens:
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\Sound Tuner\Soundpacks

Place a pack folder containing manifest.json and supported category folders (Car, Train, BulletTrain, Tram, Subway) in that directory. Train pack selection follows the three observed Train AudioClip keys: Electronic Engine, Diesel Engine, and Wheel Truck. BulletTrain is a manifest-designated per-asset overlay; it never replaces Train for other assets. Tram convention files are Tram/tram-engine.ogg and Tram/tram-rolling.ogg.

"refresh" rescans local packs, packs bundled with the mod, and downloaded subscriptions in:
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods

All category dropdown lists update after scanning. Select a newly discovered pack to apply it. Missing selected packs return to Default Game Sounds. Existing valid selections remain selected, and changed OGG files reload. Download subscriptions in Paradox Mods before refreshing; this button scans files already present on disk.

EFFECT VOLUME CONTROLS (2026-11-13)
Vehicle Sirens, Train Arrival Jingles, Building Effects and Station Ambience each
have a Volume slider directly after their soundpack selector. Range: 0-200%,
step: 5%, default: 100%. Volume applies to both original and custom audio.
0% mutes; 100% preserves the base level. Values above 100% use a multiplier,
but the final AudioSource volume is capped at 1, so 200% need not be twice as loud.
Pitch is unchanged. Volume changes do not reload OGG files or restart one-shots.
Default Game Sounds restores original clips while retaining volume settings.
For event jingles, Default adds no sound. Disabling the mod restores base values.
Vehicle pitch and volume settings follow the owner's effective audio category,
including personal and enabled manifest category overrides, rather than the
original clip name.

PLAYBACK DIAGNOSTICS
Vehicle mapping logs report the selected subcategory pack, observed original keys
and matching files. Vehicle playback logs report the final source clip and whether
Default, disabled playback, pending clips or missing mappings prevent replacement.
Audio binding skipped messages report unresolved owners/original sources and are
bounded per session. An original clip containing 'subway' in its name does not
change a vehicle's category. No silent replacement is made for
missing files. Mapping diagnostics include the original clip, selected slot group,
pack, and resulting OGG path. A declared exact-owner path that is missing or invalid
blocks fallback for that clip and restores its original audio.
Sound replacement uses game-created AudioSources and the original looping clip
keys discovered from each vehicle prefab or playback source. No synthetic source or
fallback clip is created for vehicles without a matching native source; those
vehicles retain the game's behavior.

TRAIN AND RAIL SELECTION
Train uses independent selectors for the native keys public_transportation_train_engine_loop1
(Electronic Engine), public_transportation_train_engine_loop2 (Diesel Engine), and
public_transportation_train_car_loop (Wheel Truck). The observed AudioClip key—not
prefab energy, passenger/freight type, or a guessed vehicle property—selects its
soundpack slot. Missing or invalid OGGs keep the original game clip. Tram remains
its own category with independent Engine and Rolling selectors. Subway retains its
existing owner-group selection. Exact owner-targeted mappings can route an owner and
clip to another supported category without changing its game track or AI.

BulletTrain is a special overlay enabled only by a matching, identity-checked
manifest assetRules entry whose audioCategory is BulletTrain in a selected
BulletTrain soundpack. It affects only that exact Train asset and only the three
native Train keys. A valid BulletTrain mapping takes priority for that owner's key;
if it is missing or invalid, the same owner's Train mapping is tried, then the game
original is retained. Non-designated Train owners and non-Train categories never
use BulletTrain mappings. Disabling BulletTrain returns designated assets to their
ordinary Train route.

Train originals are identified by their native keys:
`public_transportation_train_engine_loop1`,
`public_transportation_train_engine_loop2`, and
`public_transportation_train_car_loop`. Key identity comes from the observed
AudioClip, not an assumed propulsion type. Train shared files may use
`Train/ElectronicEngine`, `Train/DieselEngine`, or `Train/WheelTruck`; BulletTrain
uses the corresponding groups under `BulletTrain/`. Subway groups remain
`Subway/Electric` and `Subway/Diesel`. An unset slot selector follows its category's
parent soundpack.

Train mappings use category `Train` and the exact native keys above. BulletTrain
mappings use category `BulletTrain` and those same keys, but are applied only to
owners explicitly designated by an active manifest asset rule. Standard
`mappings` entries remain keyed by original AudioClip; `sharedFiles` group entries
select the OGG for every discovered clip on owners in that group. An absent or
invalid OGG keeps the original game clip.

Tram OGGs use category `Tram`, with keys
`public_transportation_tram_engine_loop` (slot `Engine`) and
`public_transportation_tram_car_loop` (slot `Rolling`). A convention pack can use
`Tram/tram-engine.ogg` and `Tram/tram-rolling.ogg`. These are separate from Subway audio.
AssetOverrides.json remains a reference list. Personal asset rules are stored in
Soundpacks/AssetAudioRules.json and can override a category's Default selection.
Selected-pack manifest assetRules and saved personal rules can change per-asset
behavior; personal rules take precedence.

ASSET AUDIO EDITOR
In the Asset Audio group, search for a currently discovered vehicle, effect owner,
or station. Choose Auto or an audio category, then select an observed original
clip/event and choose Follow category, Use private OGG, or Use game original.
Private files must be OGGs under Soundpacks/Overrides; the editor's file dropdown
and Open Private OGG Folder button help manage them. Save and Apply writes
AssetAudioRules.json atomically. A private OGG is loaded even when the category is
Default Game Sounds. Follow category removes that slot's personal override; Clear
Personal Rules removes all personal category/slot settings for the asset.

To apply a rule to a whole subscribed package, select any asset from it, preview
the exact discovered names and count, review the list, then apply. The operation
is rejected if discovery changes after preview. It never affects assets from a
different subscription. Assets without a discovered original clip can be assigned
a category, but their slots remain unavailable until the game reveals them.

Pack authors may include an optional assetRules array in manifest.json. A rule is
eligible only while its pack is selected for Train, BulletTrain, Tram, or Subway, at the
parent or an active subcategory selection; packs on disk but not selected are
ignored. When
selected packs declare identical rules for one asset they coalesce. Conflicting
category or slot rules are not guessed: the manifest rule is skipped and the
detected category remains available as fallback. Each rule requires sourceKind and
exact prefabName; subscribed assets also require subscriptionId, and built-in
assets require assetId. Optional audioCategory reassigns only Sound Tuner's audio
Category precedence is personal asset rule, matching rule from selected
Train/Tram/Subway packs, unique per-clip target-route inference when neither explicit
rule applies, then the game's detected category. The Asset Audio status shows the
effective category and its source. Slot keys are exact observed clip names
or effect keys, with mode FollowCategory, GameOriginal, or CustomOgg. Personal slot
rules take precedence over selected-pack manifest slot rules. Custom OGG paths are
relative to the pack root and must exist. The effective category then controls
eligible slots, selected soundpacks, mapping lookup, volume, and vehicle pitch.
Missing or invalid mappings preserve the original game clip. BulletTrain is the
only deliberate cross-category fallback: for an exact manifest-designated owner
and matching Train key, it tries that owner's Train mapping after the BulletTrain
mapping is missing or fails to decode. Other explicit category overrides do not
fall back across categories.

Volume settings logs show UI and live values. Volume applied logs distinguish
immediate refresh from frame-end values, including owner, category, source ID,
base volume and final volume. Samples are limited per category after Apply.
AudioManager owner binding updates clips during its frame; gain is applied only
after game velocity/fade calculations finish. This avoids treating an earlier
mod-scaled value as a new game baseline. These changes require a rebuilt,
postprocessed DLL; source tests are not proof of audible in-game behavior.

AUDIO SLOT AND CATEGORY-SCOPED ORIGINAL CLIPS
A clip name does not determine the vehicle category. A rail vehicle can be
assigned a supported category such as Subway using an exact manifest asset rule.
To route one asset to Subway, declare an exact mapping with category
Subway, target set to the exact prefab name, and the original audioKey. The route
applies only to that owner and clip, and only when its selected Subway pack contains
the mapping. A unique exact-target route may infer the audio category; if exact
routes exist in multiple categories, the detected category wins. An enabled
manifest assetRules.audioCategory or personal category rule explicitly overrides
that inference. These audio choices do not alter the game's track or AI category.
Train is a supported main category with the game's native audio keys:
`public_transportation_train_engine_loop1`,
`public_transportation_train_engine_loop2`, and
`public_transportation_train_car_loop`. Its advanced selectors match those
keys as Electronic Engine, Diesel Engine, and Wheel Truck. If a selected pack has no
valid OGG mapping for a clip, the game-original clip remains active.

Unknown original keys stay owner-scoped until discovered and use only an exact
original-clip mapping. They do not inherit a Train slot from another key or from
propulsion metadata. Mapping precedence is vehicle-specific clip, valid shared file
for the exact slot, then same-category exact clip. Do not reuse an engine file to
fill a missing rolling slot.

The game's reference inventory is
Mods\Sound Tuner\Soundpacks\AssetOverrides.json. Active Entries/Effects are
restricted to subscribed assets confirmed in the current session; Builtin,
unknown, and unsubscribed records are preserved in archived lists. An incomplete
vehicle scan does not archive unseen prior entries. Build and deployment do not
overwrite an existing installed reference JSON.

BOUNDED PLAYBACK CAPTURE
The previous automatic first-source volume samples have been replaced by an
explicit capture. Under Effects, set Playback trace owner filter if desired
(for example JR-E235-yamanote or DMU), then click Capture playback trace.
For a missing owner, repeat once with an empty filter. An empty filter may
sample other nearby sources first; a full sample is not a global source census.
Capture lasts 10 seconds, at most 16 source IDs and 256 playback records.
It does not decode sounds, modify gain, or scan all AudioSources every frame.
One listener lookup occurs when capture starts; distance is unavailable when
there is not exactly one discoverable AudioListener. No listener is guessed.

Keep the camera near the affected vehicle. Start at 0% volume, then capture
50% and 100% separately; capture 150% and 200% if needed. Use the same camera
and operating conditions. Test the engine and coach rolling sound separately.
Capture all categories separately, including a jingle while it is playing.
Logs include settings, patch owners, source entity/version, effect index,
SFX, owner chain, original/final clips, playing state, position, distance,
mixer, baseline, multiplier, applied volume and actual readback.
Stages include configuration, owner binding, cached owner binding,
gain-applied and before-render. The trace observes selected sources through
the existing per-source hooks instead of scanning every source each frame.
Before-render is an observation callback, not proof of the DSP output or the
last possible writer. A property readback alone does not prove audible muting.
Capture stops automatically and its render callback is removed on mod teardown.
The non-generic Harmony transpiler entry point retains existing layout checks
and avoids registering a generic MethodInfo that may fail during repatching.


ELECTRIC MOTOR SOUND (VVVF)

Turn on Electric Motor Sound in the first tab. Choose the default VVVF
pattern or a specific pattern in Train, Bullet Train, Tram or Subway.
The pattern controls pitch as vehicle speed changes. It works on the
original motor recording and replacement OGGs. Rolling sounds, horns
and other non-motor clips keep their normal pitch behavior.

In Asset Audio, VVVF Traction defaults to Auto. Auto uses game traction.
There is one extra case for a rail vehicle explicitly routed to Subway
in Asset Audio or by an identity-matched assetRules entry in a selected
soundpack. If the vehicle uses public_transportation_subway_engine_loop,
that observed motor follows Subway/Electric and the Subway VVVF pattern,
even if the game identifies its physical propulsion as fuel. This only
changes audio. An OGG filename or an individual file mapping by itself
cannot activate the rule.

Choose Exclude from VVVF and save the traction setting to keep game pitch
for an individual vehicle. Choose Treat as electric for VVVF to enable
its eligible motor. A saved per-asset pattern takes priority over the
category pattern. Switching off Electric Motor Sound restores game pitch.

DISTRIBUTING MOTOR PATTERNS WITH A SOUNDPACK

Place VVVFPattern.json next to manifest.json in your own pack folder.
The same layout works for local and subscribed packs.

Soundpacks/
  Metro Motors/
    manifest.json
    VVVFPattern.json
    Subway/
      motor.ogg

Keep your usual audio mappings in manifest.json. For a pattern-only pack
you can use {"version":1,"name":"Metro Motors"} and omit the OGG folder.
The plural filename VVVFPatterns.json also works. Use just one file per pack.
If both exist, VVVFPattern.json takes priority.

Example VVVFPattern.json

{
  "version": 1,
  "patterns": [
    {
      "id": "metro-igbt",
      "displayName": "Metro IGBT",
      "pitchBands": [
        {"startKmh": 0, "endKmh": 35, "startMultiplier": 0.7, "endMultiplier": 1.0},
        {"startKmh": 35, "endKmh": 100, "startMultiplier": 1.0, "endMultiplier": 1.5},
        {"startKmh": 100, "startMultiplier": 1.5, "endMultiplier": 1.5}
      ]
    }
  ]
}

Press Refresh and enable Electric Motor Sound. Select Metro IGBT [Metro Motors]
as the default, for a rail category, or for an individual vehicle in Asset Audio.
You can use the pattern with the game's engine clip or another pack's OGG.
Selecting an audio pack alone leaves your pattern selection unchanged.
Keep the pack folder and pattern IDs stable for saved selections.
Each pack has its own IDs. Removing a selected pack temporarily restores
the built-in Hyundai Rotem profile until the pack returns or you choose another.

SHARED MOTOR PATTERNS

Developers can edit the built-in profiles in VvvfPatternCatalog.cs.
A build updates those IDs in the project's Soundpacks/VVVFPatterns.json
and keeps additional profiles. Use a distinct ID for a project-only profile.
A local build updates installed profiles that match the previous bundle.
Profiles edited in the installed file keep their local values.

In the installed mod, edit Soundpacks/VVVFPatterns.json and press Refresh.
Each pattern needs an id, a displayName and pitchBands. A band specifies
startKmh, endKmh, startMultiplier and endMultiplier. The last band may
omit endKmh. Use decelerationPitchBands for a separate braking curve.

Flight soundpacks

Flight has its own enable switch, volume, pitch and soundpack selector.
Show Advanced exposes separate Airplane and Helicopter selections. Selecting
Default Game Sounds restores the original clip. Volume is 0-200%, with 100%
as the game baseline.

Aircraft are classified using the game's AirplaneData and HelicopterData
components. Each replacement is matched to an observed original clip on the
owning aircraft. No global clip replacement is made for unknown aircraft
keys. A pack must declare Flight mappings to appear in the Flight selector.

To find an original key, enable Diagnostic Logging, load a city, and play the
aircraft sound. Look for [Flight original clip] or [Vehicle source] in
Sound_Tuner.Mod.log. Copy the exact audioKey and, for an individual aircraft,
the owner name. Turn diagnostics off after collecting the names.

Example manifest template. Replace the placeholder with the observed key;
the placeholder is not a game clip name.

{
  "version": 1,
  "name": "My Flight Pack",
  "mappings": [
    {
      "category": "Flight",
      "audioKey": "REPLACE_WITH_OBSERVED_CLIP_KEY",
      "file": "Flight/airplane.ogg"
    }
  ]
}

Place the file at My Flight Pack/Flight/airplane.ogg next to the manifest.
Add a separate mapping for each observed helicopter or airplane clip. To
limit a mapping to one prefab, add "target" with its exact prefab name.
Refresh the catalog, select the pack under Flight, and select the desired
Airplane or Helicopter override. A missing or invalid OGG keeps the original.
Harmony dependency
Keep 0Harmony.dll (Harmony 2.4.3), Harmony.LICENSE.txt and
SoundTuner.HarmonyBridge.dll beside Sound Tuner.dll. The mod package includes
Harmony. Build through Sound Tuner.csproj to generate the bridge and copy
the runtime dependency. The game postprocessor processes the main mod only.