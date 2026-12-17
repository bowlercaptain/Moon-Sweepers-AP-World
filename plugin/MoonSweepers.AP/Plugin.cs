using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using BepInEx;
using BepInEx.Logging;
using BepInEx.Unity.IL2CPP;
using HarmonyLib;
using MoonCleaners;
using UnityEngine;

namespace MoonSweepers.AP
{
    [BepInPlugin("moon.ap", "Moon Sweepers AP", "0.1.0")]
    public partial class MoonApPlugin : BasePlugin
    {
        internal static ManualLogSource Log2;
        internal static MoonApPlugin Instance;

        internal string BridgeRoot;
        internal string BridgeDir;
        internal HashSet<string> Sent = new();
        internal SlotData Slot = new();
        internal DateTime SlotWrite = DateTime.MinValue;

        internal byte[] PrevStates;
        internal bool InitialSectors;
        internal int MilestonesReported;
        internal bool GoalSent;
        internal long ItemOffset;
        internal int ItemsApplied;
        internal float NextTick;

        internal readonly Dictionary<string, int> NodeLevel = new();
        internal readonly Dictionary<string, int> ContainerTier = new();
        internal readonly HashSet<string> AchSeen = new();
        internal readonly Dictionary<string, int> VehicleUpgradeLevels = new();
        internal readonly Dictionary<string, string> VehicleUpgradeFailures = new();
        internal long VehicleItemsLength = -1;
        internal static readonly int[] VehicleIndices = { 0, 1, 4, 20, 21 };
        internal bool CatalogDumped;

        public override void Load()
        {
            Instance = this;
            Log2 = Log;
            BridgeRoot = Path.Combine(Paths.ConfigPath, "moon_ap");
            var overrideFile = Path.Combine(Paths.ConfigPath, "moon_ap_path.txt");
            if (File.Exists(overrideFile))
            {
                var custom = File.ReadAllText(overrideFile).Trim();
                if (custom.Length > 0)
                    BridgeRoot = custom;
            }
            Directory.CreateDirectory(BridgeRoot);
            Log.LogInfo($"MOONAP plugin 0.1 loaded; bridge root={BridgeRoot}; waiting for an active session");
            Harmony.CreateAndPatchAll(typeof(MoonApPlugin).Assembly);
        }

        internal bool RefreshBridge()
        {
            var activePath = Path.Combine(BridgeRoot, "active.json");
            if (!File.Exists(activePath))
                return false;
            try
            {
                using var active = JsonDocument.Parse(File.ReadAllText(activePath));
                var descriptor = active.RootElement;
                var session = descriptor.GetProperty("session").GetString();
                if (session == null || session.Length != 64)
                    throw new InvalidDataException("Invalid bridge session directory");
                foreach (char c in session)
                    if (!(c >= '0' && c <= '9') && !(c >= 'a' && c <= 'f'))
                        throw new InvalidDataException("Invalid bridge session directory");
                var directory = Path.Combine(BridgeRoot, "sessions", session);
                if (directory == BridgeDir)
                    return true;

                var slotPath = Path.Combine(directory, "slot.json");
                var text = File.ReadAllText(slotPath);
                using var config = JsonDocument.Parse(text);
                var metadata = config.RootElement;
                if (metadata.GetProperty("seed_name").GetString() != descriptor.GetProperty("seed_name").GetString()
                    || metadata.GetProperty("team").GetInt32() != descriptor.GetProperty("team").GetInt32()
                    || metadata.GetProperty("slot").GetInt32() != descriptor.GetProperty("slot").GetInt32())
                    throw new InvalidDataException("Bridge session identity does not match slot data");
                var slot = SlotData.Parse(text);

                BridgeDir = directory;
                Slot = slot;
                SlotWrite = File.GetLastWriteTimeUtc(slotPath);
                Sent.Clear();
                ItemOffset = 0;
                ItemsApplied = 0;
                PrevStates = null;
                InitialSectors = false;
                MilestonesReported = 0;
                GoalSent = File.Exists(Path.Combine(directory, "goal_sent.txt"));
                NodeLevel.Clear();
                ContainerTier.Clear();
                AchSeen.Clear();
                VehicleUpgradeLevels.Clear();
                VehicleUpgradeFailures.Clear();
                VehicleItemsLength = -1;
                ReceiptLevels.Clear();
                ReceiptFirstEnds.Clear();
                ReceiptFailures.Clear();
                ReceiptJournalLength = -1;
                LoadChecked();
                LoadItemOffset();
                Log2.LogInfo($"MOONAP active session: seed={descriptor.GetProperty("seed_name").GetString()} team={descriptor.GetProperty("team").GetInt32()} slot={descriptor.GetProperty("slot").GetInt32()}; bridge={BridgeDir}; known checks={Sent.Count}");
                return true;
            }
            catch (Exception e)
            {
                BridgeDir = null;
                Log2.LogError("MOONAP cannot activate bridge session: " + e.Message);
                return false;
            }
        }

