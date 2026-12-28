Sound Tuner

The top button row contains "open local folder" (left) and "refresh" (right), above the category controls.

"open local folder" opens:
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\Sound Tuner\Soundpacks

Place a pack folder containing manifest.json and supported category folders (Car, Train, BulletTrain, Tram, Subway, Flight, Building) in that directory. Train pack selection follows the three observed Train AudioClip keys: Electronic Engine, Diesel Engine, and Wheel Truck. BulletTrain is a manifest-designated per-asset overlay; it never replaces Train for other assets. Tram convention files are Tram/tram-engine.ogg and Tram/tram-rolling.ogg.

"refresh" rescans local packs, packs bundled with the mod, and downloaded subscriptions in:
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\.cache\Mods\pdx_mods

On first use all soundpack slots use Default Game Sounds. Volume starts at
100%, pitch at zero, and VVVF and diagnostics are off. Personal settings stay
in the game's SoundTuner profile when you update the mod. Startup preserves
a saved pack selection if PDX is still updating. Finish downloading before
clicking Refresh. An explicit refresh resets unavailable pack selections.

PERSONAL SETTINGS

Your profile is stored under
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\ModsData\SoundTuner

  SoundTuner.coc                 Options and soundpack selections
  personal building connection.txt   Your building type and loop assignments
  VVVFPatterns.json              Your motor patterns
  SoundpackMappings.json         Resolved audio mappings
  AssetOverrides.json            Reference inventory, when present
  AssetAudioRules.json           Optional personal audio rules

On upgrade, Sound Tuner moves known settings here. If two copies exist,
the active file stays in place and the older location's copy goes into
Previous. Local soundpacks and private Overrides recordings stay in the
Soundpacks folder opened by Open Local Folder. Keep relative OGG paths
unchanged. Per-pack VVVFPattern.json files stay inside their own packs.

DISTRIBUTING A PACK ON PARADOX MODS

For a separate code mod, start with the official Cities Skylines II code
mod template. Keep your own Mod.cs entry point, project and publication
settings. Declare Sound Tuner (170687) as a dependency. Use your own mod
ID. Do not copy the Sound Tuner DLLs or any player settings into your mod.
Include this item group in the pack project to copy authored resources.

<ItemGroup>
  <Content Include="Soundpacks\**\manifest.json;Soundpacks\**\*.ogg;Soundpacks\**\Building\connection list.txt;Soundpacks\**\VVVFPattern.json"
           CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
</ItemGroup>

Check the actual publication content folder. Put Soundpacks next to your
compiled DLL and keep the pack folder name stable across updates. The
scanner reads manifest.json directly inside each pack. A DLL, a ZIP
inside the subscription, or a folder of loose OGGs alone is insufficient.
One mod can contain several packs. See the City Voices example below.

CAR VOLUME

Enable Show Advanced to see a volume slider below each Car group. Each
slider runs from 0% to 200% in 5% steps. Car volume and one matching group
volume multiply. With Car at 50% and Bus at 50%, buses play at 25% of their
game level. A Sedan uses Sedan once. Passenger Car covers vehicles without
a more specific passenger class. These controls also work on original clips.
For a pack example, select Bullet Train Soundpack under Motorbike.

BUILDING SOUNDS

Add any named OGG under Building in a local or subscribed pack. For example,
  Soundpacks/City Voices/manifest.json
  Soundpacks/City Voices/Building/connection list.txt
  Soundpacks/City Voices/Building/Quiet lobby.ogg
  Soundpacks/City Voices/Building/Outdoor/Water fountain.ogg

A building-only pack can use this manifest.
  {"version":1,"name":"City Voices"}

Choose Building Soundpack at the top of Building to apply the whole list.
Click Scan Files first if Building is off or the pack just downloaded.
Default Game Sounds removes the selected pack and keeps your own links.
Disable Building to restore all original building and station sounds.

The author writes Building/connection list.txt in UTF-8. For example,

Type | Office/High Density Office | Quiet lobby.ogg | 100 | 0
Type | Service/Police | Outdoor/Water fountain.ogg | 75 | -0.5

Replace the sample targets and sounds with your own. Use a path relative
to Building. For a shared loop use Loop in the first field and the exact
original clip name in the second. Use Apply once and look in your personal
list for the exact target. Never copy a personal pack ID or an absolute
file path into a published list. Empty or comment-only lists do not add a
pack to the selector. A valid Building manifest mapping still works.

The individual sound picker includes nested
folders and accepts the legacy Buildings folder. Filenames need not match
game clips. Load a city and scan if its sounds were unavailable in the menu.

Service, Residential, Commercial, Office and Industrial each have two lists
and their own Apply button.

1. Leave Assign by original loop off. In the first list, choose a zoning
   type such as Low Density Housing or a service such as Police. This covers
   every building of that type with a known sound, including new instances.
2. In the second list, choose a sound such as (City Voices)Quiet lobby.
3. Set Volume and Pitch and press Apply in that group. Changes are saved
   only when you press Apply. Switching modes discards unsaved edits.

