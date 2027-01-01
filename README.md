# HousingPos Renewed

A cloud-based housing layout tool for Final Fantasy XIV. Upload layouts, browse and download shared designs, then save, import, export, preview layouts inside your own house in real time, or place furniture in-game.

A re-imagining of [Bluefissure's HousingPos](https://github.com/Bluefissure/HousingPos), maintained by leahminka.

## Features

- Upload housing layouts to the HousingPos Renewed cloud server, with tags and housing size/type.
- Browse and download shared layouts, with search, category and size filters, and sorting.
- Save, import, and export complete furniture layouts.
- Export layouts as MakePlace-compatible JSON files.
- Preview layouts inside your own house in real time before making permanent changes.
- Place individual furniture pieces or use **Set All** to apply a saved layout.
- Group furniture and keep child-item positions relative to the group.
- Search furniture, adjust positions and rotation, and draw furniture markers on screen.
- Build a housing material list using your inventory, with recipe details and optional Artisan integration.

## Installation

1. Start FFXIV with Dalamud enabled.
2. Open Dalamud settings with `/xlsettings`.
3. Go to **Experimental → Custom Plugin Repositories**.
4. Add this repository URL:

   `https://raw.githubusercontent.com/leahminka/HousingPos-Renewed/master/pluginmaster.json`

5. Save, open the Plugin Installer, and search for **HousingPos Renewed**.

Once added, updates are delivered through Dalamud using the same repository.

## Cloud layouts

Cloud uploads are available again through a cloud server set up and maintained for HousingPos Renewed. Upload layouts to share them, or browse and download layouts already on the server.

## Preview

Preview lets you see a saved layout inside your own house in real time, directly in your game client. It does not make permanent changes to the actual house or show the preview to other players. Preview support depends on the current game version and the plugin's housing hook.

## Compatibility

HousingPos Renewed is a Dalamud plugin targeting API level 15. A compatible FFXIV and Dalamud installation is required. Cloud uploads and downloads use the HousingPos Renewed server.

## Credits

- **Original author:** [Bluefissure](https://github.com/Bluefissure/HousingPos)
- **Maintainer:** [leahminka](https://github.com/leahminka)
- **Native placement reference:** [ReMakePlace](https://github.com/ReMakePlace/plugin)
- **Cloud backend:** [BackendForHousingPos](https://github.com/lclichen/BackendForHousingPos)
