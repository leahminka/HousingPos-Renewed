# HousingPos Renewed — English documentation

This document is an English translation of the former Chinese README, retained so users who relied on that document can still find its installation and usage notes.

HousingPos Renewed is a Dalamud plugin that reads and saves Final Fantasy XIV housing furniture position presets. It can save the current furniture arrangement and apply a saved preset later.

## Installation

Add this exact custom repository URL in Dalamud settings under Experimental → Custom Plugin Repositories:

`https://raw.githubusercontent.com/leahminka/HousingPos-Renewed/master/pluginmaster.json`

In game, enter `/hous` to open the configuration window.

## Instructions

Clear the furniture list before entering the room when you want to capture a fresh arrangement. After opening the **Housing-Indoor Furnishings** page, the plugin reads the furniture list automatically.

**Preview:** Enable **Preview**, leave the house, and enter it again to apply the selected decoration plan locally. To disable preview, leave the house before switching it off. The preview is client-side and does not permanently place furniture on the server.

**Native placement:** Enter Rotate Furniture mode, select the matching in-game furniture, then click **Set** beside its saved layout entry. **Set All** matches saved entries to furniture already placed in the house and applies their positions sequentially. The placement interval is configurable, and an active Set All operation can be cancelled.

## Importing and exporting a whole house

- **Copy:** Copies the furniture list to the clipboard. This is useful for shopping and inventory planning; use Import and Export to save position presets.
- **Export:** Exports the furniture position preset to the clipboard.
- **Import:** Imports a furniture position preset from the clipboard.

## Creating and exporting furniture groups

- Click **Group** to enter group-selection mode and add furniture to the group. The first item is the base item; the other items are stored using coordinates relative to it.
- When selection is complete, toggle group mode off. The selected furniture is attached to the base item's data, and the group can then be exported using **Single Export**.
- Enable **Single Export** to export an individual furniture item or a group separately.
- To reposition a group, change the base furniture's X/Y/Z/rotation values. The remaining furniture positions are recalculated relative to the base item. The remaining furniture positions are recalculated relative to the base item.

## On-screen drawing

Enable **Draw on screen** to display furniture markers. You can set a drawing distance; zero means unlimited distance.

## Cloud upload and download

Cloud Upload and Cloud Download work similarly to whole-house Export and Import. The server address can be changed in the cloud interface. You can host a compatible service using [BackendForHousingPos](https://github.com/lclichen/BackendForHousingPos).

The original documentation recommended IMEPlugin for Chinese text input. The renewed interface is English-only, so that recommendation is no longer required for the plugin UI.

Optional cloud metadata may include a location, house type, tags (including custom tags), and uploader name. Anonymous upload is available.

## FAQ

**Can this plugin retrieve another player's furniture preset?**

No. The plugin can only read the furnishing list of a house where your character has decorating permission.
