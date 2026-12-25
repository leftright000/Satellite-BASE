[![Satellite BASE](docs/media/banner.jpg)](https://leftright000.github.io/Satellite-BASE/)

# Satellite BASE for s&box

Fly six aircraft, deploy ten ground weapons or call in support from a live drone feed. The same controllers power independent Workshop packs.

**[Workshop](https://steamcommunity.com/sharedfiles/filedetails/?id=3859170002) · [Player guide](https://leftright000.github.io/Satellite-BASE/) · [Build a pack](https://leftright000.github.io/Satellite-BASE/#studio) · [Report a bug](https://steamcommunity.com/workshop/filedetails/discussion/3859170002/613216824214028521/) · [Discord](https://discord.gg/T9UDtucRT)**

## Play

Enable Satellite BASE in **Sandbox** and open **Q → Satellite BASE**. Only the base is needed for the equipment in the [field guide](https://leftright000.github.io/Satellite-BASE/#gear). [Optional packs](https://leftright000.github.io/Satellite-BASE/#packs) add their own models and cards.

## Build a first item

[Download Content Studio 1.0](https://leftright000.github.io/Satellite-BASE/ST-BASE-Content-Studio-1.0.zip) or use the [studio](studio/) folder with Python 3.10+ and Tk. Run these commands from the repository root in a fresh checkout.

~~~sh
python studio/st_sdk.py create mortar ./my_range --pack my_range --item demo_mortar --title "Training Mortar" --author Studio --set ServiceTime=4.5
python studio/st_sdk.py check ./my_range
~~~

Compare your output with [the example project](examples/training/). Choose your own IDs before publishing. Open its .sbproj in the s&box editor and test with Satellite BASE mounted in Sandbox.

* [Studio manual](studio/README.md) · [Руководство на русском](studio/STUDIO_RU.md)
* [Card and catalog discovery](scripts/stcontent.csx) · [Spawn menu](scripts/satelliteequipmentpage.csx)
* [Flight](scripts/aircraft/aircraftcontroller.csx) · [Ground weapons](scripts/satellitegroundweapon.csx) · [Tracked vehicles](scripts/sttrackedvehicle.csx) · [Drones](scripts/stremotevehicle.csx)
* [Drone camera](scripts/satellitemapsystem.csx) · [Support calls](scripts/satellitestrikesystem.csx) · [Bomb effects](scripts/satellitebombdisplay.csx)

## Scope and credits

The scripts directory mirrors the Breen scripts from Workshop item 3859170002. Install the Workshop item for game assets and runtime components. Keep the base controllers in one place. A content pack should ship its own resources and reference Satellite BASE. Third-party assets retain their individual terms. [Credits](docs/credits.md).
