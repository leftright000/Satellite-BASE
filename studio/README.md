# ST BASE Content Studio 1.0

Create an independent s&box addon for Satellite BASE. The game reads mounted Sandbox cards and their prefabs. No server list, custom launcher, separate plugin or change to the main addon is required.

## Quick start

1. Install Python 3.10 or later with Tk support. On Windows, double-click **Content Studio.cmd**. You can also run `python st_sdk.py gui`.
2. Select a new project folder outside other projects' Assets trees. Enter an author, a unique lowercase pack ID such as `northstar_fleet`, a template, an item ID and a title. Use a different item ID for each item.
3. For a first test, keep the linked meshes. To use your own, place your ModelDoc files, source meshes and materials under `Assets/<pack_id>/`. Select a node and choose **Assign .vmdl**. This changes that renderer only. Update the collision geometry and other moving parts in the prefab editor to match.
4. Select a property, enter a value and press **Set value**. Press **Create item**. The tool writes the project, catalog, card and prefab. It refuses to overwrite an existing item. Reuse the same project folder, author and pack ID for additional cards.
5. Press **Validate pack**. Compile the assets in s&box. Mount this addon and Satellite BASE in the same Sandbox session. Test the item under **Q → Satellite BASE**. Open **Ordnance → Content diagnostics → Refresh mounted content** after enabling a pack or changing a catalog. Restart the session when updating scripts that change a component's base class.
6. In Workshop, set Satellite BASE as a required item, ID **3859170002**. The local project reference is for development. Check Workshop dependencies and the publish preview separately. Publish only content you may distribute, with the original credits and licenses.

In the main development tree **Preview in Play** mounts a selected local, data-only project in the existing solo Satellite BASE editor. Use only a project you trust. This option relies on local editor tooling and is omitted from the portable archive. It never uploads anything. When compiling resources for the first time, allow time for the editor's content build to finish.

## What the pack owns

- Each `.sent` is a standard Sandbox Scripted Entity. `Prefab` is relative to Assets, `Title` is the menu label, `Category` determines where players see it. Use a unique resource path for each card.
- Each `.prefab` owns its model references, component settings, colliders and attachment nodes. The SDK generates new object and component IDs and remaps internal links. The original template stays intact.
- A catalog at `Assets/data/st_base/<pack_id>.json` is optional for existing packs. Include its path relative to Assets in the project Resources. Only cards below `<pack_id>/` or `entity/<pack_id>/` can be declared. Keep the UTF-8 catalog below 64 KiB. No executable expressions.
- A model file alone has no vehicle role, collision, seats or rotation axes. Keep all required moving nodes, their axes and the correct scale. A custom class can implement additional behavior under a unique name. Never copy the base controllers into your pack.

```json
{
  "Api": "1.0",
  "Id": "northstar_fleet",
  "Name": "Northstar Fleet",
  "Author": "Studio",
  "Card.rescue": "northstar_fleet/rescue.sent"
}
```

Only mounted, visible Sandbox cards can appear. A newer unsupported catalog hides its own declared cards in the ST BASE menu. Invalid metadata produces a warning and leaves native cards available. A new category under `Satellite Fire Support/` appears in **Extensions** if no existing section covers it. Never reuse another author's ID or override their paths. File system collisions can conceal the earlier file before the game loads. Run cross-project checks before release.

## Built-in templates

| Templates | Main component | What to set |
|---|---|---|
| fighter, bomber, helicopter, transport-helicopter | AircraftController | Entry, eye, exit and seat nodes, hull, gear, engine pitch, speed, mass and thrust. Match the seat count to real seat nodes. |
| tank, armored-vehicle | StTrackedVehicle | Hull, traverse, cradle, barrel, wheel array and radii, track path, physical seats, audio and motion. The second template is a lighter tracked profile. |
| machine-gun, anti-aircraft, artillery, mortar | SatelliteGroundWeapon | Traverse, cradle, bolt, local muzzle, sight, ejection and loader positions, fire sound and mechanism. |
| bomb | SatelliteMunition | CallType selects an existing game effect. Keep the rigidbody and collider. |
| drone, fpv | StRemoteVehicle | Airframe, rotors, stores, clearance, motor, speed, signal, battery and durability. |

