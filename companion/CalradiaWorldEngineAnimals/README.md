# Calradia World Engine: Animals (by Artem)

Animals by Artem (ArtemsHunts), used with permission: his red deer, wild boar and wolf (and the brown bear, not yet in
the world), with their skeletons, animations and sounds, from ArtemsHunts v1.2.0. With this module ticked, the deer,
boar and wolves you meet and hunt in Open World Bannerlord are Artem's, not the old stand-ins (a horse, a hog, a dog).

- **To use it:** in the game's launcher (Singleplayer > Mods), tick "Calradia World Engine: Animals (by Artem)" along
  with "Open World Bannerlord".
- **To turn it off:** untick it, or add the line `wildlife_artem_animals=0` to Open World Bannerlord's
  `battle_settings.txt`. Either way the stand-ins come back.
- **If you also play ArtemsHunts,** tick only one of the two: both carry the same animals. ArtemsHunts itself needs
  Artem's ArtemCore module ticked as well (his code is built on it). Without it the game stops at start-up with
  "ArtemsHunts could not be loaded correctly." This module needs neither.
- Like ArtemsHunts, this module replaces five of the game's own resources with Artem's versions: the village pig's
  walk and trot, a standing idle, the bow-command gesture and a fur material. Side by side in our tests they looked
  the same as the game's own.
- It holds no code: Artem's asset pack (`AssetPackages/cwe_artem_animals.tpac`), his sounds, and data files of ours
  that name his animals under `cwe_artem_` ids.

For developers: the data files are made by `tools/assets/artem/make_artem_xml.py` from his XML. The pack and the sounds
come from a checked local copy (the pack is 184 MB, not in the repository). `tools/assets/artem/stage_artem_animals.ps1`
stages it for test runs, and `tools/package/stage_alpha.py --with-companion` puts it in a release zip.
