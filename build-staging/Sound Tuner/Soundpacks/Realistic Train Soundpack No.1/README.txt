Realistic Train Soundpack No.1

Rail clip mappings in manifest.json

| Category | Original clip | Slot | OGG path |
|---|---|---|---|
| Train | public_transportation_train_engine_loop1 | Engine | Train/train_passenger_engine.ogg |
| Train | public_transportation_train_engine_loop2 | Engine | Train/freighttrainloop.ogg |
| Train | public_transportation_train_car_loop | Rolling | Train/train_carriage_rolling.ogg |
| Subway | public_transportation_subway_engine_loop | Engine | Subway/subway_motor.ogg |
| Train | public_transportation_subway_engine_loop | Engine | Train/train_passenger_engine.ogg |
| Train | public_transportation_subway_car_loop | Rolling | Train/train_carriage_rolling.ogg |

The two Train rows using subway-named originals are for Train-category owners
such as a DMU. A clip name does not change the vehicle's category. The engine
clip selects Electric Engine or Diesel Engine from the vehicle's propulsion;
the carriage clip selects Passenger Rolling or Freight Rolling from its
transport purpose. The word "passenger" in an OGG filename does not choose a
Passenger Rolling setting.

These are exact original-clip mappings, not sharedFiles assets. This pack has
no valid shared Train or Subway OGG. Its Subway engine mapping is not split by
propulsion, and it has no Subway rolling recording. Train rolling selections
without a matching file keep the game's original clip. The freighttrainloop.ogg
mapping is an Engine clip mapping, not Freight Rolling.

This manifest has exact Subway Engine mappings for the eight DMU engine/consist
The separate subscribed prefab DMU Car
owns the rolling original public_transportation_subway_car_loop; it has its own
identity-checked Subway category rule below. To route all nine owners through
Subway, enable this pack under Asset Audio > Enabled Pack Rules. Since this pack
has no verified Subway rolling OGG, DMU Car's unmapped rolling clip stays on game
audio and never falls back to the Train Passenger OGG. Without the pack rule
enabled, exact DMU Engine mappings route only those clips; other clips retain
their detected category.

To add a vehicle-specific mapping, copy its exact prefab and original clip
from the active subscribed Entries in AssetOverrides.json. Example:

  {"category":"Train","target":"EXACT_PREFAB_NAME",
   "audioKey":"EXACT_ORIGINAL_CLIP","slot":"Engine",
   "file":"Train/my-engine.ogg"}

Replace both placeholders with observed values and place the OGG at the
pack-relative path. "slot" is optional and accepts Engine or Rolling for Train
and Subway mappings. Known original clip keys are classified automatically.
For an unknown key, declare its confirmed role with "slot". Do not infer the
role from the vehicle name or copy an engine file into a rolling slot.

For example, map public_transportation_train_engine_loop1 to
Train/my-engine.ogg with slot Engine, then choose the pack under Train >
Electric Engine or Train > Diesel Engine according to the asset's propulsion.
Map public_transportation_train_car_loop to a rolling recording with slot
Rolling, then choose Passenger Rolling or Freight Rolling for that asset.
If a vehicle has conflicting propulsion or transport-purpose metadata and the
actual operating state cannot resolve it, the parent Train pack's exact
original-clip mapping is used instead of guessing.

Mappings are resolved in this order within the selected slot pack:
vehicle-specific original clip, a valid sharedFiles file for that slot, then a
same-category original-clip mapping. A declared vehicle-specific path that is
missing or invalid blocks fallback for that clip and leaves the original audio
in place; the path is reported in the game log.

AssetOverrides.json is a reference list, not a playback configuration. Active
Entries and Effects contain only subscribed assets confirmed in the current
loading session. Builtin, unknown, and unsubscribed records are retained in
ArchivedEntries or ArchivedEffects. The game-updated reference file is
Mods\Sound Tuner\Soundpacks\AssetOverrides.json. Build and deployment preserve
an existing installed JSON.

The train-approach jingle remains a TrainArrival manifest mapping. Select its
pack in Effects > Train Arrival Soundpack. Refresh after changing a manifest
or OGG. Pack parsing and OGG decoding do not prove audible in-game playback;
verify the owner, original clip, selected slot, loaded file, and active
AudioSource in a game session.