**Linked art.** The four aircraft, four ground weapons and bomb templates reference Satellite BASE. Both tracked templates initially reference Tank [ST BASE] (3861550886), both remote templates reference DRONES & FPV [ST BASE] (3862442741). Those two optional packs provide linked models. Keep the corresponding required item while using those assets. To ship with just Satellite BASE, replace every referenced optional asset, including wheels, tracks and wreck parts, then remove the unused reference and validate. The controllers live in the base. The portable tool contains prefab descriptions and asset names. It includes no meshes from those templates.

**AircraftAbilitySystem** supports `default`, `utility`, `attack` and `transport` in LoadoutProfile. Transport disables weapons. Legacy Package names still work. **StTrackedSeat** is for additional seats. **SatelliteCrewGun** can be placed on a crew seat. **SatelliteGroundWeapon.Mechanism** selects an animation rig independently of ReportSound. Use `custom` for a custom rig, check muzzle alignment and ensure the rig matches the geometry. ReportSound is a sound event prefix as used by the corresponding mount. Tank MotorSound, TrackSound, ShotSound, TraverseSound and drone MotorSound are paths to `.sound` assets. Missing optional sound paths fall back to the original profile or a base sound.

## Validation and release

- `python st_sdk.py list` shows templates. `python st_sdk.py list helicopter` lists properties and renderer indices.
- `python st_sdk.py create mortar ./my_range --pack my_range --item demo_mortar --title "Training Mortar" --author Studio --set ServiceTime=4.5`
- `python st_sdk.py check ./my_range` checks IDs, assets, mounts, references, selected rig fields, limits and catalog entries. Pass multiple paths to detect inter-pack collisions. Exit code 1 means errors.
- `python test_sdk.py` runs the authoring tests. Requires a desktop session for Tk.
- Test spawn, entry, controls, movement, camera, sound, removal and respawn in Play. Repeat after reconnecting with a second client before claiming online compatibility. Check the game log for script errors. Validation cannot prove collision shape, pivot alignment, license status or remote delivery.
- Only publish the actual addon project. Never put this toolkit, test reports, screenshots, archives or the editor cache under your Assets directory. Native publish preview can include referenced resources from other projects. Check it before upload.

The local example project `st_range` uses its own ModelDoc file and an orange material on the supplied mortar's barrel assembly. Its `ServiceTime` is 4.5 seconds and its card is in **Extensions → Training**. The example uses a mesh provided for development and is excluded from the SDK archive.

## Aircraft parts

Content Studio exposes `AircraftDamageSystem` on all aircraft templates. Leave a field blank to use the original profile. Use 1–4 for `EngineCount`. `EngineSpacing` is the distance from the centerline to the outermost engine. `WingArm` and `TailArm` are local lever lengths. `JointStrength` accepts 0.25–4. A value of 1 keeps the normal strength. `WingMassFraction` is per wing (0.01–0.22) and `TailMassFraction` is for the tail (0.01–0.18).

Export the center, wings and tail separately. Create `st_wing_l`, `st_wing_r` and `st_tail` under the prefab root. Put each section's mesh, colliders and dependents under its own node. The central collider should cover only the intact core. The runtime cannot cut an arbitrary one-piece mesh or collider. Leave crew and cameras on the airframe. Use local X forward, Y left, Z up.

Optional `st_engine_1` through `st_engine_4` anchors mark actual exhaust positions. A socket under a detachable wing shuts down with it. A socket under the central body survives wing loss. Number engines in propeller-pair order on bombers. Use **Validate pack** to check settings and anchor names. In Play check both sides, the tail, touchdown and repairs. Missing parts stay detached until respawn. Visual debris is local to each client.
