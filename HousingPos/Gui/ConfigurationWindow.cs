using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Dalamud.Plugin;
using Dalamud.Game.Text;
using Dalamud.Bindings.ImGui;
using HousingPos.Objects;
using System.ComponentModel.DataAnnotations;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System.Numerics;
using System.Reflection;
using Lumina.Excel.Sheets;
using Dalamud.Interface;
using Dalamud.Interface.Utility;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using Dalamud.Interface.ImGuiFileDialog;
using Dalamud.Utility;
using Dalamud.Logging;
using Dalamud.Interface.Textures;

namespace HousingPos.Gui
{
    public class ConfigurationWindow : Window<HousingPos>
    {

        public Configuration Config => Plugin.Config;
        private Localizer _localizer;
        private string CustomTag = string.Empty;
        private readonly List<string> SelectedUploadTags = new();
        private readonly List<string> CustomUploadTags = new();
        private const string HouseTypeTagPrefix = "__housingpos_housetype=";
        private const string InteriorStyleTagPrefix = "__housingpos_interiorstyle=";
        private static readonly string[] InteriorStyles = { "Riviera", "Glade", "Oasis", "Far Eastern", "Highland", "Minimalist", "Dark Minimalist" };
        private static readonly string[] UploadTagOptions = { "Whole House", "Far Eastern", "Modern", "Plants", "Loft", "Cartoon Style" };
        private static readonly string[] UploadHouseTypes = { "Apartment", "Private Chambers", "Small", "Medium", "Large" };
        private string ImportNameSearch = string.Empty;
        private string FurnitureSearch = string.Empty;
        private string ImportTagSearch = string.Empty;
        private string ImportCategory = string.Empty;
        private string ImportInteriorStyle = string.Empty;
        private int ImportSortMode = 0;
        private readonly Dictionary<uint, uint> iconToFurniture = new() { };
        private readonly FileDialogManager fileDialogManager = new();
        private string materialListStatus = string.Empty;
        private string numericEditControlId = null;
        private bool focusNumericEditControl = false;
        private bool transformSavePending = false;
        private bool transformInputDeactivatedThisFrame = false;
        private IntPtr lastGameSelectedTransformItemPointer = IntPtr.Zero;

        public ConfigurationWindow(HousingPos plugin) : base(plugin)
        {
            _localizer = new Localizer("en");
            Config.UILanguage = "en";
        }

        protected override void DrawUi()
        {
            ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(530, 450), ImGuiCond.FirstUseEver);
            if (!ImGui.Begin($"{Plugin.Name}", ref WindowVisible, ImGuiWindowFlags.NoScrollWithMouse))
            {
                ImGui.End();
                return;
            }
            if (ImGui.BeginChild("##SettingsRegion"))
            {
                DrawGeneralSettings();
                if (ImGui.BeginChild("##ItemListRegion"))
                {
                    DrawItemList();
                    ImGui.EndChild();
                }
                ImGui.EndChild();
            }
            ImGui.End();
            fileDialogManager.Draw();
        }

