using System;
using System.Linq;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using HousingPos.Objects;
using System.Numerics;
using Newtonsoft.Json;

namespace HousingPos.Gui
{
    /// <summary>
    /// Independent, closeable material list. The furniture snapshot is stored in
    /// plugin configuration, not tied to the currently selected layout.
    /// </summary>
    public sealed class MaterialListWindow : Window<HousingPos>
    {
        private Configuration Config => Plugin.Config;
        private string status = string.Empty;

        public MaterialListWindow(HousingPos plugin) : base(plugin)
        {
            Visible = plugin.Config.MaterialListVisible;
        }

        protected override void DrawUi()
        {
            ImGui.SetNextWindowSize(ImGuiHelpers.ScaledVector2(520, 340), ImGuiCond.FirstUseEver);
            ImGui.SetNextWindowSizeConstraints(ImGuiHelpers.ScaledVector2(360, 220), ImGuiHelpers.ScaledVector2(1800, 1400));
            bool open = Config.MaterialListVisible;
            bool expanded = ImGui.Begin("Housing Materials", ref open, ImGuiWindowFlags.None);
            if (open != Config.MaterialListVisible)
            {
                Config.MaterialListVisible = open;
                Visible = open;
                Config.Save();
            }

            if (expanded)
            {
                ImGui.TextUnformatted("Saved furniture requirements");
                ImGui.SameLine();
                if (ImGui.SmallButton("Refresh from current layout"))
                {
                    Config.MaterialListItems = JsonConvert.DeserializeObject<System.Collections.Generic.List<HousingItem>>(
                        JsonConvert.SerializeObject(Config.HousingItemList)) ?? new System.Collections.Generic.List<HousingItem>();
                    Config.Save();
                    status = "Material list refreshed from the current layout.";
                }
                ImGui.SameLine();
                if (ImGui.SmallButton("Artisan"))
                {
                    var artisanResult = MaterialListService.Build(Config.MaterialListItems);
                    CreateArtisanList(artisanResult);
                }
                ImGui.SameLine();
                if (ImGui.SmallButton("Clear"))
                {
                    Config.MaterialListItems.Clear();
                    Config.Save();
                    status = "Material list cleared.";
                }

                var result = MaterialListService.Build(Config.MaterialListItems);
                ImGui.Separator();
                ImGui.Text($"Items: {result.TotalItems}   Remaining: {result.RemainingItems}");

                // Keep the window heading, actions, and counters fixed. Only the
                // furniture rows belong to this scrollable region.
                if (ImGui.BeginChild("##HousingPosPersistentMaterialsList", new Vector2(0, 0), false))
                {
                    if (result.Entries.Count == 0)
                    {
                        ImGui.TextUnformatted("No saved furniture requirements. Use Refresh from current layout to create a list.");
                    }
                    else if (ImGui.BeginTable("##HousingPosPersistentMaterials", 5,
                        ImGuiTableFlags.Borders | ImGuiTableFlags.RowBg | ImGuiTableFlags.SizingStretchProp | ImGuiTableFlags.ScrollY, new Vector2(0, 0)))
                    {
                        ImGui.TableSetupColumn("Item");
                        ImGui.TableSetupColumn("Required");
                        ImGui.TableSetupColumn("Owned");
                        ImGui.TableSetupColumn("Needed");
                        ImGui.TableSetupColumn("Source");
                        ImGui.TableHeadersRow();
                        foreach (var entry in result.Entries)
                        {
                            ImGui.TableNextRow();
                            ImGui.TableNextColumn(); ImGui.TextUnformatted(entry.Name);
                            ImGui.TableNextColumn(); ImGui.Text(entry.Required.ToString());
                            ImGui.TableNextColumn(); ImGui.Text(entry.Owned.ToString());
                            ImGui.TableNextColumn();
                            if (entry.Remaining == 0)
                                ImGui.TextColored(new Vector4(0.3f, 0.9f, 0.4f, 1f), $"{entry.Owned}/{entry.Required}");
                            else
                                ImGui.Text($"{entry.Owned}/{entry.Required} (need {entry.Remaining})");
                            ImGui.TableNextColumn(); ImGui.TextUnformatted(entry.Source);
                        }
                        ImGui.EndTable();
                    }
                }
                ImGui.EndChild();

                if (!string.IsNullOrWhiteSpace(status))
                    ImGui.TextWrapped(status);
            }

            ImGui.End();
        }

        private void CreateArtisanList(MaterialListResult result)
        {
            try
            {
                if (result.RecipeIds.Length == 0)
                {
                    status = "No craftable furniture or subcomponents were found.";
                    return;
                }

                var create = HousingPos.Interface.GetIpcSubscriber<string, uint[], int[], int>("Artisan.CreateList");
                var id = create.InvokeFunc("HousingPos - " + DateTime.Now.ToString("yyyy-MM-dd HH:mm"),
                    result.RecipeIds, result.CraftCounts);
                HousingPos.Interface.GetIpcSubscriber<int, object>("Artisan.OpenList").InvokeAction(id);
                status = $"Created and opened Artisan crafting list #{id}.";
            }
            catch (Exception ex)
            {
                status = $"Artisan is unavailable or rejected the list: {ex.Message}";
                HousingPos.PluginLog.Error(ex, "HousingPos: Artisan IPC failed.");
            }
        }

        protected override void DrawScreen() { }
        protected override void DrawUploadUi() { }
        protected override void DrawImportUi() { }
    }
}
