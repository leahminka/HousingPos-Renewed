using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Dalamud.Game.Inventory;
using HousingPos.Objects;
using Lumina.Excel.Sheets;

namespace HousingPos.Objects;

public sealed class MaterialListEntry
{
    public uint ItemId { get; init; }
    public string Name { get; init; } = string.Empty;
    public int Required { get; set; }
    public int Owned { get; set; }
    public int Remaining => Math.Max(0, Required - Owned);
    public string Source { get; set; } = "Unknown source";
}

public sealed class MaterialListResult
{
    public List<MaterialListEntry> Entries { get; } = new();
    // Counts only the furniture explicitly present in the saved layout, not
    // the ingredients recursively expanded for crafting/gathering guidance.
    public int TotalItems { get; set; }
    public int RemainingItems { get; set; }
    public List<uint> AmbiguousRecipeItemIds { get; } = new();
    public uint[] RecipeIds { get; set; } = Array.Empty<uint>();
    public int[] CraftCounts { get; set; } = Array.Empty<int>();
}

public static class MaterialListService
{
    private const int MaxRecipeDepth = 12;
    private static Dictionary<uint, Recipe>? recipeByResult;
    private static HashSet<uint>? gatheringItemIds;
    private static readonly HashSet<uint> ambiguousRecipeOutputIds = new();

    public static MaterialListResult Build(IReadOnlyList<HousingItem> housingItems)
    {
        var result = new MaterialListResult();
        if (housingItems == null || housingItems.Count == 0)
            return result;

        var inventory = ReadInventory();
        var mutableEntries = new Dictionary<uint, MaterialListEntry>();
        var recipeCounts = new Dictionary<uint, int>();
        var recipeOrder = new List<uint>();
        var recipeSheet = GetRecipes();
        var gatherables = GetGatheringItemIds();

        var rootRequirements = new Dictionary<uint, int>();
        foreach (var item in housingItems)
        {
            AddRoot(item);
            if (item.children != null)
            {
                foreach (var child in item.children)
                    AddRoot(child);
            }
        }

        // The headline counters track requested furniture pieces only. Recipe
        // ingredients are expanded below for the detail table, but must not
        // inflate the number of items the user still needs to obtain.
        result.TotalItems = rootRequirements.Values.Sum();
        result.RemainingItems = rootRequirements.Sum(pair =>
            Math.Max(0, pair.Value - inventory.GetValueOrDefault(pair.Key)));

        // Resolve against a separate inventory copy because recursive ingredient
        // expansion consumes inventory for crafting calculations, not list progress.
        var materialInventory = new Dictionary<uint, int>(inventory);
        foreach (var pair in rootRequirements.OrderBy(x => x.Key))
            Resolve(pair.Key, pair.Value, 0);

        result.Entries.AddRange(mutableEntries.Values.OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase));
        result.RecipeIds = recipeOrder.ToArray();
        result.CraftCounts = recipeOrder.Select(id => recipeCounts[id]).ToArray();
        return result;

        void AddRoot(HousingItem? item)
        {
            if (item == null || item.ItemKey == 0) return;
            rootRequirements[item.ItemKey] = rootRequirements.GetValueOrDefault(item.ItemKey) + 1;
        }

