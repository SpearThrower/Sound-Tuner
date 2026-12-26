Bullet Train Soundpack

## Explicit asset designation

This pack's `assetRules` designates the listed N700S prefab names using their
subscription ID and exact asset IDs. Only a matching identity whose rule has
`"audioCategory": "BulletTrain"` receives BulletTrain routing. Pack authors can
add their own exact `Subscribed` or `Builtin` identity rules; a name alone is not
sufficient. This pack's unrelated Subway rules remain Subway rules.

## Per-key override and fallback

The three mappings use category `BulletTrain`:

| UI slot | Original game AudioClip key | OGG |
|---|---|---|
| Electronic Engine | `public_transportation_train_engine_loop1` | Disabled until a valid BulletTrain engine OGG is provided |
| Diesel Engine | `public_transportation_train_engine_loop2` | `Train/freighttrainloop.ogg` |
| Wheel Truck | `public_transportation_train_car_loop` | `Train/bullet-rolling.ogg` |

They are applied only to the exact assets designated by the manifest. For each
designated asset and key, a valid BulletTrain OGG takes priority; if it is absent,
invalid, or fails to load, the same owner's selected Train mapping is tried. If
neither is available, the original game clip remains active. All other Train assets
continue to use only Train selections. Disabling BulletTrain also returns designated
assets to the ordinary Train route.

The Electronic Engine row is disabled because this pack does not include
`Train/bullet-engine.ogg`. Add a valid file and re-enable that mapping to provide a
BulletTrain-specific electronic engine; until then, designated assets use their
selected Train mapping or retain the original game clip.

The Subway and TrainArrival entries remain separate categories; the TrainArrival
entry is a TrainStations Approaching event. Refresh the soundpack list after editing
the manifest or replacing an OGG.

Soundpack mappings and decoded OGGs do not by themselves prove audible in-game
playback; verify the owner's exact identity, original clip key, selected pack,
loaded file, and active game AudioSource.
