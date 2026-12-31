# HousingPos Renewed

HousingPos Renewed is a Dalamud plugin for managing Final Fantasy XIV housing furniture layouts. It can read a furnishing list, save and restore layout presets, organize furniture into groups, draw layout markers on screen, and preview a saved decoration plan.

This project is maintained by **leahminka** with permission from the original author, **Bluefissure**. It is a community-maintained continuation of HousingPos. The plugin's internal name remains `HousingPos` so existing plugin configuration can be retained.

## Features

- Read furniture from a house you are authorized to decorate.
- Copy the furniture list for shopping, or export and import complete position presets.
- Save and restore furniture positions.
- Group furniture and preserve child-item positions relative to a group's base item.
- Preview a decoration plan through the plugin's client-side housing-load hook.
- Draw furniture markers on screen and adjust item coordinates.
- Optional BDTHPlugin integration.
- Upload and download layouts through a compatible HousingPos cloud backend.

## Install

The project can be built with the official Dalamud SDK. See [Building from source](#building-from-source).

For in-game use, install the packaged plugin through a Dalamud plugin repository that distributes this project. Merely adding this source-code repository as a custom plugin repository will not install it; a Dalamud repository needs a correctly generated plugin manifest and package.

Use `/xhouse` in-game to open the plugin window.

## Install through a custom Dalamud repository

After the first tagged release has been published, add this repository URL in-game:

```
https://raw.githubusercontent.com/leahminka/HousingPos-Renewed/renewed/english-and-build/pluginmaster.json
```

Open `/xlsettings`, go to **Experimental**, paste the URL into **Custom Plugin Repositories**, save, and refresh or reopen the plugin installer. The build workflow publishes a release package for an explicitly tagged version. The current verified release is listed on the [Releases page](https://github.com/leahminka/HousingPos-Renewed/releases).

## Basic workflow

1. Open the housing furnishing interface and allow HousingPos to read the furniture list.
2. Use **Export** to copy a position preset, or **Import** to load a previously saved preset.
3. Enable **Preview** in the plugin window.
4. Leave the house and enter it again so the preview can be applied during the housing load.
5. To turn preview off, leave the house first and then disable **Preview**.

Preview is implemented by intercepting the housing load on the local client. It is intended to display a proposed arrangement for evaluation, not to submit furniture placements to the game server or permanently alter the actual house. Other players do not receive your local preview. The actual in-game arrangement remains unchanged when the preview is no longer applied.

**Important:** HousingPos can only read the furniture list of a house where your character has decorating permission. It cannot retrieve another player's private layout without that access.

## Furniture lists and presets

- **Copy** copies the furniture list for shopping and inventory planning. It is not a saved position preset.
- **Export** copies furniture positions to the clipboard.
- **Import** reads a previously exported position preset from the clipboard.
- Clear the furniture list before entering the room if you need to capture a fresh list. Open the **Housing-Indoor Furnishings** page to trigger the read.

## Furniture groups

Use **Group** to enter group-selection mode. The first selected furniture item becomes the base item; the remaining items are stored relative to it. Finish the selection by toggling the group mode off. Enable **Single Export** to export an individual item or a grouped arrangement.

When repositioning a group, change the base item's X/Y/Z/rotation values. Child furniture positions are recalculated relative to the base item.

## On-screen drawing

Enable **Draw on screen** to display furniture markers. The drawing distance can be adjusted; a value of zero means unlimited distance. The **Undo** control restores the most recently hidden marker.

## Cloud layouts

**Cloud Upload** and **Cloud Download** use the configured HousingPos-compatible backend. You can configure a different server address in the cloud interface. Operators can host their own backend using [BackendForHousingPos](https://github.com/lclichen/BackendForHousingPos).

Cloud services are optional. Do not upload layouts to a server unless you trust its operator.

## Integrations

- [BDTHPlugin](https://github.com/LeonBlade/BDTHPlugin): optional placement integration.
- [BackendForHousingPos](https://github.com/lclichen/BackendForHousingPos): backend implementation for cloud layout sharing.

## Building from source

Requirements:
- Windows development environment supported by Dalamud.
- .NET 10 SDK.
- Dalamud API 15 development dependencies supplied by `Dalamud.NET.Sdk`.

Build the solution:

```powershell
dotnet build HousingPos.sln --configuration Release
```

The repository includes a GitHub Actions workflow to build the project on pushes and pull requests.

## Project identity

- Display name: **HousingPos Renewed**
- Internal name: `HousingPos` (kept for existing configuration compatibility)
- Original project: [Bluefissure/HousingPos](https://github.com/Bluefissure/HousingPos)

Maintainer: **leahminka**. Original author: **Bluefissure**. This continuation is maintained and redistributed with permission from the original author. That permission is specific to this project and should not be treated as a general license for unrelated reuse.


<!-- [release] Publish HousingPos Renewed v1.4.5 cloud browser improvements -->