Turn on Assign by original loop to pick a game loop in the first list.
Apply then affects every building using that loop, even across groups.
Personal choices always win over pack assignments. Within each list,
a loop assignment takes priority over a type assignment in either mode.
To clear it, choose Follow building type, Volume 100 and Pitch 0, then Apply.
Use building defaults at 100 and 0 clears a type assignment. Default Game
Sounds forces the original. Older individual rules still work where no
loop or type overrides them. A shared zone emitter follows the zoning
information supplied by the game. It cannot separate buildings whose
sound the game has already combined.

Enable controls building sounds and station ambience. Disabling restores
the game mix. Sirens and train arrival jingles stay independent. Without a
usable linked OGG, playback turns off. Use Scan Files to check again.
Refresh alone does not wake the feature. If files have no assignments,
Scan Files opens the editor and playback stays off until a valid Apply.
Building defaults adjusts the overall mix. Shared manifest mappings cover
sounds without a more specific rule.

EDIT BUILDING CONNECTIONS

Click Open Connection List next to Scan Files in the Building tab. This
opens ModsData/SoundTuner/personal building connection.txt in your editor, even
when Building is off. Save your edits and click Scan Files. This UTF-8
file is personal and survives mod and pack updates. It starts empty on a
fresh installation. On the first upgrade, if the file is missing, the mod
imports old buildingTypes and buildingSources from AssetAudioRules.json.
The original JSON and any older individual asset settings are preserved.

Apply updates one line per target. The five fields are separated by |.

Type | Office/High Density Office | pack/TU Realistic Soundpack/Building/office working.ogg | 100 | 0
Type | Service/Police | Overrides/Police.ogg | 75 | -0.5
Loop | ORIGINAL_LOOP_NAME | Default | 100 | 0

Use an exact type or loop from the first list. Apply once to obtain the
exact file ID for a pack. Keep its prefix, including any subscription ID.
The last fields are volume (0 to 200) and pitch (-5 to 5). Use a decimal
point. Default selects the original clip. Follow lets the broader rule
choose the sound while keeping this level and pitch.

Edit one row per target. Delete a row to remove its assignment. An empty
personal file clears just your own links. Lines starting with # are comments.
Save and click Scan Files, or restart with Building enabled. If a file is
missing, its link stays in the list. Restore the file and click Scan Files.
Malformed or duplicate rows block saving. Correct the line shown in Status
and rescan. AssetOverrides.json remains a reference list.

EFFECT CONTROLS

Vehicle Sirens and Train Arrival Jingles are on the Effects tab. Volume
ranges from 0 to 200% in 5% steps. 100% preserves the base level and 0%
mutes it. Unity caps the final volume. Each pitch unit is four semitones.
Volume and pitch changes do not reload files or replay active one-shots.
Loop replacements update after loading. A new one-shot uses the new sound
on its next playback. Default Game Sounds adds no arrival jingle.
Disabling the mod restores the original values.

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
uses the corresponding groups under `BulletTrain/`. Subway uses
`Subway/Electric`, `Subway/Diesel` and `Subway/Rolling`. An unset slot follows its category's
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

SAVED ASSET RULES
Personal rules in ModsData/SoundTuner/AssetAudioRules.json take precedence over
selected-pack rules. They can override a category's Default selection.
Use Building to assign a sound to a zoning type, service or original loop.
Private OGG files belong under Soundpacks/Overrides. Use Scan Files after
changing building sounds. AssetOverrides.json remains a reference list.

Pack authors may include an optional assetRules array in manifest.json. A rule is
eligible only while its pack is selected for Train, BulletTrain, Tram, or Subway, at the
parent or an active subcategory selection; packs on disk but not selected are
ignored. When selected packs declare identical rules for one asset they coalesce. Conflicting
category or slot rules are not guessed: the manifest rule is skipped and the
detected category remains available as fallback. Each rule requires sourceKind and
exact prefabName; subscribed assets also require subscriptionId, and built-in
assets require assetId. Optional audioCategory reassigns only Sound Tuner's audio routing.
Category precedence is personal asset rule, matching rule from selected
Train/BulletTrain/Tram/Subway packs, unique per-clip target-route inference when neither explicit
rule applies, then the game's detected category. Slot keys are exact observed clip names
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
ModsData\SoundTuner\AssetOverrides.json. Active Entries/Effects are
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

VVVF normally follows the vehicle's game traction. One exception applies
to a rail vehicle explicitly routed to Subway by a saved personal rule
or by an identity-matched assetRules entry in a selected
soundpack. If the vehicle uses public_transportation_subway_engine_loop,
that observed motor follows Subway/Electric and the Subway VVVF pattern,
even if the game identifies its physical propulsion as fuel. This only
changes audio. An OGG filename or an individual file mapping by itself
cannot activate the rule.

Existing per-asset traction settings and pattern choices are preserved.
A saved per-asset pattern takes priority over the category pattern.
Switching off Electric Motor Sound restores game pitch.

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
as the default or for a rail category.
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

Edit ModsData/SoundTuner/VVVFPatterns.json and press Refresh.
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
keys. A pack must declare Flight mappings or valid sharedFiles to appear in the Flight selector.

To replace each aircraft type with a shared sound, use this manifest
and put both OGG files under Flight in the same pack.

{
  "version": 1,
  "name": "Aircraft",
  "sharedFiles": {
    "Flight/Airplane": "Flight/airplane.ogg",
    "Flight/Helicopter": "Flight/helicopter.ogg"
  }
}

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