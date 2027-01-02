using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Dalamud.Hooking;
using Dalamud.Plugin.Services;
using HousingPos.Objects;
using Lumina.Excel.Sheets;

namespace HousingPos
{
    /// <summary>Native furniture placement adapted from the ReMakePlace placement flow.</summary>
    public sealed unsafe class NativePlacement : IDisposable
    {
        private const string SelectSig = "48 85 D2 0F 84 ?? ?? ?? ?? 53 41 56 48 83 EC ?? 48 89 6C 24";
        private const string PlaceSig = "48 89 5C 24 10 48 89 74 24 18 57 48 83 EC 20 4C 8B 41 18 33 FF 0F B6 F2";
        private readonly HousingPos plugin;
        private readonly IntPtr moduleAddress, worldAddress;
        private Hook<SelectItemDelegate> selectHook;
        private Hook<PlaceItemDelegate> placeHook;
        private readonly Queue<(HousingItem Item, IntPtr Pointer)> queue = new();
        private CancellationTokenSource cancellation;
        private IntPtr placeAnywhereAddress, wallAnywhereAddress, wallmountAnywhereAddress;
        private PlacementFlags restorePlaceAnywhere;

        private struct PlacementFlags
        {
            public bool Place;
            public bool Wall;
            public bool Wallmount;
        }
        private bool placeAnywhereWasChanged;
        private IntPtr selectedTransformItemPointer = IntPtr.Zero;
        private uint selectedTransformFurnitureKey = 0;
        private HousingItem selectedTransformLayoutItem = null!;
        private int total, completed, placed, unmatched, failed;
        private bool disposed;
        private IntPtr liveDragMasterPointer = IntPtr.Zero;
        private HousingItem liveDragGroup = null!;
        private List<(HousingItem Item, IntPtr Pointer)> liveDragChildren = new();
        private Vector3 lastLiveDragPosition;
        private Quaternion lastLiveDragRotation;
        private long nextLiveDragResolveAttempt;
        private IntPtr lastLiveDragResolutionWarningPointer = IntPtr.Zero;
        private IntPtr selectedTransformGroupPointer = IntPtr.Zero;
        private List<(HousingItem Item, IntPtr Pointer)> selectedTransformGroupChildren = new();

        public bool IsAvailable => !disposed && selectHook != null && placeHook != null && moduleAddress != IntPtr.Zero && worldAddress != IntPtr.Zero;
        public bool IsRunning { get; private set; }
        public string ProgressText { get; private set; } = "";

        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] private delegate void SelectItemDelegate(IntPtr housing, IntPtr item);
        [UnmanagedFunctionPointer(CallingConvention.ThisCall)] private delegate void PlaceItemDelegate(IntPtr housing, IntPtr item);

        [StructLayout(LayoutKind.Explicit)] private struct LayoutWorld { [FieldOffset(0x40)] public HousingStructure* Structure; }
        [StructLayout(LayoutKind.Explicit)] private struct HousingModule
        {
            // ReMakePlace's HousingModule.currentTerritory is the active manager at offset 0.
            [FieldOffset(0x00)] public HousingObjectManager* Current;
            [FieldOffset(0x08)] public HousingObjectManager* Outdoor;
            [FieldOffset(0x10)] public HousingObjectManager* Indoor;
        }
        [StructLayout(LayoutKind.Explicit)] private struct HousingStructure
        {
            [FieldOffset(0x00)] public int Mode;
            [FieldOffset(0x18)] public HousingItemStruct* ActiveItem;
        }
        [StructLayout(LayoutKind.Explicit)] private struct HousingItemStruct
        {
            [FieldOffset(0x50)] public Vector3 Position;
            [FieldOffset(0x60)] public Quaternion Rotation;
        }
        [StructLayout(LayoutKind.Explicit)] private struct HousingObjectManager
        {
            [FieldOffset(0x12628)] public HousingGameObject* IndoorActive;
            [FieldOffset(0x129F8)] public HousingGameObject* OutdoorActive;
        }
        [StructLayout(LayoutKind.Explicit, Size = 0x1D0)] private struct HousingGameObject
        {
            [FieldOffset(0x084)] public uint FurnitureKey;
            [FieldOffset(0x0B0)] public float X;
            [FieldOffset(0x0B4)] public float Y;
            [FieldOffset(0x0B8)] public float Z;
            [FieldOffset(0x108)] public HousingItemStruct* Item;
            [FieldOffset(0x1B0)] public byte Stain;
        }

        public NativePlacement(HousingPos plugin)
        {
            this.plugin = plugin;
            IntPtr module = IntPtr.Zero, world = IntPtr.Zero;
            try
            {
                module = HousingPos.Scanner.GetStaticAddressFromSig("48 8B 05 ?? ?? ?? ?? 8B 52");
                world = HousingPos.Scanner.GetStaticAddressFromSig("48 8B D1 48 8B 0D ?? ?? ?? ?? 48 85 C9 74 0A", 3);
                var select = HousingPos.Scanner.ScanText(SelectSig);
                var place = HousingPos.Scanner.ScanText(PlaceSig);
                if (module == IntPtr.Zero || world == IntPtr.Zero || select == IntPtr.Zero || place == IntPtr.Zero)
                    throw new InvalidOperationException("One or more native housing signatures could not be resolved.");
                moduleAddress = module;
                worldAddress = world;
                var placeAnywhere = HousingPos.Scanner.ScanText("C6 83 ?? ?? ?? ?? ?? 0F 29 44 24");
                var wallAnywhere = HousingPos.Scanner.ScanText("48 85 C0 74 ?? C6 87 ?? ?? 00 00 00");
                var wallmountAnywhere = HousingPos.Scanner.ScanText("C6 87 83 01 00 00 00 48 83 C4 ??");
                placeAnywhereAddress = placeAnywhere == IntPtr.Zero ? IntPtr.Zero : placeAnywhere + 6;
                wallAnywhereAddress = wallAnywhere == IntPtr.Zero ? IntPtr.Zero : wallAnywhere + 11;
                wallmountAnywhereAddress = wallmountAnywhere == IntPtr.Zero ? IntPtr.Zero : wallmountAnywhere + 6;
                selectHook = HousingPos.Hook.HookFromAddress<SelectItemDelegate>(select, SelectDetour);
                placeHook = HousingPos.Hook.HookFromAddress<PlaceItemDelegate>(place, PlaceDetour);
                selectHook.Enable();
                placeHook.Enable();
                HousingPos.Framework.Update += OnFrameworkUpdate;
                HousingPos.PluginLog.Info("HousingPos Renewed: native furniture placement initialized.");
            }
            catch (Exception ex)
            {
                DisposeHooks();
                HousingPos.PluginLog.Error(ex, "HousingPos Renewed: native furniture placement could not initialize.");
            }
        }

        private void SelectDetour(IntPtr housing, IntPtr item) => selectHook.Original(housing, item);

