using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Text.Json;

if (args.Length != 2)
    throw new ArgumentException("Provide the built plugin DLL path and game directory.");

var game = Path.GetFullPath(args[1]);
AssemblyLoadContext.Default.Resolving += (_, name) =>
{
    foreach (var folder in new[] { "core", "interop" })
    {
        var path = Path.Combine(game, "BepInEx", folder, name.Name + ".dll");
        if (File.Exists(path))
            return AssemblyLoadContext.Default.LoadFromAssemblyPath(path);
    }
    return null;
};
var assembly = AssemblyLoadContext.Default.LoadFromAssemblyPath(Path.GetFullPath(args[0]));
var pluginType = assembly.GetType("MoonSweepers.AP.MoonApPlugin", true);
var slotType = assembly.GetType("MoonSweepers.AP.SlotData", true);
const BindingFlags fields = BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public;
var plugin = RuntimeHelpers.GetUninitializedObject(pluginType);
var logType = Assembly.Load("BepInEx.Core").GetType("BepInEx.Logging.ManualLogSource", true);
pluginType.GetField("Log2", BindingFlags.Static | BindingFlags.NonPublic)
    .SetValue(null, Activator.CreateInstance(logType, "Sector bridge tests"));
var directory = Path.Combine(Path.GetTempPath(), "moon-sector-tests-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    void Set(string name, object value) => pluginType.GetField(name, fields).SetValue(plugin, value);
    object Parse(string json) => slotType.GetMethod("Parse").Invoke(null, new object[] { json });
    object Invoke(string name, object value) =>
        pluginType.GetMethod(name, fields).Invoke(plugin, new[] { value });
    void Assert(bool condition, string message)
    {
        if (!condition) throw new Exception(message);
    }
    string[] Checks() => File.Exists(Path.Combine(directory, "checks.jsonl"))
        ? File.ReadAllLines(Path.Combine(directory, "checks.jsonl"))
            .Select(line => JsonDocument.Parse(line).RootElement.GetProperty("location").GetString()).ToArray()
        : Array.Empty<string>();

    Set("Sent", new HashSet<string>());
    Set("BridgeDir", directory);
    Set("Slot", Parse("""{"goal_sectors":690,"sector_checks":"sample","sector_sample":3,"sector_check_mode":"count"}"""));
    Invoke("PollSectorMilestones", 0);
    Invoke("PollSectorMilestones", 2);
    Assert(Checks().Length == 0, "No check before the first sampled threshold.");
    Invoke("PollSectorMilestones", 10);
    Assert(Checks().SequenceEqual(new[] { "Sectors Cleared: 000003", "Sectors Cleared: 000006", "Sectors Cleared: 000009" }),
        "Cleared count must catch up sampled milestones in order.");
    Invoke("PollSectorMilestones", 690);
    Invoke("PollSectorMilestones", 1000);
    Set("MilestonesReported", 0);
    Invoke("PollSectorMilestones", 690);
    Invoke("PollSectorMilestones", 3);
    Assert(Checks().Length == 230 && Checks().Distinct().Count() == 230, "Cap, reload and rollback must not duplicate checks.");

    Set("Sent", new HashSet<string>());
    Set("MilestonesReported", 0);
    Set("Slot", Parse("""{"goal_sectors":7,"sector_checks":"sample","sector_sample":3,"sector_check_mode":"count"}"""));
    Set("BridgeDir", Path.Combine(directory, "missing"));
    Invoke("PollSectorMilestones", 3);
    Assert((int)pluginType.GetField("MilestonesReported", fields).GetValue(plugin) == 0,
        "Failed writes must remain pending.");
    Set("BridgeDir", directory);
    var before = Checks().Length;
    Invoke("PollSectorMilestones", 6);
    Assert(Checks().Length == before + 2, "A failed write must be retried.");
    Invoke("PollSectorMilestones", 7);
    Assert(Checks()[^1] == "Sectors Cleared: 000007", "A remainder must award the final goal check.");

    Set("Slot", Parse("""{"goal_sectors":690,"sector_checks":"sample","sector_sample":3}"""));
    Assert((bool)Invoke("ShouldSendSector", 100000), "Legacy slots must retain full-map physical IDs.");
    Set("Slot", Parse("""{"goal_sectors":690,"sector_checks":"sample","sector_sample":3,"sector_check_mode":"physical"}"""));
    Assert((bool)Invoke("ShouldSendSector", 687) && !(bool)Invoke("ShouldSendSector", 688)
        && !(bool)Invoke("ShouldSendSector", 690), "New physical slots must respect sampling and the goal cap.");
    Set("Sent", new HashSet<string>());
    Set("MilestonesReported", 0);
    Set("Slot", Parse("""{"slot_data_version":7,"goal_sectors":100,"sector_check_mode":"both","count_sector_goal":7,"count_sector_sample":3,"physical_sector_goal":10,"physical_sector_sample":4}"""));
    var beforeBoth = Checks().Length;
    Invoke("PollSectorMilestones", 10);
    Assert(Checks().Skip(beforeBoth).SequenceEqual(new[] { "3rd", "6th", "7th" }),
        "Count checks must use actual thresholds, including the final partial interval.");
    Assert((bool)Invoke("ShouldSendSector", 0) && (bool)Invoke("ShouldSendSector", 4)
        && (bool)Invoke("ShouldSendSector", 8) && !(bool)Invoke("ShouldSendSector", 9)
        && !(bool)Invoke("ShouldSendSector", 12), "Physical checks must use their own goal and sample.");
    Assert((string)Invoke("SectorLocationName", 0) == "1"
        && (string)Invoke("SectorLocationName", 420) == "421", "Physical names must be decimal and one-based.");
    foreach (var (number, expected) in new[] {
        (1, "1st"), (2, "2nd"), (3, "3rd"), (11, "11th"), (12, "12th"), (13, "13th"),
        (21, "21st"), (69, "69th"), (111, "111th"), (112, "112th"), (113, "113th"),
        (121, "121st"), (420, "420th")
    })
        Assert((string)Invoke("MilestoneLocationName", number) == expected, $"Wrong ordinal for {number}.");
    foreach (var (mode, countEnabled, physicalEnabled) in new[] {
        ("count", true, false), ("physical", false, true), ("both", true, true), ("neither", false, false)
    })
    {
        var parsed = Parse($$"""{"slot_data_version":7,"sector_check_mode":"{{mode}}","count_sector_goal":7,"count_sector_sample":3,"physical_sector_goal":10,"physical_sector_sample":4}""");
        Assert((bool)slotType.GetProperty("CountSectorChecks").GetValue(parsed) == countEnabled
            && (bool)slotType.GetProperty("PhysicalSectorChecks").GetValue(parsed) == physicalEnabled,
            $"Incorrect sector tracks for {mode}.");
    }
    Set("Slot", Parse("""{"slot_data_version":2}"""));
    Assert((int)Invoke("RuntimeVehicleIndex", 2) == 4 && (int)Invoke("RuntimeVehicleIndex", 3) == 20
        && (int)Invoke("RuntimeVehicleIndex", 4) == 21, "Legacy vehicle grants must resolve to the visible models.");
    Set("Slot", Parse("""{"slot_data_version":3,"vehicle_upgrades":{"0:0":3,"1:0":3},"item_grants":{"Push":["vehicle_upgrade","0:0"],"Ride":["vehicle_upgrade","1:0"],"Tether":["tree","logi.tether"]}}"""));
    Assert((int)Invoke("RuntimeVehicleIndex", 4) == 4, "New vehicle grants already use runtime indexes.");
    var vehicleLevels = new Dictionary<string, int>();
    Set("VehicleUpgradeLevels", vehicleLevels);
    Set("VehicleItemsLength", -1L);
    var journal = Path.Combine(directory, "items.jsonl");
    File.WriteAllLines(journal, new[] {
        """{"index":0,"item":"Push"}""", """{"index":1,"item":"Ride"}""",
        """{"index":2,"item":"Push"}""", """{"index":2,"item":"Push"}""",
        """{"index":3,"item":"Tether"}""", """{"index":4,"item":"Push"}""",
        """{"index":5,"item":"Push"}"""
    });
    var loadVehicleLevels = pluginType.GetMethod("LoadVehicleUpgradeLevels", fields);
    loadVehicleLevels.Invoke(plugin, null);
    Assert(vehicleLevels.Count == 2 && vehicleLevels["0:0"] == 3 && vehicleLevels["1:0"] == 1,
        "Pending receipts must be model-specific, tier-capped and deduplicated, without treating Tether as a vehicle upgrade.");
    File.AppendAllText(journal, """{"index":6,"item":"Ride"}""" + "\n");
    loadVehicleLevels.Invoke(plugin, null);
    Assert(vehicleLevels["1:0"] == 2, "New receipts must update the pending model.");
    vehicleLevels.Clear();
    Set("VehicleItemsLength", -1L);
    loadVehicleLevels.Invoke(plugin, null);
    Assert(vehicleLevels["0:0"] == 3 && vehicleLevels["1:0"] == 2,
        "Pending upgrades must survive a restart using the persisted queue, even with no vehicle owned.");
    Set("ItemOffset", new FileInfo(journal).Length + 1);
    try { loadVehicleLevels.Invoke(plugin, null); throw new Exception("Truncated journal was accepted."); }
    catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { }
    Assert(vehicleLevels["1:0"] == 2, "A damaged journal must not silently clear pending upgrades.");
    Set("ItemOffset", 0L);
    Set("Slot", Parse("""{"slot_data_version":4,"independent_shop":true,"purchase_locations":{"tree:clean.width:1":"Width 1","tree:clean.width:2":"Width 2","container:wide_broom:1":"Container 1"},"item_grants":{"Width":["tree","clean.width"],"Container":["tree","container.wide_broom"],"Tool":["tool","wide_broom"]},"money_items":{"Cash":50}}"""));
    var receipts = new Dictionary<string, int>();
    var ends = new Dictionary<int, long>();
    Set("ReceiptLevels", receipts);
    Set("ReceiptFirstEnds", ends);
    Set("ReceiptJournalLength", -1L);
    Set("Sent", new HashSet<string>());
    File.WriteAllText(journal,
        """{"index":0,"item":"Width"}""" + "\n"
        + """{"index":0,"item":"Width"}""" + "\n"
        + """{"index":1,"item":"Container"}""" + "\r\n"
        + """{"index":2,"item":"Cash"}""" + "\n"
        + """{"index":3,"item":"Tool"}""");
    var loadReceipts = pluginType.GetMethod("LoadReceiptLevels", fields);
    loadReceipts.Invoke(plugin, null);
    Assert(receipts.Count == 2 && receipts["tree:clean.width"] == 1
        && receipts["tree:container.wide_broom"] == 1 && ends.Count == 3,
        "Receipts must deduplicate by index, retain locked grants, exclude cash and ignore incomplete tails.");
    var shopLevel = pluginType.GetMethod("ShopLevel", fields);
    Assert((int)shopLevel.Invoke(plugin, new object[] { "tree", "clean.width" }) == 0,
        "Received effects must not complete their shop locations.");
    Set("Sent", new HashSet<string> { "Width 1", "Container 1" });
    Assert((int)shopLevel.Invoke(plugin, new object[] { "tree", "clean.width" }) == 1
        && (int)shopLevel.Invoke(plugin, new object[] { "tree", "container.wide_broom" }) == 1,
        "Shop tiers must follow checks, including tree/container aliases.");
    Assert(receipts["tree:clean.width"] == 1, "Purchasing a location must not add received effects.");
    File.AppendAllText(journal, "\n");
    loadReceipts.Invoke(plugin, null);
    Assert(receipts["tool:wide_broom"] == 1, "An incomplete receipt must apply after its newline arrives.");
    receipts.Clear();
    Set("ReceiptJournalLength", -1L);
    loadReceipts.Invoke(plugin, null);
    Assert(receipts.Count == 3 && receipts["tree:clean.width"] == 1,
        "Ordinary pending grants must reconstruct independently of consumed cash offsets after restart.");
    File.AppendAllText(journal, """{"index":3,"item":"Width"}""" + "\n");
    try { loadReceipts.Invoke(plugin, null); throw new Exception("Conflicting receipt was accepted."); }
    catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { }
    Assert(receipts.Count == 3 && receipts["tree:clean.width"] == 1,
        "A corrupt journal must not replace the last valid receipt state.");
    var mirrorFailure = Path.Combine(directory, "mirror-failure");
    Directory.CreateDirectory(Path.Combine(mirrorFailure, "checked.txt"));
    Set("BridgeDir", mirrorFailure);
    Set("Sent", new HashSet<string>());
    Assert((bool)Invoke("Send", "Width 1"),
        "A committed client-visible check must not be refunded when its checked.txt mirror fails.");
    var restoredChecks = new HashSet<string>();
    Set("Sent", restoredChecks);
    pluginType.GetMethod("LoadChecked", fields).Invoke(plugin, null);
    Assert(restoredChecks.SetEquals(new[] { "Width 1" })
        && (int)shopLevel.Invoke(plugin, new object[] { "tree", "clean.width" }) == 1,
        "Shop purchases must recover from the authoritative check journal after a mirror failure.");
    var hasShopEntry = pluginType.GetMethod("HasShopEntry", fields);
    Set("Slot", Parse("""{"slot_data_version":5,"independent_shop":true,"shuffle_tools":false,"purchase_locations":{"tool:hand_brush:1":"Hand Brush","container:hand_brush:1":"Hand Container","tree:clean.width:1":"Width 1"}}"""));
    Assert(!(bool)hasShopEntry.Invoke(plugin, new object[] { "tool", "hand_brush" })
        && (bool)hasShopEntry.Invoke(plugin, new object[] { "container", "hand_brush" })
        && (bool)hasShopEntry.Invoke(plugin, new object[] { "tree", "clean.width" }),
        "Unshuffled tools must bypass AP price, level and purchase interception without disabling shuffled upgrades.");
    foreach (var json in new[] {
        """{"slot_data_version":4,"independent_shop":true,"purchase_locations":{"tool:hand_brush:1":"Hand Brush"}}""",
        """{"slot_data_version":5,"independent_shop":true,"shuffle_tools":true,"purchase_locations":{"tool:hand_brush:1":"Hand Brush"}}"""
    })
    {
        Set("Slot", Parse(json));
        Assert((bool)hasShopEntry.Invoke(plugin, new object[] { "tool", "hand_brush" }),
            "Old slots and explicitly shuffled tools must retain independent AP tool purchases.");
    }
    foreach (var json in new[] {
        """{"sector_check_mode":"unknown"}""",
        """{"sector_checks":"sample","sector_sample":0}""",
        """{"goal_sectors":0}""",
        """{"vehicle_upgrades":{"2:0":3}}""",
        """{"vehicle_upgrades":{"0:7":1}}"""
    })
    {
        try { Parse(json); throw new Exception("Invalid sector configuration was accepted."); }
        catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { }
    }
    Console.WriteLine("Bridge tests passed: milestones, legacy compatibility, pending receipt restoration, independent shop tiers and partial/corrupt journals.");
}
finally
{
    Directory.Delete(directory, recursive: true);
}
