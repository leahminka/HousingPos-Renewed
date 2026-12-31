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

## Features

- Read the furniture list from a house where your character has decorating permission.
- Copy furniture lists for shopping and planning.
- Export and import complete furniture position presets.
- Save and restore furniture positions.
- Organize furniture into groups and maintain child-item positions relative to a group's base item.
- Draw furniture markers on screen and adjust furniture coordinates.
- Preview a proposed arrangement locally through the client-side housing-load hook.
- Browse and import layouts from a compatible HousingPos cloud service.
- Search cloud layouts by name and tag.
- Filter cloud layouts by the fixed categories **Apartment**, **Small**, **Medium**, and **Large**.
- Sort cloud layouts by **Oldest**, **Newest**, **A-Z**, or **Z-A**.

## Basic usage

1. Install the plugin and enter a house where your character has decorating permission.
2. Open the plugin window with `/xhouse`.
3. Open the housing furnishing interface and the **Housing-Indoor Furnishings** page to let HousingPos read the furniture list.
4. Use **Export** to copy a complete position preset, or **Import** to load a previously exported preset from the clipboard.
5. Use **Copy** when you only need a furniture shopping list; this is different from exporting a position preset.

To capture a fresh furniture list, clear the current list before opening the furnishing page.

## Local housing preview

Preview mode applies a saved decoration plan during the local client's housing-load process. To use it, enable **Preview**, leave the house, and enter it again so the preview can be applied during loading.

To disable preview, leave the house first and then turn **Preview** off.

Preview is client-side only. It does not submit furniture placements to the game server or permanently change the actual house. Other players do not see your local preview. The server-side arrangement remains unchanged when the local preview is no longer applied.

Preview depends on a client-side game hook and may be unavailable if the required game signature cannot be found after a game update. In that case, the plugin disables the preview control rather than claiming that preview is active.

## Cloud layouts

Use **Cloud Upload** to share the current layout and **Cloud Download** to browse layouts from the configured HousingPos-compatible service. The import window supports combined name and tag searches, one of four fixed category filters, and compact sorting controls.

The **Apartment**, **Small**, **Medium**, and **Large** category filters match those exact category labels in a layout's cloud tags. Other tags remain available through tag search and do not become additional categories.

Cloud upload and download require a compatible backend. You can configure the server address in the plugin's cloud interface. One available backend implementation is [BackendForHousingPos](https://github.com/lclichen/BackendForHousingPos). Cloud services are optional; only upload layouts to a server whose operator you trust.

The Oldest/Newest options use the order supplied by the cloud service: the service returns oldest layouts first and newest layouts last. Newest simply reverses that returned order. No upload timestamps are required.

## Furniture groups and on-screen markers

Use **Group** to enter group-selection mode. The first selected furniture item becomes the base item; the remaining selected items are stored relative to it. Finish selection by toggling group mode off. When repositioning a group, change the base item's coordinates or rotation; child positions are recalculated relative to the base.

Enable **Draw on screen** to display furniture markers. The drawing distance can be adjusted; zero means unlimited distance. **Undo** restores the most recently hidden marker.

## Compatibility and limitations

- HousingPos Renewed is a Dalamud plugin for Windows and targets Dalamud API level 15.
- The plugin requires a compatible FFXIV/Dalamud environment.
- HousingPos can only read furniture from a house where your character has decorating permission.
- Cloud features depend on the availability and compatibility of the configured backend.
- Local preview is not a server-side placement tool and does not permanently change the house.
- Optional BDTHPlugin integration requires BDTHPlugin to be installed and configured separately.

## Building from source

Requirements:

- Windows development environment supported by Dalamud.
- .NET 10 SDK.
- Dalamud API 15 development dependencies provided by `Dalamud.NET.Sdk`.

Build the solution:

```powershell
dotnet build HousingPos.sln --configuration Release
```

The repository includes a GitHub Actions workflow that builds and packages the plugin.

## Credits

- **Original author:** [Bluefissure](https://github.com/Bluefissure/HousingPos)
- **Maintainer:** leahminka
- **Optional placement integration:** [BDTHPlugin](https://github.com/LeonBlade/BDTHPlugin)
- **Compatible cloud backend:** [BackendForHousingPos](https://github.com/lclichen/BackendForHousingPos)

HousingPos Renewed is a community-maintained continuation of HousingPos. The original creator is credited above; the continuation is maintained by leahminka.

<!-- [release] Publish HousingPos Renewed v1.4.7 cloud import UI improvements -->