        // PlaceItem is called when a selected object is committed, not continuously
        // throughout a mouse drag. Poll the active housing item on the framework thread
        // so grouped children follow the master's live native transform.
        private void OnFrameworkUpdate(IFramework framework)
        {
            if (disposed || !IsAvailable || IsRunning || plugin.Config?.Previewing != false)
                return;

            try
            {
                var structure = GetStructure();
                var manager = GetManager(GetModule());
                if (!CanPlace(structure) || manager == null || structure->ActiveItem == null)
                {
                    ResetLiveDragTracking();
                    return;
                }

                var active = structure->ActiveItem;
                var activePointer = (IntPtr)active;
                if (activePointer != liveDragMasterPointer)
                {
                    ResetLiveDragTracking();
                    liveDragMasterPointer = activePointer;
                }

                // Keep retrying selection-to-layout resolution while this same item is
                // active. The first framework tick can occur before the UI selection
                // mapping is ready; recording the pointer and never retrying would leave
                // grouped dragging disabled until the player selected the item again.
                if (liveDragGroup == null || liveDragChildren.Count == 0)
                {
                    long now = Environment.TickCount64;
                    if (now < nextLiveDragResolveAttempt)
                        return;
                    nextLiveDragResolveAttempt = now + 100;

                    if (!TryGetSelectedLayoutItem(plugin.Config.HousingItemList, out var selected, out var selectedPointer) ||
                        selectedPointer != activePointer || selected?.children == null || selected.children.Count == 0)
                        return;

                    if (!TryResolveGroupedChildren(selected, plugin.Config.HousingItemList, manager, activePointer, out var children, out var error))
                    {
                        if (lastLiveDragResolutionWarningPointer != activePointer)
                        {
                            HousingPos.PluginLog.Warning($"HousingPos Renewed: could not begin live grouped dragging: {error}");
                            lastLiveDragResolutionWarningPointer = activePointer;
                        }
                        return;
                    }

                    lastLiveDragResolutionWarningPointer = IntPtr.Zero;
                    liveDragGroup = selected;
                    liveDragChildren = children;
                    lastLiveDragPosition = active->Position;
                    lastLiveDragRotation = active->Rotation;
                    return;
                }

                var position = active->Position;
                var rotation = active->Rotation;
                if (Vector3.DistanceSquared(position, lastLiveDragPosition) < 0.00000001f &&
                    Math.Abs(Quaternion.Dot(rotation, lastLiveDragRotation)) > 0.9999999f)
                    return;

                liveDragGroup.X = position.X;
                liveDragGroup.Y = position.Y;
                liveDragGroup.Z = position.Z;
                liveDragGroup.Rotate = (float)(2.0 * Math.Atan2(rotation.Y, rotation.W));
                while (liveDragGroup.Rotate > Math.PI) liveDragGroup.Rotate -= (float)(Math.PI * 2);
                while (liveDragGroup.Rotate < -Math.PI) liveDragGroup.Rotate += (float)(Math.PI * 2);

                // If a nested child is moved directly in-game, retain its new offset
                // from its parent so later movement of the ancestor keeps the assembly connected.
                if (TryFindParent(plugin.Config.HousingItemList, liveDragGroup, out var layoutParent))
                    liveDragGroup.CalcRelativeTo(layoutParent);

                liveDragGroup.ReCalcChildrenPos();
                if (!ApplyGroupedChildTransforms(structure, manager, liveDragChildren, false, out var applyError))
                    HousingPos.PluginLog.Warning($"HousingPos Renewed: live grouped dragging paused: {applyError}");

                lastLiveDragPosition = position;
                lastLiveDragRotation = rotation;
            }
            catch (Exception ex)
            {
                HousingPos.PluginLog.Warning(ex, "HousingPos Renewed: live grouped drag synchronization failed.");
                ResetLiveDragTracking();
            }
        }

        private static bool TryFindParent(IEnumerable<HousingItem> roots, HousingItem child, out HousingItem parent)
        {
            foreach (var candidate in roots ?? Enumerable.Empty<HousingItem>())
            {
                if (candidate?.children == null) continue;
                if (candidate.children.Any(item => ReferenceEquals(item, child)))
                {
                    parent = candidate;
                    return true;
                }
                if (TryFindParent(candidate.children, child, out parent))
                    return true;
            }

            parent = null!;
            return false;
        }

        private void ResetLiveDragTracking()
        {
            liveDragMasterPointer = IntPtr.Zero;
            liveDragGroup = null!;
            liveDragChildren.Clear();
            nextLiveDragResolveAttempt = 0;
            lastLiveDragResolutionWarningPointer = IntPtr.Zero;
        }
        private void PlaceDetour(IntPtr housing, IntPtr item)
        {
            placeHook.Original(housing, item);
            try
            {
                SynchronizeGroupedChildrenAfterPlacement(item);
            }
            catch (Exception ex)
            {
                HousingPos.PluginLog.Warning(ex, "HousingPos Renewed: could not synchronize grouped furniture after an in-game placement.");
            }
        }
        private HousingModule* GetModule() => moduleAddress == IntPtr.Zero ? null : (HousingModule*)Marshal.ReadIntPtr(moduleAddress);
        private HousingStructure* GetStructure()
        {
            if (worldAddress == IntPtr.Zero) return null;
            var world = (LayoutWorld*)Marshal.ReadIntPtr(worldAddress);
            return world == null ? null : world->Structure;
        }
        private HousingObjectManager* GetManager(HousingModule* module) =>
            module == null ? null : module->Current;
        // Mode 2 is Rotate Furniture mode. ActiveItem is only populated while an
        // individual object is selected; it is not part of the mode state. Requiring it
        // here incorrectly rejects Set All immediately after entering the mode and also
        // rejects later Set All iterations when the game clears the active selection.
        private bool CanPlace(HousingStructure* structure) => structure != null && structure->Mode == 2;

        private struct PlacedObjectRef
        {
            public IntPtr Pointer;
            public IntPtr ItemPointer;
            public uint FurnitureKey;
            public byte Stain;
            public float X, Y, Z;
            public float Rotate;
        }

        private List<PlacedObjectRef> GetObjects(HousingObjectManager* manager)
        {
            var result = new List<PlacedObjectRef>();
            if (manager == null) return result;
            var pointers = (ulong*)((byte*)manager + 0x11260);
            for (int i = 0; i < 600; i++)
            {
                if (pointers[i] == 0) continue;
                var obj = (HousingGameObject*)pointers[i];
                if (obj != null && obj->Item != null && obj->FurnitureKey != 0)
                    result.Add(new PlacedObjectRef
                    {
                        Pointer = (IntPtr)obj,
                        ItemPointer = (IntPtr)obj->Item,
                        FurnitureKey = obj->FurnitureKey,
                        Stain = obj->Stain,
                        X = obj->X, Y = obj->Y, Z = obj->Z,
                        Rotate = (float)(2.0 * Math.Atan2(obj->Item->Rotation.Y, obj->Item->Rotation.W))
                    });
            }
            return result;
        }

