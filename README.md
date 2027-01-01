# HousingPos Renewed

HousingPos Renewed is a Dalamud plugin for **Final Fantasy XIV** that helps you read, organize, save, restore, share, and locally preview housing furniture layouts. It is a community-maintained continuation of the original HousingPos project.

Maintained by **leahminka**, with credit to the original author **Bluefissure**. The internal plugin name remains `HousingPos` to preserve compatibility with existing plugin configuration.

## Installation

### Install through Dalamud

1. Start FFXIV with Dalamud enabled.
2. Open Dalamud settings with `/xlsettings`.
3. Select the **Experimental** tab.
4. Find **Custom Plugin Repositories**.
5. Add this exact repository URL:

   `https://raw.githubusercontent.com/leahminka/HousingPos-Renewed/master/pluginmaster.json`

6. Save the settings.
7. Open the Dalamud Plugin Installer.
8. Refresh the plugin list, or close and reopen the installer if needed.
9. Search for **HousingPos Renewed** and select **Install**.

**Important:** Use the raw `master/pluginmaster.json` URL above. Do not enter the GitHub repository homepage, README page, or Releases page as the custom repository URL.

### Updating

After installing the custom repository, future releases are delivered through Dalamud. Open the Plugin Installer and refresh the list to check for an available update. You do not need to add a different repository URL for each release.

## Latest maintenance update

Version 1.5.9 republishes the corrected Dependencies dropdown as a new version so existing installations can detect the update. Version 1.5.8 added a compact Dependencies dropdown linking to Artisan, DisPlace, and ReMakePlace. MakePlace is not listed as a dependency. Version 1.5.7 removed the GatherBuddy Reborn integration while retaining the native housing-material list and Artisan crafting-list integration. Version 1.5.3 added Private Chambers classification and MakePlace-compatible `.json` export.

## Features

- Read the furniture list from a house where your character has decorating permission.
- Copy furniture lists for shopping and planning.
- Export and import complete furniture position presets.
- Export the loaded furniture layout as a MakePlace-compatible `.json` file using **Export → Export as File**. This is a file-format compatibility feature, not a dependency on the defunct MakePlace plugin.
- Create a native material shopping list with consolidated furniture requirements, recipe expansion, and inventory counts.
- Send crafting recipes to Artisan through its optional IPC integration.
- Save and restore furniture positions using native placement, without requiring BDTH.
- Apply an entire saved layout with **Set All**, including one-to-one matching for duplicate furniture, sequential placement, progress, and cancellation.
- Search the loaded furniture list by name, including grouped child furniture.
- Organize furniture into groups and maintain child-item positions relative to a group's base item.
- Draw furniture markers on screen and adjust furniture coordinates.
- Preview a proposed arrangement locally through the client-side housing-load hook.
- Browse and import layouts from a compatible HousingPos cloud service.
- Search cloud layouts by name and tag, including housing district names in the location field.
- Filter cloud layouts by **Size**: **All**, **Apartment**, **Private Chambers**, **Small**, **Medium**, and **Large**; unclassified legacy layouts remain visible.
- Sort cloud layouts by **Oldest**, **Newest**, **A-Z**, or **Z-A**.

## Basic usage

Open HousingPos Renewed with `/hous` while inside a house where you have decorating permission.

## Preview

Preview lets you view a saved layout locally. Enable **Preview**, leave the house, and enter it again. Preview remains active while enabled; leave the house and disable **Preview** to restore your original house.

Preview is local to your game client. It does not change the actual house or show the preview to other players. Availability depends on the current game version and the plugin's housing-load hook.

## Cloud layouts

**Cloud Upload** and **Cloud Download** let you share layouts with, or retrieve layouts from, a compatible cloud service. Cloud access is optional and requires a working backend. Only use a cloud service you trust.

## Groups and markers

The plugin includes furniture grouping and on-screen furniture markers. These tools are available from the main plugin window.

## Compatibility

HousingPos Renewed is a Dalamud plugin targeting API level 15. It requires a compatible FFXIV and Dalamud installation. Some features, including cloud access and local preview, depend on external services or game-version-specific functionality.

## Credits

- **Original author:** [Bluefissure](https://github.com/Bluefissure/HousingPos)
- **Maintainer:** [leahminka](https://github.com/leahminka)
- **Native placement reference:** [ReMakePlace](https://github.com/ReMakePlace/plugin) (adapted with permission from its creator).
- **Cloud backend project:** [BackendForHousingPos](https://github.com/lclichen/BackendForHousingPos)

HousingPos Renewed is a community-maintained continuation of the original HousingPos project.


<!-- [release] Publish HousingPos Renewed v1.5.2 audit fixes -->

<!-- [release] Publish HousingPos Renewed v1.5.3 -->

<!-- [release] Publish HousingPos Renewed v1.5.5 -->
