using System;
using System.Collections.Generic;
using System.Linq;
using Dalamud.Plugin;
using Dalamud.IoC;
using Dalamud.Game.Command;
using Dalamud.Game.Gui;
using Lumina.Excel.Sheets;
using HousingPos.Objects;
using System.Runtime.InteropServices;
using Dalamud.Game;
using Dalamud.Hooking;
using HousingPos.Gui;
using Dalamud.Game.ClientState;
using Dalamud.Data;
using Dalamud.Logging;
using Dalamud.Plugin.Services;
using Dalamud.Interface.Internal;
using System.Net;
using Dalamud.Game.ClientState.Conditions;

namespace HousingPos
{

    public class HousingPos : IDalamudPlugin
    {
        public string Name => "HousingPos Renewed";
        public PluginUi Gui { get; private set; }
        public Configuration Config { get; private set; }
        public OpcodeDefinition Opcode { get; private set; }
        public NativePlacement NativePlacement { get; private set; }


        [PluginService]
        public static ICommandManager CommandManager { get; private set; } = null!;
        [PluginService]
        public static IFramework Framework { get; private set; } = null!;
        [PluginService]
        public static ISigScanner SigScanner { get; private set; } = null!;
        [PluginService]
        public static IDalamudPluginInterface Interface { get; private set; } = null!;
        [PluginService]
        public static IGameGui GameGui { get; private set; } = null!;
        [PluginService]
        public static IChatGui ChatGui { get; private set; } = null!;
        [PluginService]
        public static IClientState ClientState { get; private set; } = null!;
        [PluginService]
        public static IObjectTable ObjectTable { get; private set; } = null!;
        [PluginService]
        public static IPlayerState PlayerState { get; private set; } = null!;
        [PluginService]
        public static IDataManager Data { get; private set; } = null!;
        public static ISigScanner Scanner => SigScanner;
        [PluginService]
        public static IGameInteropProvider Hook { get; private set; } = null!;
        [PluginService]
        public static IPluginLog PluginLog { get; private set; } = null!;
        [PluginService]
        public static ITextureProvider Tex { get; private set; } = null!;
        [PluginService]
        public static ICondition Condition { get; private set; } = null!;
        [PluginService]
        public static IGameInventory GameInventory { get; private set; } = null!;

        private Localizer _localizer;

        // Texture dictionary for the housing item icons.
        // public readonly Dictionary<ushort, TextureWrap> TextureDictionary = new Dictionary<ushort, TextureWrap>();

        private bool threadRunning = false;

        public List<HousingItem> HousingItemList = new List<HousingItem>();
        public List<int> PreviewPages = new List<int>();
        public uint PreviewTerritory = 0;