        // Capture furniture from the active house without requiring Rotate Furniture
        // mode and without modifying any in-game object.
        public bool TryReadHouse(out List<HousingItem> items, out string error)
        {
            items = new List<HousingItem>();
            error = null;
            if (!IsAvailable)
            {
                error = "Native housing access is unavailable.";
                return false;
            }

            try
            {
                var manager = GetManager(GetModule());
                if (manager == null)
                {
                    error = "The game is not currently providing an active housing object manager. Enter your house and try again.";
                    return false;
                }

                var objects = GetObjects(manager);
                if (objects.Count == 0)
                {
                    error = "No placed furniture was found. Make sure you are inside your house and try again.";
                    return false;
                }

                var furnitureSheet = HousingPos.Data.GetExcelSheet<HousingFurniture>();
                if (furnitureSheet == null)
                {
                    error = "The game's housing furniture data is not available.";
                    return false;
                }

                foreach (var obj in objects)
                {
                    var furniture = furnitureSheet.GetRow(obj.FurnitureKey);
                    if (furniture.RowId == 0 || furniture.Item.RowId == 0)
                        continue;

                    var item = furniture.Item.Value;
                    if (!float.IsFinite(obj.X) || !float.IsFinite(obj.Y) ||
                        !float.IsFinite(obj.Z) || !float.IsFinite(obj.Rotate))
                        continue;

                    items.Add(new HousingItem(obj.FurnitureKey, furniture.ModelKey, item.RowId,
                        obj.Stain, obj.X, obj.Y, obj.Z, obj.Rotate, item.Name.ToString()));
                }

                if (items.Count == 0)
                {
                    error = "Furniture was detected, but none of its entries could be resolved through the game's furniture data.";
                    return false;
                }

                return true;
            }
            catch (Exception ex)
            {
                items.Clear();
                error = "Could not read the current house: " + ex.Message;
                HousingPos.PluginLog.Error(ex, "HousingPos Renewed: reading furniture from the current house failed.");
                return false;
            }
        }

        // Keep physical child pointers stable throughout repeated slider updates. Matching
        // children again after their coordinates have already changed can associate
        // duplicate furniture with the wrong native objects.
        private bool TryGetCachedGroupedChildren(
            HousingItem parent,
            IList<HousingItem> layout,
            HousingObjectManager* manager,
            out List<(HousingItem Item, IntPtr Pointer)> children,
            out string error)
        {
            children = new List<(HousingItem Item, IntPtr Pointer)>();
            error = null;
            if (parent?.children == null || parent.children.Count == 0)
            {
                selectedTransformGroupPointer = IntPtr.Zero;
                selectedTransformGroupChildren.Clear();
                return true;
            }

            var expectedItems = Flatten(parent.children).ToList();
            if (selectedTransformGroupPointer == selectedTransformItemPointer &&
                selectedTransformGroupChildren.Count == expectedItems.Count &&
                expectedItems.Select((item, index) => ReferenceEquals(item, selectedTransformGroupChildren[index].Item)).All(x => x))
            {
                var liveObjects = GetObjects(manager);
                if (selectedTransformGroupChildren.All(child =>
                    liveObjects.Count(x => x.ItemPointer == child.Pointer && x.FurnitureKey == child.Item.FurnitureKey) == 1))
                {
                    children = selectedTransformGroupChildren;
                    return true;
                }
            }

            if (!TryResolveGroupedChildren(parent, layout, manager, selectedTransformItemPointer, out children, out error))
                return false;

            selectedTransformGroupPointer = selectedTransformItemPointer;
            selectedTransformGroupChildren = children.ToList();
            return true;
        }

        private static float DistanceSquared(PlacedObjectRef obj, HousingItem target)
        {
            var dx = obj.X - target.X;
            var dy = obj.Y - target.Y;
            var dz = obj.Z - target.Z;
            return dx * dx + dy * dy + dz * dz;
        }

        private static bool IsTableOrWallMounted(HousingItem item)
        {
            try
            {
                var sheet = HousingPos.Data.GetExcelSheet<Item>();
                if (sheet == null) return false;
                var row = sheet.GetRow(item.ItemKey);
                return row.RowId != 0 && (row.ItemUICategory.Value.RowId == 78 || row.ItemUICategory.Value.RowId == 79);
            }
            catch
            {
                return false;
            }
        }

        private IEnumerable<HousingItem> Flatten(IEnumerable<HousingItem> items)
        {
            foreach (var item in items ?? Enumerable.Empty<HousingItem>())
            {
                if (item == null) continue;
                yield return item;
                if (item.children != null)
                    foreach (var child in Flatten(item.children)) yield return child;
            }
        }

        // Individual Set resolves the physical furniture object from the selected layout
        // entry. It does not depend on a manually targeted or potentially stale game selection.
        // Compatibility entry point: individual Set resolves the matching live furniture object from the layout entry.
        private bool TryResolveGroupedChildren(
            HousingItem parent,
            IList<HousingItem> layout,
            HousingObjectManager* manager,
            IntPtr masterItemPointer,
            out List<(HousingItem Item, IntPtr Pointer)> resolved,
            out string error)
        {
            resolved = new List<(HousingItem Item, IntPtr Pointer)>();
            error = null;
            if (parent?.children == null || parent.children.Count == 0)
                return true;

            // Resolve every physical child against its pre-transform layout position.
            // The master and already-resolved children are excluded so repeated
            // furniture identities cannot be assigned to the same native object.
            var matchingLayout = layout ?? new List<HousingItem> { parent };
            var usedPointers = new HashSet<IntPtr>();
            var resolvedItems = new HashSet<HousingItem>();
            if (masterItemPointer != IntPtr.Zero)
                usedPointers.Add(masterItemPointer);

            foreach (var child in Flatten(parent.children))
            {
                if (child.FurnitureKey == 0)
                {
                    error = $"Grouped item '{child.Name}' has no valid furniture identity.";
                    return false;
                }

                var remainingLayout = Flatten(matchingLayout)
                    .Where(x => !ReferenceEquals(x, parent) && !resolvedItems.Contains(x))
                    .ToList();
                var candidates = GetObjects(manager)
                    .Where(x => x.FurnitureKey == child.FurnitureKey && !usedPointers.Contains(x.ItemPointer))
                    .ToList();
                if (!TryFindLayoutMatchWithDyePriority(child, remainingLayout, candidates, out var match, out error))
                    return false;
                if (match.ItemPointer == IntPtr.Zero || !usedPointers.Add(match.ItemPointer))
                {
                    error = $"Could not uniquely resolve grouped item '{child.Name}' in the current house.";
                    return false;
                }

                resolved.Add((child, match.ItemPointer));
                resolvedItems.Add(child);
            }

            return true;
        }

