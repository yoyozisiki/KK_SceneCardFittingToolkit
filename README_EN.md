[简体中文](README.md) | [English](README_EN.md)

# Scene Card Fitting Toolkit

A plugin for Koikatsu Sunshine (KKS) CharaStudio.

The sole entry point for creating scene card sets, integrating the functionality of other plugins.

## 1.Automatically select multiple scene cards for import and replace female character cards

The toolkit corrects unambiguous uncensor GUID casing in memory when loading scenes. A male character with BP target constraints and no explicit selection uses BP SoS if installed. Native Studio loads are unaffected.

For a female BP entry target, missing `bp.profundis_nt` uses installed `BP.profundis`. Missing `bp.sac_innie`, `bp.sac_innie_nt` and `bp.sac_clit2` use installed `BP.innie`. A replacement with no body selection inherits the scene BP body. Substitutions can change appearance.

1. Global skin applies the template’s Material Editor edits to the existing body and face materials, including edited textures.
2. Removes mosaic, guide spheres, guide shadows, and static text overlays from scene cards
3. Selects the primary character card and secondary preset character card; if a scene card displays multiple female characters, the primary character card takes precedence for replacement; if not specified, the secondary preset character card is selected
4. Replace character cards hidden and then displayed in the timeline with the same card
5. Remove the new node binding caused by the J694 bone sphere after replacing the female character
6. Limit lighting for female characters in scene cards
7. Add transparency processing for male characters, skipping specific parts
8. Enable specified clothing and parts from the character card
9. Specify the character card’s body type, limit height, and determine whether the skeleton follows the female character in the scene card
10. Specify the preview after the scene card is replaced

## 2.Merge after rendering each scene card frame by frame

1. Align replays in the timeline when shorter than the specified duration
2. Apply fade-in/fade-out effects for the specified duration
3. Compatibility with kkreshade-dlssnr
4. Addresses Charastudio memory growth issues; automatically saves export progress; resumes after restarting the game
5. Pause, Exit

The export window has tabs for scenes, characters, global skin, export settings and shortcuts. Part hiding is at the bottom of Export settings. Native preview loads the first checked scene as is. Replace preview runs the existing preview workflow on that scene. Neither records video. Select balanced random assignment under Characters. Export settings include a numeric speed multiplier and H.265. Defaults are 1× and H.264.

## 3.Keyboard Shortcuts

Click a binding in Shortcuts and press a key or combination to save it. Esc cancels. Default restores that binding. For folders, choose Ctrl, Shift or Alt with left click. The defaults are listed below.

1. O loads the previous card and P loads the next in natural filename order. Both wrap within the current folder and skip reloading a lone card. In native mode, repeated presses run in order. Outside export, Esc clears pending switches and lets the current load finish. Selecting a card manually supersedes queued switches. By default these shortcuts only load the scene. Enable Replace female under Shortcuts to run the full preview workflow with female replacement enabled for that load. Export settings stay unchanged. Further switches are ignored during preview.
2. Ctrl+Y to back up and overwrite the current scene card
3. Esc to pause or resume export
4. Ctrl+Left Click to select all scene cards and character card folders

Clear removes all checks across folders and search results in the scene list or secondary character picker. It keeps the current folder, main character and last export queue.

### Host Program

Koikatsu Sunshine / CharaStudio © Illusion. This project has **no affiliation whatsoever** with its developer or publisher and does not contain any of the game’s resource files.

## License

**Commercial use is strictly prohibited.** See [LICENSE](LICENSE) for details.

- ✅ Free to download, use, and share the original compressed package / original repository link
- ✅ Modify it for personal use (modified versions are for personal use only)
- ❌ Selling in any form, paid downloads, paywalls, membership-only access, or bundled sales
- ❌ Uploading to any cloud storage service or website that requires payment, viewing ads, or earning points to download
- ❌ Using it for live-streaming tips, accepting commissions to create custom versions, or as part of a product

If you obtained this plugin through a paid channel, you have been scammed—please request a refund and report the seller.

---