        internal string CheckPath => Path.Combine(BridgeDir, "checks.jsonl");
        internal string ItemsPath => Path.Combine(BridgeDir, "items.jsonl");
        internal string StatusPath => Path.Combine(BridgeDir, "status.json");
        internal string CheckedPath => Path.Combine(BridgeDir, "checked.txt");
        internal string SlotPath => Path.Combine(BridgeDir, "slot.json");
        internal string OffsetPath => Path.Combine(BridgeDir, "item_offset.txt");

        internal void LoadChecked()
        {
            try
            {
                if (File.Exists(CheckedPath))
                {
                    foreach (var line in File.ReadLines(CheckedPath))
                    {
                        var s = line.Trim();
                        if (s.Length > 0)
                            Sent.Add(s);
                    }
                }
                if (Slot.IndependentShop && File.Exists(CheckPath))
                {
                    foreach (var line in CompleteItemLines(CheckPath, 0))
                    {
                        if (string.IsNullOrWhiteSpace(line.Text))
                            continue;
                        using var doc = JsonDocument.Parse(line.Text);
                        if (doc.RootElement.GetProperty("type").GetString() == "check")
                            Sent.Add(doc.RootElement.GetProperty("location").GetString());
                    }
                }
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP could not read checked.txt: " + e.Message);
                throw;
            }
        }

        internal void LoadItemOffset()
        {
            try
            {
                if (File.Exists(OffsetPath))
                {
                    if (!long.TryParse(File.ReadAllText(OffsetPath).Trim(), out ItemOffset) || ItemOffset < 0)
                        throw new InvalidDataException("Invalid item offset");
                }
            }
            catch (Exception e)
            {
                Log2.LogError("MOONAP could not read item offset: " + e.Message);
                throw;
            }
        }

        internal void SaveItemOffset()
        {
            try { File.WriteAllText(OffsetPath, ItemOffset.ToString(CultureInfo.InvariantCulture)); }
            catch (Exception e)
            {
                Log2.LogError("MOONAP could not save item offset: " + e.Message);
                throw;
            }
        }

        internal void LoadSlot(bool force = false)
        {
            try
            {
                if (!File.Exists(SlotPath))
                    return;
                var write = File.GetLastWriteTimeUtc(SlotPath);
                if (!force && write == SlotWrite)
                    return;
                var slot = SlotData.Parse(File.ReadAllText(SlotPath));
                Slot = slot;
                SlotWrite = write;
                Log2.LogInfo($"MOONAP slot loaded: goal={Slot.GoalSectors} grants={Slot.ItemGrants.Count} purchases={Slot.PurchaseLocations.Count} money={Slot.MoneyItems.Count}");
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP could not read slot.json: " + e.Message);
            }
        }