        private bool ApplyGroupedChildTransforms(
            HousingStructure* structure,
            HousingObjectManager* manager,
            List<(HousingItem Item, IntPtr Pointer)> children,
            bool invokePlacement,
            out string error)
        {
            error = null;
            var previousFlags = CapturePlacementFlags();
            var restoreFlags = invokePlacement && HasPlaceAnywhereFlags;
            var liveObjects = GetObjects(manager);
            try
            {
                if (invokePlacement)
                    SetPlaceAnywhere(true);

                foreach (var child in children)
                {
                    var liveMatches = liveObjects
                        .Where(x => x.ItemPointer == child.Pointer && x.FurnitureKey == child.Item.FurnitureKey)
                        .ToList();
                    if (liveMatches.Count != 1)
                    {
                        error = $"Grouped item '{child.Item.Name}' is no longer available in the current house.";
                        return false;
                    }

                    var liveObject = (HousingGameObject*)liveMatches[0].Pointer;
                    HousingItemStruct* liveItem = liveObject == null ? null : liveObject->Item;
                    if (liveObject == null || liveItem == null || (IntPtr)liveItem != child.Pointer)
                    {
                        error = $"Grouped item '{child.Item.Name}' is no longer available in the current house.";
                        return false;
                    }

                    var restoreItemPointer = structure->ActiveItem == null
                        ? selectedTransformItemPointer
                        : (IntPtr)structure->ActiveItem;
                    bool childPlaced = false;
                    try
                    {
                        // Use the game's normal selection and placement sequence for a
                        // final commit. Swapping ActiveItem alone leaves other native
                        // selection state untouched and can commit against stale state.
                        if (invokePlacement)
                        {
                            selectHook.Original((IntPtr)structure, child.Pointer);
                            if (structure->ActiveItem == null || (IntPtr)structure->ActiveItem != child.Pointer)
                                throw new InvalidOperationException("The game did not activate the grouped child.");
                        }

                        liveItem->Position = new Vector3(child.Item.X, child.Item.Y, child.Item.Z);
                        liveItem->Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, child.Item.Rotate);
                        liveObject->X = child.Item.X;
                        liveObject->Y = child.Item.Y;
                        liveObject->Z = child.Item.Z;

                        if (invokePlacement)
                            placeHook.Original((IntPtr)structure, child.Pointer);

                        childPlaced = true;
                    }
                    catch (Exception ex)
                    {
                        error = $"Could not place grouped item '{child.Item.Name}': {ex.Message}";
                    }
                    finally
                    {
                        if (invokePlacement && restoreItemPointer != IntPtr.Zero &&
                            (structure->ActiveItem == null || (IntPtr)structure->ActiveItem != restoreItemPointer))
                        {
                            try
                            {
                                selectHook.Original((IntPtr)structure, restoreItemPointer);
                            }
                            catch (Exception ex)
                            {
                                error ??= $"Could not restore the selected furniture after placing '{child.Item.Name}': {ex.Message}";
                                childPlaced = false;
                            }
                        }
                    }

                    if (!childPlaced)
                        return false;
                }

                return true;
            }
            finally
            {
                if (restoreFlags)
                    RestorePlacementFlags(previousFlags);
            }
        }

        private void SynchronizeGroupedChildrenAfterPlacement(IntPtr placedItemPointer)
        {
            if (placedItemPointer == IntPtr.Zero || plugin.Config?.HousingItemList == null)
                return;

            var structure = GetStructure();
            var manager = GetManager(GetModule());
            if (structure == null || manager == null)
                return;

            // The placement hook receives the HousingItemStruct pointer, not the
            // enclosing HousingGameObject pointer.
            var placedObjects = GetObjects(manager)
                .Where(x => x.ItemPointer == placedItemPointer)
                .ToList();
            if (placedObjects.Count != 1)
                return;

            var placed = placedObjects[0];
            // Prefer the layout entry captured when the game selected this exact
            // native item. Its old coordinates are no longer useful after placement.
            var group = selectedTransformItemPointer == placedItemPointer
                ? selectedTransformLayoutItem
                : null;

            if (group == null || group.children == null || group.children.Count == 0)
            {
                group = null;
                foreach (var candidateGroup in plugin.Config.HousingItemList.Where(x => x != null && x.children != null && x.children.Count > 0))
                {
                    if (candidateGroup.FurnitureKey != placed.FurnitureKey)
                        continue;
                    var candidates = GetObjects(manager)
                        .Where(x => x.FurnitureKey == candidateGroup.FurnitureKey)
                        .ToList();
                    if (TryFindLayoutMatchWithDyePriority(candidateGroup, plugin.Config.HousingItemList, candidates, out var masterMatch, out _)
                        && masterMatch.ItemPointer == placedItemPointer)
                    {
                        group = candidateGroup;
                        break;
                    }
                }
            }

            if (group == null || group.children == null || group.children.Count == 0)
                return;

            // Resolve children before recalculating their positions. Their previous
            // coordinates are needed to identify the correct physical duplicates.
            if (!TryResolveGroupedChildren(group, plugin.Config.HousingItemList, manager, placedItemPointer, out var children, out var error))
            {
                HousingPos.PluginLog.Warning($"HousingPos Renewed: could not resolve grouped children after master placement: {error}");
                return;
            }

            var liveMaster = (HousingGameObject*)placed.Pointer;
            if (liveMaster == null || liveMaster->Item == null)
                return;

            group.X = liveMaster->X;
            group.Y = liveMaster->Y;
            group.Z = liveMaster->Z;
            var rotation = liveMaster->Item->Rotation;
            group.Rotate = (float)(2.0 * Math.Atan2(rotation.Y, rotation.W));
            while (group.Rotate > Math.PI) group.Rotate -= (float)(Math.PI * 2);
            while (group.Rotate < -Math.PI) group.Rotate += (float)(Math.PI * 2);

            group.ReCalcChildrenPos();
            if (!ApplyGroupedChildTransforms(structure, manager, children, true, out error))
                HousingPos.PluginLog.Warning($"HousingPos Renewed: grouped children were not fully synchronized after master placement: {error}");
        }

        public bool TrySetSelected(HousingItem item, out string error) => TrySetLayoutItem(item, out error);

        public bool TrySetLayoutItemWithDyePriority(HousingItem item, IList<HousingItem> layout, out string error)
            => TrySetLayoutItem(item, layout, out error);

        public bool TrySetLayoutItem(HousingItem item, out string error)
            => TrySetLayoutItem(item, null, out error);

        private bool TrySetLayoutItem(HousingItem item, IList<HousingItem> layout, out string error)
        {
            error = null;
            if (!IsAvailable) { error = "Native placement hooks are unavailable."; return false; }
            if (plugin.Config.Previewing) { error = "Disable HousingPos Preview before moving furniture."; return false; }
            if (item == null || item.FurnitureKey == 0) { error = "This layout entry has no valid furniture identity."; return false; }
            try
            {
                var structure = GetStructure();
                var module = GetModule();
                var manager = GetManager(module);
                if (!CanPlace(structure) || manager == null)
                {
                    error = "Enter Rotate Furniture mode before using Set.";
                    return false;
                }

                // A new individual Set attempt replaces the previously tracked object.
                selectedTransformItemPointer = IntPtr.Zero;
                selectedTransformFurnitureKey = 0;
                selectedTransformLayoutItem = null;

                var candidates = GetObjects(manager).Where(x => x.FurnitureKey == item.FurnitureKey).ToList();
                if (candidates.Count == 0)
                {
                    error = "Could not find this furniture object in the current house.";
                    return false;
                }

                PlacedObjectRef match;
                if (layout != null)
                {
                    if (!TryFindLayoutMatchWithDyePriority(item, layout, candidates, out match, out error))
                        return false;
                }
                else
                {
                    // Preserve the existing Draw on Screen matching behavior.
                    var ordered = candidates
                        .Select(x => new { Object = x, Distance = DistanceSquared(x, item) })
                        .OrderBy(x => x.Distance)
                        .ToList();
                    match = ordered[0].Object;
                    if (ordered.Count > 1 && Math.Abs(ordered[1].Distance - ordered[0].Distance) <= 0.0001f)
                    {
                        error = "Multiple matching furniture objects are equally close to this layout entry. Nothing was changed.";
                        return false;
                    }
                }

                var liveMatches = GetObjects(manager).Where(x => x.ItemPointer == match.ItemPointer).ToList();
                if (match.ItemPointer == IntPtr.Zero || liveMatches.Count != 1)
                {
                    error = "The matching furniture could not be uniquely verified in the current house. Nothing was changed.";
                    return false;
                }

                // Resolve children against their existing positions before recalculating
                // the group. This preserves the identity of duplicate furniture pieces.
                if (!TryResolveGroupedChildren(item, layout, manager, match.ItemPointer, out var groupedChildren, out error))
                    return false;
                if (item.children != null && item.children.Count > 0)
                    item.ReCalcChildrenPos();

                var previousFlags = CapturePlacementFlags();
                var restoreFlags = HasPlaceAnywhereFlags;
                try
                {
                    SetPlaceAnywhere(true);
                    PlaceObject(structure, match.ItemPointer, item, true);
                    if (!ApplyGroupedChildTransforms(structure, manager, groupedChildren, true, out error))
                        return false;
                    selectedTransformItemPointer = match.ItemPointer;
                    selectedTransformFurnitureKey = item.FurnitureKey;
                    selectedTransformLayoutItem = item;
                }
                finally
                {
                    if (restoreFlags) RestorePlacementFlags(previousFlags);
                }
                return true;
            }
            catch (Exception ex)
            {
                error = "Native Set failed: " + ex.Message;
                HousingPos.PluginLog.Error(ex, "HousingPos Renewed: native individual Set failed.");
                return false;
            }
        }

        private bool TryFindLayoutMatchWithDyePriority(
            HousingItem selected,
            IList<HousingItem> layout,
            List<PlacedObjectRef> candidates,
            out PlacedObjectRef match,
            out string error)
        {
            match = default;
            error = null;
            var targets = Flatten(layout)
                .Where(item => item.FurnitureKey == selected.FurnitureKey)
                .Distinct()
                .ToList();
            if (!targets.Any(item => ReferenceEquals(item, selected)))
                targets.Add(selected);

            if (candidates == null || candidates.Count == 0)
            {
                error = "Could not find an available matching furniture object for this layout entry.";
                return false;
            }

            int selectedIndex = targets.FindIndex(item => ReferenceEquals(item, selected));
            int size = Math.Max(targets.Count, candidates.Count);
            const double dyeMismatchPenalty = 100000000.0;
            const double missingObjectPenalty = 1000000000000.0;
            var costs = new double[size, size];

            for (int row = 0; row < size; row++)
            {
                for (int column = 0; column < size; column++)
                {
                    if (row >= targets.Count)
                    {
                        costs[row, column] = 0.0;
                        continue;
                    }

                    if (column >= candidates.Count)
                    {
                        costs[row, column] = missingObjectPenalty;
                        continue;
                    }

                    var target = targets[row];
                    var candidate = candidates[column];
                    double distance = DistanceSquared(candidate, target);
                    costs[row, column] = distance + (candidate.Stain == target.Stain ? 0.0 : dyeMismatchPenalty);
                }
            }

            var assignment = FindMinimumCostAssignment(costs, size);
            int selectedCandidateIndex = selectedIndex >= 0 ? assignment[selectedIndex] : -1;
            if (selectedCandidateIndex < 0 || selectedCandidateIndex >= candidates.Count)
            {
                error = $"Could not uniquely resolve grouped item '{selected.Name}' in the current house.";
                return false;
            }

            var selectedCandidate = candidates[selectedCandidateIndex];
            bool hasExactDyeCandidate = candidates.Any(candidate => candidate.Stain == selected.Stain);
            double selectedDistance = DistanceSquared(selectedCandidate, selected);
            int equallyCloseCandidates = candidates.Count(candidate =>
                (!hasExactDyeCandidate || candidate.Stain == selected.Stain) &&
                Math.Abs(DistanceSquared(candidate, selected) - selectedDistance) <= 0.0001f);
            if (equallyCloseCandidates > 1)
            {
                error = "Multiple matching furniture objects are equally close to this layout entry. Nothing was changed.";
                return false;
            }

            match = selectedCandidate;
            return true;
        }

        private static int[] FindMinimumCostAssignment(double[,] costs, int size)
        {
            var rowPotential = new double[size + 1];
            var columnPotential = new double[size + 1];
            var matchedRow = new int[size + 1];
            var previousColumn = new int[size + 1];

            for (int row = 1; row <= size; row++)
            {
                matchedRow[0] = row;
                int currentColumn = 0;
                var minimumReducedCost = Enumerable.Repeat(double.PositiveInfinity, size + 1).ToArray();
                var usedColumn = new bool[size + 1];

                do
                {
                    usedColumn[currentColumn] = true;
                    int currentRow = matchedRow[currentColumn];
                    double delta = double.PositiveInfinity;
                    int nextColumn = 0;

                    for (int column = 1; column <= size; column++)
                    {
                        if (usedColumn[column]) continue;

                        double reducedCost = costs[currentRow - 1, column - 1] -
                            rowPotential[currentRow] - columnPotential[column];
                        if (reducedCost < minimumReducedCost[column])
                        {
                            minimumReducedCost[column] = reducedCost;
                            previousColumn[column] = currentColumn;
                        }

                        if (minimumReducedCost[column] < delta)
                        {
                            delta = minimumReducedCost[column];
                            nextColumn = column;
                        }
                    }

                    for (int column = 0; column <= size; column++)
                    {
                        if (usedColumn[column])
                        {
                            rowPotential[matchedRow[column]] += delta;
                            columnPotential[column] -= delta;
                        }
                        else
                        {
                            minimumReducedCost[column] -= delta;
                        }
                    }

                    currentColumn = nextColumn;
                }
                while (matchedRow[currentColumn] != 0);

                do
                {
                    int nextColumn = previousColumn[currentColumn];
                    matchedRow[currentColumn] = matchedRow[nextColumn];
                    currentColumn = nextColumn;
                }
                while (currentColumn != 0);
            }

            var assignment = Enumerable.Repeat(-1, size).ToArray();
            for (int column = 1; column <= size; column++)
            {
                if (matchedRow[column] != 0)
                    assignment[matchedRow[column] - 1] = column - 1;
            }

            return assignment;
        }

        // Resolve the exact furniture object currently selected by the game's housing UI
        // back to its corresponding top-level layout entry. This avoids requiring Set to
        // establish the transform target and avoids guessing by furniture identity alone.
        public bool TryGetSelectedLayoutItem(
            IList<HousingItem> layout,
            out HousingItem selectedItem,
            out IntPtr selectedItemPointer)
        {
            selectedItem = null;
            selectedItemPointer = IntPtr.Zero;
            if (!IsAvailable || layout == null) return false;

            try
            {
                var structure = GetStructure();
                var manager = GetManager(GetModule());
                if (!CanPlace(structure) || manager == null || structure->ActiveItem == null)
                    return false;

                var activePointer = (IntPtr)structure->ActiveItem;
                var objects = GetObjects(manager);
                var activeMatches = objects.Where(x => x.ItemPointer == activePointer).ToList();
                if (activeMatches.Count != 1) return false;

                var activeObject = activeMatches[0];
                // Include nested group members as valid in-game transform masters.
                var pendingTargets = Flatten(layout)
                    .Where(x => x.FurnitureKey == activeObject.FurnitureKey)
                    .Distinct()
                    .ToList();
                if (pendingTargets.Count == 0) return false;

                var pendingObjects = objects
                    .Where(x => x.FurnitureKey == activeObject.FurnitureKey)
                    .ToList();

                // Use the same global one-to-one assignment policy as Set: exact dye
                // matches first, then same-identity fallback, with current position
                // determining the closest corresponding layout entry.
                foreach (var exactDyeOnly in new[] { true, false })
                {
                    var pairs = pendingTargets
                        .SelectMany(target => pendingObjects
                            .Where(obj => !exactDyeOnly || obj.Stain == target.Stain)
                            .Select(obj => new
                            {
                                Target = target,
                                Object = obj,
                                Distance = DistanceSquared(obj, target)
                            }))
                        .OrderBy(pair => pair.Distance)
                        .ToList();

                    foreach (var pair in pairs)
                    {
                        if (!pendingTargets.Any(x => ReferenceEquals(x, pair.Target)) ||
                            !pendingObjects.Any(x => x.Pointer == pair.Object.Pointer))
                            continue;

                        if (pair.Object.Pointer == activeObject.Pointer)
                        {
                            var equallyClose = pendingObjects.Count(obj =>
                                (!exactDyeOnly || obj.Stain == pair.Target.Stain) &&
                                Math.Abs(DistanceSquared(obj, pair.Target) - pair.Distance) <= 0.0001f);
                            if (equallyClose > 1) return false;

                            selectedItem = pair.Target;
                            selectedItemPointer = activePointer;
                            selectedTransformItemPointer = activePointer;
                            selectedTransformFurnitureKey = activeObject.FurnitureKey;
                            selectedTransformLayoutItem = pair.Target;
                            return true;
                        }

                        pendingTargets.RemoveAll(x => ReferenceEquals(x, pair.Target));
                        pendingObjects.RemoveAll(x => x.Pointer == pair.Object.Pointer);
                    }
                }
            }
            catch (Exception ex)
            {
                HousingPos.PluginLog.Warning(ex, "HousingPos Renewed: could not resolve the in-game selected furniture for transform controls.");
            }

            return false;
        }

        public bool TryUpdateLayoutItem(HousingItem item, out string error)
            => TryUpdateLayoutItem(item, null, out error);

        public bool TryUpdateLayoutItem(HousingItem item, IList<HousingItem> layout, out string error)
        {
            error = null;
            if (!IsAvailable) { error = "Native placement hooks are unavailable."; return false; }
            if (plugin.Config.Previewing) { error = "Disable HousingPos Preview before moving furniture."; return false; }
            if (item == null || item.FurnitureKey == 0) { error = "This layout entry has no valid furniture identity."; return false; }

            try
            {
                var structure = GetStructure();
                var manager = GetManager(GetModule());
                if (!CanPlace(structure) || manager == null)
                {
                    error = "Enter Rotate Furniture mode before adjusting furniture.";
                    return false;
                }

                // The selected layout entry can outlive this native pointer (for example,
                // after a plugin reload). Resolve its matching physical furniture object on
                // the first transform edit instead of requiring the user to press Set.
                // Once resolved, keep that exact pointer for the rest of the drag so moving
                // coordinates never cause a duplicate item to be selected mid-edit.
                if (selectedTransformItemPointer == IntPtr.Zero || selectedTransformFurnitureKey != item.FurnitureKey)
                {
                    if (!TryResolveTransformTarget(item, layout, manager, out error))
                        return false;
                }

                var liveMatches = GetObjects(manager)
                    .Where(x => x.ItemPointer == selectedTransformItemPointer && x.FurnitureKey == item.FurnitureKey)
                    .ToList();
                if (liveMatches.Count != 1)
                {
                    selectedTransformItemPointer = IntPtr.Zero;
                    selectedTransformFurnitureKey = 0;
                    if (!TryResolveTransformTarget(item, layout, manager, out error))
                        return false;
                    liveMatches = GetObjects(manager)
                        .Where(x => x.ItemPointer == selectedTransformItemPointer && x.FurnitureKey == item.FurnitureKey)
                        .ToList();
                    if (liveMatches.Count != 1)
                    {
                        selectedTransformItemPointer = IntPtr.Zero;
                        selectedTransformFurnitureKey = 0;
                        error = "The matching furniture is no longer available in the current house.";
                        return false;
                    }
                }

                // Update the already-resolved physical object directly. Calling the
                // game's select/place hooks for every drag update replays the placement
                // interaction repeatedly and can make slider movement click through
                // into the game world. The object and its native item transform are
                // both updated so the visible furniture follows the controls in real time.
                // Resolve children before recalculating their layout positions so
                // repeated furniture identities retain their correct native pointers.
                if (!TryGetCachedGroupedChildren(item, layout, manager, out var groupedChildren, out error))
                    return false;
                if (item.children != null && item.children.Count > 0)
                    item.ReCalcChildrenPos();

                var liveObject = (HousingGameObject*)liveMatches[0].Pointer;
                HousingItemStruct* liveItem = liveObject == null ? null : liveObject->Item;
                if (liveObject == null || liveItem == null ||
                    (IntPtr)liveItem != selectedTransformItemPointer)
                {
                    selectedTransformItemPointer = IntPtr.Zero;
                    selectedTransformFurnitureKey = 0;
                    error = "The selected furniture is no longer available. Use Set to select it again.";
                    return false;
                }

                liveItem->Position = new Vector3(item.X, item.Y, item.Z);
                liveItem->Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, item.Rotate);
                liveObject->X = item.X;
                liveObject->Y = item.Y;
                liveObject->Z = item.Z;

                if (!ApplyGroupedChildTransforms(structure, manager, groupedChildren, false, out error))
                    return false;

                return true;
            }
            catch (Exception ex)
            {
                error = "Native transform update failed: " + ex.Message;
                HousingPos.PluginLog.Error(ex, "HousingPos Renewed: native transform update failed.");
                return false;
            }
        }

        // Commit grouped child placements once after the user finishes editing the
        // transform controls. Live slider updates already moved the native transforms.
        public bool TryCommitGroupedChildren(HousingItem item, IList<HousingItem> layout, out string error)
        {
            error = null;
            if (item?.children == null || item.children.Count == 0)
                return true;
            if (!IsAvailable) { error = "Native placement hooks are unavailable."; return false; }
            if (plugin.Config.Previewing) { error = "Disable HousingPos Preview before moving furniture."; return false; }

            try
            {
                var structure = GetStructure();
                var manager = GetManager(GetModule());
                if (!CanPlace(structure) || manager == null)
                {
                    error = "Enter Rotate Furniture mode before adjusting furniture.";
                    return false;
                }

                if (selectedTransformItemPointer == IntPtr.Zero || selectedTransformFurnitureKey != item.FurnitureKey)
                {
                    if (!TryResolveTransformTarget(item, layout, manager, out error))
                        return false;
                }

                if (!TryGetCachedGroupedChildren(item, layout, manager, out var groupedChildren, out error))
                    return false;

                return ApplyGroupedChildTransforms(structure, manager, groupedChildren, true, out error);
            }
            catch (Exception ex)
            {
                error = "Grouped furniture commit failed: " + ex.Message;
                HousingPos.PluginLog.Error(ex, "HousingPos Renewed: grouped furniture commit failed.");
                return false;
            }
        }

        private bool TryResolveTransformTarget(
            HousingItem item,
            IList<HousingItem> layout,
            HousingObjectManager* manager,
            out string error)
        {
            error = null;
            var candidates = GetObjects(manager)
                .Where(x => x.FurnitureKey == item.FurnitureKey)
                .ToList();
            if (candidates.Count == 0)
            {
                error = "Could not find this furniture object in the current house.";
                return false;
            }

            PlacedObjectRef match;
            if (layout != null)
            {
                if (!TryFindLayoutMatchWithDyePriority(item, layout, candidates, out match, out error))
                    return false;
            }
            else
            {
                var ordered = candidates
                    .Select(x => new { Object = x, Distance = DistanceSquared(x, item) })
                    .OrderBy(x => x.Distance)
                    .ToList();
                if (ordered.Count > 1 && Math.Abs(ordered[1].Distance - ordered[0].Distance) <= 0.0001f)
                {
                    error = "Multiple matching furniture objects are equally close to this layout entry. Nothing was changed.";
                    return false;
                }
                match = ordered[0].Object;
            }

            var verified = GetObjects(manager)
                .Where(x => x.ItemPointer == match.ItemPointer && x.FurnitureKey == item.FurnitureKey)
                .ToList();
            if (match.ItemPointer == IntPtr.Zero || verified.Count != 1)
            {
                error = "The matching furniture could not be uniquely verified in the current house. Nothing was changed.";
                return false;
            }

            selectedTransformItemPointer = match.ItemPointer;
            selectedTransformFurnitureKey = item.FurnitureKey;
            selectedTransformLayoutItem = item;
            return true;
        }

        public bool StartSetAll(IList<HousingItem> layout, out string error)
        {
            error = null;
            if (!IsAvailable) { error = "Native placement hooks are unavailable."; return false; }
            if (IsRunning) { error = "Set All is already running."; return false; }
            if (plugin.Config.Previewing) { error = "Disable HousingPos Preview before moving furniture."; return false; }
            try
            {
                var structure = GetStructure();
                var manager = GetManager(GetModule());
                if (!CanPlace(structure) || manager == null)
                {
                    error = "Enter Rotate Furniture mode before using Set All.";
                    return false;
                }
                // ReMakePlace places table-top and wall-mounted furniture after ordinary items.
                var targets = Flatten(layout).OrderBy(IsTableOrWallMounted).ToList();
                var available = GetObjects(manager).ToList();
                queue.Clear();
                unmatched = 0;
                foreach (var target in targets)
                {
                    if (target.FurnitureKey == 0) { unmatched++; continue; }
                    var candidates = available.Where(x => x.FurnitureKey == target.FurnitureKey).ToList();
                    // Prefer the exact dye match, as ReMakePlace does, then fall back
                    // to identity-only matching when the dye differs.
                    var match = candidates.Where(x => x.Stain == target.Stain)
                        .OrderBy(x => DistanceSquared(x, target)).FirstOrDefault();
                    if (match.Pointer == IntPtr.Zero)
                        match = candidates.OrderBy(x => DistanceSquared(x, target)).FirstOrDefault();
                    if (match.Pointer == IntPtr.Zero) { unmatched++; continue; }
                    queue.Enqueue((target, match.ItemPointer));
                    available.RemoveAll(x => x.Pointer == match.Pointer);
                }
                total = targets.Count; completed = placed = failed = 0;
                cancellation?.Cancel(); cancellation?.Dispose();
                cancellation = new CancellationTokenSource();
                if (queue.Count == 0)
                {
                    ProgressText = $"Nothing matched; {unmatched} layout entries were unmatched.";
                    error = ProgressText;
                    return false;
                }
                restorePlaceAnywhere = CapturePlacementFlags();
                placeAnywhereWasChanged = HasPlaceAnywhereFlags;
                SetPlaceAnywhere(true);
                IsRunning = true;
                ProgressText = $"Starting Set All: 0/{total}; {unmatched} unmatched.";
                ProcessNext();
                return true;
            }
            catch (Exception ex)
            {
                queue.Clear(); IsRunning = false;
                if (placeAnywhereWasChanged)
                {
                    try { RestorePlacementFlags(restorePlaceAnywhere); }
                    catch (Exception restoreEx) { HousingPos.PluginLog.Error(restoreEx, "HousingPos Renewed: failed to restore placement flags after Set All startup failure."); }
                    placeAnywhereWasChanged = false;
                }
                error = "Could not start Set All: " + ex.Message;
                HousingPos.PluginLog.Error(ex, "HousingPos Renewed: failed to prepare native Set All.");
                return false;
            }
        }

        private void ProcessNext()
        {
            if (!IsRunning || disposed) return;
            if (cancellation == null || cancellation.IsCancellationRequested) { Finish(true); return; }
            if (queue.Count == 0) { Finish(false); return; }
            var next = queue.Dequeue();
            try
            {
                var structure = GetStructure();
                var manager = GetManager(GetModule());
                if (!CanPlace(structure) || manager == null)
                    throw new InvalidOperationException("Rotate Furniture mode is no longer active.");
                if (!GetObjects(manager).Any(x => x.ItemPointer == next.Pointer))
                    throw new InvalidOperationException("The matched furniture object is no longer present.");
                PlaceObject(structure, next.Pointer, next.Item);
                placed++;
            }
            catch (Exception ex)
            {
                failed++;
                HousingPos.PluginLog.Warning(ex, $"HousingPos Renewed: could not place '{next.Item.Name}'.");
            }
            completed++;
            ProgressText = $"Set All: {completed}/{total} processed; {placed} placed; {unmatched} unmatched; {failed} failed.";
            if (queue.Count == 0) { Finish(false); return; }
            var token = cancellation.Token;
            var delay = Math.Max(100, Math.Min(3000, plugin.Config.NativePlacementIntervalMs));
            Task.Delay(delay, token).ContinueWith(task =>
            {
                if (!task.IsCanceled && !token.IsCancellationRequested && !disposed)
                    HousingPos.Framework.RunOnFrameworkThread(ProcessNext);
            }, TaskScheduler.Default);
        }

        private bool HasPlaceAnywhereFlags =>
            placeAnywhereAddress != IntPtr.Zero && wallAnywhereAddress != IntPtr.Zero && wallmountAnywhereAddress != IntPtr.Zero;

        private PlacementFlags CapturePlacementFlags()
        {
            return new PlacementFlags
            {
                Place = placeAnywhereAddress != IntPtr.Zero && Marshal.ReadByte(placeAnywhereAddress) != 0,
                Wall = wallAnywhereAddress != IntPtr.Zero && Marshal.ReadByte(wallAnywhereAddress) != 0,
                Wallmount = wallmountAnywhereAddress != IntPtr.Zero && Marshal.ReadByte(wallmountAnywhereAddress) != 0
            };
        }

        private void RestorePlacementFlags(PlacementFlags flags)
        {
            WriteProtectedByte(placeAnywhereAddress, (byte)(flags.Place ? 1 : 0));
            WriteProtectedByte(wallAnywhereAddress, (byte)(flags.Wall ? 1 : 0));
            WriteProtectedByte(wallmountAnywhereAddress, (byte)(flags.Wallmount ? 1 : 0));
        }

        private static void WriteProtectedByte(IntPtr address, byte value)
        {
            if (address == IntPtr.Zero) return;
            if (!VirtualProtect(address, new UIntPtr(1), 0x40, out var oldProtection))
                throw new InvalidOperationException("Could not change protection for a housing placement flag.");
            try { Marshal.WriteByte(address, value); }
            finally { VirtualProtect(address, new UIntPtr(1), oldProtection, out _); }
        }

        private void SetPlaceAnywhere(bool enabled)
        {
            if (!HasPlaceAnywhereFlags) return;
            var value = (byte)(enabled ? 1 : 0);
            WriteProtectedByte(placeAnywhereAddress, value);
            WriteProtectedByte(wallAnywhereAddress, value);
            WriteProtectedByte(wallmountAnywhereAddress, value);
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool VirtualProtect(IntPtr address, UIntPtr size, uint newProtection, out uint oldProtection);

        private void PlaceObject(HousingStructure* structure, IntPtr pointer, HousingItem item, bool requireExactSelection = false)
        {
            if (structure == null || pointer == IntPtr.Zero || selectHook == null || placeHook == null)
                throw new InvalidOperationException("Furniture selection or placement hook is unavailable.");
            selectHook.Original((IntPtr)structure, pointer);
            var active = structure->ActiveItem;
            if (active == null) throw new InvalidOperationException("The game did not activate the selected furniture.");
            if (requireExactSelection && (IntPtr)active != pointer)
                throw new InvalidOperationException("The game activated a different furniture item. Nothing was changed.");
            active->Position = new Vector3(item.X, item.Y, item.Z);
            active->Rotation = Quaternion.CreateFromAxisAngle(Vector3.UnitY, item.Rotate);
            placeHook.Original((IntPtr)structure, pointer);
        }

        public void CancelSetAll()
        {
            if (!IsRunning) return;
            cancellation?.Cancel();
            queue.Clear();
            Finish(true);
        }
        private void Finish(bool cancelled)
        {
            IsRunning = false; queue.Clear();
            if (placeAnywhereWasChanged)
            {
                try { RestorePlacementFlags(restorePlaceAnywhere); }
                catch (Exception ex) { HousingPos.PluginLog.Error(ex, "HousingPos Renewed: failed to restore housing placement flags."); }
                placeAnywhereWasChanged = false;
            }
            cancellation?.Dispose(); cancellation = null;
            ProgressText = cancelled
                ? $"Set All cancelled: {placed} placed; {unmatched} unmatched; {failed} failed."
                : $"Set All finished: {placed} placed; {unmatched} unmatched; {failed} failed.";
            HousingPos.PluginLog.Info("HousingPos Renewed: " + ProgressText);
        }
        private void DisposeHooks()
        {
            try { if (selectHook != null) { if (selectHook.IsEnabled) selectHook.Disable(); selectHook.Dispose(); selectHook = null; } }
            catch (Exception ex) { HousingPos.PluginLog.Warning(ex, "Failed to dispose native selection hook."); }
            try { if (placeHook != null) { if (placeHook.IsEnabled) placeHook.Disable(); placeHook.Dispose(); placeHook = null; } }
            catch (Exception ex) { HousingPos.PluginLog.Warning(ex, "Failed to dispose native placement hook."); }
        }
        public void Dispose()
        {
            if (disposed) return;
            if (placeAnywhereWasChanged)
            {
                try { RestorePlacementFlags(restorePlaceAnywhere); }
                catch (Exception ex) { HousingPos.PluginLog.Error(ex, "HousingPos Renewed: failed to restore placement flags during plugin shutdown."); }
                placeAnywhereWasChanged = false;
            }
            HousingPos.Framework.Update -= OnFrameworkUpdate;
            ResetLiveDragTracking();
            disposed = true; cancellation?.Cancel(); cancellation?.Dispose(); cancellation = null;
            queue.Clear(); IsRunning = false; DisposeHooks();
        }
    }
}