        void Resolve(uint itemId, int required, int depth)
        {
            if (itemId == 0 || required <= 0) return;

            int available = materialInventory.GetValueOrDefault(itemId);
            int owned = Math.Min(available, required);
            materialInventory[itemId] = Math.Max(0, available - owned);
            int remaining = required - owned;

            if (!mutableEntries.TryGetValue(itemId, out var entry))
            {
                entry = new MaterialListEntry
                {
                    ItemId = itemId,
                    Name = GetItemName(itemId),
                    Source = recipeSheet.ContainsKey(itemId)
                        ? (ambiguousRecipeOutputIds.Contains(itemId) ? "Crafted (multiple recipes)" : "Crafted (Artisan)")
                        : gatherables.Contains(itemId) ? "Gathered" : "Vendor / quest / other"
                };
                mutableEntries[itemId] = entry;
            }

            if (ambiguousRecipeOutputIds.Contains(itemId) && !result.AmbiguousRecipeItemIds.Contains(itemId))
                result.AmbiguousRecipeItemIds.Add(itemId);
            entry.Required += required;
            entry.Owned += owned;

            if (remaining <= 0) return;

            if (ambiguousRecipeOutputIds.Contains(itemId))
            {
                // Do not silently pick one of several valid recipes. Keep the
                // requirement visible for manual recipe selection in Artisan,
                // rather than silently expanding an arbitrary recipe.
                entry.Source = "Crafted (choose recipe in Artisan)";
                return;
            }

            if (recipeSheet.TryGetValue(itemId, out var recipe))
            {
                // Never misclassify a craftable intermediate as a gathering
                // material if a defensive recursion limit is reached.
                if (depth >= MaxRecipeDepth)
                    return;

                int resultCount = Math.Max(1, (int)recipe.AmountResult);
                int crafts = (int)Math.Ceiling(remaining / (double)resultCount);

                foreach (var ingredient in GetIngredients(recipe))
                    Resolve(ingredient.ItemId, ingredient.Amount * crafts, depth + 1);

                recipeCounts[recipe.RowId] = recipeCounts.GetValueOrDefault(recipe.RowId) + crafts;
                if (!recipeOrder.Contains(recipe.RowId))
                    recipeOrder.Add(recipe.RowId);
            }
        }
    }

    private static Dictionary<uint, int> ReadInventory()
    {
        var counts = new Dictionary<uint, int>();
        foreach (var type in new[]
        {
            GameInventoryType.Inventory1,
            GameInventoryType.Inventory2,
            GameInventoryType.Inventory3,
            GameInventoryType.Inventory4
        })
        {
            foreach (var item in HousingPos.GameInventory.GetInventoryItems(type))
            {
                if (item.IsEmpty || item.BaseItemId == 0 || item.Quantity <= 0)
                    continue;
                counts[item.BaseItemId] = counts.GetValueOrDefault(item.BaseItemId) + item.Quantity;
            }
        }
        return counts;
    }

    private static Dictionary<uint, Recipe> GetRecipes()
    {
        if (recipeByResult != null)
            return recipeByResult;

        var lookup = new Dictionary<uint, Recipe>();
        foreach (var recipe in HousingPos.Data.GetExcelSheet<Recipe>())
        {
            uint resultId = recipe.ItemResult.RowId;
            if (resultId == 0 || recipe.AmountResult == 0)
                continue;
            // Keep the first valid recipe row in deterministic sheet order, but
            // remember ambiguity so the UI never silently implies that this is
            // the only possible recipe.
            if (!lookup.TryAdd(resultId, recipe))
                ambiguousRecipeOutputIds.Add(resultId);
        }
        recipeByResult = lookup;
        return lookup;
    }

    private static HashSet<uint> GetGatheringItemIds()
    {
        if (gatheringItemIds != null)
            return gatheringItemIds;

        var ids = new HashSet<uint>();
        foreach (var gatheringItem in HousingPos.Data.GetExcelSheet<GatheringItem>())
        {
            object? itemRef = ReadMember(typeof(GatheringItem), gatheringItem, "Item");
            object? rowIdValue = itemRef == null ? null : ReadMember(itemRef.GetType(), itemRef, "RowId");
            if (rowIdValue == null)
                continue;

            uint itemId = Convert.ToUInt32(rowIdValue);
            if (itemId != 0)
                ids.Add(itemId);
        }

        gatheringItemIds = ids;
        return ids;
    }

    private static IEnumerable<(uint ItemId, int Amount)> GetIngredients(Recipe recipe)
    {
        var type = typeof(Recipe);
        for (int i = 0; i < 8; i++)
        {
            object? itemRef = ReadMember(type, recipe, $"ItemIngredient{i}");
            object? amountValue = ReadMember(type, recipe, $"AmountIngredient{i}");
            if (itemRef == null || amountValue == null)
                continue;

            object? rowIdValue = ReadMember(itemRef.GetType(), itemRef, "RowId");
            if (rowIdValue == null)
                continue;

            uint itemId = Convert.ToUInt32(rowIdValue);
            int amount = Convert.ToInt32(amountValue);
            if (itemId != 0 && amount > 0)
                yield return (itemId, amount);
        }
    }

    private static object? ReadMember(Type type, object instance, string name)
    {
        var property = type.GetProperty(name, BindingFlags.Public | BindingFlags.Instance);
        if (property != null)
            return property.GetValue(instance);

        var field = type.GetField(name, BindingFlags.Public | BindingFlags.Instance);
        return field?.GetValue(instance);
    }

    private static string GetItemName(uint itemId)
    {
        try
        {
            var item = HousingPos.Data.GetExcelSheet<Item>().GetRow(itemId);
            var name = item.Name.ToString();
            return string.IsNullOrWhiteSpace(name) ? $"Item #{itemId}" : name;
        }
        catch
        {
            return $"Item #{itemId}";
        }
    }
}
