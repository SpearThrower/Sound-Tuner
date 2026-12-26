Realistic Train Soundpack No.2

Train, Subway, and effect soundpack files

| Category | Original clip | Owner group / role | OGG path |
|---|---|---|---|
| Train | public_transportation_train_engine_loop1 | Electronic Engine | Train/train-passenger-engine.ogg |
| Train | public_transportation_train_car_loop | Wheel Truck | Train/train-carriage-rolling.ogg |
| Subway | public_transportation_subway_engine_loop | Subway group mapping | Subway/subway_motor.ogg (generic and exact DMU engine targets) |
| TrainArrival | TrainStations / Approaching event | Event | jingles-train-approach.ogg |

Train soundpack selection follows the observed native AudioClip key, not vehicle
energy or type. The Train tab offers Electronic Engine (loop1), Diesel Engine
(loop2), and Wheel Truck (car_loop) selectors. This pack's enabled loop1 and
car_loop mappings use the existing OGGs. No loop2 recording is enabled because
this pack has no verified OGG for that key. Train shared files use
`Train/ElectronicEngine`, `Train/DieselEngine`, or `Train/WheelTruck`; a shared
file applies only to its matching observed key slot. Missing or invalid mappings
leave the original game clip in place.

Tram is a separate top-level category. Disabled Tram manifest templates use
`public_transportation_tram_engine_loop` and
`public_transportation_tram_car_loop`, with files at
`Tram/tram-engine.ogg` and `Tram/tram-rolling.ogg`. Add those OGGs and enable
the rows to make this pack available in the Tram selector; alternatively change
the manifest `file` values to any pack-relative OGG paths. Tram sounds are never
routed through Subway/subway_motor.ogg.

This pack has no shared Subway group OGGs and no Subway rolling recording. Its
Subway engine mappings are not split by propulsion. Train/Trainrolling_track.ogg
and Subway/ICELoop.ogg are present but intentionally not mapped: their source
clip and role have not been confirmed. No engine file is copied into a rolling slot.
The old manifest's missing train_diesel_engine.ogg, train_electric_engine.ogg,
subway_carriage_rolling.ogg, and Car OGG mappings have been removed.

To author an exact vehicle mapping, copy the exact prefab name and original
clip from active subscribed Entries in AssetOverrides.json. Example:

  {"category":"Train","target":"EXACT_PREFAB_NAME",
	  "audioKey":"EXACT_ORIGINAL_CLIP","file":"Train/engine.ogg"}

Replace both placeholders with observed values and place the OGG at the
pack-relative path. Train keys are determined from the observed original clip;
do not infer the key from a vehicle's energy type. Known original clip keys are classified automatically.
For an unknown Tram or Subway key, declare its confirmed role with "slot". A DMU using
public_transportation_subway_engine_loop remains an Engine role. The exact DMU
targets in this manifest route only those owner-and-clip pairs to the selected
Subway pack; the clip name alone does not change category. Those engine slots
use the Subway selection and volume. No DMU rolling mapping is included because
this pack has no confirmed rolling recording for it.

To route every clip on the listed DMU engine/consist prefabs and the separate
rolling-audio owner DMU Car through Subway, select this pack for Train or Subway
in Sound Tuner. Its identity-checked assetRules then classify all nine owners as
Subway. DMU Car uses the original public_transportation_subway_car_loop; because this
pack has no Subway rolling OGG, that clip stays on game audio and cannot fall back
to Train rolling. If the pack is not selected, exact target rows route only the
specified engine clips; other clips retain their detected category.

Mappings are resolved within the pack selected for the owner and original clip:
vehicle-specific mapping, a matching shared group file (for example
Train/ElectronicEngine or Subway/Diesel), then a same-category original-clip mapping. A declared vehicle-specific path that is
missing or invalid blocks fallback for that clip and leaves the original audio
in place; the path is reported in the game log. A missing shared file does not
substitute another slot's sound.

AssetOverrides.json is a reference list, not a playback configuration. Active
Entries and Effects contain only subscribed assets confirmed in the current
loading session. Builtin, unknown, and unsubscribed records are retained in
ArchivedEntries or ArchivedEffects. The game-updated reference file is
Mods\Sound Tuner\Soundpacks\AssetOverrides.json. Build and deployment preserve
an existing installed JSON.

The TrainArrival mapping is an Approaching event for TrainStations. It requires
an observed station owner and does not play on a waypoint change. Refresh after
changing a manifest or OGG. Pack parsing and OGG decoding do not prove audible
in-game playback; verify the owner, original clip, selected slot, loaded file,
and active AudioSource in a game session.