        #region Helper Functions
        public void DrawIcon(ushort icon, Vector2 size)
        {
            // Game textures use explicit pixel dimensions; match Dalamud's UI scale.
            size *= ImGuiHelpers.GlobalScale;
            if (icon < 65000)
            {
                var tex = HousingPos.Tex.GetFromGameIcon(new GameIconLookup(icon));
                if (tex == null || tex.GetWrapOrEmpty().Handle == IntPtr.Zero)
                {
                    ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(1, 0, 0, 1));
                    ImGui.BeginChild("FailedTexture", size);
                    ImGui.Text(icon.ToString());
                    ImGui.EndChild();
                    ImGui.PopStyleColor();
                }
                else
                    ImGui.Image(tex.GetWrapOrEmpty().Handle, size);
            }
        }
        #endregion


        #region Basic UI
        private void DrawGeneralSettings()
        {
            transformInputDeactivatedThisFrame = false;
            ImGui.TextUnformatted("HousingPos Renewed");
            ImGui.SameLine(ImGui.GetWindowContentRegionMax().X - (225 * ImGuiHelpers.GlobalScale));
            ImGui.SetNextItemWidth(112 * ImGuiHelpers.GlobalScale);
            if (ImGui.BeginCombo("##HousingPosDependencies", "Dependencies", ImGuiComboFlags.HeightSmall))
            {
                if (ImGui.Selectable("Artisan"))
                    Util.OpenLink("https://github.com/PunishXIV/Artisan");
                if (ImGui.Selectable("DisPlace"))
                    Util.OpenLink("https://github.com/Drakansoul/DisPlace");
                if (ImGui.Selectable("ReMakePlace"))
                    Util.OpenLink("https://github.com/ReMakePlace/plugin");
                ImGui.EndCombo();
            }
            ImGui.SameLine();
            ImGui.TextUnformatted(_localizer.Localize("Tooltips"));
            ImGui.AlignTextToFramePadding();
            ImGui.SameLine();
            if (ImGui.Checkbox("##hideTooltipsOnOff", ref Config.ShowTooltips)) Config.Save();

            // Keep the Preview control interactive even when the native hook is unavailable.
            // The requested setting is persisted separately from the runtime-active state so
            // enabling it cannot disable normal housing controls or imply that preview is running.
            bool previewRequested = Plugin.PreviewHookAvailable ? Config.Previewing : Config.PreviewRequested;
            if (ImGui.Checkbox(_localizer.Localize("Preview"), ref previewRequested))
            {
                Config.PreviewRequested = previewRequested;
                if (Plugin.PreviewHookAvailable)
                {
                    var currentTerritory = HousingPos.ClientState.TerritoryType;
                    if (previewRequested)
                    {
                        Config.Previewing = true;
                        if (Config.ShowTooltips)
                            Plugin.Log("House preview is active. Disable Preview to restore your original house.");
                    }
                    else if (currentTerritory != Plugin.PreviewTerritory)
                    {
                        Config.Previewing = false;
                    }
                    else
                    {
                        // Keep the active preview state until the player exits the house.
                        Config.PreviewRequested = true;
                        Plugin.Log(_localizer.Localize("Exit your house to disable preview."));
                    }
                }
                Config.Save();
            }

            if (!Plugin.PreviewHookAvailable)
            {
                if (Config.ShowTooltips && ImGui.IsItemHovered())
                    ImGui.SetTooltip(Plugin.PreviewHookStatus);
                ImGui.TextColored(new Vector4(1.0f, 0.65f, 0.2f, 1.0f),
                    Config.PreviewRequested
                        ? "Preview is selected but inactive: the housing preview hook is unavailable."
                        : "Preview is currently unavailable because its housing hook did not initialize.");
            }
            else if (Config.ShowTooltips && ImGui.IsItemHovered())
            {
                ImGui.SetTooltip(_localizer.Localize("Preview remains active while enabled. Disable Preview to restore your original house."));
            }

            ImGui.SameLine();
            if (ImGui.Checkbox(_localizer.Localize("Single Export"), ref Config.SingleExport)) Config.Save();
            if (Config.ShowTooltips && ImGui.IsItemHovered())
                ImGui.SetTooltip(_localizer.Localize("Add Export button to the single furnitures."));
            if (ImGui.Checkbox(_localizer.Localize("Draw on screen"), ref Config.DrawScreen)) Config.Save();
            if (Config.ShowTooltips && ImGui.IsItemHovered())
                ImGui.SetTooltip(_localizer.Localize("May reduce FPS"));
            
            if (Config.DrawScreen)
            {
                ImGui.SameLine();
                if (ImGui.Button(_localizer.Localize("Undo") + "##Undo"))
                {
                    if (Config.HiddenScreenItemHistory != null && Config.HiddenScreenItemHistory.Count > 0)
                    {
                        var lastIndex = Config.HiddenScreenItemHistory.Last();
                        if (lastIndex < Config.HousingItemList.Count && lastIndex >= 0)
                        {
                            Config.HiddenScreenItemHistory.RemoveAt(Config.HiddenScreenItemHistory.Count - 1);
                            Config.Save();
                        }
                    }
                }
                if (Config.ShowTooltips && ImGui.IsItemHovered())
                    ImGui.SetTooltip(_localizer.Localize("Undo the on-screen setting."));
                ImGui.TextUnformatted(_localizer.Localize("Drawing Distance:"));
                if (Config.ShowTooltips && ImGui.IsItemHovered())
                    ImGui.SetTooltip(_localizer.Localize("0 is the minimum drawing distance; the maximum draws the whole house."));
                ImGui.SetNextItemWidth(140f * ImGuiHelpers.GlobalScale);
                if (ImGui.DragFloat("##DrawDistance", ref Config.DrawDistance, 0.1f, 0f, 52f))
                {
                    Config.DrawDistance = Math.Max(0f, Math.Min(52f, Config.DrawDistance));
                    Config.Save();
                }
                if (Config.ShowTooltips && ImGui.IsItemHovered())
                    ImGui.SetTooltip("May reduce FPS");
            }
            SyncInGameSelectedFurniture();
            ImGui.SetWindowFontScale(1.0f);
            ImGui.TextColored(new Vector4(1f, 1f, 1f, 1f), "↔");
            ImGui.SetWindowFontScale(1.0f);
            ImGui.SameLine(0, 2 * ImGuiHelpers.GlobalScale);
            ImGui.Text("X:");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(65 * ImGuiHelpers.GlobalScale);
            if (DrawTransformInput("##placeX", ref Config.PlaceX, 0.01f, 0.1f))
            {
                if (Config.SelectedItemIndex >= 0 && Config.SelectedItemIndex < Config.HousingItemList.Count) 
                { 
                    Config.HousingItemList[Config.SelectedItemIndex].X = Config.PlaceX;
                    ApplySelectedTransform();
                }
                else transformSavePending = true;
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
            ImGui.SetWindowFontScale(1.0f);
            ImGui.TextColored(new Vector4(1f, 1f, 1f, 1f), "↕");
            ImGui.SetWindowFontScale(1.0f);
            ImGui.SameLine(0, 2 * ImGuiHelpers.GlobalScale);
            ImGui.Text("Y:");
            ImGui.SameLine();
            // A compact, informational marker above the Y value control.
            var yValuePosition = ImGui.GetCursorScreenPos();
            ImGui.SetCursorScreenPos(new Vector2(yValuePosition.X, yValuePosition.Y - ImGui.GetFrameHeightWithSpacing()));
            ImGui.Button("!##TransformInputHelp", new Vector2(16f * ImGuiHelpers.GlobalScale, 0));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("drag numbers to slide, double click for input");
            ImGui.SetCursorScreenPos(yValuePosition);
            ImGui.SetNextItemWidth(65 * ImGuiHelpers.GlobalScale);
            if (DrawTransformInput("##placeY", ref Config.PlaceY, 0.01f, 0.1f))
            {
                if (Config.SelectedItemIndex >= 0 && Config.SelectedItemIndex < Config.HousingItemList.Count)
                {
                    Config.HousingItemList[Config.SelectedItemIndex].Y = Config.PlaceY;
                    ApplySelectedTransform();
                }
                else transformSavePending = true;
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
            ImGui.SetWindowFontScale(1.0f);
            ImGui.TextColored(new Vector4(1f, 1f, 1f, 1f), "↗");
            ImGui.SetWindowFontScale(1.0f);
            ImGui.SameLine(0, 2 * ImGuiHelpers.GlobalScale);
            ImGui.Text("Z:");
            ImGui.SameLine();
            ImGui.SetNextItemWidth(65 * ImGuiHelpers.GlobalScale);
            if (DrawTransformInput("##placeZ", ref Config.PlaceZ, 0.01f, 0.1f))
            {
                if (Config.SelectedItemIndex >= 0 && Config.SelectedItemIndex < Config.HousingItemList.Count)
                {
                    Config.HousingItemList[Config.SelectedItemIndex].Z = Config.PlaceZ;
                    ApplySelectedTransform();
                }
                else transformSavePending = true;
            }
            ImGui.SameLine();
            ImGui.SetNextItemWidth(100 * ImGuiHelpers.GlobalScale);
            ImGui.Text(_localizer.Localize("Rotate:"));
            ImGui.SameLine();
            ImGui.SetNextItemWidth(65 * ImGuiHelpers.GlobalScale);
            float rotateDegree = Config.PlaceRotate / (float)Math.PI * 180;
            if (DrawTransformInput("##placeRotate", ref rotateDegree, 1f, 5f, -180f, 180f))
            {
                rotateDegree = (rotateDegree + 180 + 360) % 360 - 180;
                Config.PlaceRotate = rotateDegree / 180 * (float)Math.PI;
                if (Config.SelectedItemIndex >= 0 && Config.SelectedItemIndex < Config.HousingItemList.Count)
                {
                    Config.HousingItemList[Config.SelectedItemIndex].Rotate = Config.PlaceRotate;
                    ApplySelectedTransform();
                }
                else transformSavePending = true;
            }

            if (transformSavePending && transformInputDeactivatedThisFrame)
            {
                if (Config.SelectedItemIndex >= 0 && Config.SelectedItemIndex < Config.HousingItemList.Count)
                {
                    var selectedItem = Config.HousingItemList[Config.SelectedItemIndex];
                    string commitError = null;
                    if (Plugin.NativePlacement != null &&
                        !Plugin.NativePlacement.TryCommitGroupedChildren(selectedItem, Config.HousingItemList, out commitError) &&
                        !string.Equals(commitError, "Enter Rotate Furniture mode before adjusting furniture.", StringComparison.Ordinal))
                    {
                        Plugin.LogError(commitError ?? "Could not finish placing grouped furniture.");
                    }
                }

                Config.Save();
                transformSavePending = false;
            }

            if (ImGui.Button(_localizer.Localize("Cloud Upload")))
            {
                Config.UploadItems = Config.HousingItemList;
                PrepareUpload();
                Config.Save();
            }
            ImGui.SameLine();
            if (ImGui.Button(_localizer.Localize("Cloud Download")))
            {
                Task<string> strTask = HttpPost.GetMap(Config.DefaultCloudUri);
                strTask.ContinueWith((t) =>
                {
                    try
                    {
                        Config.CloudMap = JsonConvert.DeserializeObject<List<CloudMap>>(t.Result);
                        Config.Save();
                        CanImport = true;
                    }
                    catch (Exception e)
                    {
                        Plugin.LogError($"Error Importing from cloud: {e.Message}", e.ToString());
                    }
                });
            }
            /*
            ImGui.SameLine();
            if (ImGui.Button(_localizer.Localize("LeanCloud Import")))
            {
                Task<string> strTask = HttpPost.GetMapWithLeanCloud(Config.API_BASE_URL + Config.CLASS_NAME);
                strTask.ContinueWith((t) =>
                {
                    try
                    {
                        Config.CloudMap = JsonConvert.DeserializeObject<List<CloudMap>>(JObject.Parse(t.Result)["results"].ToString());
                        Config.Save();
                        CanImport = true;
                    }
                    catch (Exception e)
                    {
                        Plugin.LogError($"Error Importing from cloud: {e.Message}");
                    }
                });
            }
            */

            if (ImGui.Button(_localizer.Localize("Clear")))
            {
                Config.HousingItemList.Clear();
                Config.Save();
            }
            ImGui.SameLine();
            if (ImGui.Button("Read from House"))
            {
                string readError = null;
                var houseItems = new List<HousingItem>();
                if (Plugin.NativePlacement == null ||
                    !Plugin.NativePlacement.TryReadHouse(out houseItems, out readError))
                {
                    Plugin.LogError(readError ?? "Native housing access is unavailable.");
                }
                else
                {
                    Config.HousingItemList = houseItems;
                    Config.SelectedItemIndex = -1;
                    Config.GroupingList.Clear();
                    Config.Grouping = false;
                    Config.HiddenScreenItemHistory.Clear();
                    Config.LocationId = (int)HousingPos.ClientState.TerritoryType;
                    lastGameSelectedTransformItemPointer = IntPtr.Zero;
                    Config.Save();
                    Plugin.Log($"Read {houseItems.Count} furniture items directly from your current house.");
                }
            }
            ImGui.SameLine();
            if (!Config.Grouping && ImGui.Button(_localizer.Localize("Sort")))
            {
                Config.SelectedItemIndex = -1;
                Config.HousingItemList.Sort((x, y) => {
                    if (x.ItemKey.CompareTo(y.ItemKey) != 0)
                        return x.ItemKey.CompareTo(y.ItemKey);
                    if (x.X.CompareTo(y.X) != 0)
                        return x.X.CompareTo(y.X);
                    if (x.Y.CompareTo(y.Y) != 0)
                        return x.Y.CompareTo(y.Y);
                    if (x.Z.CompareTo(y.Z) != 0)
                        return x.Z.CompareTo(y.Z);
                    if (x.Rotate.CompareTo(y.Rotate) != 0)
                        return x.Rotate.CompareTo(y.Rotate);
                    return 0;
                });
                Config.Save();
            }
            ImGui.SameLine();
            if (ImGui.Button(_localizer.Localize("Export")))
                ImGui.OpenPopup("##HousingPosExportOptions");
            if (ImGui.BeginPopup("##HousingPosExportOptions"))
            {
                if (ImGui.MenuItem("Export"))
                {
                    try
                    {
                        string str = JsonConvert.SerializeObject(Config.HousingItemList);
                        Win32Clipboard.CopyTextToClipboard(str);
                        Plugin.Log(String.Format(_localizer.Localize("Exported {0} items to your clipboard."), Config.HousingItemList.Count));
                    }
                    catch (Exception e)
                    {
                        Plugin.LogError($"Error while exporting items: {e.Message}");
                    }
                }
                if (ImGui.MenuItem("Export as file"))
                {
                    fileDialogManager.SaveFileDialog(
                        "Export complete HousingPos layout",
                        ".json",
                        "HousingPos-Layout",
                        "json",
                        (ok, filePath) =>
                        {
                            if (!ok || string.IsNullOrWhiteSpace(filePath)) return;
                            try
                            {
                                File.WriteAllText(filePath, JsonConvert.SerializeObject(Config.HousingItemList, Formatting.Indented));
                                Plugin.Log($"Exported complete HousingPos layout ({Config.HousingItemList.Count} top-level items) to: {filePath}");
                            }
                            catch (Exception e)
                            {
                                Plugin.LogError($"Error exporting HousingPos layout: {e.Message}", e.ToString());
                            }
                        });
                }
                ImGui.EndPopup();
            }
            ImGui.SameLine();
            if (ImGui.Button(_localizer.Localize("Import")))
                ImGui.OpenPopup("##HousingPosImportOptions");
            if (ImGui.BeginPopup("##HousingPosImportOptions"))
            {
                if (ImGui.MenuItem("Import"))
                {
                    var clipboardText = ImGui.GetClipboardText();
                if (string.IsNullOrWhiteSpace(clipboardText))
                {
                    Plugin.Log("Clipboard is empty. Nothing was imported; your current furniture list was left unchanged.");
                }
                else
                {
                    try
                    {
                        // Parse the clipboard once, then dispatch only supported JSON shapes.
                        // This gives non-JSON clipboard contents (URLs, HTML, plain text) a
                        // clear error instead of surfacing a misleading JSON parser exception.
                        var payload = JToken.Parse(clipboardText);

                        if (payload is JArray)
                        {
                            var importedItems = payload.ToObject<List<HousingItem>>();
                            if (importedItems == null || importedItems.Any(item => item == null))
                                throw new JsonSerializationException("The layout contains an empty or invalid furniture list.");

                            // Keep the active layout untouched until parsing and translation succeed.
                            Plugin.TranslateFurnitureList(ref importedItems);
                            Config.HousingItemList = importedItems;
                            Config.ResetRecord();
                            Config.Save();
                            Plugin.Log(String.Format(_localizer.Localize("Imported {0} items from your clipboard."), Config.HousingItemList.Count));
                        }
                        else if (payload is JObject legacyPayload && legacyPayload["list"] is JArray)
                        {
                            // The legacy importer now builds a temporary list and only commits
                            // it after the entire Chocobo payload has been processed.
                            if (!LoadChocoboSave(clipboardText))
                                Plugin.LogError("The clipboard contains a Chocobo save, but it could not be imported. Your current layout was left unchanged.");
                        }
                        else
                        {
                            Plugin.LogError("Unsupported layout data. Copy a HousingPos furniture-list JSON export or a supported Chocobo save to the clipboard, then try Import again. Your current layout was left unchanged.");
                        }
                    }
                    catch (JsonException)
                    {
                        var preview = clipboardText.TrimStart();
                        var sourceType = preview.StartsWith("http", StringComparison.OrdinalIgnoreCase)
                            ? "a URL"
                            : preview.StartsWith("<", StringComparison.Ordinal)
                                ? "HTML or XML"
                                : "plain text or an unsupported format";
                        Plugin.LogError($"Clipboard import failed: the clipboard contains {sourceType}, not supported layout JSON. Copy the actual layout data and try again. Your current layout was left unchanged.");
                    }
                    catch (Exception e)
                    {
                        Plugin.LogError($"Error while importing items: {e.Message}. Your current layout was left unchanged.");
                    }
                    }
                }
                if (ImGui.MenuItem("Import from File"))
                {
                    fileDialogManager.OpenFileDialog(
                        "Import complete HousingPos layout",
                        ".json",
                        (ok, filePath) =>
                        {
                            if (ok && !string.IsNullOrWhiteSpace(filePath))
                                ImportHousingPosLayoutFromFile(filePath);
                        });
                }
                ImGui.EndPopup();
            }
            ImGui.SameLine(ImGui.GetColumnWidth() - (260 * ImGuiHelpers.GlobalScale));
            if (ImGui.Button("Create List"))
            {
                Config.MaterialListItems = JsonConvert.DeserializeObject<List<HousingItem>>(JsonConvert.SerializeObject(Config.HousingItemList)) ?? new List<HousingItem>();
                Config.MaterialListVisible = true;
                Config.Save();
            }
            ImGui.SameLine();
            if (ImGui.Button("Artisan Import")) ImportCraftingListToArtisan();
            ImGui.SameLine(ImGui.GetColumnWidth() - (72 * ImGuiHelpers.GlobalScale)); // Keep a visible gap after Artisan Import.
            if (ImGui.Button(_localizer.Localize(Config.Grouping ? "Grouping" : "Group"))) 
            {
                if (Config.Grouping)
                {
                    var selectedIndices = Config.GroupingList
                        .Where(index => index >= 0 && index < Config.HousingItemList.Count)
                        .Distinct()
                        .ToList();
                    if (selectedIndices.Count > 1)
                    {
                        int baseIndex = selectedIndices[0];
                        var baseItem = Config.HousingItemList[baseIndex];
                        var childrenList = selectedIndices.Skip(1).OrderByDescending(index => index).ToList();
                        foreach (var index in childrenList)
                        {
                            if (index == baseIndex) continue;
                            var housingItem = Config.HousingItemList[index];
                            if (housingItem == null) continue;
                            housingItem.CalcRelativeTo(baseItem);
                            baseItem.children.Add(housingItem);
                            Config.HousingItemList.RemoveAt(index);
                        }
                    }
                    Config.GroupingList.Clear();
                    Config.Grouping = false;
                }
                else
                {
                    Config.GroupingList.Clear();
                    Config.Grouping = true;
                }
                Config.Save();
            }
            if (Config.ShowTooltips && ImGui.IsItemHovered())
                ImGui.SetTooltip("Group lets you combine selected furniture into one parent item. Click Group, select the parent furniture first, then select the furniture to attach as children. Click Grouping again to finish. The child furniture keeps its position relative to the parent, so moving the parent moves the whole group.");

        }
        private void ImportCraftingListToArtisan()
        {
            try
            {
                var result = MaterialListService.Build(Config.HousingItemList);
                if (result.RecipeIds.Length == 0)
                {
                    materialListStatus = "No craftable furniture or subcomponents were found.";
                    Plugin.Log(materialListStatus);
                    return;
                }

                var createList = HousingPos.Interface.GetIpcSubscriber<string, uint[], int[], int>("Artisan.CreateList");
                var id = createList.InvokeFunc("HousingPos - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"), result.RecipeIds, result.CraftCounts);
                HousingPos.Interface.GetIpcSubscriber<int, object>("Artisan.OpenList").InvokeAction(id);
                materialListStatus = $"Created and opened Artisan crafting list #{id}.";
                Plugin.Log(materialListStatus);
            }
            catch (Exception ex)
            {
                materialListStatus = $"Artisan is unavailable or rejected the list: {ex.Message}";
                Plugin.LogError(materialListStatus, ex.ToString());
            }
        }

        private void ExportMakePlaceLayout(string filePath)
        {
            if (Config.HousingItemList == null || Config.HousingItemList.Count == 0)
                throw new InvalidOperationException("There are no housing items to export.");

            var furniture = new List<object>();

            void AddFurniture(HousingItem item)
            {
                var rotation = System.Numerics.Quaternion.CreateFromYawPitchRoll(0, 0, -item.Rotate);
                var properties = new Dictionary<string, object>();

                if (item.Stain != 0)
                {
                    var stain = HousingPos.Data.GetExcelSheet<Stain>().GetRow(item.Stain);
                    uint color = stain.Color;
                    properties["color"] = $"{(color >> 16) & 0xFF:X2}{(color >> 8) & 0xFF:X2}{color & 0xFF:X2}{(color >> 24) & 0xFF:X2}";
                }

                furniture.Add(new
                {
                    name = item.Name ?? string.Empty,
                    itemId = item.ItemKey,
                    transform = new
                    {
                        location = new[] { item.X, item.Z, item.Y },
                        rotation = new[] { rotation.X, rotation.Y, rotation.Z, rotation.W },
                        scale = new[] { 1f, 1f, 1f }
                    },
                    properties,
                    attachments = Array.Empty<object>()
                });
            }

            foreach (var parent in Config.HousingItemList)
            {
                AddFurniture(parent);

                if (parent.children == null || parent.children.Count == 0) continue;

                // Grouped children are stored relative to their parent. Recalculate
                // a serialized copy so the exported file contains absolute positions
                // without mutating the user's saved HousingPos configuration.
                var copy = JsonConvert.DeserializeObject<HousingItem>(JsonConvert.SerializeObject(parent));
                copy.ReCalcChildrenPos();
                foreach (var child in copy.children)
                    AddFurniture(child);
            }

            var layout = new
            {
                playerTransform = new
                {
                    location = new[] { 0f, 0f, 0f },
                    rotation = new[] { 0f, 0f, 0f, 1f },
                    scale = new[] { 1f, 1f, 1f }
                },
                houseSize = Config.MakePlaceHouseSize ?? string.Empty,
                interiorScale = 1f,
                interiorFixture = Array.Empty<object>(),
                interiorFurniture = furniture,
                exteriorScale = 1f,
                exteriorFixture = Array.Empty<object>(),
                exteriorFurniture = Array.Empty<object>(),
                properties = new Dictionary<string, object>()
            };

            var json = JsonConvert.SerializeObject(layout, Formatting.Indented);
            File.WriteAllText(filePath, json);
            Plugin.Log($"Exported {furniture.Count} furniture items to MakePlace file: {filePath}");
        }

        private static JToken GetRequiredToken(JToken source, string propertyName)
        {
            var value = source?[propertyName];
            if (value == null || value.Type == JTokenType.Null)
                throw new JsonSerializationException($"The layout is missing required data: {propertyName}.");
            return value;
        }

        private static float ReadMakePlaceScale(JToken layout, string propertyName)
        {
            var token = layout[propertyName];
            if (token == null || token.Type == JTokenType.Null)
                return 1f;

            float value = token.Value<float>();
            if (!float.IsFinite(value) || value <= 0)
                throw new JsonSerializationException($"The MakePlace {propertyName} value is invalid.");
            return value;
        }

        private static float ReadTransformComponent(JArray values, int index, string fieldName)
        {
            if (values == null || values.Count <= index || values[index].Type == JTokenType.Null)
                throw new JsonSerializationException($"A MakePlace furniture transform is missing {fieldName}.");
            float value = values[index].Value<float>();
            if (!float.IsFinite(value))
                throw new JsonSerializationException($"A MakePlace furniture transform contains an invalid {fieldName} value.");
            return value;
        }

        private static byte FindClosestHousingStain(JToken properties)
        {
            // Older MakePlace saves use an empty properties array; newer saves use an object.
            if (properties is not JObject propertyObject)
                return 0;

            var colorToken = propertyObject["color"];
            if (colorToken == null || colorToken.Type != JTokenType.String)
                return 0;

            string colorText = colorToken.Value<string>()?.Trim().TrimStart('#');
            if (string.IsNullOrEmpty(colorText) || colorText.Length < 6 ||
                !uint.TryParse(colorText.Substring(0, 6), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
                throw new JsonSerializationException("A MakePlace furniture dye contains an invalid color value.");

            int red = (int)((rgb >> 16) & 0xFF);
            int green = (int)((rgb >> 8) & 0xFF);
            int blue = (int)(rgb & 0xFF);
            int bestDistance = int.MaxValue;
            byte bestStain = 0;

            foreach (var stain in HousingPos.Data.GetExcelSheet<Stain>())
            {
                if (stain.RowId == 0 || stain.RowId > byte.MaxValue)
                    continue;

                uint stainColor = stain.Color;
                int dr = red - (int)((stainColor >> 16) & 0xFF);
                int dg = green - (int)((stainColor >> 8) & 0xFF);
                int db = blue - (int)(stainColor & 0xFF);
                int distance = dr * dr + dg * dg + db * db;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    bestStain = (byte)stain.RowId;
                }
            }

            return bestStain;
        }

        private static HousingItem ConvertMakePlaceFurniture(JToken furniture, float layoutScale)
        {
            if (furniture is not JObject)
                throw new JsonSerializationException("The MakePlace layout contains a furniture entry that is not an object.");

            uint itemId = GetRequiredToken(furniture, "itemId").Value<uint>();
            string name = furniture["name"]?.Value<string>() ?? string.Empty;
            var transform = GetRequiredToken(furniture, "transform");
            var location = GetRequiredToken(transform, "location") as JArray;
            var rotation = GetRequiredToken(transform, "rotation") as JArray;
            if (location == null || rotation == null || rotation.Count < 4)
                throw new JsonSerializationException($"The MakePlace transform for '{name}' is incomplete.");

            float x = ReadTransformComponent(location, 0, "X") / layoutScale;
            float z = ReadTransformComponent(location, 1, "Z") / layoutScale;
            float y = ReadTransformComponent(location, 2, "Y") / layoutScale;

            float qx = ReadTransformComponent(rotation, 0, "rotation X");
            float qy = ReadTransformComponent(rotation, 1, "rotation Y");
            float qz = ReadTransformComponent(rotation, 2, "rotation Z");
            float qw = ReadTransformComponent(rotation, 3, "rotation W");
            var quaternion = new Quaternion(qx, qy, qz, qw);
            if (quaternion.LengthSquared() < 0.000001f)
                throw new JsonSerializationException($"The MakePlace rotation for '{name}' is invalid.");

            float rotate = -2f * (float)Math.Atan2(qz, qw);
            while (rotate > Math.PI) rotate -= (float)(Math.PI * 2);
            while (rotate < -Math.PI) rotate += (float)(Math.PI * 2);

            var furnitureSheet = HousingPos.Data.GetExcelSheet<HousingFurniture>();
            var housingFurniture = furnitureSheet.FirstOrDefault(row =>
                row.Item.RowId == itemId ||
                (!string.IsNullOrWhiteSpace(name) &&
                 string.Equals(row.Item.Value.Name.ToString(), name, StringComparison.OrdinalIgnoreCase)));

            if (housingFurniture.RowId == 0 || housingFurniture.Item.RowId == 0)
                throw new JsonSerializationException($"Could not match MakePlace furniture '{name}' (item ID {itemId}) to an FFXIV housing item.");

            var item = new HousingItem(
                housingFurniture.RowId,
                housingFurniture.ModelKey,
                housingFurniture.Item.RowId,
                FindClosestHousingStain(furniture["properties"]),
                x, y, z, rotate,
                housingFurniture.Item.Value.Name.ToString());

            if (furniture["attachments"] is JArray attachments)
            {
                foreach (var attachment in attachments)
                {
                    var child = ConvertMakePlaceFurniture(attachment, layoutScale);
                    child.CalcRelativeTo(item);
                    item.children.Add(child);
                }
            }

            return item;
        }

        private static List<HousingItem> ConvertMakePlaceLayout(JObject layout)
        {
            var importedItems = new List<HousingItem>();
            float interiorScale = ReadMakePlaceScale(layout, "interiorScale");
            float exteriorScale = ReadMakePlaceScale(layout, "exteriorScale");

            if (layout["interiorFurniture"] is JArray interiorFurniture)
                foreach (var furniture in interiorFurniture)
                    importedItems.Add(ConvertMakePlaceFurniture(furniture, interiorScale));

            if (layout["exteriorFurniture"] is JArray exteriorFurniture)
                foreach (var furniture in exteriorFurniture)
                    importedItems.Add(ConvertMakePlaceFurniture(furniture, exteriorScale));

            if (importedItems.Count == 0)
                throw new JsonSerializationException("The MakePlace JSON contains no interior or exterior furniture.");

            return importedItems;
        }

        private static bool IsValidImportedHousingItem(HousingItem item)
        {
            if (item == null || item.FurnitureKey == 0 || item.ItemKey == 0)
                return false;
            if (!float.IsFinite(item.X) || !float.IsFinite(item.Y) ||
                !float.IsFinite(item.Z) || !float.IsFinite(item.Rotate) ||
                !float.IsFinite(item.relative.X) || !float.IsFinite(item.relative.Y) ||
                !float.IsFinite(item.relative.Z) || !float.IsFinite(item.relative.W))
                return false;
            return item.children != null && item.children.All(IsValidImportedHousingItem);
        }

        private void ImportHousingPosLayoutFromFile(string filePath)
        {
            try
            {
                // The selected filename is deliberately irrelevant. Detect the format
                // from the JSON contents so any appropriately structured .json file works.
                string json = File.ReadAllText(filePath);
                var payload = JToken.Parse(json);
                List<HousingItem> importedItems;
                string importedHouseSize = null;
                string importedInteriorStyle = null;

                if (payload is JArray housingPosArray)
                {
                    importedItems = housingPosArray.ToObject<List<HousingItem>>();
                    if (importedItems == null || importedItems.Count == 0 ||
                        importedItems.Any(item => !IsValidImportedHousingItem(item)))
                        throw new JsonSerializationException("The HousingPos JSON contains an empty layout or invalid furniture data.");
                }
                else if (payload is JObject housingPosEnvelope && housingPosEnvelope["items"] is JArray envelopeItems)
                {
                    importedItems = envelopeItems.ToObject<List<HousingItem>>();
                    if (importedItems == null || importedItems.Count == 0 ||
                        importedItems.Any(item => !IsValidImportedHousingItem(item)))
                        throw new JsonSerializationException("The HousingPos metadata export contains an empty layout or invalid furniture data.");

                    importedHouseSize = housingPosEnvelope["houseSize"]?.Value<string>();
                    importedInteriorStyle = housingPosEnvelope["interiorStyle"]?.Value<string>();
                    if (!string.IsNullOrWhiteSpace(importedHouseSize) && !UploadHouseTypes.Contains(importedHouseSize, StringComparer.OrdinalIgnoreCase))
                        importedHouseSize = null;
                    if (!string.IsNullOrWhiteSpace(importedInteriorStyle) && !InteriorStyles.Contains(importedInteriorStyle, StringComparer.OrdinalIgnoreCase))
                        importedInteriorStyle = null;
                }
                else if (payload is JObject makePlaceLayout &&
                         (makePlaceLayout["interiorFurniture"] is JArray ||
                          makePlaceLayout["exteriorFurniture"] is JArray))
                {
                    importedItems = ConvertMakePlaceLayout(makePlaceLayout);
                    if (importedItems.Any(item => !IsValidImportedHousingItem(item)))
                        throw new JsonSerializationException("The MakePlace JSON contains invalid furniture data.");
                }
                else
                {
                    throw new JsonSerializationException("The selected JSON does not contain a supported HousingPos furniture list or MakePlace layout.");
                }

                // Do not replace the active layout until the complete file has parsed,
                // every furniture entry has been resolved, and all transforms validated.
                Config.HousingItemList = importedItems;
                if (importedHouseSize != null) Config.MakePlaceHouseSize = importedHouseSize;
                if (importedInteriorStyle != null) Config.MakePlaceInteriorStyle = importedInteriorStyle;
                Config.ResetRecord();
                Config.Save();
                Plugin.Log($"Imported complete layout with {importedItems.Count} top-level furniture items from: {filePath}");
            }
            catch (Exception e)
            {
                Plugin.LogError($"Could not import layout JSON: {e.Message}. Your current layout was left unchanged.", e.ToString());
            }
        }

        private void PrepareUpload()
        {
            SelectedUploadTags.Clear();
            CustomUploadTags.Clear();
            CustomTag = string.Empty;
            Config.UploadName = string.Empty;
            Config.MakePlaceHouseSize = string.Empty;
            Config.MakePlaceInteriorStyle = string.Empty;
            CanUpload = true;
        }

        private void SyncInGameSelectedFurniture()
        {
            if (Plugin.NativePlacement == null ||
                !Plugin.NativePlacement.TryGetSelectedLayoutItem(
                    Config.HousingItemList,
                    out var selectedItem,
                    out var selectedPointer))
                return;

            int selectedIndex = Config.HousingItemList.IndexOf(selectedItem);
            if (selectedIndex < 0 || selectedPointer == IntPtr.Zero)
                return;

            // Only refresh the numeric controls when the player selects a different
            // in-game object (or its layout entry changes). Never overwrite values
            // during an active slider drag for the same selected furniture.
            if (selectedPointer == lastGameSelectedTransformItemPointer &&
                selectedIndex == Config.SelectedItemIndex)
                return;

            lastGameSelectedTransformItemPointer = selectedPointer;
            Config.SelectedItemIndex = selectedIndex;
            Config.PlaceX = selectedItem.X;
            Config.PlaceY = selectedItem.Y;
            Config.PlaceZ = selectedItem.Z;
            Config.PlaceRotate = selectedItem.Rotate;
        }

        private void SetFurniture(int i, HousingItem housingItem)
        {
            Config.SelectedItemIndex = i;
            Config.PlaceX = housingItem.X;
            Config.PlaceY = housingItem.Y;
            Config.PlaceZ = housingItem.Z;
            Config.PlaceRotate = housingItem.Rotate;
            string error = null;
            if (Plugin.NativePlacement == null || !Plugin.NativePlacement.TrySetLayoutItemWithDyePriority(housingItem, Config.HousingItemList, out error))
                Plugin.LogError(error ?? "Native placement is unavailable. Enter Rotate Furniture mode before using Set.");
            Config.Save();
        }
        private void ApplySelectedTransform()
        {
            if (Config.SelectedItemIndex < 0 || Config.SelectedItemIndex >= Config.HousingItemList.Count)
                return;

            var item = Config.HousingItemList[Config.SelectedItemIndex];
            item.X = Config.PlaceX;
            item.Y = Config.PlaceY;
            item.Z = Config.PlaceZ;
            item.Rotate = Config.PlaceRotate;
            string error = null;
            if (Plugin.NativePlacement == null || !Plugin.NativePlacement.TryUpdateLayoutItem(item, Config.HousingItemList, out error))
            {
                // Transform controls run on every slider update. Not being in Rotate Furniture
                // mode is an expected, temporary state, so do not flood chat while the user
                // drags a slider. Other placement errors remain visible.
                if (!string.Equals(error, "Enter Rotate Furniture mode before adjusting furniture.", StringComparison.Ordinal))
                    Plugin.LogError(error ?? "Could not update the selected furniture. Enter Rotate Furniture mode.");
            }
            transformSavePending = true;
        }

        private bool DrawTransformInput(string id, ref float value, float step, float fastStep, float minimum = float.MinValue, float maximum = float.MaxValue)
        {
            // Keep the drag bar at its assigned width in both interaction modes.
            // The step buttons are separate controls after the bar, so entering
            // numeric-edit mode never steals width from or resizes the bar.
            bool changed = false;
            float scale = ImGuiHelpers.GlobalScale;
            float buttonWidth = 16f * scale;

            if (string.Equals(numericEditControlId, id, StringComparison.Ordinal))
            {
                if (focusNumericEditControl)
                {
                    ImGui.SetKeyboardFocusHere();
                    focusNumericEditControl = false;
                }

                changed = ImGui.InputFloat(id, ref value, 0f, 0f, "%.3f", ImGuiInputTextFlags.AutoSelectAll);
                value = Math.Max(minimum, Math.Min(maximum, value));
                if (ImGui.IsItemDeactivated())
                {
                    numericEditControlId = null;
                    transformInputDeactivatedThisFrame = true;
                }
            }
            else
            {
                changed = ImGui.DragFloat(id, ref value, step, minimum, maximum, "%.3f");
                value = Math.Max(minimum, Math.Min(maximum, value));
                if (ImGui.IsItemDeactivated())
                    transformInputDeactivatedThisFrame = true;

                if (ImGui.IsItemHovered() && ImGui.IsMouseDoubleClicked(ImGuiMouseButton.Left))
                {
                    numericEditControlId = id;
                    focusNumericEditControl = true;
                }
            }

            ImGui.SameLine(0, 2f * scale);
            if (ImGui.Button("-##minus" + id, new Vector2(buttonWidth, 0)))
            {
                value = Math.Max(minimum, Math.Min(maximum, value - step));
                changed = true;
            }

            ImGui.SameLine(0, 2f * scale);
            if (ImGui.Button("+##plus" + id, new Vector2(buttonWidth, 0)))
            {
                value = Math.Max(minimum, Math.Min(maximum, value + step));
                changed = true;
            }

            return changed;
        }

        private void DrawRow(int i, HousingItem housingItem, int childIndex = -1)
        {
            ImGui.Text($"{housingItem.X:N3}"); ImGui.NextColumn();
            ImGui.Text($"{housingItem.Y:N3}"); ImGui.NextColumn();
            ImGui.Text($"{housingItem.Z:N3}"); ImGui.NextColumn();
            ImGui.Text($"{housingItem.Rotate:N3}"); ImGui.NextColumn();
            var colorName = HousingPos.Data.GetExcelSheet<Stain>().GetRow(housingItem.Stain).Name;
            ImGui.Text($"{colorName}"); ImGui.NextColumn();
            string uniqueID = childIndex == -1 ? i.ToString() : i.ToString() + "_" + childIndex.ToString();
            if (ImGui.Button(_localizer.Localize("Set") + "##" + uniqueID))
                SetFurniture(i, housingItem);
            ImGui.NextColumn();
            if (Config.Grouping)
            {
                var index = Config.GroupingList.IndexOf(i);
                var buttonText = housingItem.children.Count == 0 ? (index == -1 ? "Add" : "Del") : "Disband";
                if (childIndex == -1 && ImGui.Button(_localizer.Localize(buttonText) + "##Group_" + uniqueID))
                {
                    if (buttonText == "Add")
                        Config.GroupingList.Add(i);
                    else if (buttonText == "Del")
                        Config.GroupingList.RemoveAt(index);
                    else if (buttonText == "Disband")
                    {
                        for (int j = 0; j < housingItem.children.Count; j++)
                        {
                            Config.HousingItemList.Add(housingItem.children[j]);
                        }
                        housingItem.children.Clear();
                        Config.Save();
                    }
                }
                ImGui.NextColumn();
            }

            if (Config.SingleExport)
            {
                if (ImGui.Button(_localizer.Localize("Export") + "##Single_" + uniqueID))
                {
                    List<HousingItem> tempList = new List<HousingItem>();
                    tempList.Add(housingItem);
                    string str = JsonConvert.SerializeObject(tempList);
                    Win32Clipboard.CopyTextToClipboard(str);
                    Plugin.Log(String.Format(_localizer.Localize("Exported {0} items to your clipboard."), tempList.Count));
                }
                if(housingItem.children.Count > 0)
                {
                    ImGui.SameLine();
                    if (ImGui.Button(_localizer.Localize("Cloud Upload") + "##Single_" + uniqueID))
                    {
                        List<HousingItem> tempList = new List<HousingItem>();
                        tempList.Add(housingItem);
                        Config.UploadItems = tempList;
                        PrepareUpload();
                        Config.Save();
                    }
                }
                ImGui.NextColumn();
            }
        }
        private static void NormalizeHousingItemChildren(HousingItem item)
        {
            if (item == null) return;
            item.children ??= new List<HousingItem>();
            foreach (var child in item.children)
                NormalizeHousingItemChildren(child);
        }

        private static bool NameMatches(HousingItem item, string query)
        {
            return !string.IsNullOrWhiteSpace(query) &&
                (item?.Name ?? string.Empty).IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static bool HasMatchingGroupedDescendant(HousingItem parent, string query)
        {
            if (parent?.children == null || string.IsNullOrWhiteSpace(query)) return false;
            foreach (var child in parent.children)
            {
                if (NameMatches(child, query) || HasMatchingGroupedDescendant(child, query))
                    return true;
            }
            return false;
        }

        private void DrawAllGroupedChildren(int rootIndex, HousingItem parent, string query, int depth, ref int childRowIndex)
        {
            if (parent?.children == null) return;

            foreach (var child in parent.children)
            {
                if (!string.IsNullOrWhiteSpace(query) &&
                    !NameMatches(child, query) &&
                    !HasMatchingGroupedDescendant(child, query))
                    continue;

                var item = HousingPos.Data.GetExcelSheet<Item>().GetRow(child.ItemKey);
                float extraIndent = Math.Max(0, depth - 1) * 12f * ImGuiHelpers.GlobalScale;
                if (extraIndent > 0)
                    ImGui.Indent(extraIndent);
                if (item.RowId != 0)
                {
                    DrawIcon(item.Value.Icon, new Vector2(20, 20));
                    ImGui.SameLine();
                }
                ImGui.Text(child.Name ?? string.Empty);
                if (extraIndent > 0)
                    ImGui.Unindent(extraIndent);
                ImGui.NextColumn();
                DrawRow(rootIndex, child, childRowIndex++);

                if (child.children != null && child.children.Count > 0)
                    DrawAllGroupedChildren(rootIndex, child, query, depth + 1, ref childRowIndex);
            }
        }

        private void DrawItemList()
        {
            if (Config.HousingItemList != null)
                foreach (var item in Config.HousingItemList)
                    NormalizeHousingItemChildren(item);
            if (Plugin.NativePlacement == null || !Plugin.NativePlacement.IsAvailable)
            {
                ImGui.TextColored(new Vector4(1.0f, 0.65f, 0.2f, 1.0f), "Native placement could not initialize. Check the plugin log.");
            }
            else if (Plugin.NativePlacement.IsRunning)
            {
                if (ImGui.Button("Cancel Set All"))
                    Plugin.NativePlacement.CancelSetAll();
                ImGui.SameLine();
                ImGui.TextUnformatted(Plugin.NativePlacement.ProgressText);
            }
            else
            {
                if (ImGui.Button("Set All"))
                    ImGui.OpenPopup("Confirm Set All");
                ImGui.SameLine();
                ImGui.SetNextItemWidth(110 * ImGuiHelpers.GlobalScale);
                int interval = Math.Max(100, Config.NativePlacementIntervalMs);
                if (ImGui.DragInt("Interval (ms)", ref interval, 10, 100, 3000))
                {
                    Config.NativePlacementIntervalMs = Math.Max(100, Math.Min(3000, interval));
                    Config.Save();
                }
                ImGui.SameLine();
                ImGui.SetNextItemWidth(140f * ImGuiHelpers.GlobalScale);
                ImGui.InputTextWithHint("##FurnitureSearch", "Search furniture...", ref FurnitureSearch, 128);
                if (!string.IsNullOrEmpty(Plugin.NativePlacement.ProgressText))
                {
                    ImGui.SameLine();
                    ImGui.TextUnformatted(Plugin.NativePlacement.ProgressText);
                }
                if (ImGui.BeginPopupModal("Confirm Set All", ImGuiWindowFlags.AlwaysAutoResize))
                {
                    ImGui.TextUnformatted("This will reposition the matching furniture in your current house.");
                    ImGui.TextUnformatted("Make sure the correct layout is loaded and you are in Rotate Furniture mode.");
                    if (ImGui.Button("Start Set All"))
                    {
                        if (!Plugin.NativePlacement.StartSetAll(Config.HousingItemList, out var placementError))
                            Plugin.LogError(placementError);
                        ImGui.CloseCurrentPopup();
                    }
                    ImGui.SameLine();
                    if (ImGui.Button("Cancel##ConfirmSetAll"))
                        ImGui.CloseCurrentPopup();
                    ImGui.EndPopup();
                }
            }

            // Keep Set All, Interval, and Search fixed above the independently
            // scrollable furniture rows.
            if (ImGui.BeginChild("##HousingFurnitureRows", new Vector2(0, 0), false))
            {
                // name, x, y, z, rotation, color, set
                int columns = 6;
            columns += 1;
            if (Config.SingleExport) columns += 1;
            if (Config.Grouping) columns += 1;
            ImGui.Columns(columns, "ItemList", true);
            ImGui.Separator();
            ImGui.Text(_localizer.Localize("Name")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("X")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Y")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Z")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Rotate")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Color")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Set"));
            if (Config.ShowTooltips && ImGui.IsItemHovered())
                ImGui.SetTooltip("Click Set to find the matching furniture in the current house and apply this layout entry's position and rotation. Enter Rotate Furniture mode first.");
            ImGui.NextColumn();
            if (Config.Grouping)
            {
                ImGui.Text(_localizer.Localize("Grouping")); ImGui.NextColumn();
            }
            if (Config.SingleExport)
            {
                ImGui.Text(_localizer.Localize("Single Export")); ImGui.NextColumn();
            }
            ImGui.Separator();
            string furnitureQuery = FurnitureSearch.Trim();
            var visibleFurniture = Config.HousingItemList
                .Select((item, index) => new { Item = item, Index = index })
                .Where(entry => string.IsNullOrWhiteSpace(furnitureQuery)
                    || NameMatches(entry.Item, furnitureQuery)
                    || HasMatchingGroupedDescendant(entry.Item, furnitureQuery))
                .ToList();

            foreach (var entry in visibleFurniture)
            {
                int i = entry.Index;
                var housingItem = entry.Item;
                var displayName = housingItem.Name;
                if (i == Config.SelectedItemIndex)
                    displayName = '\ue06f' + displayName;
                if (housingItem.children.Count == 0)
                {
                    Nullable<Item> item = HousingPos.Data.GetExcelSheet<Item>().GetRow(housingItem.ItemKey);
                    if (item != null)
                    {
                        DrawIcon(item.Value.Icon, new Vector2(20, 20));
                        ImGui.SameLine();
                    }
                    if (Config.Grouping && Config.GroupingList.IndexOf(i) != -1)
                    {
                        if (Config.GroupingList.IndexOf(i) == 0)
                            ImGui.TextColored(new Vector4(1.0f, 0.0f, 1.0f, 1.0f), displayName);
                        else
                            ImGui.TextColored(new Vector4(1.0f, 1.0f, 0.0f, 1.0f), displayName);
                    }
                    else
                    {
                        ImGui.Text(displayName);
                    }
                    ImGui.NextColumn();
                    DrawRow(i, housingItem);
                }
                else
                {
                    Nullable<Item> item = HousingPos.Data.GetExcelSheet<Item>().GetRow(housingItem.ItemKey);
                    if (item != null)
                    {
                        DrawIcon(item.Value.Icon, new Vector2(20, 20));
                        ImGui.SameLine();
                    }
                    bool hasMatchingChild = HasMatchingGroupedDescendant(housingItem, furnitureQuery);
                    if (hasMatchingChild)
                        ImGui.SetNextItemOpen(true, ImGuiCond.Always);
                    bool open1 = ImGui.TreeNodeEx($"{displayName}##HousingGroup_{i}", ImGuiTreeNodeFlags.SpanAvailWidth);
                    ImGui.NextColumn();
                    DrawRow(i, housingItem);
                    if (open1)
                    {
                        int childRowIndex = 0;
                        DrawAllGroupedChildren(i, housingItem, furnitureQuery, 1, ref childRowIndex);
                        ImGui.TreePop();
                    }
                }

                    ImGui.Separator();
                }
            }
            ImGui.EndChild();

        }

        #endregion


        #region Draw Screen
        protected override void DrawScreen()
        {
            if (Config.DrawScreen)
            {
                DrawItemOnScreen();
            }
        }

        private void DrawItemOnScreen()
        {
            for (int i = 0; i < Config.HousingItemList.Count(); i++)
            {
                var playerPos = HousingPos.ObjectTable.LocalPlayer.Position;
                var housingItem = Config.HousingItemList[i];
                var itemPos = new Vector3(housingItem.X, housingItem.Y, housingItem.Z);
                if (Config.HiddenScreenItemHistory.IndexOf(i) >= 0) continue;
                if (Config.DrawDistance < 52f && (playerPos - itemPos).Length() > Config.DrawDistance)
                    continue;
                var displayName = housingItem.Name;
                if (HousingPos.GameGui.WorldToScreen(itemPos, out var screenCoords))
                {
                    ImGui.PushID("HousingItemWindow" + i);
                    ImGui.SetNextWindowPos(new Vector2(screenCoords.X, screenCoords.Y));
                    ImGui.SetNextWindowBgAlpha(0.8f);
                    if (ImGui.Begin("HousingItem" + i,
                        ImGuiWindowFlags.NoDecoration |
                        ImGuiWindowFlags.AlwaysAutoResize |
                        ImGuiWindowFlags.NoSavedSettings | ImGuiWindowFlags.NoMove |
                        ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav))
                    {
                        if (Config.Grouping && Config.GroupingList.IndexOf(i) != -1)
                        {
                            if (Config.GroupingList.IndexOf(i) == 0)
                                ImGui.TextColored(new Vector4(1.0f, 0.0f, 1.0f, 1.0f), displayName);
                            else
                                ImGui.TextColored(new Vector4(1.0f, 1.0f, 0.0f, 1.0f), displayName);
                        }
                        else
                        {
                            ImGui.Text(displayName);
                        }
                        ImGui.SameLine();
                        if (ImGui.Button(_localizer.Localize("Set") + "##ScreenItem" + i.ToString()))
                        {
                            Config.SelectedItemIndex = i;
                            Config.PlaceX = housingItem.X;
                            Config.PlaceY = housingItem.Y;
                            Config.PlaceZ = housingItem.Z;
                            Config.PlaceRotate = housingItem.Rotate;
                            string setError = null;
                            if (Plugin.NativePlacement == null || !Plugin.NativePlacement.TrySetLayoutItem(housingItem, out setError))
                                Plugin.LogError(setError ?? "Native placement is unavailable. Enter Rotate Furniture mode before using Set.");
                            else
                                Config.HiddenScreenItemHistory.Add(i);
                            Config.Save();
                        }
                        ImGui.SameLine();
                        if (Config.Grouping)
                        {
                            var index = Config.GroupingList.IndexOf(i);
                            if (ImGui.Button(_localizer.Localize(index == -1 ? "Add" : "Del") + "##Group_" + i.ToString()))
                            {
                                if (index == -1)
                                    Config.GroupingList.Add(i);
                                else
                                    Config.GroupingList.RemoveAt(index);
                            }
                            ImGui.NextColumn();
                        }
                        ImGui.End();
                    }

                    ImGui.PopID();
                }
            }
        }
        #endregion


        #region Chocobo Shit
        private bool LoadChocoboSave(string str)
        {
            try
            {
                var chocoboInput = JsonConvert.DeserializeObject<ChocoboInput>(str);
                if (chocoboInput?.list == null)
                    return false;

                // Build separately so malformed legacy data cannot partially clear
                // or replace the currently loaded furniture layout.
                var importedItems = new List<HousingItem>();
                int failed = 0;
                int successed = 0;
                if (iconToFurniture.Count == 0)
                {
                    var housingFurnitures = HousingPos.Data.GetExcelSheet<HousingFurniture>();
                    foreach (var furniture in housingFurnitures)
                    {
                        var item = furniture.Item.Value;
                        ushort iconId = item.Icon;
                        if (!iconToFurniture.ContainsKey(iconId))
                            iconToFurniture.Add(item.Icon, furniture.RowId);
                    }
                }
                bool oldSave = false;
                foreach (var chocoboItem in chocoboInput.list)
                {
                    var iconIdOrCategoryId = chocoboItem.categoryId;
                    Nullable<HousingFurniture> furniture = HousingPos.Data.GetExcelSheet<HousingFurniture>().GetRow(iconIdOrCategoryId + 0x30000);
                    if (furniture == null)
                    {
                        oldSave = true;
                        var furnitureId = iconToFurniture.ContainsKey(iconIdOrCategoryId) ? (int)iconToFurniture[iconIdOrCategoryId] : -1;
                        if(furnitureId == -1)
                        {
                            Plugin.Log($"Cannot find iconIdOrCategoryId:{iconIdOrCategoryId}");
                            failed += chocoboItem.count;
                            continue;
                        }
                        furniture = HousingPos.Data.GetExcelSheet<HousingFurniture>().GetRow((uint)furnitureId);
                    }
                    var item = furniture.Value.Item.Value;
                    int len = chocoboItem.count;
                    for (int i = 0; i < len; i++)
                    {
                        var x = chocoboItem.posX[i];
                        var y = chocoboItem.posY[i];
                        var z = chocoboItem.posZ[i];
                        var rotation = oldSave ? (float)(Math.Asin(chocoboItem.Rotation[i]) * 2) : chocoboItem.Rotation[i];
                        if (float.IsNaN(rotation))
                            rotation = 0;
                        importedItems.Add(new HousingItem(
                            furniture.Value.RowId, furniture.Value.ModelKey, item.RowId, 0, x, y, z, rotation, item.Name.ToString()));
                        successed++;
                    }
                }

                Config.HousingItemList = importedItems;
                Config.ResetRecord();
                Config.Save();
                Plugin.Log(String.Format(_localizer.Localize("Imported {0} chocobo items from your clipboard, {1} failed."), successed, failed));
                return true;
            }
            catch (Exception e)
            {
                Plugin.LogError($"Error while importing chocobo save: {e.Message}", e.ToString());
            }
            return false;
        }

        #endregion
        
        
        #region Cloud Upload & Import

        private static string GetCloudLocationText(CloudMap cloudMap)
        {
            if (!string.IsNullOrWhiteSpace(cloudMap?.Location))
                return cloudMap.Location.Trim();

            // Older map responses may not include the full Location string.
            // Fall back to the territory name for display, but it will be
            // categorized as Unknown because a district name does not identify
            // the plot's housing size.
            try
            {
                var territory = HousingPos.Data.GetExcelSheet<TerritoryType>().GetRow((uint)cloudMap.LocationId);
                if (territory.RowId != 0 && territory.PlaceName.RowId != 0)
                    return territory.PlaceName.Value.Name.ToString();
            }
            catch
            {
                // Keep the import list usable when a territory row is unavailable.
            }

            return "Unknown";
        }

        private static string? GetCloudCategory(string location)
        {
            if (string.IsNullOrWhiteSpace(location) ||
                string.Equals(location.Trim(), "Unknown", StringComparison.OrdinalIgnoreCase))
                return null;

            string normalized = location.Trim();
            foreach (var type in UploadHouseTypes)
            {
                if (string.Equals(normalized, type, StringComparison.OrdinalIgnoreCase))
                    return type;
            }

            // Match complete housing-type words, not arbitrary substrings.
            if (System.Text.RegularExpressions.Regex.IsMatch(location, @"\b(Private\s+Chambers?|Private\s+Room|FC\s+Room|Free\s+Company\s+Room)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                return "Private Chambers";
            if (System.Text.RegularExpressions.Regex.IsMatch(location, @"\bApartment\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                return "Apartment";
            if (System.Text.RegularExpressions.Regex.IsMatch(location, @"\bCottage\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                return "Small";
            if (System.Text.RegularExpressions.Regex.IsMatch(location, @"\bMansion\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                return "Large";
            if (System.Text.RegularExpressions.Regex.IsMatch(location, @"\bHouse\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase | System.Text.RegularExpressions.RegexOptions.CultureInvariant))
                return "Medium";

            return null;
        }

        private static string? GetCloudInteriorStyle(CloudMap map)
        {
            var metadata = (map?.Tags ?? string.Empty)
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(tag => tag.Trim())
                .FirstOrDefault(tag => tag.StartsWith(InteriorStyleTagPrefix, StringComparison.OrdinalIgnoreCase));

            if (string.IsNullOrEmpty(metadata)) return null;
            var value = metadata.Substring(InteriorStyleTagPrefix.Length).Trim();
            return InteriorStyles.FirstOrDefault(style => string.Equals(style, value, StringComparison.OrdinalIgnoreCase));
        }

        private static string? GetCloudCategory(CloudMap map)
        {
            var metadata = (map?.Tags ?? string.Empty)
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(tag => tag.Trim())
                .FirstOrDefault(tag => tag.StartsWith(HouseTypeTagPrefix, StringComparison.OrdinalIgnoreCase));

            if (!string.IsNullOrEmpty(metadata))
            {
                var value = metadata.Substring(HouseTypeTagPrefix.Length).Trim();
                var matched = UploadHouseTypes.FirstOrDefault(type =>
                    string.Equals(type, value, StringComparison.OrdinalIgnoreCase));
                if (matched != null)
                    return matched;
            }

            return GetCloudCategory(GetCloudLocationText(map));
        }

        private void DrawImportRow(int i, CloudMap cloudMap)
        {
            string uniqueId = i.ToString();
            string locationText = GetCloudLocationText(cloudMap);
            string category = GetCloudCategory(cloudMap);
            string displayLocation = category == null ? locationText :
                (string.Equals(category, locationText, StringComparison.OrdinalIgnoreCase) ? category : $"{category} — {locationText}");
            string interiorStyle = GetCloudInteriorStyle(cloudMap);
            bool isUnknown = category == null;

            ImGui.Text($"{cloudMap.Name}"); ImGui.NextColumn();
            // Emphasize the existing location/category indicator itself. Do not
            // append a second warning label or recolor the layout name/whole row.
            if (isUnknown)
                ImGui.TextColored(new Vector4(1.0f, 0.30f, 0.30f, 1.0f), displayLocation);
            else
                ImGui.TextUnformatted(displayLocation);
            if (interiorStyle != null)
                ImGui.TextDisabled($"Interior: {interiorStyle}");
            ImGui.NextColumn();
            ImGui.Text(string.Join(", ", GetCloudTags(cloudMap))); ImGui.NextColumn();
            if (ImGui.Button(_localizer.Localize("Import") + "##" + uniqueId))
            {
                Config.LocationId = cloudMap.LocationId;
                Config.MakePlaceHouseSize = GetCloudCategory(cloudMap) ?? string.Empty;
                Config.MakePlaceInteriorStyle = GetCloudInteriorStyle(cloudMap) ?? string.Empty;
                Config.Save();
                HousingPos.PluginLog.Info("CloudMap Hash: {0}", cloudMap.Hash);
                if (cloudMap.Hash != "")
                {
                    Task<string> cloudItems = HttpPost.GetItems(Config.DefaultCloudUri, cloudMap.Hash);
                    cloudItems.ContinueWith((t) => {
                        string str = t.Result;
                        try
                        {
                            Config.HousingItemList = JsonConvert.DeserializeObject<List<HousingItem>>(str);
                            Plugin.TranslateFurnitureList(ref Config.HousingItemList);
                            Config.ResetRecord();
                            Plugin.Log(String.Format(_localizer.Localize("Imported {0} items from Cloud."), Config.HousingItemList.Count));
                        }
                        catch (Exception e)
                        {
                            Plugin.LogError($"Error while importing items: {e.Message}", e.ToString());
                            LoadChocoboSave(str);
                        }
                    });
                }
            }
            ImGui.NextColumn();
        }

        private static IEnumerable<string> GetCloudTags(CloudMap map)
        {
            return (map?.Tags ?? string.Empty)
                .Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(tag => tag.Trim())
                .Where(tag => tag.Length > 0 &&
                    !tag.StartsWith(HouseTypeTagPrefix, StringComparison.OrdinalIgnoreCase) &&
                    !tag.StartsWith(InteriorStyleTagPrefix, StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase);
        }

        private static bool MatchesCloudSearch(CloudMap map, string query)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;

            var tags = string.Join(", ", GetCloudTags(map));
            var location = GetCloudLocationText(map);
            var category = GetCloudCategory(map) ?? string.Empty;
            var interiorStyle = GetCloudInteriorStyle(map) ?? string.Empty;
            var district = location;
            var fields = new[] { tags, category, interiorStyle, location, district };
            var terms = query.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            return terms.All(term => fields.Any(field =>
                field.IndexOf(term, StringComparison.OrdinalIgnoreCase) >= 0));
        }

        private static readonly string[] CloudCategories = { "Apartment", "Private Chambers", "Small", "Medium", "Large" };
        private static readonly string[] CloudSortLabels = { "Oldest", "Newest", "A-Z", "Z-A" };

        private void DrawImportList()
        {
            var maps = Config.CloudMap
                .Select((map, index) => new { Map = map, Index = index })
                .Where(entry => entry.Map != null)
                .ToList();

            ImGui.Columns(4, "CloudImportFilters", false);

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##CloudNameSearch", "Search name", ref ImportNameSearch, 128);
            ImGui.NextColumn();

            string categoryLabel = string.IsNullOrEmpty(ImportCategory) ? "Size" : ImportCategory;
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.16f, 0.17f, 0.19f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.22f, 0.23f, 0.26f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.26f, 0.28f, 0.32f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.62f, 0.66f, 0.72f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.055f, 0.065f, 0.08f, 1.0f));
            ImGui.SetNextItemWidth(-1);
            if (ImGui.BeginCombo("##CloudCategory", categoryLabel))
            {
                if (ImGui.Selectable("All", string.IsNullOrEmpty(ImportCategory)))
                    ImportCategory = string.Empty;
                foreach (var category in CloudCategories)
                {
                    if (ImGui.Selectable(category, string.Equals(ImportCategory, category, StringComparison.OrdinalIgnoreCase)))
                        ImportCategory = category;
                }
                ImGui.EndCombo();
            }
            ImGui.PopStyleColor(5);
            ImGui.NextColumn();

            ImGui.SetNextItemWidth(-1);
            ImGui.InputTextWithHint("##CloudTagSearch", "Search tag", ref ImportTagSearch, 128);
            ImGui.NextColumn();

            var sortButtonWidth = Math.Min(92f * ImGuiHelpers.GlobalScale, Math.Max(68f * ImGuiHelpers.GlobalScale, ImGui.GetColumnWidth() - ImGui.GetStyle().ItemSpacing.X));
            ImGui.SetNextItemWidth(sortButtonWidth);
            ImGui.PushStyleColor(ImGuiCol.Button, new Vector4(0.07f, 0.07f, 0.07f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonHovered, new Vector4(0.16f, 0.16f, 0.16f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.ButtonActive, new Vector4(0.22f, 0.22f, 0.22f, 1.0f));
            bool openSortMenu = ImGui.Button("Sort", new Vector2(sortButtonWidth, 0));
            ImGui.PopStyleColor(3);
            if (openSortMenu)
                ImGui.OpenPopup("##CloudSortPopup");
            if (ImGui.BeginPopup("##CloudSortPopup"))
            {
                for (int i = 0; i < CloudSortLabels.Length; i++)
                {
                    if (ImGui.Selectable(CloudSortLabels[i], ImportSortMode == i))
                        ImportSortMode = i;
                }
                ImGui.EndPopup();
            }
            ImGui.Columns(1);

            // Interior design is an independent filter row; it never changes house-size classification.
            ImGui.SetNextItemWidth(190 * ImGuiHelpers.GlobalScale);
            string interiorStyleLabel = string.IsNullOrEmpty(ImportInteriorStyle) ? "Interior: All" : ImportInteriorStyle;
            ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.16f, 0.17f, 0.19f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.22f, 0.23f, 0.26f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.26f, 0.28f, 0.32f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.62f, 0.66f, 0.72f, 1.0f));
            ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.055f, 0.065f, 0.08f, 1.0f));
            if (ImGui.BeginCombo("##CloudInteriorStyle", interiorStyleLabel))
            {
                if (ImGui.Selectable("All", string.IsNullOrEmpty(ImportInteriorStyle)))
                    ImportInteriorStyle = string.Empty;
                foreach (var style in InteriorStyles)
                {
                    if (ImGui.Selectable(style, string.Equals(ImportInteriorStyle, style, StringComparison.OrdinalIgnoreCase)))
                        ImportInteriorStyle = style;
                }
                ImGui.EndCombo();
            }
            ImGui.PopStyleColor(5);
            ImGui.SameLine(0, 5 * ImGuiHelpers.GlobalScale);
            ImGui.Button("!##CloudInteriorInfo", new Vector2(16f * ImGuiHelpers.GlobalScale, 0));
            if (ImGui.IsItemHovered())
                ImGui.SetTooltip("1686 old uploads predate the interior system. Select All to see them.");

            var filtered = maps.Where(entry =>
            {
                var map = entry.Map;
                var nameMatches = string.IsNullOrWhiteSpace(ImportNameSearch) ||
                    (map.Name ?? string.Empty).IndexOf(ImportNameSearch.Trim(), StringComparison.OrdinalIgnoreCase) >= 0;

                string category = GetCloudCategory(map);
                // Unknown layouts deliberately belong to every selected category.
                var categoryMatches = string.IsNullOrEmpty(ImportCategory) ||
                    category == null ||
                    string.Equals(category, ImportCategory, StringComparison.OrdinalIgnoreCase);

                var interiorStyle = GetCloudInteriorStyle(map);
                var interiorStyleMatches = string.IsNullOrEmpty(ImportInteriorStyle) ||
                    string.Equals(interiorStyle, ImportInteriorStyle, StringComparison.OrdinalIgnoreCase);
                var tagMatches = MatchesCloudSearch(map, ImportTagSearch);
                return nameMatches && categoryMatches && interiorStyleMatches && tagMatches;
            }).ToList();

            // Oldest is the original service order; Newest is its exact reverse.
            switch (ImportSortMode)
            {
                case 1:
                    filtered.Reverse();
                    break;
                case 2:
                    filtered = filtered.OrderBy(entry => entry.Map.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase).ToList();
                    break;
                case 3:
                    filtered = filtered.OrderByDescending(entry => entry.Map.Name ?? string.Empty, StringComparer.OrdinalIgnoreCase).ToList();
                    break;
            }

            ImGui.Text($"Showing {filtered.Count} of {maps.Count} layouts");

            // Keep the column labels fixed with the filters and result count.
            ImGui.Columns(4, "CloudItemsHeader", false);
            ImGui.Separator();
            ImGui.Text(_localizer.Localize("Name")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Location")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Tags")); ImGui.NextColumn();
            ImGui.Text(_localizer.Localize("Import")); ImGui.NextColumn();
            ImGui.Separator();
            ImGui.Columns(1);

            // Only the layout rows scroll; reserve space for the fixed footer buttons.
            if (ImGui.BeginChild("##CloudImportResults", new Vector2(0, -ImGui.GetFrameHeightWithSpacing()), false))
            {
                ImGui.Columns(4, "CloudItemsList", true);
                foreach (var entry in filtered)
                {
                    DrawImportRow(entry.Index, entry.Map);
                    ImGui.Separator();
                }
                ImGui.Columns(1);
            }
            ImGui.EndChild();
        }
        protected override void DrawUploadUi()
        {
            ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(440, 440), ImGuiCond.FirstUseEver);
            if (ImGui.Begin($"{Plugin.Name} - Cloud Upload", ref WindowCanUpload, ImGuiWindowFlags.NoScrollWithMouse))
            {
                if (ImGui.BeginChild("##SettingUpload", new Vector2(0, -ImGui.GetFrameHeightWithSpacing()), false))
                {
                    ImGui.TextUnformatted("Upload your housing layout");
                    ImGui.Separator();

                    ImGui.TextUnformatted("Upload name *");
                    ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                    ImGui.InputText("##UploadName", ref Config.UploadName, 255);
                    ImGui.TextDisabled("Required — give this layout a name.");

                    ImGui.Spacing();
                    ImGui.TextUnformatted("House type *");
                    string houseTypeLabel = string.IsNullOrWhiteSpace(Config.MakePlaceHouseSize)
                        ? "Select a house type..."
                        : Config.MakePlaceHouseSize;
                    ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.16f, 0.17f, 0.19f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.22f, 0.23f, 0.26f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.26f, 0.28f, 0.32f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.62f, 0.66f, 0.72f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.055f, 0.065f, 0.08f, 1.0f));
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo("##UploadHouseType", houseTypeLabel))
                    {
                        foreach (var type in UploadHouseTypes)
                        {
                            if (ImGui.Selectable(type, string.Equals(Config.MakePlaceHouseSize, type, StringComparison.OrdinalIgnoreCase)))
                                Config.MakePlaceHouseSize = type;
                        }
                        ImGui.EndCombo();
                    }
                    ImGui.PopStyleColor(5);
                    ImGui.TextDisabled("Required — choose Apartment, Private Chambers, Small, Medium, or Large.");

                    ImGui.Spacing();
                    ImGui.TextUnformatted("Interior style (optional)");
                    string interiorStyleLabel = string.IsNullOrWhiteSpace(Config.MakePlaceInteriorStyle)
                        ? "Select an interior style..."
                        : Config.MakePlaceInteriorStyle;
                    ImGui.PushStyleColor(ImGuiCol.FrameBg, new Vector4(0.16f, 0.17f, 0.19f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.FrameBgHovered, new Vector4(0.22f, 0.23f, 0.26f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.FrameBgActive, new Vector4(0.26f, 0.28f, 0.32f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.Border, new Vector4(0.62f, 0.66f, 0.72f, 1.0f));
                    ImGui.PushStyleColor(ImGuiCol.PopupBg, new Vector4(0.055f, 0.065f, 0.08f, 1.0f));
                    ImGui.SetNextItemWidth(-1);
                    if (ImGui.BeginCombo("##UploadInteriorStyle", interiorStyleLabel))
                    {
                        if (ImGui.Selectable("Not specified", string.IsNullOrEmpty(Config.MakePlaceInteriorStyle)))
                            Config.MakePlaceInteriorStyle = string.Empty;
                        foreach (var style in InteriorStyles)
                        {
                            if (ImGui.Selectable(style, string.Equals(Config.MakePlaceInteriorStyle, style, StringComparison.OrdinalIgnoreCase)))
                                Config.MakePlaceInteriorStyle = style;
                        }
                        ImGui.EndCombo();
                    }
                    ImGui.PopStyleColor(5);
                    ImGui.TextDisabled("Select the interior design used by this layout. Leave blank if unknown.");

                    ImGui.Spacing();
                    ImGui.TextUnformatted("Tags (optional)");
                    ImGui.TextDisabled("Choose only the tags that describe this layout.");
                    foreach (var tag in UploadTagOptions)
                    {
                        bool selected = SelectedUploadTags.Contains(tag, StringComparer.OrdinalIgnoreCase);
                        if (ImGui.Selectable(tag, selected))
                        {
                            if (selected)
                                SelectedUploadTags.RemoveAll(value => string.Equals(value, tag, StringComparison.OrdinalIgnoreCase));
                            else
                                SelectedUploadTags.Add(tag);
                        }
                    }

                    ImGui.Spacing();
                    ImGui.TextUnformatted("Custom tag (optional)");
                    ImGui.SetNextItemWidth(150 * ImGuiHelpers.GlobalScale);
                    ImGui.InputText("##CustomUploadTag", ref CustomTag, 40);
                    ImGui.SameLine();
                    if (ImGui.Button("Add##CustomUploadTag") && !string.IsNullOrWhiteSpace(CustomTag))
                    {
                        string custom = CustomTag.Trim();
                        if (!CustomUploadTags.Contains(custom, StringComparer.OrdinalIgnoreCase))
                            CustomUploadTags.Add(custom);
                        CustomTag = string.Empty;
                    }
                    for (int i = 0; i < CustomUploadTags.Count; i++)
                    {
                        ImGui.PushID("CustomTag" + i);
                        ImGui.TextUnformatted(CustomUploadTags[i]);
                        ImGui.SameLine();
                        if (ImGui.SmallButton("Remove"))
                        {
                            CustomUploadTags.RemoveAt(i);
                            ImGui.PopID();
                            break;
                        }
                        ImGui.PopID();
                    }

                    ImGui.Spacing();
                    ImGui.Separator();
                    ImGui.Checkbox("Upload anonymously", ref Config.Anonymous);
                    if (!Config.Anonymous)
                    {
                        ImGui.TextUnformatted("Uploader name");
                        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                        ImGui.InputText("##Uploader", ref Config.Uploader, 255);
                    }
                    else
                    {
                        Config.Uploader = "Anonymous";
                    }

                    ImGui.Text($"Layout contains {Config.UploadItems.Count} items.");

                    ImGui.Spacing();
                    bool validName = !string.IsNullOrWhiteSpace(Config.UploadName);
                    bool validHouseType = UploadHouseTypes.Contains(Config.MakePlaceHouseSize, StringComparer.OrdinalIgnoreCase);
                    bool validItems = Config.UploadItems != null && Config.UploadItems.Count > 0;
                    if (!validName)
                        ImGui.TextColored(new Vector4(1f, 0.35f, 0.35f, 1f), "Upload name is required.");
                    if (!validHouseType)
                        ImGui.TextColored(new Vector4(1f, 0.35f, 0.35f, 1f), "Select a house type before uploading.");
                    if (!validItems)
                        ImGui.TextColored(new Vector4(1f, 0.35f, 0.35f, 1f), "There are no items to upload.");

                    ImGui.BeginDisabled(!validName || !validHouseType || !validItems);
                    if (ImGui.Button("Upload layout"))
                    {
                        Config.Save();
                        string itemsJson = JsonConvert.SerializeObject(Config.UploadItems);
                        var allTags = SelectedUploadTags.Concat(CustomUploadTags).ToList();
                        // Store house type as a reserved metadata tag. This preserves the
                        // existing API/database schema and the territory LocationId while
                        // allowing old servers and old layouts to remain readable.
                        allTags.Add(HouseTypeTagPrefix + Config.MakePlaceHouseSize);
                        if (InteriorStyles.Contains(Config.MakePlaceInteriorStyle, StringComparer.OrdinalIgnoreCase))
                            allTags.Add(InteriorStyleTagPrefix + Config.MakePlaceInteriorStyle);
                        string tags = string.Join(",", allTags.Distinct(StringComparer.OrdinalIgnoreCase));
                        var contentId = HousingPos.PlayerState.ContentId.ToString();
                        var uploadTask = HttpPost.Post(Config.DefaultCloudUri, Config.LocationId,
                            Config.UploadName.Trim(), itemsJson, tags, Config.Uploader,
                            contentId, Config.Md5Salt);
                        CanUpload = false;
                        Plugin.Log($"Uploading {Config.UploadItems.Count} items to Cloud.");
                        uploadTask.ContinueWith(task =>
                        {
                            if (task.IsFaulted || task.IsCanceled)
                            {
                                var message = task.Exception?.GetBaseException().Message ?? "Upload was cancelled.";
                                Plugin.LogError($"Cloud upload failed: {message}", task.Exception?.ToString() ?? message);
                                CanUpload = true;
                                return;
                            }

                            string result = task.Result ?? string.Empty;
                            Plugin.Log(result);
                            if (result.IndexOf("Success", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                SelectedUploadTags.Clear();
                                CustomUploadTags.Clear();
                                CustomTag = string.Empty;
                                Config.MakePlaceHouseSize = string.Empty;
                                Config.MakePlaceInteriorStyle = string.Empty;
                                Config.Save();
                            }
                            else
                            {
                                CanUpload = true;
                            }
                        });
                    }
                    ImGui.EndDisabled();

                    ImGui.SameLine();
                    if (ImGui.Button("Cancel"))
                    {
                        PrepareUpload();
                        CanUpload = false;
                    }

                    // Keep advanced server configuration directly beneath Upload Layout.
                    if (ImGui.Button("Advanced server settings"))
                        ImGui.OpenPopup("##CloudAdvancedSettings");
                    if (ImGui.BeginPopup("##CloudAdvancedSettings"))
                    {
                        ImGui.TextUnformatted("Advanced cloud configuration");
                        ImGui.Separator();
                        ImGui.TextUnformatted("Server address");
                        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                        if (ImGui.InputText("##ServerAddr", ref Config.DefaultCloudUri, 255))
                            Config.Save();
                        ImGui.TextUnformatted("MD5 salt");
                        ImGui.SetNextItemWidth(220 * ImGuiHelpers.GlobalScale);
                        if (ImGui.InputText("##Md5Salt", ref Config.Md5Salt, 255))
                            Config.Save();
                        ImGui.TextDisabled("Change these only if you are configuring a different compatible cloud server.");
                        ImGui.EndPopup();
                    }

                    Config.Save();
                    ImGui.EndChild();
                }

                ImGui.End();
            }
        }

        protected override void DrawImportUi()
        {
            ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(520, 430), ImGuiCond.FirstUseEver);
            if (ImGui.Begin($"{Plugin.Name} - Import", ref WindowCanImport, ImGuiWindowFlags.NoScrollWithMouse))
            {
                if (CanImport)
                {
                    DrawImportList();
                    if (ImGui.Button("Clear filters"))
                    {
                        ImportNameSearch = string.Empty;
                        ImportTagSearch = string.Empty;
                        ImportCategory = string.Empty;
                        ImportInteriorStyle = string.Empty;
                        ImportSortMode = 0;
                    }
                    ImGui.SameLine();
                    if (ImGui.Button(_localizer.Localize("Cancel")))
                    {
                        CanImport = false;
                    }
                }
                ImGui.End();
            }
            

        }

        #endregion

    }
}