        internal bool Send(string location)
        {
            if (BridgeDir == null)
                return false;
            if (string.IsNullOrEmpty(location) || !Sent.Add(location))
                return !string.IsNullOrEmpty(location);
            try
            {
                var json = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["type"] = "check",
                    ["location"] = location,
                    ["time"] = DateTime.UtcNow.ToString("O"),
                });
                File.AppendAllText(CheckPath, json + "\n");
            }
            catch (Exception e)
            {
                Sent.Remove(location);
                Log2.LogError("MOONAP check write failed: " + e.Message);
                return false;
            }
            try { File.AppendAllText(CheckedPath, location + "\n"); }
            catch (Exception e)
            {
                // The client-visible check is committed; refunding now would give a free check.
                Log2.LogError("MOONAP check queued but checked.txt update failed: " + e.Message);
                if (!Slot.IndependentShop)
                {
                    Sent.Remove(location);
                    return false;
                }
            }
            return true;
        }

        internal void SendGoal()
        {
            if (GoalSent)
                return;
            try
            {
                var json = JsonSerializer.Serialize(new Dictionary<string, object> { ["type"] = "goal" });
                File.AppendAllText(CheckPath, json + "\n");
                File.WriteAllText(Path.Combine(BridgeDir, "goal_sent.txt"), "1");
                GoalSent = true;
                Log2.LogInfo("MOONAP goal reached");
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP goal write failed: " + e.Message);
            }
        }

        internal void WriteStatus(MoonWorld world, string player)
        {
            try
            {
                int completed = 0;
                try { completed = world.CompletedRegionCount; } catch { }
                int goal = Slot.GoalSectors;
                var json = JsonSerializer.Serialize(new Dictionary<string, object>
                {
                    ["player"] = player ?? "",
                    ["completed"] = completed,
                    ["goal"] = goal,
                    ["sectors"] = 163842,
                    ["checks_sent"] = Sent.Count,
                    ["items_applied"] = ItemsApplied,
                    ["goal_sent"] = GoalSent,
                    ["updated"] = DateTime.UtcNow.ToString("O"),
                });
                File.WriteAllText(StatusPath, json);
            }
            catch { }
        }

        internal bool ApplyMoney(MoonWorld world, string player, int amount)
        {
            try
            {
                int scaled = checked(amount * Math.Max(1, Slot.MoneyMultiplier));
                var wallet = world.wallets;
                var before = wallet.get_Item(player);
                var expected = before + new Il2CppSystem.Decimal(scaled);
                wallet.set_Item(player, expected);
                var after = wallet.get_Item(player);
                if (after != expected)
                {
                    Log2.LogWarning($"MOONAP money grant mismatch for {player}: expected {expected}, got {after}");
                    return false;
                }
                Log2.LogInfo($"MOONAP money +{scaled} -> {player}: {before} -> {after}");
                return true;
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP money failed: " + e.Message);
                return false;
            }
        }

        internal static Il2CppSystem.Decimal ToDecimal(decimal value)
        {
            return new Il2CppSystem.Decimal((double)value);
        }

        internal decimal Wallet(MoonWorld world, string player)
        {
            try { return (decimal)world.WalletDollars(player).System_IConvertible_ToDecimal(null); } catch { return 0m; }
        }

        internal void Refund(MoonWorld world, string player, decimal before)
        {
            try
            {
                var after = Wallet(world, player);
                var spent = before - after;
                if (spent > 0m)
                {
                    world.DevAddMoney(player, ToDecimal(spent));
                    Log2.LogInfo($"MOONAP refunded {spent}");
                }
            }
            catch { }
        }

        internal void ApplyItem(MoonWorld world, string player, string item)
        {
            if (string.IsNullOrEmpty(item))
                return;

            if (Slot.MoneyItems.TryGetValue(item, out var money))
            {
                if (ApplyMoney(world, player, money))
                    ItemsApplied++;
                return;
            }

            if (!Slot.ItemGrants.TryGetValue(item, out var grant) || grant.Count < 2)
            {
                Log2.LogWarning($"MOONAP no grant for item '{item}'");
                ItemsApplied++;
                return;
            }

            var kind = grant[0];
            var id = grant[1];
            if (kind == "vehicle_upgrade")
            {
                // The queue is the persistent receipt journal, including upgrades received before ownership.
                Log2.LogInfo($"MOONAP queued vehicle upgrade {item} ({id})");
                ItemsApplied++;
                return;
            }
            try
            {
                decimal before = Wallet(world, player);
                // Purchase APIs charge the wallet. Float the cost, then put the wallet back to where it was.
                world.DevAddMoney(player, ToDecimal(100000m));

                bool ok;
                string msg = "";
                switch (kind)
                {
                    case "tool":
                    {
                        int level = NodeLevel.TryGetValue("tool:" + id, out var l) ? l : 0;
                        ok = world.TryPurchaseTool(player, id, level, out msg);
                        if (!ok)
                            ok = world.CrewPurchase(player, MoonWorld.PurchaseKind.Tool, id, level + 1);
                        if (ok) NodeLevel["tool:" + id] = level + 1;
                        break;
                    }
                    case "tree":
                    {
                        int level = NodeLevel.TryGetValue(id, out var l) ? l : 0;
                        ok = world.TryPurchaseTreeNode(player, id, level, out msg);
                        if (!ok)
                            ok = world.CrewPurchase(player, MoonWorld.PurchaseKind.TreeNode, id, level + 1);
                        if (ok) NodeLevel[id] = level + 1;
                        break;
                    }
                    case "container":
                    {
                        int tier = ContainerTier.TryGetValue(id, out var t) ? t : 0;
                        ok = world.TryPurchaseContainer(player, id, tier, out msg);
                        if (!ok)
                            ok = world.CrewPurchase(player, MoonWorld.PurchaseKind.Container, id, tier + 1);
                        if (ok) ContainerTier[id] = tier + 1;
                        break;
                    }
                    case "vehicle":
                    {
                        int index = int.TryParse(id, out var v) ? v : 0;
                        ok = world.TryBuyVehicle(player, 0, RuntimeVehicleIndex(index), out msg);
                        break;
                    }
                    default:
                        Log2.LogWarning($"MOONAP unknown grant kind '{kind}' for {item}");
                        ItemsApplied++;
                        return;
                }

                if (!ok)
                {
                    Log2.LogWarning($"MOONAP purchase path failed {item} ({kind}:{id}): {msg}; trying direct grant");
                    ok = GrantDirect(world, player, kind, id);
                }

                decimal excess = Wallet(world, player) - before;
                if (excess != 0m)
                {
                    world.DevAddMoney(player, ToDecimal(-excess));
                    Log2.LogInfo($"MOONAP wallet reconciled by {-excess}");
                }

                if (ok)
                {
                    Log2.LogInfo($"MOONAP granted {item} ({kind}:{id})");
                    if (kind == "tool" && NodeLevel.TryGetValue("tool:" + id, out var toolLevel))
                        SendPurchaseCheck("tool", id, toolLevel);
                    else if (kind == "tree" && NodeLevel.TryGetValue(id, out var treeLevel))
                        SendPurchaseCheck("tree", id, treeLevel);
                    else if (kind == "container" && ContainerTier.TryGetValue(id, out var tierLevel))
                        SendPurchaseCheck("container", id, tierLevel);
                    else if (kind == "vehicle" && int.TryParse(id, out var vehicleIndex))
                        OnVehicle(RuntimeVehicleIndex(vehicleIndex));
                }
                else
                {
                    Log2.LogWarning($"MOONAP grant failed {item} ({kind}:{id})");
                }
            }
            catch (Exception e)
            {
                Log2.LogWarning($"MOONAP grant error {item}: {e.Message}");
            }
            ItemsApplied++;
        }

        internal bool GrantDirect(MoonWorld world, string player, string kind, string id)
        {
            try
            {
                var state = world.PlayerUpgradeState(player);
                if (state == null)
                    return false;
                if (kind == "tree")
                {
                    int current = state.tree.ContainsKey(id) ? state.tree.get_Item(id) : 0;
                    state.tree.set_Item(id, current + 1);
                    world.SetPlayerUpgradeState(player, state);
                    world.TreeVersion = world.TreeVersion + 1;
                    world.CommitUpgrade(player);
                    Log2.LogInfo($"MOONAP direct tree {id} -> {world.TreeLevel(player, id)}");
                    return world.TreeLevel(player, id) > current;
                }
                if (kind == "container")
                {
                    int current = state.containers.ContainsKey(id) ? state.containers.get_Item(id) : 0;
                    state.containers.set_Item(id, current + 1);
                    world.SetPlayerUpgradeState(player, state);
                    world.CommitUpgrade(player);
                    Log2.LogInfo($"MOONAP direct container {id} -> {world.ContainerTier(player, id)}");
                    return world.ContainerTier(player, id) > current;
                }
                if (kind == "tool")
                {
                    Log2.LogInfo($"MOONAP tool before level={world.ToolLevel(id, player)} has={state.tools.ContainsKey(id)}");
                    state.tools.set_Item(id, 1);
                    world.SetPlayerUpgradeState(player, state);
                    Log2.LogInfo($"MOONAP tool after set level={world.ToolLevel(id, player)} has={state.tools.ContainsKey(id)}");
                    world.CommitUpgrade(player);
                    Log2.LogInfo($"MOONAP tool after commit level={world.ToolLevel(id, player)}");
                    bool crew0 = world.CrewPurchase(player, MoonWorld.PurchaseKind.Tool, id, 0);
                    bool crew1 = world.CrewPurchase(player, MoonWorld.PurchaseKind.Tool, id, 1);
                    Log2.LogInfo($"MOONAP crew tool level0={crew0} level1={crew1} now={world.ToolLevel(id, player)}");
                    world.TryAssignTool(player, id, 0, out var assignMsg);
                    Log2.LogInfo($"MOONAP assign tool '{assignMsg}' has={state.tools.ContainsKey(id)}");
                    return state.tools.ContainsKey(id);
                }
            }
            catch (Exception e)
            {
                Log2.LogWarning($"MOONAP direct grant error {kind}:{id}: {e.Message}");
            }
            return false;
        }

        internal void DumpCatalog(MoonWorld world)
        {
            if (CatalogDumped)
                return;
            CatalogDumped = true;
            try
            {
                var catalog = world.UpgradeCatalog;
                if (catalog == null)
                    return;
                foreach (var offer in catalog.tools)
                {
                    if (offer?.tool == null)
                        continue;
                    Log2.LogInfo($"MOONAP TOOL|{offer.tool.toolId}|{offer.tool.displayName}|{offer.purchaseDollars}");
                }
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP catalog dump failed: " + e.Message);
            }
        }

        internal void ReadItems(MoonWorld world, string player)
        {
            if (Slot.IndependentShop)
            {
                ReadIndependentItems(world, player);
                return;
            }
            try
            {
                if (!File.Exists(ItemsPath))
                    return;
                using var fs = new FileStream(ItemsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                if (ItemOffset > fs.Length)
                {
                    Log2.LogError("MOONAP item queue is shorter than its saved offset; refusing to replay items");
                    return;
                }
                fs.Seek(ItemOffset, SeekOrigin.Begin);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                string line;
                while ((line = sr.ReadLine()) != null)
                {
                    if (string.IsNullOrWhiteSpace(line))
                        continue;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        if (doc.RootElement.TryGetProperty("item", out var itemEl))
                            ApplyItem(world, player, itemEl.GetString());
                    }
                    catch (Exception e)
                    {
                        Log2.LogWarning("MOONAP bad item line: " + e.Message);
                    }
                }
                ItemOffset = fs.Position;
                SaveItemOffset();
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP items read failed: " + e.Message);
            }
        }

        internal void Tick(MoonWorld world)
        {
            if (world == null)
                return;
            if (UnityEngine.Time.time < NextTick)
                return;
            NextTick = UnityEngine.Time.time + 0.5f;
            if (!RefreshBridge())
                return;

            string player = null;
            try { player = MoonWorld.LocalPlayer; } catch { }
            if (string.IsNullOrEmpty(player))
                return;

            LoadSlot();
            DumpCatalog(world);
            PollSectors(world);
            if (!Slot.IndependentShop)
                PollPurchases(world, player);
            else if (!Slot.ShuffleTools)
                PollVanillaToolPurchases(world, player);
            PollFlags(world);
            PollAchievements();

            ReadItems(world, player);
            if (Slot.IndependentShop)
                PollIndependentGrants(world, player);
            else
                PollVehicleUpgrades(world, player);

            if (!GoalSent && Slot.GoalSectors > 0)
            {
                int completed = 0;
                try { completed = world.CompletedRegionCount; } catch { }
                if (completed >= Slot.GoalSectors)
                    SendGoal();
            }

            WriteStatus(world, player);
        }

        internal void PollSectors(MoonWorld world)
        {
            try
            {
                if (Slot.CountSectorChecks)
                    PollSectorMilestones(world.CompletedRegionCount);
                if (!Slot.PhysicalSectorChecks)
                    return;
                var st = world.regionStates;
                if (st == null)
                    return;
                int len = st.Length;
                if (PrevStates == null || PrevStates.Length != len)
                {
                    PrevStates = new byte[len];
                    for (int i = 0; i < len; i++)
                        PrevStates[i] = st[i];
                    if (!InitialSectors)
                    {
                        InitialSectors = true;
                        for (int i = 0; i < len; i++)
                            if (ShouldSendSector(i) && PrevStates[i] != 0 && world.IsRegionComplete(i))
                                Send(SectorLocationName(i));
                    }
                    return;
                }
                for (int i = 0; i < len; i++)
                {
                    byte now = st[i];
                    if (ShouldSendSector(i) && PrevStates[i] != now && world.IsRegionComplete(i))
                        Send(SectorLocationName(i));
                    PrevStates[i] = now;
                }
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP sector poll failed: " + e.Message);
            }
        }

        internal bool ShouldSendSector(int index)
        {
            return !Slot.LimitSectorChecks || (index < Slot.PhysicalSectorGoal && index % Slot.PhysicalSectorStep == 0);
        }

        internal void PollSectorMilestones(int completed)
        {
            int bounded = Math.Min(completed, Slot.CountSectorGoal);
            while (MilestonesReported < (bounded + Slot.CountSectorStep - 1) / Slot.CountSectorStep)
            {
                int next = MilestonesReported + 1;
                int threshold = Math.Min(next * Slot.CountSectorStep, Slot.CountSectorGoal);
                if (threshold > bounded || !Send(MilestoneLocationName(threshold)))
                    return;
                MilestonesReported = next;
            }
        }

        internal static string SectorName(int index)
        {
            return $"Sector {index + 1:000000}";
        }

        internal string SectorLocationName(int index)
        {
            return Slot.Version >= 7 ? (index + 1).ToString(CultureInfo.InvariantCulture) : SectorName(index);
        }

        internal string MilestoneLocationName(int count)
        {
            if (Slot.Version < 7)
                return $"Sectors Cleared: {count:000000}";
            int lastTwo = count % 100;
            string suffix = lastTwo >= 11 && lastTwo <= 13 ? "th" : (count % 10) switch
            {
                1 => "st",
                2 => "nd",
                3 => "rd",
                _ => "th"
            };
            return count.ToString(CultureInfo.InvariantCulture) + suffix;
        }

        internal void PollFlags(MoonWorld world)
        {
            try
            {
                var all = MoonLandmarks.All;
                if (all == null)
                    return;
                foreach (var flag in UnityEngine.Object.FindObjectsOfType<MoonLandmarkFlag>())
                {
                    if (flag == null || !flag.Raised)
                        continue;
                    int index = flag.Index;
                    if (index >= 0 && index < all.Length)
                        Send("Flag: " + all[index].name);
                }
                foreach (var site in UnityEngine.Object.FindObjectsOfType<MoonLunarSite>())
                {
                    if (site == null || !site.Raised)
                        continue;
                    int index = site.Index;
                    if (index >= 0 && index < all.Length)
                        Send("Site: " + all[index].name);
                }
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP landmark poll failed: " + e.Message);
            }
        }

        internal void PollAchievements()
        {
            try
            {
                var unlocked = MoonAchievements.unlocked;
                if (unlocked == null)
                    return;
                foreach (var id in unlocked)
                {
                    if (!string.IsNullOrEmpty(id) && AchSeen.Add(id))
                        Send("Achievement: " + id);
                }
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP achievement poll failed: " + e.Message);
            }
        }

        internal void PollPurchases(MoonWorld world, string player)
        {
            try
            {
                var state = world.PlayerUpgradeState(player);
                if (state == null)
                    return;
                foreach (var tool in state.tools)
                    SendOwnedPurchaseChecks("tool", tool.Key, tool.Value);
                foreach (var container in state.containers)
                    SendOwnedPurchaseChecks("container", container.Key, container.Value);
                foreach (var node in state.tree)
                    SendOwnedPurchaseChecks("tree", node.Key, node.Value);
            }
            catch (Exception e)
            {
                Log2.LogWarning("MOONAP purchase poll failed: " + e.Message);
            }
        }

        internal void SendOwnedPurchaseChecks(string kind, string id, int level)
        {
            for (int candidate = 1; candidate <= level; candidate++)
            {
                var key = $"{kind}:{id}:{candidate}";
                if (Slot.PurchaseLocations.TryGetValue(key, out var location))
                    Send(location);
            }
        }

        internal void SendPurchaseCheck(string kind, string id, int level)
        {
            if (!RefreshBridge())
                return;
            LoadSlot();
            var key = $"{kind}:{id}:{level}";
            if (Slot.PurchaseLocations.TryGetValue(key, out var location))
                Send(location);
        }

        internal int RuntimeVehicleIndex(int index)
        {
            if (Slot.Version >= 3)
                return index;
            if (index < 0 || index >= VehicleIndices.Length)
                throw new InvalidDataException("Unknown legacy vehicle index");
            return VehicleIndices[index];
        }

        internal static (int Vehicle, MoonVehicleUpgrades.Kind Kind) ParseVehicleUpgradeKey(string key)
        {
            var parts = key.Split(':');
            if (parts.Length != 2 || !int.TryParse(parts[0], out var vehicle)
                || Array.IndexOf(VehicleIndices, vehicle) < 0 || !int.TryParse(parts[1], out var kind)
                || !Enum.IsDefined(typeof(MoonVehicleUpgrades.Kind), kind))
                throw new InvalidDataException("Invalid vehicle upgrade key: " + key);
            return (vehicle, (MoonVehicleUpgrades.Kind)kind);
        }

        internal void LoadVehicleUpgradeLevels()
        {
            if (!File.Exists(ItemsPath))
                return;
            long length = new FileInfo(ItemsPath).Length;
            if (length < ItemOffset)
                throw new InvalidDataException("Vehicle receipt journal is shorter than its saved offset");
            if (length == VehicleItemsLength)
                return;
            var levels = new Dictionary<string, int>();
            var indices = new HashSet<int>();
            foreach (var line in File.ReadLines(ItemsPath))
            {
                if (string.IsNullOrWhiteSpace(line))
                    continue;
                using var doc = JsonDocument.Parse(line);
                var item = doc.RootElement.GetProperty("item").GetString();
                if (!Slot.ItemGrants.TryGetValue(item, out var grant) || grant.Count < 2
                    || grant[0] != "vehicle_upgrade")
                    continue;
                var key = grant[1];
                if (!Slot.VehicleUpgradeMaxLevels.TryGetValue(key, out var maximum))
                    throw new InvalidDataException("Vehicle upgrade grant lacks a tier limit: " + key);
                int index = doc.RootElement.GetProperty("index").GetInt32();
                if (index < 0)
                    throw new InvalidDataException("Invalid vehicle item index");
                if (indices.Add(index))
                    levels[key] = Math.Min(maximum, levels.TryGetValue(key, out var current) ? current + 1 : 1);
            }
            VehicleUpgradeLevels.Clear();
            foreach (var level in levels)
                VehicleUpgradeLevels[level.Key] = level.Value;
            VehicleItemsLength = length;
        }

        internal void PollVehicleUpgrades(MoonWorld world, string player)
        {
            if (Slot.VehicleUpgradeMaxLevels.Count == 0)
                return;
            try
            {
                LoadVehicleUpgradeLevels();
                var owned = world.ownedVehicles;
                if (owned == null)
                    return;
                foreach (var entry in owned)
                {
                    var vehicle = entry.Value;
                    if (vehicle == null || vehicle.owner != player)
                        continue;
                    foreach (var upgrade in Slot.VehicleUpgradeMaxLevels)
                    {
                        var key = ParseVehicleUpgradeKey(upgrade.Key);
                        if (vehicle.vehicle != key.Vehicle)
                            continue;
                        int current = MoonWorld.VehicleUpgradeLevel(vehicle, key.Kind);
                        SendOwnedPurchaseChecks("vehicle_upgrade", upgrade.Key, Math.Min(current, upgrade.Value));
                        if (!VehicleUpgradeLevels.TryGetValue(upgrade.Key, out var target))
                            continue;
                        string failureKey = vehicle.Storage + ":" + upgrade.Key;
                        while (current < target)
                        {
                            if (!MoonWorld.TryGetVehicleUpgradePrice(vehicle, key.Kind, out var price))
                                throw new InvalidOperationException("No price for pending vehicle upgrade " + upgrade.Key);
                            var wallet = world.wallets;
                            var before = wallet.get_Item(player);
                            bool ok;
                            string message;
                            try
                            {
                                wallet.set_Item(player, before + price);
                                ok = world.TryUpgradeVehicle(player, vehicle.Storage, key.Kind, current, out message);
                            }
                            finally
                            {
                                wallet.set_Item(player, before);
                                if (wallet.get_Item(player) != before)
                                    throw new InvalidOperationException("Vehicle upgrade wallet restoration failed");
                            }
                            int after = world.VehicleUpgradeLevel(vehicle.Storage, key.Kind);
                            if (!ok || after != current + 1)
                            {
                                if (!VehicleUpgradeFailures.TryGetValue(failureKey, out var last) || last != message)
                                    Log2.LogWarning($"MOONAP vehicle upgrade pending {upgrade.Key} on {vehicle.Storage}: {message}; before={current} after={after}");
                                VehicleUpgradeFailures[failureKey] = message;
                                break;
                            }
                            VehicleUpgradeFailures.Remove(failureKey);
                            Log2.LogInfo($"MOONAP vehicle upgrade {upgrade.Key} on {vehicle.Storage}: {current} -> {after}; wallet unchanged");
                            current = after;
                        }
                    }
                }
            }
            catch (Exception e)
            {
                Log2.LogError("MOONAP vehicle upgrade poll failed: " + e.Message);
            }
        }

        internal void OnVehicle(int vehicle)
        {
            if (!RefreshBridge())
                return;
            LoadSlot();
            if (Slot.IndependentShop)
                return;
            if (Slot.Version < 3)
            {
                vehicle = Array.IndexOf(VehicleIndices, vehicle);
                if (vehicle < 0)
                    return;
            }
            if (Slot.PurchaseLocations.TryGetValue($"vehicle:{vehicle}:1", out var location))
                Send(location);
        }
    }

    internal sealed class SlotData
    {
        public int Version = 1;
        public int GoalSectors = 500;
        public int MoneyMultiplier = 1;
        public string SectorCheckMode = "physical";
        public int SectorStep = 1;
        public int CountSectorGoal = 500;
        public int PhysicalSectorGoal = 500;
        public int CountSectorStep = 1;
        public int PhysicalSectorStep = 1;
        public bool LimitSectorChecks;
        public bool CountSectorChecks => SectorCheckMode == "count" || SectorCheckMode == "both";
        public bool PhysicalSectorChecks => SectorCheckMode == "physical" || SectorCheckMode == "both";
        public bool IndependentShop;
        public bool ShuffleTools = true;
        public readonly Dictionary<string, List<string>> ItemGrants = new();
        public readonly Dictionary<string, string> PurchaseLocations = new();
        public readonly Dictionary<string, int> MoneyItems = new();
        public readonly Dictionary<string, int> VehicleUpgradeMaxLevels = new();

        public static SlotData Parse(string text)
        {
            var data = new SlotData();
            using var doc = JsonDocument.Parse(text);
            var root = doc.RootElement;

            if (root.TryGetProperty("slot_data_version", out var version))
                data.Version = version.GetInt32();
            if (root.TryGetProperty("independent_shop", out var independentShop))
                data.IndependentShop = independentShop.GetBoolean();
            if (data.Version >= 5 && root.TryGetProperty("shuffle_tools", out var shuffleTools))
                data.ShuffleTools = shuffleTools.GetBoolean();
            if (root.TryGetProperty("vehicle_upgrades", out var vehicleUpgrades))
                foreach (var prop in vehicleUpgrades.EnumerateObject())
                {
                    MoonApPlugin.ParseVehicleUpgradeKey(prop.Name);
                    int maximum = prop.Value.GetInt32();
                    if (maximum < 1 || maximum > 3)
                        throw new InvalidDataException("Invalid vehicle upgrade tier limit");
                    data.VehicleUpgradeMaxLevels[prop.Name] = maximum;
                }
            if (root.TryGetProperty("sector_check_mode", out var mode))
            {
                data.SectorCheckMode = mode.GetString();
                if (data.SectorCheckMode != "count" && data.SectorCheckMode != "physical"
                    && (data.Version < 7 || (data.SectorCheckMode != "both" && data.SectorCheckMode != "neither")))
                    throw new InvalidDataException("Unknown sector check mode");
                data.LimitSectorChecks = true;
            }
            if (root.TryGetProperty("sector_checks", out var sectorChecks) && sectorChecks.GetString() == "sample")
            {
                data.SectorStep = root.GetProperty("sector_sample").GetInt32();
                if (data.SectorStep < 1 || data.SectorStep > 1000)
                    throw new InvalidDataException("Invalid sector sample step");
            }
            if (root.TryGetProperty("goal_sectors", out var goal))
                data.GoalSectors = goal.GetInt32();
            if (data.GoalSectors < 1 || data.GoalSectors > 163842)
                throw new InvalidDataException("Invalid sector goal");
            data.CountSectorGoal = data.GoalSectors;
            data.PhysicalSectorGoal = data.GoalSectors;
            data.CountSectorStep = data.SectorStep;
            data.PhysicalSectorStep = data.SectorStep;
            if (data.Version >= 7)
            {
                data.CountSectorGoal = root.GetProperty("count_sector_goal").GetInt32();
                data.PhysicalSectorGoal = root.GetProperty("physical_sector_goal").GetInt32();
                data.CountSectorStep = root.GetProperty("count_sector_sample").GetInt32();
                data.PhysicalSectorStep = root.GetProperty("physical_sector_sample").GetInt32();
                if (data.CountSectorGoal < 1 || data.CountSectorGoal > 163830
                    || data.PhysicalSectorGoal < 1 || data.PhysicalSectorGoal > 163842
                    || data.CountSectorStep < 1 || data.CountSectorStep > 1000
                    || data.PhysicalSectorStep < 1 || data.PhysicalSectorStep > 1000)
                    throw new InvalidDataException("Invalid sector track settings");
            }
            if (root.TryGetProperty("money_multiplier", out var multiplier))
                data.MoneyMultiplier = Math.Max(1, multiplier.GetInt32());

            if (root.TryGetProperty("item_grants", out var grants) && grants.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in grants.EnumerateObject())
                {
                    var list = new List<string>();
                    foreach (var v in prop.Value.EnumerateArray())
                        list.Add(v.ValueKind == JsonValueKind.String ? v.GetString() : v.GetRawText());
                    data.ItemGrants[prop.Name] = list;
                }
            }

            if (root.TryGetProperty("purchase_locations", out var purchases) && purchases.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in purchases.EnumerateObject())
                    data.PurchaseLocations[prop.Name] = prop.Value.GetString();
            }

            if (root.TryGetProperty("money_items", out var money) && money.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in money.EnumerateObject())
                    data.MoneyItems[prop.Name] = prop.Value.GetInt32();
            }

            return data;
        }
    }

    [HarmonyPatch(typeof(MoonWorld), nameof(MoonWorld.Update))]
    public static class MoonApUpdatePatch
    {
        [HarmonyPostfix]
        public static void Postfix(MoonWorld __instance)
        {
            try { MoonApPlugin.Instance?.Tick(__instance); }
            catch (Exception e) { MoonApPlugin.Log2?.LogError("MOONAP tick error: " + e); }
        }
    }

    [HarmonyPatch(typeof(MoonWorld), "TryBuyVehicle")]
    public static class MoonApVehiclePatch
    {
        [HarmonyPostfix]
        public static void Postfix(bool __result, int vehicle)
        {
            if (__result)
                MoonApPlugin.Instance?.OnVehicle(vehicle);
        }
    }
}