        public bool PreviewHookAvailable { get; private set; }
        public string PreviewHookStatus { get; private set; } = "Preview hook has not been initialized.";
        public IntPtr LoadHousingFunc;
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate Int64 LoadHousingFuncDelegate(Int64 a1, Int64 a2);
        private Hook<LoadHousingFuncDelegate> LoadHousingFuncHook;
        public IntPtr LoadHouFurFunc;
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate void LoadHouFurFuncDelegate(Int64 a1, IntPtr a2);
        private Hook<LoadHouFurFuncDelegate> LoadHouFurFuncHook;
        public IntPtr UIFunc;
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)]
        private delegate void UIFuncDelegate(Int64 a1, UInt32 a2, char a3);
        private Hook<UIFuncDelegate> UIFuncHook;
        public void Dispose()
        {
            // A plugin can fail part-way through construction. Cleanup must be safe
            // even when services, hooks, or the UI were never initialized.
            try
            {
                NativePlacement?.Dispose();
                NativePlacement = null;
                if (Condition != null)
                    Condition.ConditionChange -= OnConditionChange;
            }
            catch (Exception ex)
            {
                PluginLog?.Error(ex, "HousingPos Renewed: failed to detach condition event during cleanup.");
            }

            try
            {
                if (LoadHousingFuncHook != null)
                {
                    if (LoadHousingFuncHook.IsEnabled)
                        LoadHousingFuncHook.Disable();
                    LoadHousingFuncHook.Dispose();
                    LoadHousingFuncHook = null;
                }
            }
            catch (Exception ex)
            {
                PluginLog?.Error(ex, "HousingPos Renewed: failed to dispose housing hook.");
            }

            try
            {
                if (Config != null)
                    Config.PlaceAnywhere = false;
                if (ClientState != null)
                    ClientState.TerritoryChanged -= TerritoryChanged;
                if (CommandManager != null)
                    CommandManager.RemoveHandler("/hous");
                Gui?.Dispose();
                Gui = null;
            }
            catch (Exception ex)
            {
                PluginLog?.Error(ex, "HousingPos Renewed: failed to clean up plugin UI or command.");
            }
        }

        public HousingPos()
        {
            try
            {
                // Dalamud injects the static [PluginService] properties before
                // invoking this parameterless plugin constructor.
                if (Interface == null || CommandManager == null || Framework == null ||
                    SigScanner == null || GameGui == null || ChatGui == null ||
                    ClientState == null || ObjectTable == null || PlayerState == null ||
                    Data == null || Hook == null || PluginLog == null || Tex == null ||
                    Condition == null || GameInventory == null)
                {
                    throw new InvalidOperationException("Dalamud did not populate all required HousingPos plugin services.");
                }

                Config = Interface.GetPluginConfig() as Configuration ?? new Configuration();

                // Older or partially written configuration files can deserialize
                // collection fields as null. Normalize them before any startup code
                // enumerates or mutates them.
                Config.HousingItemList ??= new List<HousingItem>();
                Config.HiddenScreenItemHistory ??= new List<int>();
                Config.GroupingList ??= new List<int>();
                Config.Tags ??= new List<string>();
                Config.TagsSelectList ??= new List<bool>();
                Config.UploadItems ??= new List<HousingItem>();
                Config.CloudMap ??= new List<CloudMap>();

                // Move every existing installation to the shared cloud service and salt.
                // Reset the legacy persisted tag collection; upload tags are now temporary
                // selections managed by the upload window.
                if (Config.Version < 1)
                {
                    Config.DefaultCloudUri = "https://powdery.helioho.st/ffxiv";
                    Config.Md5Salt = "CSKM153q";
                    Config.Tags = new List<string>();
                    Config.TagsSelectList = new List<bool>();
                    Config.Version = 1;
                }
                Config.UILanguage = "en";

                // Furniture-key migration is helpful but must not prevent the plugin
                // UI from loading if a game-data sheet is temporarily unavailable.
                try
                {
                    RefreshFurnitureList(ref Config.HousingItemList);
                }
                catch (Exception migrationException)
                {
                    PluginLog.Warning(migrationException, "HousingPos Renewed: skipped furniture configuration migration during startup.");
                }

                Config.Grouping = false;
                // Persisting a migrated configuration is not required to construct
                // the plugin. A filesystem/configuration write failure must not
                // prevent the UI and remaining features from starting.
                try
                {
                    Config.Save();
                }
                catch (Exception saveException)
                {
                    PluginLog.Warning(saveException, "HousingPos Renewed: configuration could not be saved during startup; continuing with the in-memory configuration.");
                }

                _localizer = new Localizer(Config.UILanguage);

                Initialize();
                NativePlacement = new NativePlacement(this);

                CommandManager.AddHandler("/hous", new CommandInfo(CommandHandler)
                {
                    HelpMessage = "/hous - open HousingPos Renewed and load the housing item list."
                });
                Gui = new PluginUi(this);
                ClientState.TerritoryChanged += TerritoryChanged;
            }
            catch (Exception ex)
            {
                PluginLog?.Error(ex, "HousingPos Renewed failed during plugin initialization.");
                Dispose();
                throw;
            }
        }

        public void Initialize()
        {
            // Furniture-list capture and the layout UI do not depend on the native
            // preview hook, so keep those features available if a game update changes
            // the housing-load signature.
            Condition.ConditionChange += OnConditionChange;

            // Preserve the user's requested setting separately from the runtime-active state.
            // A failed hook must never leave Previewing true, since other housing safeguards
            // rely on Previewing to mean that the detour is actually operational.
            Config.PreviewRequested |= Config.Previewing;
            Config.Previewing = false;

            var previewHookStage = "signature scan";
            const string housingLoadSignature =
                "48 89 5C 24 ?? 48 89 6C 24 ?? 48 89 74 24 ?? 48 89 7C 24 ?? 41 56 48 83 EC 20 48 8B 71 08 48 8B FA";

            try
            {
                PreviewHookAvailable = false;
                PluginLog.Info($"HousingPos Renewed: Preview hook initialization started; stage={previewHookStage}.");
                PluginLog.Info($"HousingPos Renewed: scanning housing-load signature: {housingLoadSignature}");

                LoadHousingFunc = Scanner.ScanText(housingLoadSignature);
                if (LoadHousingFunc == IntPtr.Zero)
                    throw new InvalidOperationException("Signature scan returned a null address; this game client does not match the known housing-load signature.");

                PluginLog.Info($"HousingPos Renewed: housing-load signature resolved to 0x{LoadHousingFunc.ToInt64():X}.");
                previewHookStage = "hook creation";
                PluginLog.Info("HousingPos Renewed: creating housing-load detour hook.");
                LoadHousingFuncHook = Hook.HookFromAddress<LoadHousingFuncDelegate>(
                    LoadHousingFunc,
                    new LoadHousingFuncDelegate(LoadHousingFuncDetour)
                );

                if (LoadHousingFuncHook == null)
                    throw new InvalidOperationException("Hook creation returned null.");

                previewHookStage = "hook enable";
                PluginLog.Info("HousingPos Renewed: hook created; enabling housing-load detour.");
                LoadHousingFuncHook.Enable();
                if (!LoadHousingFuncHook.IsEnabled)
                    throw new InvalidOperationException("Hook Enable() returned without the hook becoming enabled.");

                PreviewHookAvailable = true;
                PreviewHookStatus = "Housing preview hook installed.";
                Config.Previewing = Config.PreviewRequested;
                Config.Save();
                PluginLog.Info($"HousingPos Renewed: Preview hook initialized successfully at 0x{LoadHousingFunc.ToInt64():X}; enabled={LoadHousingFuncHook.IsEnabled}; previewRequested={Config.PreviewRequested}.");
            }
            catch (Exception ex)
            {
                PreviewHookAvailable = false;
                PreviewHookStatus = $"Preview unavailable during {previewHookStage}: {ex.Message}";
                PluginLog.Error(ex, $"HousingPos Renewed: Preview hook initialization failed at stage '{previewHookStage}'.");
                // Preview is optional. Do not turn a persistence failure while
                // disabling it into a fatal plugin-construction failure.
                Config.Previewing = false;

                try
                {
                    if (LoadHousingFuncHook != null)
                    {
                        if (LoadHousingFuncHook.IsEnabled)
                            LoadHousingFuncHook.Disable();
                        LoadHousingFuncHook.Dispose();
                        LoadHousingFuncHook = null;
                    }
                }
                catch (Exception cleanupException)
                {
                    PluginLog.Error(cleanupException, "HousingPos Renewed: failed to clean up an incomplete preview hook.");
                }

                // Do not fail plugin loading because an optional native hook could
                // not be installed. The UI, saved layouts, import/export, and
                // furniture-list features remain usable.
                PluginLog.Error(ex, "HousingPos Renewed: preview hook unavailable; plugin loaded with preview disabled.");
            }
        }


        public void RefreshFurnitureList(ref List<HousingItem> FurnitureList)
        {
            FurnitureList ??= new List<HousingItem>();
            var furnitureSheet = Data.GetExcelSheet<HousingFurniture>();
            if (furnitureSheet == null)
                return;

            for (var i = 0; i < FurnitureList.Count; i++)
            {
                var item = FurnitureList[i];
                if (item == null || item.ModelKey == 0 || item.FurnitureKey != 0)
                    continue;

                var furnitureKey = (uint)(item.ModelKey + 0x30000);
                var furniture = furnitureSheet.GetRow(furnitureKey);
                // Lumina's generated GetRow returns the row struct directly;
                // a missing row is represented by the default row (RowId == 0).
                if (furniture.RowId == 0)
                    continue;

                item.FurnitureKey = furnitureKey;
                item.ModelKey = furniture.ModelKey;
            }
        }

        public void TranslateFurnitureList(ref List<HousingItem> FurnitureList)
        {
            for (var i = 0; i < FurnitureList.Count; i++)
            {
                if (FurnitureList[i].FurnitureKey == 0)
                {
                    RefreshFurnitureList(ref FurnitureList);
                    break;
                }
            }
            for (var i = 0; i < FurnitureList.Count; i++)
            {
                Nullable<HousingFurniture> furniture = Data.GetExcelSheet<HousingFurniture>().GetRow(FurnitureList[i].FurnitureKey);
                FurnitureList[i].Name = furniture == null ? "" : furniture.Value.Item.Value.Name.ToString();
            }
            FurnitureList = FurnitureList.Where(e => e.Name != "").ToList();
        }


        private void OnConditionChange(ConditionFlag flag, bool value)
        {
            if (flag != ConditionFlag.UsingHousingFunctions)
            {
                return;
            }

            if (Config.Previewing)  // disable decorate UI
            {
                LogError("Decorating in preview mode can be dangerous! Moving items will affect your own house layout. Please proceed with caution.");
                return;
            }

            if (HousingItemList.Count > 0 && Config.HousingItemList.Count == 0)
            {
                Log(String.Format(_localizer.Localize("Load {0} furnitures."), HousingItemList.Count));
                RefreshFurnitureList(ref HousingItemList);
                RefreshFurnitureList(ref Config.HousingItemList);
                Config.HousingItemList = HousingItemList.ToList();
                Config.HiddenScreenItemHistory = new List<int>();
                var territoryTypeId = ClientState.TerritoryType;
                Config.LocationId = (int)territoryTypeId;
                Config.Save();
            }
            else
            {
                Log(_localizer.Localize("Please clear the furniture list and re-enter house to load current furniture list."));
            }
        }

        private void UIFuncDetour(Int64 a1, UInt32 a2, char a3)
        {
            //Log($"TestFuncHook: {a1}, {a2}, {(int)a3}");
            if(a2 == 67 && a3 == 1 )
            {
                if (Config.Previewing)  // disable decorate UI
                {
                    LogError("Decorating in preview mode can be dangerous! Moving items will affect your own house layout. Please proceed with caution.");
                    this.UIFuncHook.Original(a1, a2, (char)0);
                    return;
                }
                if(HousingItemList.Count > 0 && Config.HousingItemList.Count == 0)
                {
                    Log(String.Format(_localizer.Localize("Load {0} furnitures."), HousingItemList.Count));
                    RefreshFurnitureList(ref HousingItemList);
                    RefreshFurnitureList(ref Config.HousingItemList);
                    Config.HousingItemList = HousingItemList.ToList();
                    Config.HiddenScreenItemHistory = new List<int>();
                    var territoryTypeId = ClientState.TerritoryType;
                    Config.LocationId = (int)territoryTypeId;
                    Config.Save();
                }
                else
                {
                    Log(_localizer.Localize("Please clear the furniture list and re-enter house to load current furniture list."));
                }
            }
            this.UIFuncHook.Original(a1, a2, a3);
        }

        /*
        public void LoadHouFurFuncDetour(Int64 a1, IntPtr a2)
        {
            PluginLog.Info($"a1:{a1:X} a2:{a2:X}");
            this.LoadHouFurFuncHook.Original(a1, a2);
        }
        */

        private Int64 LoadHousingFuncDetour(Int64 a1, Int64 a2)
        {
            IntPtr dataPtr = (IntPtr)a2;

            byte[] posArr = new byte[2416];
            Marshal.Copy(dataPtr, posArr, 0, 12);
            if (BitConverter.ToString(posArr).Replace("-", " ").StartsWith("FF FF FF FF FF FF FF FF"))
            {
                HousingItemList.Clear();
                Config.DrawScreen = false;
                Config.Save();
                return this.LoadHousingFuncHook.Original(a1, a2);
            }
            if (Config.Previewing)
            {
                RefreshFurnitureList(ref Config.HousingItemList);
                if (DateTime.Now > Config.lastPosPackageTime.AddSeconds(5))
                {
                    PreviewPages.Clear();
                    Config.lastPosPackageTime = DateTime.Now;
                    Config.Save();
                }
                int curPage = 0;
                int count = 0;
                while (PreviewPages.IndexOf(curPage) != -1)
                    curPage++;
                /*
                string s = string.Join(",", PreviewPages);
                // Log($"PreviewPages:{s}");
                // Log($"curPage:{curPage}");
                */
                PreviewPages.Add(curPage);
                List<string> compatibleTalks = new()
                {
                    "CmnDefHousingObject",
                    "CmnDefRetainerBell",
                    "ComDefCompanyChest",
                    "CmnDefBeautySalon",
                    "CmnDefCutSceneReplay",
                    "CmnDefMiniGame",
                    "CmnDefCabinet",
                    "HouFurVisitNote"
                };
                for (int i = 12; i < posArr.Length && i + 24 < posArr.Length; i += 24)
                {
                    var hashIndex = ((i - 12) / 24) + curPage * 100;
                    if(hashIndex < Config.HousingItemList.Count)
                    {
                        count++;
                        var item = Config.HousingItemList[hashIndex];
                        var furniture = Data.GetExcelSheet<HousingFurniture>().GetRow(item.FurnitureKey);
                        ushort furnitureNetId = (ushort)(item.FurnitureKey - 0x30000);
                        byte[] itemBytes = new byte[24];
                        itemBytes[2] = 1;
                        if (furniture.CustomTalk.RowId > 0)
                        {
                            string talk = furniture.CustomTalk.Value.Name.ToString().Split('_')[0];
                            if (compatibleTalks.Contains(talk))
                            {
                                itemBytes[2] = 1;
                            }
                            else
                            {
                                switch (talk)
                                {
                                    case "CmnDefHousingDish":
                                        itemBytes[2] = 0;
                                        break;
                                    case "HouFurOrchestrion":
                                        itemBytes[2] = 2;
                                        break;
                                    case "HouFurAquarium":
                                        furnitureNetId = 0x1EF;
                                        itemBytes[2] = 1;
                                        break;
                                    case "HouFurVase":
                                        ushort oldId = furnitureNetId;
                                        furnitureNetId = oldId switch
                                        {
                                            196828 - 0x30000 => 196751 - 0x30000,
                                            196829 - 0x30000 => 196752 - 0x30000,
                                            _ => 196753 - 0x30000,
                                        };
                                        itemBytes[2] = 1;
                                        break;
                                    case "HouFurPlantPot":
                                        furnitureNetId = 0x160;
                                        itemBytes[2] = 1;
                                        break;
                                    case "HouFurPicture":
                                    case "HouFurFishprint":
                                        furnitureNetId = (ushort)(furnitureNetId == 0x222 ? 0x2F0 : 0x1E);
                                        itemBytes[2] = 1;
                                        break;
                                    case "HouFurWallpaperPartition":
                                        furnitureNetId = 0x20C;
                                        itemBytes[2] = 1;
                                        break;
                                    default:
                                        PluginLog.Info($"ignore {furniture.Item.Value.Name}:{furniture.CustomTalk.Value.Name}");
                                        Array.Copy(itemBytes, 0, posArr, i, 24);
                                        count--;
                                        continue;
                                }
                            }
                        }

                        BitConverter.GetBytes(furnitureNetId).CopyTo(itemBytes, 0);
                        itemBytes[4] = item.Stain;
                        BitConverter.GetBytes(item.Rotate).CopyTo(itemBytes, 8);
                        BitConverter.GetBytes(item.X).CopyTo(itemBytes, 12);
                        BitConverter.GetBytes(item.Y).CopyTo(itemBytes, 16);
                        BitConverter.GetBytes(item.Z).CopyTo(itemBytes, 20);
                        /*
                        byte[] tmpArr = new byte[24];
                        Array.Copy(itemBytes, 0, tmpArr, 0, 24);
                        PluginLog.Log($"Replace {item.Name}:" + (BitConverter.ToString(tmpArr).Replace("-", " ")));
                        */
                        Array.Copy(itemBytes, 0, posArr, i, 24);
                    }
                }
                Log(String.Format(_localizer.Localize("Previewing {0} furnitures."), count));
                PreviewTerritory = ClientState.TerritoryType;
                Marshal.Copy(posArr, 0, dataPtr, 2416);
                return this.LoadHousingFuncHook.Original(a1, a2);
            }


            Marshal.Copy(dataPtr, posArr, 0, 2416);
            if (DateTime.Now > Config.lastPosPackageTime.AddSeconds(5))
            {
                HousingItemList.Clear();
                // Config.HousingItemList.Clear();
                Config.lastPosPackageTime = DateTime.Now;
                Config.Save();
            }
            /*
            byte[] headArr = new byte[12];
            Array.Copy(posArr, 0, headArr, 0, 12);
            Log($"Head: {BitConverter.ToString(headArr).Replace('-', ' ')}");
            */
            int cnt = 0;
            for (int i = 12; i < posArr.Length && i + 24 < posArr.Length; i += 24)
            {
                uint furnitureKey = (uint)(BitConverter.ToUInt16(posArr, i) + 0x30000);
                var furniture = Data.GetExcelSheet<HousingFurniture>().GetRow(furnitureKey);
                var item = furniture.Item.Value;
                if (item.RowId == 0) continue;
#if DEBUG
                byte[] tmpArr = new byte[24];
                Array.Copy(posArr, i, tmpArr, 0, 24);
                PluginLog.Info($"{item.Name}:" + (BitConverter.ToString(tmpArr).Replace("-", " ")));
                if (furniture.CustomTalk.RowId > 0 || furniture.Item.Value.Name.ToString().Contains("Partition", StringComparison.OrdinalIgnoreCase))
                {
                    string talk = furniture.CustomTalk.Value.Name.ToString();
                    PluginLog.Info($"FurnitureTalk {furniture.Item.Value.Name}: {talk}");
                    PluginLog.Info(BitConverter.ToString(tmpArr).Replace("-", " "));
                }
#endif

                byte stain = posArr[i + 4];
                var rotate = BitConverter.ToSingle(posArr, i + 8);
                var x = BitConverter.ToSingle(posArr, i + 12);
                var y = BitConverter.ToSingle(posArr, i + 16);
                var z = BitConverter.ToSingle(posArr, i + 20);
                cnt++;
                HousingItemList.Add(new HousingItem(
                        furnitureKey,
                        furniture.ModelKey,
                        item.RowId,
                        stain,
                        x,
                        y,
                        z,
                        rotate,
                        item.Name.ToString()
                    ));
            }
            return this.LoadHousingFuncHook.Original(a1, a2);
        }
        private void TerritoryChanged(uint e)
        {
            Config.DrawScreen = false;
            Config.Save();
        }
        public void CommandHandler(string command, string arguments)
        {
            var args = arguments.Trim().Replace("\"", string.Empty);

            if (string.IsNullOrEmpty(args) || args.Equals("config", StringComparison.OrdinalIgnoreCase))
            {
                Gui.ConfigWindow.Visible = !Gui.ConfigWindow.Visible;
                return;
            }
        }

        public void Log(string message, string detail_message = "")
        {
            //if (!Config.PrintMessage) return;
            var msg = $"[{Name}] {message}";
            PluginLog.Info(detail_message == "" ? msg : detail_message);
            ChatGui.Print(msg);
        }
        public void LogError(string message, string detail_message = "")
        {
            //if (!Config.PrintError) return;
            var msg = $"[{Name}] {message}";
            PluginLog.Error(detail_message == "" ? msg : detail_message);
            ChatGui.PrintError(msg);
        }

    }

}
