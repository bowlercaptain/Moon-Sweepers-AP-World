using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.Json;
using HarmonyLib;
using MoonCleaners;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace MoonSweepers.AP
{
    public partial class MoonApPlugin
    {
        internal readonly Dictionary<string, int> ReceiptLevels = new();
        internal readonly Dictionary<int, long> ReceiptFirstEnds = new();
        internal readonly Dictionary<string, string> ReceiptFailures = new();
        internal long ReceiptJournalLength = -1;
        [ThreadStatic] internal static int ShopViewDepth;
        [ThreadStatic] internal static int RealStateDepth;
        [ThreadStatic] internal static int GrantDepth;

        internal static MoonApPlugin Shop => Instance?.BridgeDir != null && Instance.Slot.IndependentShop
            ? Instance : null;
        internal static bool ViewingShop => Shop != null && ShopViewDepth > 0 && RealStateDepth == 0;

        internal static (string Kind, string Id) ShopKey(string kind, string id)
        {
            if (kind == "tree" && id.StartsWith("container.", StringComparison.Ordinal))
                return ("container", id.Substring("container.".Length));
            return (kind, id);
        }

        internal int ShopLevel(string kind, string id)
        {
            (kind, id) = ShopKey(kind, id);
            int level = 0;
            while (Slot.PurchaseLocations.TryGetValue($"{kind}:{id}:{level + 1}", out var location)
                && Sent.Contains(location))
                level++;
            return level;
        }

        internal bool HasShopEntry(string kind, string id)
        {
            (kind, id) = ShopKey(kind, id);
            if (kind == "tool" && !Slot.ShuffleTools)
                return false;
            return Slot.PurchaseLocations.ContainsKey($"{kind}:{id}:1");
        }

        internal void PollVanillaToolPurchases(MoonWorld world, string player)
        {
            try
            {
                var state = world.PlayerUpgradeState(player);
                if (state == null)
                    return;
                foreach (var tool in state.tools)
                    SendOwnedPurchaseChecks("tool", tool.Key, 1);
            }
            catch (Exception e) { Log2.LogError("MOONAP vanilla tool purchase poll failed: " + e.Message); }
        }

        internal string SlotVehicleId(int vehicle)
        {
            int index = Slot.Version >= 3 ? vehicle : Array.IndexOf(VehicleIndices, vehicle);
            return index.ToString(CultureInfo.InvariantCulture);
        }

        internal bool QuoteShop(MoonWorld world, string player, string kind, string id,
            out Il2CppSystem.Decimal price, out string message)
        {
            (kind, id) = ShopKey(kind, id);
            price = new Il2CppSystem.Decimal(0);
            int level = ShopLevel(kind, id);
            message = "All AP checks purchased.";
            if (!Slot.PurchaseLocations.ContainsKey($"{kind}:{id}:{level + 1}"))
                return false;
            RealStateDepth++;
            try
            {
                message = "";
                switch (kind)
                {
                    case "tool":
                        var offer = world.UpgradeCatalog.Find(id);
                        if (offer?.tool == null)
                            throw new InvalidDataException("Unknown AP tool offer: " + id);
                        price = world.Discounted(player, new Il2CppSystem.Decimal(offer.purchaseDollars));
                        break;
                    case "tree":
                    case "container":
                        string nodeId = kind == "container" ? "container." + id : id;
                        var node = MoonUpgradeTree.Find(nodeId);
                        if (node == null)
                            throw new InvalidDataException("Unknown AP tree offer: " + nodeId);
                        if (world.TreeToolMissing(player, node))
                        {
                            message = "Receive the base tool first.";
                            return false;
                        }
                        if (!world.TreeRequirementsMet(player, node))
                        {
                            message = "Receive the required upgrades first.";
                            return false;
                        }
                        if (kind == "container")
                        {
                            var containerTool = world.UpgradeCatalog.Find(id)?.tool;
                            if (containerTool == null)
                                throw new InvalidDataException("Unknown AP container tool: " + id);
                            price = world.Discounted(player, world.UpgradeCatalog.ContainerPrice(containerTool, level));
                        }
                        else if (node.prices != null && level < node.prices.Length)
                            price = world.Discounted(player, new Il2CppSystem.Decimal(node.prices[level]));
                        else if (nodeId != "core")
                            throw new InvalidDataException("Missing AP tree price: " + nodeId);
                        break;
                    case "vehicle":
                        var vehicleOffer = MoonWorld.GarageOfferFor(RuntimeVehicleIndex(int.Parse(id, CultureInfo.InvariantCulture)));
                        if (vehicleOffer == null)
                            throw new InvalidDataException("Unknown AP vehicle offer: " + id);
                        price = world.Discounted(player, vehicleOffer.price);
                        break;
                    case "vehicle_upgrade":
                        var key = ParseVehicleUpgradeKey(id);
                        bool owned = false;
                        foreach (var entry in world.ownedVehicles)
                            if (entry.Value.owner == player && entry.Value.vehicle == key.Vehicle)
                                owned = true;
                        if (!owned)
                        {
                            message = "Receive the base vehicle first.";
                            return false;
                        }
                        price = MoonVehicleUpgrades.Price(MoonVehicleUpgrades.Find(key.Kind), key.Vehicle, level);
                        break;
                    default:
                        throw new InvalidDataException("Unknown AP shop kind: " + kind);
                }
                if (price < new Il2CppSystem.Decimal(0))
                    throw new InvalidDataException("Invalid AP shop price");
                return true;
            }
            finally { RealStateDepth--; }
        }

        internal bool PurchaseShop(MoonWorld world, string player, string kind, string id, int expected,
            out string message)
        {
            (kind, id) = ShopKey(kind, id);
            int level = ShopLevel(kind, id);
            if (expected != level)
            {
                message = "The AP shop changed. Select the offer again.";
                return false;
            }
            if (!QuoteShop(world, player, kind, id, out var price, out message))
                return false;
            var wallet = world.wallets;
            var before = wallet.get_Item(player);
            if (before < price)
            {
                message = "Not enough money.";
                return false;
            }
            var after = before - price;
            wallet.set_Item(player, after);
            if (wallet.get_Item(player) != after)
                throw new InvalidOperationException("AP shop wallet charge failed");
            string location = Slot.PurchaseLocations[$"{kind}:{id}:{level + 1}"];
            if (!Send(location))
            {
                wallet.set_Item(player, before);
                if (wallet.get_Item(player) != before)
                    throw new InvalidOperationException("AP shop failed-purchase refund failed");
                message = "Could not record the AP check. Purchase refunded; see the mod log.";
                return false;
            }
            world.TreeVersion++;
            world.VehicleUpgradesVersion++;
            message = "AP check purchased. Upgrade effects come from received items.";
            Log2.LogInfo($"MOONAP bought check {location}; wallet {before} -> {after}; gameplay unchanged");
            return true;
        }

        internal static IEnumerable<(long End, string Text)> CompleteItemLines(string path, long offset)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            if (offset > stream.Length)
                throw new InvalidDataException("Item journal is shorter than its saved offset");
            stream.Seek(offset, SeekOrigin.Begin);
            using var line = new MemoryStream();
            int next;
            while ((next = stream.ReadByte()) != -1)
            {
                if (next != '\n')
                {
                    line.WriteByte((byte)next);
                    continue;
                }
                yield return (stream.Position, Encoding.UTF8.GetString(line.ToArray()).TrimStart('\uFEFF').TrimEnd('\r'));
                line.SetLength(0);
            }
        }

        internal void LoadReceiptLevels()
        {
            if (!File.Exists(ItemsPath))
                return;
            long length = new FileInfo(ItemsPath).Length;
            if (length < ItemOffset)
                throw new InvalidDataException("Item journal is shorter than its saved offset");
            if (length == ReceiptJournalLength)
                return;
            var levels = new Dictionary<string, int>();
            var indices = new Dictionary<int, string>();
            var firstEnds = new Dictionary<int, long>();
            foreach (var line in CompleteItemLines(ItemsPath, 0))
            {
                if (string.IsNullOrWhiteSpace(line.Text))
                    continue;
                using var doc = JsonDocument.Parse(line.Text);
                string item = doc.RootElement.GetProperty("item").GetString();
                int index = doc.RootElement.GetProperty("index").GetInt32();
                if (index < 0)
                    throw new InvalidDataException("Invalid AP receipt index");
                if (indices.TryGetValue(index, out var previous))
                {
                    if (previous != item)
                        throw new InvalidDataException("Conflicting AP receipts at index " + index);
                    continue;
                }
                indices[index] = item;
                firstEnds[index] = line.End;
                if (!Slot.ItemGrants.TryGetValue(item, out var grant))
                {
                    if (!Slot.MoneyItems.ContainsKey(item))
                        throw new InvalidDataException("No grant for AP item: " + item);
                    continue;
                }
                if (grant.Count < 2)
                    throw new InvalidDataException("Incomplete AP item grant: " + item);
                string key = grant[0] + ":" + grant[1];
                levels[key] = levels.TryGetValue(key, out int current) ? current + 1 : 1;
            }
            ReceiptLevels.Clear();
            foreach (var level in levels)
                ReceiptLevels[level.Key] = level.Value;
            ReceiptFirstEnds.Clear();
            foreach (var end in firstEnds)
                ReceiptFirstEnds[end.Key] = end.Value;
            ReceiptJournalLength = length;
        }

        internal void ReadIndependentItems(MoonWorld world, string player)
        {
            try
            {
                if (!File.Exists(ItemsPath))
                    return;
                LoadReceiptLevels();
                foreach (var line in CompleteItemLines(ItemsPath, ItemOffset))
                {
                    if (!string.IsNullOrWhiteSpace(line.Text))
                    {
                        using var doc = JsonDocument.Parse(line.Text);
                        string item = doc.RootElement.GetProperty("item").GetString();
                        int index = doc.RootElement.GetProperty("index").GetInt32();
                        if (ReceiptFirstEnds[index] == line.End && Slot.MoneyItems.TryGetValue(item, out int money))
                        {
                            if (!ApplyMoney(world, player, money))
                                return;
                            ItemsApplied++;
                        }
                        else if (!Slot.ItemGrants.ContainsKey(item) && !Slot.MoneyItems.ContainsKey(item))
                            throw new InvalidDataException("No grant for AP item: " + item);
                    }
                    ItemOffset = line.End;
                    SaveItemOffset();
                }
            }
            catch (Exception e) { Log2.LogError("MOONAP independent item read failed: " + e.Message); }
        }

        internal void PollIndependentGrants(MoonWorld world, string player)
        {
            try
            {
                LoadReceiptLevels();
                foreach (var receipt in ReceiptLevels)
                {
                    int split = receipt.Key.IndexOf(':');
                    string kind = receipt.Key.Substring(0, split);
                    string id = receipt.Key.Substring(split + 1);
                    try
                    {
                        if (ApplyReceiptLevel(world, player, kind, id, receipt.Value))
                            ReceiptFailures.Remove(receipt.Key);
                        else
                            PendingReceipt(receipt.Key, "waiting for base tool, vehicle or available garage");
                    }
                    catch (Exception e) { PendingReceipt(receipt.Key, e.Message); }
                }
            }
            catch (Exception e) { Log2.LogError("MOONAP pending receipts unavailable: " + e.Message); }
        }

        internal void PendingReceipt(string key, string reason)
        {
            if (!ReceiptFailures.TryGetValue(key, out string previous) || previous != reason)
                Log2.LogWarning($"MOONAP receipt pending {key}: {reason}");
            ReceiptFailures[key] = reason;
        }

        internal bool ApplyReceiptLevel(MoonWorld world, string player, string kind, string id, int received)
        {
            RealStateDepth++;
            GrantDepth++;
            try
            {
                var state = world.PlayerUpgradeState(player);
                if (state == null)
                    return false;
                if (kind == "tool")
                {
                    if (state.tools.ContainsKey(id))
                        return true;
                    if (world.UpgradeCatalog.Find(id)?.tool == null)
                        throw new InvalidDataException("Unknown received tool: " + id);
                    state.tools.set_Item(id, 0);
                    world.SetPlayerUpgradeState(player, state);
                    world.CommitUpgrade(player);
                    if (!world.PlayerUpgradeState(player).tools.ContainsKey(id))
                        throw new InvalidOperationException("Tool grant was not retained: " + id);
                    Log2.LogInfo("MOONAP received tool " + id + "; wallet unchanged");
                    return true;
                }
                if (kind == "tree" || kind == "container")
                {
                    string nodeId = kind == "container" ? "container." + id : id;
                    var node = MoonUpgradeTree.Find(nodeId);
                    if (node == null)
                        throw new InvalidDataException("Unknown received upgrade: " + nodeId);
                    if (world.TreeToolMissing(player, node))
                        return false;
                    int target = Math.Min(received, world.TreeMaxLevel(node));
                    if (nodeId.StartsWith("container.", StringComparison.Ordinal))
                    {
                        string tool = nodeId.Substring("container.".Length);
                        if (world.ContainerTier(player, tool) >= target)
                            return true;
                        state.containers.set_Item(tool, target);
                    }
                    else
                    {
                        if (world.TreeLevel(player, nodeId) >= target)
                            return true;
                        state.tree.set_Item(nodeId, target);
                    }
                    world.SetPlayerUpgradeState(player, state);
                    world.TreeVersion++;
                    world.CommitUpgrade(player);
                    if (world.TreeLevel(player, nodeId) != target)
                        throw new InvalidOperationException("Upgrade grant was not retained: " + nodeId);
                    Log2.LogInfo($"MOONAP received {nodeId} -> {target}; wallet unchanged");
                    return true;
                }
                if (kind == "vehicle")
                {
                    int model = RuntimeVehicleIndex(int.Parse(id, CultureInfo.InvariantCulture));
                    foreach (var owned in world.ownedVehicles)
                        if (owned.Value.owner == player && owned.Value.vehicle == model)
                            return true;
                    foreach (var depot in world.depots)
                    {
                        if (!world.IsGarage(depot.Key))
                            continue;
                        var offer = MoonWorld.GarageOfferFor(model);
                        if (offer == null)
                            throw new InvalidDataException("Unknown received vehicle: " + id);
                        string message = "";
                        bool ok = FreePurchase(world, player, offer.price,
                            () => world.TryBuyVehicle(player, depot.Key, model, out message));
                        if (ok)
                        {
                            Log2.LogInfo($"MOONAP received vehicle {model} in garage {depot.Key}; wallet unchanged");
                            return true;
                        }
                        PendingReceipt("vehicle:" + id, message);
                    }
                    return false;
                }
                if (kind == "vehicle_upgrade")
                {
                    var key = ParseVehicleUpgradeKey(id);
                    if (!Slot.VehicleUpgradeMaxLevels.TryGetValue(id, out int maximum))
                        throw new InvalidDataException("Missing received vehicle tier limit: " + id);
                    bool hasVehicle = false;
                    foreach (var owned in world.ownedVehicles)
                    {
                        var vehicle = owned.Value;
                        if (vehicle.owner != player || vehicle.vehicle != key.Vehicle)
                            continue;
                        hasVehicle = true;
                        int current = MoonWorld.VehicleUpgradeLevel(vehicle, key.Kind);
                        int target = Math.Min(received, maximum);
                        while (current < target)
                        {
                            if (!MoonWorld.TryGetVehicleUpgradePrice(vehicle, key.Kind, out var price))
                                throw new InvalidOperationException("No vehicle upgrade price: " + id);
                            string message = "";
                            bool ok = FreePurchase(world, player, price,
                                () => world.TryUpgradeVehicle(player, vehicle.Storage, key.Kind, current, out message));
                            if (!ok || world.VehicleUpgradeLevel(vehicle.Storage, key.Kind) != current + 1)
                                throw new InvalidOperationException("Vehicle upgrade pending: " + message);
                            current++;
                            Log2.LogInfo($"MOONAP received vehicle upgrade {id} -> {current}; wallet unchanged");
                        }
                    }
                    return hasVehicle;
                }
                throw new InvalidDataException("Unknown receipt kind: " + kind);
            }
            finally { GrantDepth--; RealStateDepth--; }
        }

        internal static bool FreePurchase(MoonWorld world, string player, Il2CppSystem.Decimal price, Func<bool> purchase)
        {
            var wallet = world.wallets;
            var before = wallet.get_Item(player);
            try
            {
                wallet.set_Item(player, price);
                if (wallet.get_Item(player) != price)
                    throw new InvalidOperationException("Temporary AP purchase funds unavailable");
                return purchase();
            }
            finally
            {
                wallet.set_Item(player, before);
                if (wallet.get_Item(player) != before)
                    throw new InvalidOperationException("AP receipt wallet restoration failed");
            }
        }

        internal static void ShopButton(Button button, string label, bool enabled)
        {
            if (button == null)
                return;
            button.interactable = enabled;
            var text = button.GetComponentInChildren<TMP_Text>();
            if (text != null)
                text.text = label;
        }

        internal bool ToolOffer(MoonUpgradeShop shop, MoonUpgradeShop.OfferView offer,
            out string kind, out string id)
        {
            kind = "";
            id = "";
            if (offer == null)
                return false;
            if (offer.kind == MoonUpgradeShop.OfferKind.Tool || offer.kind == MoonUpgradeShop.OfferKind.Container)
            {
                var offers = shop.ToolOffers;
                if (offers == null || offer.index < 0 || offer.index >= offers.Length || offers[offer.index]?.tool == null)
                    throw new InvalidDataException("Invalid tool shop offer index");
                kind = offer.kind == MoonUpgradeShop.OfferKind.Tool ? "tool" : "container";
                id = offers[offer.index].tool.toolId;
            }
            else if (offer.kind == MoonUpgradeShop.OfferKind.Gear)
            {
                if (offer.index < 0 || offer.index >= MoonUpgradeTree.Gear.Length)
                    throw new InvalidDataException("Invalid gear shop offer index");
                kind = "tree";
                id = MoonUpgradeTree.Gear[offer.index].id;
            }
            return HasShopEntry(kind, id);
        }

        internal bool HasVehicleReceipt(string id)
        {
            LoadReceiptLevels();
            return ReceiptLevels.ContainsKey("vehicle:" + id);
        }

        internal string OfferStatus(MoonWorld world, string player, string kind, string id, out bool canBuy)
        {
            bool available = QuoteShop(world, player, kind, id, out var price, out string reason);
            canBuy = available && world.wallets.get_Item(player) >= price;
            return available ? $"AP check {ShopLevel(kind, id) + 1} - {MoonWorld.FormatMoney(price)}"
                + (canBuy ? "" : " - Not enough money") : reason;
        }
    }

    [HarmonyPatch]
    internal static class ShopViewPatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string method in new[] { "RefreshShop", "RefreshDetails", "ShowChips", "Listed" })
                yield return AccessTools.Method(typeof(MoonUpgradeShop), method);
            foreach (string method in new[] { "Refresh", "ShowDetails", "CanInstall", "FirstToInstall" })
                yield return AccessTools.Method(typeof(MoonUpgradeTreeUI), method);
            foreach (string method in new[] { "RefreshUpgrades", "UpgradeDetails" })
                yield return AccessTools.Method(typeof(MoonGarageMenu), method);
        }
        static void Prefix() => MoonApPlugin.ShopViewDepth++;
        static Exception Finalizer(Exception __exception)
        {
            MoonApPlugin.ShopViewDepth--;
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class RealRequirementsPatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            yield return AccessTools.Method(typeof(MoonWorld), "TreeRequirementsMet");
            yield return AccessTools.Method(typeof(MoonWorld), "TreeToolMissing");
        }
        static void Prefix() => MoonApPlugin.RealStateDepth++;
        static Exception Finalizer(Exception __exception)
        {
            MoonApPlugin.RealStateDepth--;
            return __exception;
        }
    }

    [HarmonyPatch]
    internal static class ShopLevelPatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string method in new[] { "ToolLevel", "TreeLevel", "ContainerTier" })
                yield return AccessTools.Method(typeof(MoonWorld), method);
        }
        static bool Prefix(MethodBase __originalMethod, string __0, string __1, ref int __result)
        {
            if (!MoonApPlugin.ViewingShop)
                return true;
            string kind = __originalMethod.Name == "ToolLevel" ? "tool"
                : __originalMethod.Name == "TreeLevel" ? "tree" : "container";
            string id = kind == "tool" ? __0 : __1;
            var plugin = MoonApPlugin.Shop;
            if (!plugin.HasShopEntry(kind, id))
                return true;
            int purchased = plugin.ShopLevel(kind, id);
            __result = kind == "tool" ? purchased - 1 : purchased;
            return false;
        }
    }

    [HarmonyPatch(typeof(MoonWorld), "VehicleUpgradeLevel", new[] { typeof(MoonOwnedVehicle), typeof(MoonVehicleUpgrades.Kind) })]
    internal static class ShopVehicleLevelPatch
    {
        static bool Prefix(MoonOwnedVehicle v, MoonVehicleUpgrades.Kind kind, ref int __result)
        {
            string id = v == null ? "" : $"{v.vehicle}:{(int)kind}";
            if (!MoonApPlugin.ViewingShop || !MoonApPlugin.Shop.HasShopEntry("vehicle_upgrade", id))
                return true;
            __result = MoonApPlugin.Shop.ShopLevel("vehicle_upgrade", id);
            return false;
        }

        [HarmonyPatch(typeof(MoonWorld), "VehicleUpgradeLevel", new[] { typeof(string), typeof(MoonVehicleUpgrades.Kind) })]
        internal static class ShopStoredVehicleLevelPatch
        {
            static bool Prefix(MoonWorld __instance, string __0, MoonVehicleUpgrades.Kind __1, ref int __result)
            {
                if (!MoonApPlugin.ViewingShop)
                    return true;
                var vehicle = __instance.OwnedVehicleAt(__0);
                string id = vehicle == null ? "" : $"{vehicle.vehicle}:{(int)__1}";
                if (!MoonApPlugin.Shop.HasShopEntry("vehicle_upgrade", id))
                    return true;
                __result = MoonApPlugin.Shop.ShopLevel("vehicle_upgrade", id);
                return false;
            }
        }
    }

    [HarmonyPatch]
    internal static class ShopPricePatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string method in new[] { "TryGetToolPrice", "TryGetTreePrice", "TryGetContainerPrice" })
                yield return AccessTools.Method(typeof(MoonWorld), method);
        }
        static bool Prefix(MoonWorld __instance, MethodBase __originalMethod, string __0, string __1,
            ref Il2CppSystem.Decimal __2, ref bool __result)
        {
            if (!MoonApPlugin.ViewingShop)
                return true;
            string kind = __originalMethod.Name == "TryGetToolPrice" ? "tool"
                : __originalMethod.Name == "TryGetTreePrice" ? "tree" : "container";
            string id = kind == "tool" ? __0 : __1;
            string player = kind == "tool" ? __1 : __0;
            var plugin = MoonApPlugin.Shop;
            if (!plugin.HasShopEntry(kind, id))
                return true;
            __result = plugin.QuoteShop(__instance, player, kind, id, out __2, out _);
            return false;
        }
    }

    [HarmonyPatch]
    internal static class ShopPurchasePatch
    {
        static IEnumerable<MethodBase> TargetMethods()
        {
            foreach (string method in new[] { "TryPurchaseTool", "TryPurchaseTreeNode", "TryPurchaseContainer" })
                yield return AccessTools.Method(typeof(MoonWorld), method);
        }
        static bool Prefix(MoonWorld __instance, MethodBase __originalMethod, string __0, string __1, int __2,
            ref string __3, ref bool __result)
        {
            var plugin = MoonApPlugin.Shop;
            if (plugin == null || MoonApPlugin.GrantDepth > 0)
                return true;
            string kind = __originalMethod.Name == "TryPurchaseTool" ? "tool"
                : __originalMethod.Name == "TryPurchaseTreeNode" ? "tree" : "container";
            if (!plugin.HasShopEntry(kind, __1))
                return true;
            // Tool ownership uses -1/0 in the game; AP purchases use zero/one.
            int expected = kind == "tool" ? __2 + 1 : __2;
            __result = plugin.PurchaseShop(__instance, __0, kind, __1, expected, out __3);
            return false;
        }
    }

    [HarmonyPatch(typeof(MoonWorld), "TryUpgradeVehicle")]
    internal static class ShopVehiclePurchasePatch
    {
        static bool Prefix(MoonWorld __instance, string player, string storage, MoonVehicleUpgrades.Kind kind,
            int expectedLevel, ref string message, ref bool __result)
        {
            var plugin = MoonApPlugin.Shop;
            if (plugin == null || MoonApPlugin.GrantDepth > 0)
                return true;
            var vehicle = __instance.OwnedVehicleAt(storage);
            if (vehicle == null)
                return true;
            string id = $"{vehicle.vehicle}:{(int)kind}";
            if (!plugin.HasShopEntry("vehicle_upgrade", id))
                return true;
            __result = plugin.PurchaseShop(__instance, player, "vehicle_upgrade", id, expectedLevel, out message);
            return false;
        }

        [HarmonyPatch(typeof(MoonUpgradeShop), "ShopAction")]
        internal static class ToolShopActionPatch
        {
            static bool Prefix(MoonUpgradeShop __instance)
            {
                var plugin = MoonApPlugin.Shop;
                if (plugin == null || __instance.InventoryPage
                    || !plugin.ToolOffer(__instance, __instance.selectedOffer, out string kind, out string id))
                    return true;
                plugin.PurchaseShop(__instance.World, __instance.Player, kind, id, plugin.ShopLevel(kind, id), out string message);
                __instance.LastMessage = message;
                __instance.Refresh();
                return false;
            }
        }

        [HarmonyPatch(typeof(MoonUpgradeShop), "RefreshDetails")]
        internal static class ToolShopDetailsPatch
        {
            static void Postfix(MoonUpgradeShop __instance)
            {
                var plugin = MoonApPlugin.Shop;
                if (plugin == null || __instance.InventoryPage
                    || !plugin.ToolOffer(__instance, __instance.selectedOffer, out string kind, out string id))
                    return;
                string status = plugin.OfferStatus(__instance.World, __instance.Player, kind, id, out bool canBuy);
                __instance.detailStatus.text = status + "\nPurchases send checks; received items grant effects.";
                MoonApPlugin.ShopButton(__instance.actionButton, "BUY AP CHECK", canBuy);
            }
        }

        [HarmonyPatch(typeof(MoonUpgradeTreeUI), "InstallPicked")]
        internal static class TreeShopActionPatch
        {
            static bool Prefix(MoonUpgradeTreeUI __instance)
            {
                var plugin = MoonApPlugin.Shop;
                string id = __instance.picked?.node?.id;
                if (plugin == null || id == null || !plugin.HasShopEntry("tree", id))
                    return true;
                plugin.PurchaseShop(__instance.World, __instance.Player, "tree", id, plugin.ShopLevel("tree", id), out string message);
                __instance.message = message;
                __instance.messageUntil = Time.unscaledTime + 4;
                __instance.Refresh();
                return false;
            }
        }

        [HarmonyPatch(typeof(MoonUpgradeTreeUI), "ShowDetails")]
        internal static class TreeShopDetailsPatch
        {
            static void Postfix(MoonUpgradeTreeUI __instance)
            {
                var plugin = MoonApPlugin.Shop;
                string id = __instance.picked?.node?.id;
                if (plugin == null || id == null || !plugin.HasShopEntry("tree", id))
                    return;
                __instance.detailStatus.text = plugin.OfferStatus(__instance.World, __instance.Player,
                    "tree", id, out bool canBuy) + "\nEffects come from received items.";
                MoonApPlugin.ShopButton(__instance.action, "BUY AP CHECK", canBuy);
            }
        }

        [HarmonyPatch(typeof(MoonGarageMenu), "InstallPicked")]
        internal static class VehicleUpgradeActionPatch
        {
            static bool Prefix(MoonGarageMenu __instance)
            {
                var plugin = MoonApPlugin.Shop;
                if (plugin == null || __instance.upgradePicked == null || __instance.selected == null)
                    return true;
                string id = $"{__instance.selected.vehicle}:{(int)__instance.upgradePicked.kind}";
                if (!plugin.HasShopEntry("vehicle_upgrade", id))
                    return true;
                bool ok = plugin.PurchaseShop(__instance.World, __instance.Player, "vehicle_upgrade", id,
                    plugin.ShopLevel("vehicle_upgrade", id), out string message);
                __instance.ShowStatus(message, ok);
                __instance.Refresh();
                return false;
            }
        }

        [HarmonyPatch(typeof(MoonGarageMenu), "UpgradeDetails")]
        internal static class VehicleUpgradeDetailsPatch
        {
            static void Postfix(MoonGarageMenu __instance, int vehicle)
            {
                var plugin = MoonApPlugin.Shop;
                if (plugin == null || __instance.upgradePicked == null)
                    return;
                string id = $"{vehicle}:{(int)__instance.upgradePicked.kind}";
                if (!plugin.HasShopEntry("vehicle_upgrade", id))
                    return;
                string label = plugin.OfferStatus(__instance.World, __instance.Player, "vehicle_upgrade", id, out bool canBuy);
                __instance.status.text = label + "\nEffects come from received items.";
                MoonApPlugin.ShopButton(__instance.action, "BUY AP CHECK", canBuy);
            }
        }

        [HarmonyPatch(typeof(MoonWorld), "TryBuyVehicle")]
        internal static class VehicleShopPurchasePatch
        {
            static bool Prefix(MoonWorld __instance, string player, int garage, int vehicle, ref string message, ref bool __result)
            {
                var plugin = MoonApPlugin.Shop;
                if (plugin == null || MoonApPlugin.GrantDepth > 0)
                    return true;
                string id = plugin.SlotVehicleId(vehicle);
                if (!plugin.HasShopEntry("vehicle", id))
                    return true;
                if (plugin.ShopLevel("vehicle", id) > 0)
                {
                    if (plugin.HasVehicleReceipt(id))
                        return true;
                    message = "AP check purchased. Wait for the vehicle item.";
                    __result = false;
                    return false;
                }
                if (!__instance.IsGarage(garage))
                {
                    message = "An available garage is required.";
                    __result = false;
                    return false;
                }
                __result = plugin.PurchaseShop(__instance, player, "vehicle", id, 0, out message);
                return false;
            }
        }

        [HarmonyPatch(typeof(MoonGarageMenu), "Act")]
        internal static class VehicleShopActionPatch
        {
            static bool Prefix(MoonGarageMenu __instance)
            {
                var plugin = MoonApPlugin.Shop;
                if (plugin == null || __instance.page != MoonGarageMenu.Page.Vehicles || __instance.selected == null)
                    return true;
                string id = plugin.SlotVehicleId(__instance.selected.vehicle);
                if (!plugin.HasShopEntry("vehicle", id))
                    return true;
                if (plugin.ShopLevel("vehicle", id) > 0)
                {
                    if (plugin.HasVehicleReceipt(id))
                        return true;
                    __instance.ShowStatus("AP check purchased. Wait for the vehicle item.", false);
                    return false;
                }
                bool ok = plugin.PurchaseShop(__instance.World, __instance.Player, "vehicle", id, 0, out string message);
                __instance.ShowStatus(message, ok);
                __instance.Refresh();
                return false;
            }
        }

        [HarmonyPatch(typeof(MoonGarageMenu), "RefreshDetails")]
        internal static class VehicleShopDetailsPatch
        {
            static void Postfix(MoonGarageMenu __instance)
            {
                var plugin = MoonApPlugin.Shop;
                if (plugin == null || __instance.page != MoonGarageMenu.Page.Vehicles || __instance.selected == null)
                    return;
                string id = plugin.SlotVehicleId(__instance.selected.vehicle);
                if (!plugin.HasShopEntry("vehicle", id))
                    return;
                if (plugin.ShopLevel("vehicle", id) > 0)
                {
                    if (!plugin.HasVehicleReceipt(id))
                    {
                        __instance.status.text = "AP check purchased. Wait for the vehicle item.";
                        MoonApPlugin.ShopButton(__instance.action, "WAITING FOR ITEM", false);
                    }
                    return;
                }
                __instance.status.text = plugin.OfferStatus(__instance.World, __instance.Player, "vehicle", id, out bool canBuy)
                    + "\nVehicle delivery requires a received item.";
                MoonApPlugin.ShopButton(__instance.action, "BUY AP CHECK", canBuy);
            }
        }
    }
}
