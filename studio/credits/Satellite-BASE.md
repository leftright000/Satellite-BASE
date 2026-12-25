# Field kit: material and sound sources

## Pilotable aircraft

| Aircraft | Downloaded model | License |
|---|---|---|
| Kestrel Scout | [Light Utility Helicopter](https://3dassets.dev/assets/battle-royale-town-and-airfield-utility-helicopter-7a6086ac), 3D Assets | CC0 1.0 |
| Atlas Utility | [Medium Twin Turbine Helicopter](https://3dassets.dev/assets/aircraft-fleet-and-airfield-medium-twin-helicopter-2fc3750d), 3D Assets | CC0 1.0 |
| Spectre Interceptor | [F-35](https://github.com/zuujis-cc0/free-game-assets-aircraft/tree/main/models/f35), Zuujis | CC0 1.0 |
| Manta Multirole | [F/A-18](https://github.com/zuujis-cc0/free-game-assets-aircraft/tree/main/models/fa18), Zuujis | CC0 1.0 |
| Thunder Attack | [A-10](https://github.com/zuujis-cc0/free-game-assets-aircraft/tree/main/models/a10), Zuujis | CC0 1.0 |
| Nightwing Bomber | [Stealth Bomber](https://opengameart.org/content/stealth-bomber), Eric Buisson (MNDV.ecb), 2017 | CC BY 3.0 |

Models were adapted for s&box with rescaling, ModelDoc materials and collision proxies. Helicopter rotor meshes were exported separately around the source pivots. Nightwing uses the original textures with new material definitions; [CC BY 3.0](https://creativecommons.org/licenses/by/3.0/) attribution is retained for the model and bundled textures. The three grenade meshes are original fictional props using the existing field-kit material atlas.

## Field equipment

These scans and recordings were released under [CC0 1.0](https://creativecommons.org/publicdomain/zero/1.0/). Only the edited maps and mixes are needed at runtime.

**Material scans:** Poly Haven — [Rusty Painted Metal](https://polyhaven.com/a/rusty_painted_metal), [Metal Plate 02](https://polyhaven.com/a/metal_plate_02), [Rubber Tiles](https://polyhaven.com/a/rubber_tiles), [Denim Fabric](https://polyhaven.com/a/denim_fabric). See the [Poly Haven asset license](https://polyhaven.com/license). Cropped, recolored and composited with authored wear, substrate masks, optics and markings for the field kit.

**Recordings:** Freesound, CC0 releases listed by Openverse. Aircraft recordings drive the passes; edited thunder, air, tools and metal form the fictional effects.

| Sound | Recordist |
|---|---|
| [Bi-plane flyby](https://freesound.org/s/648720/) | itinerantmonk108 |
| [Helicopter Flyby](https://freesound.org/s/534855/) | m_cel |
| [Thunder Clap](https://freesound.org/s/672776/) | DaniloSFX |
| [Thunder Clap And Rumble #2](https://freesound.org/s/469612/) and [Deep Whoosh #1](https://freesound.org/s/351256/) | Kinoton |
| [Metallic latch release](https://freesound.org/s/481789/) | Crinkem |
| [Compressed Air-Burst Group-8](https://freesound.org/s/753112/) | wavecal22 |
| [whip02](https://freesound.org/s/72190/) | snowflakes |
| [Electric Drill](https://freesound.org/s/262213/) | stomachache |
| [Metal Impact](https://freesound.org/s/530486/) | Rickplayer |
| [Ratchet drill – Tighten fast and short](https://freesound.org/s/386209/) | ldezem |
| [Gas mask breathing](https://freesound.org/s/718626/) | JoMungus |
| [Minigun Fire](https://freesound.org/s/500304/) and [Minigun Motor Loop](https://freesound.org/s/500198/) | Bratish |
| [Cannon Shot](https://freesound.org/s/187767/) — distant artillery discharge | qubodup |
| [Cannon explosion sound](https://freesound.org/s/621000/) — shell impact | SamsterBirdies |
| [R12-28-Cannon Shot and Whistling](https://freesound.org/s/486026/) — isolated approach whistle | craigsmith |
| [Whistle and Explosion Single_Firework](https://freesound.org/s/336008/) — rocket whistle, before the explosion | Rudmer_Rotteveel |

Rebuild from the workspace: `python tools/generate_field_assets.py` (NumPy, Pillow); `python tools/generate_strike_media.py --attack-audio` (also SciPy and SoundFile with MP3 decoding). Source downloads are cached outside the project; set `FIELD_MEDIA_CACHE` to override the cache directory.

## Grenade viewmodel Foley

| Cue in the addon | Recording | License |
|---|---|---|
| Fabric on draw, grip, reach, wind-up and recovery | [Cloth Flapping On A Clothesline Thickly](https://pixabay.com/sound-effects/household-cloth-flapping-on-a-clothesline-thickly-6025/), leonelmail | [Pixabay Content License](https://pixabay.com/service/license-summary/) |
| Light metal taps, scrape and release | Edited excerpts of the field kit's existing Freesound mixes using Crinkem, ldezem, Rickplayer and snowflakes recordings listed above | CC0 1.0 |

The original downloads are separate from the addon. The shipped WAV files are short cut, filtered and leveled cues for the first-person sequence.


## Combined FPS clothing and gloves

Sleeves, cuffs, folds, UV and original fabric textures: [Hand With Gloves](https://sketchfab.com/3d-models/hand-with-gloves-a55a1444b87a4e23a9f43db29df8c51f) by [JUST (teenjust500)](https://sketchfab.com/teenjust500), licensed [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Adapted to the existing FPS skeleton; original black color and normal textures, derived missing roughness. Original geometry detail, UV and source textures retained in the authoring archive.

Gloves: [Tactical Combat Gloves 3D Model](https://sketchfab.com/3d-models/tactical-combat-gloves-3d-model-fda69c63c472449f8ded80a9e6d91562) by [Exactly (txyrm70)](https://sketchfab.com/txyrm70), licensed [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Adapted through seam welding, hand separation, fitting, skinning and derived matte roughness/micro-normal maps; black color variant preserves the original texture detail, with the original JPEG archived unchanged.

## Ground weapons – Light Mortar

[Ww2-mortar](https://sketchfab.com/3d-models/ww2-mortar-20ff1ac99a9341479bcfb09c01893045) by [Ara_my45yt](https://sketchfab.com/Ara_my45yt), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Source GLB via Allen Institute Objaverse. Adapted scale, axes, pivots, separate moving bipod and tube, split PBR channels. Audio from ElevenLabs SFX v3, mixed for Satellite BASE.

[Mortar](https://sketchfab.com/3d-models/mortar-ac1f2db7b95444af8785989a75afe6fb) by [pablosanco](https://sketchfab.com/pablosanco), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). Source GLB via Allen Institute Objaverse. Adapted scale, axis and UVs, combined four materials into one atlas for the mortar loading animation.

## Ground weapons - Browning M2, Flak 88 and AGS-17

[M2 Browning Machine Gun](https://sketchfab.com/3d-models/m2-browning-machine-gun-70a737b00d7643978a1884fa026e56c4) by Ajay Kumar (https://sketchfab.com/arvansajay), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). GLB via Allen Institute Objaverse. Scale and UV edits, combined PBR atlas, moving feed, bolt, box and elevated tripod head.

[Flak 88](https://sketchfab.com/3d-models/flak-88-9964ac04156c44faa1b0a6df48308e8e) by shamanoff (https://sketchfab.com/shamanoff), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). GLB via Allen Institute Objaverse. PBR atlas, unfolded stabilizers, stowed travel clamp, separated recoil and aiming groups, view aligned to original upper post.

[AGS-17 Plamya](https://sketchfab.com/3d-models/ags-17-plamya-fbx-c1d507d1b4dc40ef91809ee64dc9dd5b) by Jeyhun1985, [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The receiver, controls, barrel and tripod were optimised, regrouped for animation and given new surface finishes and markings. The Satellite BASE version has a new scope and animated feed.

[AGS-17](https://sketchfab.com/3d-models/ags-17-fa3012ff0a4446f0bc4924ad07d7109d) by [SiMaI](https://sketchfab.com/SiMaI), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The drum and optic mount were adapted, repositioned and refinished. Both source models were obtained through the Allen Institute's Objaverse.

The AGS-17 shot and impact, breech, reload, ejection, projectile approach, debris and remote drone sounds combine original ElevenLabs sound effects with edited material from the Satellite BASE sound library.

## Anti-aircraft mounts and reload effects

[20mm Oerlikon](https://sketchfab.com/3d-models/20mm-oerlikon-b09003e21521434eb554e3d6f75ced3d) by [PaintedTarget](https://sketchfab.com/PaintedTarget), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). GLB via Allen Institute Objaverse. Adapted scale, shield and gun pivots, detachable drum, sight alignment, recoil, UVs and finishes.

[2cm Vierlingflak - 38 ww2](https://sketchfab.com/3d-models/2cm-vierlingflak-38-ww2-8d9a764879a745a696af01d83e37736a) by [DFS studio](https://sketchfab.com/DFS_studio), [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). GLB via Allen Institute Objaverse. Rest pose correction, mesh cleanup, separated turntable, magazines and four recoil groups, UVs and finishes.

Browning M2 sight and feed animation updated from the credited Ajay Kumar model. Twin AA feeds separated from the original mount. New shot and magazine drop sounds mixed from existing Satellite BASE audio.

## Cross-pack moving parts

Adaptations of [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) assets from the companion packs include separation of covers, levers and breech parts, new pivots, UV retention and converted materials.

- Maxim ammunition box — [MG08 Ammo Box - WW1](https://sketchfab.com/3d-models/a8cc0085ca024f77be1a4b5505d04e65) by MrJamieMcC
- Browning M1919A4 — [Browning M1919 machine gun](https://sketchfab.com/3d-models/browning-m1919-machine-gun-3cb12ac3b5564ae8ae87732a7dc6a5da) by Melvin Stubbe (https://sketchfab.com/MelvinEbbuts)
- PKM on Tripod — [PKM Machine Gun](https://sketchfab.com/3d-models/pkm-machine-gun-79bc67a78b434e65950f0257fe5f09a5) by Li Zheng (https://sketchfab.com/futureoverhope)
- PaK 40 — [Pak 40 & Zis 3 / Anti-Tank Gun](https://sketchfab.com/3d-models/pak-40-zis-3-anti-tank-gun-cb0bc9257b334483ae8e72c1adb96da7) by Sellpet (https://sketchfab.com/Sellpet)
- BL 8-inch Mk V — [Bl 8 Artillery Howitzer MkV](https://sketchfab.com/3d-models/bl-8-artillery-howitzer-mkv-c5ca6e1fa2dd4bda8138c0d3bf446147) by Zanderart (https://sketchfab.com/Zanderart)
- Heavy Field Gun 1917 — [WW1 Artillery](https://sketchfab.com/3d-models/ww1-artillery-4ee955fda8db4a2ea9e6a5fe7beded21) by Lukas Bobor (https://sketchfab.com/LukasBobor)

The FPV receiver noise and revised explosion debris layer use edited Satellite BASE sound assets.
