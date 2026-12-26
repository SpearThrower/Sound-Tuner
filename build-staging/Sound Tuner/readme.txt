Sound Tuner

The top button row contains "open local folder" (left) and "refresh" (right), above the category controls.

"open local folder" opens:
%USERPROFILE%\AppData\LocalLow\Colossal Order\Cities Skylines II\Mods\Sound Tuner\Soundpacks

Place a pack folder containing manifest.json and the category folders (Car, Train, Subway) in that directory. OGG files belong in their category folder.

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

PLAYBACK DIAGNOSTICS
Vehicle mapping logs report the selected subcategory pack, observed original keys
and matching files. Vehicle playback logs report the final source clip and whether
Default, disabled playback, pending clips or missing mappings prevent replacement.
Audio binding skipped messages report unresolved owners/original sources and are
bounded per session. E235 remains a Train; an original clip containing 'subway' in
its name does not change a vehicle's category. No silent replacement is made for
missing files. Mapping diagnostics include the original clip, selected slot group,
pack, and resulting OGG path. A declared exact-owner path that is missing or invalid
blocks fallback for that clip and restores its original audio.

TRAIN AND SUBWAY SLOT SELECTION
Train engine originals select Electric Engine or Diesel Engine independently from
rolling originals, which select Passenger Rolling or Freight Rolling. Subway has
one Rolling selector; its engine sounds use the parent Subway pack. The actual rail
track determines the game's Train versus Subway classification, and a subway-named
DMU clip remains an Engine role. An exact owner-targeted manifest mapping can route
that owner and clip to another audio category without changing its game track or AI.
Known original clips determine Engine/Rolling; manifests can declare
"slot":"Engine" or "slot":"Rolling" for new originals. Unknown roles use the
parent category pack's exact-clip mapping. Conflicting classifications on the
same axis also use that parent mapping rather than guessing.

No.1's existing passenger-named engine OGG is retained and mapped as Engine;
the filename does not select Passenger Rolling. No.1 and No.2 currently have no
shared Train/Subway OGGs. No.2 has a confirmed Train rolling file, a mapping for
train engine loop1, and exact Subway engine mappings for the listed DMU targets,
but no confirmed diesel-engine, Subway rolling, or Freight rolling file. No.2's
unassigned Trainrolling_track.ogg and Subway/ICELoop.ogg are not treated as
supported clips. Check each pack README before selecting a slot.
No.1 now has the same exact DMU Subway engine targets. The rolling source belongs
to a separate subscribed prefab, DMU Car, whose original is
public_transportation_subway_car_loop; it is covered by both packs' identity-checked
assetRules. Enable the pack in Asset Audio / Enabled Pack Rules to route all nine
DMU owners through Subway. With that rule active, DMU Car has no Subway rolling
mapping and remains game-original; it cannot use No.1's Train mapping for the same
subway-named clip. Without the rule enabled, exact engine targets change only
those engine clips and other owners retain their detected category.
AssetOverrides.json remains a reference list. Personal asset rules are stored in
Soundpacks/AssetAudioRules.json and can override a category's Default selection.
Only explicitly enabled manifest assetRules or saved personal rules change
per-asset behavior.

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

Pack authors may include an optional assetRules array in manifest.json. Rules are
inactive by default; select a pack under Asset Audio / Enabled Pack Rules to opt
in. Each rule requires sourceKind and exact prefabName; subscribed assets also
require subscriptionId, and built-in assets require assetId. Optional audioCategory
reassigns only Sound Tuner's audio behavior. Slot keys are exact observed clip names
or effect keys, with mode FollowCategory, GameOriginal, or CustomOgg. Custom OGG
paths are relative to the pack root and must exist. Personal rules take precedence
over the enabled pack rule, then the final category's selected pack, then game audio.

Volume settings logs show UI and live values. Volume applied logs distinguish
immediate refresh from frame-end values, including owner, category, source ID,
base volume and final volume. Samples are limited per category after Apply.
AudioManager owner binding updates clips during its frame; gain is applied only
after game velocity/fade calculations finish. This avoids treating an earlier
mod-scaled value as a new game baseline. These changes require a rebuilt,
postprocessed DLL; source tests are not proof of audible in-game behavior.

AUDIO SLOT AND CATEGORY-SCOPED ORIGINAL CLIPS
A clip name does not determine the vehicle category. For example, a Train may
use public_transportation_subway_engine_loop. A manifest row with category
Train and that audioKey applies only after the original is observed on a Train
owner. To route one asset to Subway, declare an exact mapping with category
Subway, target set to the exact prefab name, and the original audioKey. The route
applies only to that owner and clip, and only when its selected Subway pack contains
the mapping. A unique exact-target route may infer the audio category; if exact
routes exist in multiple categories, the detected category wins. An enabled
manifest assetRules.audioCategory or personal category rule explicitly overrides
that inference. These audio choices do not alter the game's track or AI category.
Unknown original keys stay owner-scoped until discovered. Their confirmed Engine
or Rolling role can be declared with the optional manifest slot field; otherwise
the parent pack's exact original-clip mapping is used. Mapping precedence is
vehicle-specific clip, valid shared file for that slot, then same-category exact
clip. A shared Diesel file is only used for an Engine slot; Passenger/Freight
shared files are only used for Rolling slots. Do not reuse an engine file to fill
a missing rolling slot.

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
Stages include configuration, owner binding, after-game-sync, final-gain,
before-render and before-restore at the next AudioManager update.
Before-render is an observation callback, not proof of the DSP output or the
last possible writer. A property readback alone does not prove audible muting.
Capture stops automatically and its render callback is removed on mod teardown.
The non-generic Harmony transpiler entry point retains existing layout checks
and avoids registering a generic MethodInfo that may fail during repatching.
