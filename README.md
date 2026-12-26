# Satellite BASE

Scripts and authoring tools for the [s&box Sandbox addon](https://steamcommunity.com/sharedfiles/filedetails/?id=3859170002).

[Player guide](https://leftright000.github.io/Satellite-BASE/) · [Create a pack](https://leftright000.github.io/Satellite-BASE/#studio) · [Report a bug](https://steamcommunity.com/workshop/filedetails/discussion/3859170002/613216824214028521/)

## Play

Enable Satellite BASE in Sandbox and open **Q → Satellite BASE**. The [six expansion packs](https://leftright000.github.io/Satellite-BASE/#packs) are optional. Install the Workshop item for game models, sounds and materials.

## Create a pack

[Download Content Studio](https://leftright000.github.io/Satellite-BASE/ST-BASE-Content-Studio-1.0.zip) or run `python studio/st_sdk.py gui` from the repository root with Python 3.10+ and Tk.

To generate and validate a sample project from the command line, run the following in a fresh checkout.

```sh
python studio/st_sdk.py create mortar ./my_range --pack my_range --item demo_mortar --title "Training Mortar" --author Studio --set ServiceTime=4.5
python studio/st_sdk.py check ./my_range
```

Open the generated `.sbproj` in the s&box editor and test with Satellite BASE enabled. Choose unique pack and item IDs before publishing. Ship your assets in a separate addon and list Satellite BASE under Required Items.

[Studio manual](studio/README.md) · [На русском](studio/STUDIO_RU.md) · [Example project](examples/training/)

## Source

The [Breen scripts](scripts/) mirror the base Workshop release.

- [Content discovery](scripts/stcontent.csx) and [spawn menu](scripts/satelliteequipmentpage.csx)
- [Aircraft](scripts/aircraft/aircraftcontroller.csx), [tanks](scripts/sttrackedvehicle.csx) and [drones](scripts/stremotevehicle.csx)
- [Ground weapons](scripts/satellitegroundweapon.csx), [support calls](scripts/satellitestrikesystem.csx) and [bomb effects](scripts/satellitebombdisplay.csx)

Third-party assets retain their original licenses. [Base credits](docs/credits.md) · [Pack credits](docs/pack-credits.md)
