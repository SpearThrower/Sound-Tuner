Realistic Train Soundpack No.2

Verified files and rail mappings

| Category | Original clip | Slot | OGG path |
|---|---|---|---|
| Train | public_transportation_train_engine_loop1 | Engine | Train/train_passenger_engine.ogg |
| Train | public_transportation_train_car_loop | Rolling | Train/train_carriage_rolling.ogg |
| Subway | public_transportation_subway_engine_loop | Engine | Subway/subway_motor.ogg (generic and exact DMU engine targets) |
| Subway | public_transportation_tram_engine_loop (three exact TOLightSubwayEngine targets) | Engine | Subway/subway_motor.ogg |
| TrainArrival | TrainStations / Approaching event | Event | jingles-train-approach.ogg |

The manifest maps the existing train_passenger_engine.ogg only to the confirmed
train engine loop1 original. Its filename does not select Passenger Rolling;
Train Electric Engine or Diesel Engine is chosen from each vehicle's propulsion.
No train_engine_loop2/diesel-engine mapping is declared because this pack has no
confirmed diesel-specific recording. train_carriage_rolling.ogg is the confirmed
Train rolling mapping.

This pack has no shared Train or Subway OGGs, no Subway rolling recording, and
no Freight rolling recording. Its one Subway engine mapping is not split by
propulsion. Train/Trainrolling_track.ogg and
Subway/ICELoop.ogg are present but intentionally not mapped: their source clip
and role have not been confirmed. No engine file is copied into a rolling slot.
The old manifest's missing train_diesel_engine.ogg, train_electric_engine.ogg,
subway_carriage_rolling.ogg, and Car OGG mappings have been removed.

To author an exact vehicle mapping, copy the exact prefab name and original
clip from active subscribed Entries in AssetOverrides.json. Example:

  {"category":"Train","target":"EXACT_PREFAB_NAME",
   "audioKey":"EXACT_ORIGINAL_CLIP","slot":"Engine",
   "file":"Train/my-engine.ogg"}

Replace both placeholders with observed values and place the OGG at the
pack-relative path. "slot" is optional and accepts Engine or Rolling for Train
and Subway mappings. Known original clip keys are classified automatically.
For an unknown key, declare its confirmed role with "slot". A DMU using
public_transportation_subway_engine_loop remains an Engine role. The exact DMU
targets in this manifest route only those owner-and-clip pairs to the selected
Subway pack; the clip name alone does not change category. Those engine slots
use the Subway selection and volume. No DMU rolling mapping is included because
this pack has no confirmed rolling recording for it.

To route every clip on the listed DMU engine/consist prefabs and the separate
rolling-audio owner DMU Car through Subway, enable this pack under Asset Audio >
Enabled Pack Rules. Its identity-checked assetRules set all nine owners'
DMU Car uses the original
public_transportation_subway_car_loop; because this pack has no Subway rolling
OGG, it stays on game audio and cannot fall back to Train Passenger. If the rule
is not enabled, exact target rows route only the specified engine clips; other
clips retain their detected category.

Mappings are resolved within the pack selected for the owner and original clip:
vehicle-specific mapping, a valid sharedFiles file for that slot, then a
same-category original-clip mapping. A declared vehicle-specific path that is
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
