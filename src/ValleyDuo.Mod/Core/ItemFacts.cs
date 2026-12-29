using System;
using System.Collections.Generic;
using System.Linq;
using StardewValley;
using StardewValley.Extensions;
using StardewValley.GameData.Crops;
using StardewValley.GameData.Machines;
using StardewValley.Internal;
using StardewValley.ItemTypeDefinitions;
using StardewValley.Locations;
using StardewValley.TokenizableStrings;
using SObject = StardewValley.Object;

namespace ValleyDuo;

/// <summary>What the game's own data says about an item, so it works offline and covers items from other mods.</summary>
public static class ItemFacts
{
    public sealed class Entry
    {
        public string Id, Name; public ParsedItemData Data; Item icon; bool made;
        public Item Icon { get { if (!made) { made = true; try { icon = ItemRegistry.Create(Id, allowNull: true); } catch (Exception) { } } return icon; } }
    }

    public static readonly (string name, Func<ParsedItemData, bool> has)[] Groups =
    {
        ("All items", _ => true),
        ("Crops & fruit", d => d.Category is -75 or -79 or -80),
        ("Seeds", d => d.Category == -74),
        ("Foraging", d => d.Category is -81 or -23 or -17),
        ("Fish", d => d.Category == -4),
        ("Animal products", d => d.Category is -5 or -6 or -14 or -18),
        ("Artisan goods", d => d.Category is -26 or -27),
        ("Cooking", d => d.Category is -7 or -25),
        ("Minerals", d => d.Category is -2 or -12),
        ("Materials", d => d.Category is -8 or -15 or -16 or -19 or -20 or -21 or -22 or -28),
        ("Machines & more", d => !d.HasTypeObject() || d.Category is -9 or -24),
        ("Never shipped", NotShipped),
        ("Never caught", NotCaught),
        ("Not in the museum", d => d.HasTypeObject() && LibraryMuseum.IsItemSuitableForDonation(d.QualifiedItemId)),
        ("Never cooked", NotCooked),
    };

    public static bool Ships(ParsedItemData d) => d.HasTypeObject() && d.Category is not (-7 or -2) && SObject.isPotentialBasicShipped(d.ItemId, d.Category, d.ObjectType);
    public static bool Catches(ParsedItemData d) => d.HasTypeObject() && d.ObjectType == "Fish" && d.RawData is not StardewValley.GameData.Objects.ObjectData { ExcludeFromFishingCollection: true };
    public static bool NotShipped(ParsedItemData d) => Ships(d) && !Game1.player.basicShipped.ContainsKey(d.ItemId);
    public static bool NotCaught(ParsedItemData d) => Catches(d) && !Game1.player.fishCaught.ContainsKey(d.QualifiedItemId);
    public static bool NotCooked(ParsedItemData d) => d.HasTypeObject() && Dishes.Contains(d.ItemId) && !Game1.player.recipesCooked.ContainsKey(d.ItemId);

    static HashSet<string> dishes;
    public static HashSet<string> Dishes => dishes ??= CraftingRecipe.cookingRecipes.Values.Select(v => ArgUtility.SplitBySpaceAndGet(ArgUtility.Get(v.Split('/'), 2), 0)).Where(i => i != null).ToHashSet();

    static List<Entry> all;

    public static void Forget() { all = null; dishes = null; shops = null; recipes = null; makers.Clear(); }

    /// <summary>Every object and craftable worth looking up, by name. Leaves out weeds, stones and quest props.</summary>
    public static List<Entry> All
    {
        get
        {
            if (all != null) return all;
            var list = new List<Entry>();
            var names = new HashSet<string>();
            foreach (string type in new[] { "(O)", "(BC)" })
                foreach (var d in ItemRegistry.GetTypeDefinition(type).GetAllData())
                {
                    string name = d.DisplayName;
                    if (d.IsErrorItem || string.IsNullOrWhiteSpace(name) || name.StartsWith("??") || name.Contains("Error")) continue;
                    if (d.HasTypeObject() && (d.Category is -999 or -29 || d.ObjectType is "Litter" or "Quest" or "asdf" or "interactive")) continue;
                    if (d.Category == 0 && d.HasTypeObject() && string.IsNullOrWhiteSpace(d.Description)) continue;
                    if (names.Add(type + name)) list.Add(new Entry { Id = d.QualifiedItemId, Name = name, Data = d });
                }
            return all = list.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
        }
    }

    // ---------- growing ----------

    public static string Season(Season s) => Utility.getSeasonNameFromNumber((int)s);
    static string Seasons(IEnumerable<Season> s) { var l = s.Distinct().OrderBy(x => x).ToList(); return l.Count is 0 or 4 ? "Any season" : string.Join(", ", l.Select(Season)); }

    /// <summary>The seed and crop behind an item, whichever of the two it is.</summary>
    public static (string seed, CropData crop) Crop(ParsedItemData d)
    {
        if (!d.HasTypeObject()) return default;
        if (Game1.cropData.TryGetValue(d.ItemId, out var own)) return (d.ItemId, own);
        foreach (var (seed, crop) in Game1.cropData)
            if (crop.HarvestItemId != null && ItemRegistry.QualifyItemId(crop.HarvestItemId) == d.QualifiedItemId) return (seed, crop);
        return default;
    }

    public static int Days(CropData crop) => crop.DaysInPhase?.Sum() ?? 0;

    /// <summary>The last day this month it can go in the ground and still be ready, counting on into next month if it keeps growing then.</summary>
    public static int LastDay(CropData crop)
    {
        var next = (Season)((Game1.seasonIndex + 1) % 4);
        return crop.Seasons.Contains(next) ? 28 : 28 - Days(crop);
    }

    public static IEnumerable<string> Growing(CropData crop)
    {
        int days = Days(crop);
        yield return $"{Seasons(crop.Seasons)}. Ready in {days} days{(crop.RegrowDays > 0 ? $", then every {(crop.RegrowDays == 1 ? "day" : crop.RegrowDays + " days")}" : "")}.";
        if (!crop.Seasons.Contains(Game1.season)) yield break;
        int last = LastDay(crop);
        yield return last < Game1.dayOfMonth ? "Too late to plant outside this season." : last == 28 ? "There's still time to plant it." : $"Plant it by day {last} of {Season(Game1.season)}.";
    }

    public static string Tree(ParsedItemData d)
    {
        if (!d.HasTypeObject()) return null;
        foreach (var (sapling, tree) in Game1.fruitTreeData)
            if (sapling == d.ItemId || tree.Fruit?.Any(f => f.ItemId != null && ItemRegistry.QualifyItemId(f.ItemId) == d.QualifiedItemId) == true)
                return $"Grows on a tree: 28 days, then one fruit a day in {string.Join(" and ", tree.Seasons.Select(Season))}.";
        return null;
    }

    // ---------- finding ----------

    static string LocationName(string key, StardewValley.GameData.Locations.LocationData data)
    {
        string name = null;
        try { name = TokenParser.ParseText(data.DisplayName); } catch (Exception) { }
        if (!string.IsNullOrWhiteSpace(name)) return name;
        return Game1.getLocationFromName(key) is GameLocation loc ? PeoplePage.Place(loc) : null;
    }

    static readonly HashSet<string> NotPlaces = new() { "Default", "fishingGame", "Temp", "BeachNightMarket", "Backwoods" };

    static bool Is(StardewValley.GameData.ISpawnItemData s, string id) => s.ItemId != null && ItemRegistry.QualifyItemId(s.ItemId) == id || s.RandomItemId?.Any(r => ItemRegistry.QualifyItemId(r) == id) == true;

    public static IEnumerable<string> Found(ParsedItemData d)
    {
        var places = DataLoader.Locations(Game1.content);
        if (d.HasTypeObject() && DataLoader.Fish(Game1.content).TryGetValue(d.ItemId, out string raw) && raw.Split('/') is var f)
        {
            if (ArgUtility.Get(f, 1) == "trap") yield return ArgUtility.Get(f, 4) == "ocean" ? "Crab pots by the sea." : "Crab pots in fresh water.";
            else
            {
                var where = places.Where(p => !NotPlaces.Contains(p.Key) && p.Value.Fish?.Any(s => Is(s, d.QualifiedItemId)) == true).Select(p => LocationName(p.Key, p.Value)).Where(n => n != null).Distinct().ToList();
                if (where.Count > 0) yield return "Caught at " + Join(where, 5) + ".";
                var seasons = ArgUtility.SplitBySpace(ArgUtility.Get(f, 6) ?? "").Select(s => Utility.TryParseEnum(s, out Season v) ? (Season?)v : null).Where(s => s != null).Select(s => s.Value).ToList();
                yield return $"{(seasons.Count > 0 ? Seasons(seasons) + ". " : "")}{FishData.Hours(f)}.";
            }
        }
        var forage = places.Where(p => !NotPlaces.Contains(p.Key)).SelectMany(p => (p.Value.Forage ?? new()).Where(s => Is(s, d.QualifiedItemId)).Select(s => (name: LocationName(p.Key, p.Value), s.Season))).Where(x => x.name != null).ToList();
        if (forage.Count > 0)
        {
            var seasons = forage.Where(x => x.Season.HasValue).Select(x => x.Season.Value).ToList();
            yield return $"Lies around in {Join(forage.Select(x => x.name).Distinct().ToList(), 4)}{(seasons.Count > 0 && forage.All(x => x.Season.HasValue) ? " in " + Seasons(seasons).ToLower() : "")}.";
        }
        var monsters = new List<string>();
        foreach (string data in DataLoader.Monsters(Game1.content).Values)
        {
            var m = data.Split('/');
            var drops = ArgUtility.SplitBySpace(ArgUtility.Get(m, 6) ?? "");
            for (int i = 0; i < drops.Length; i += 2)
                if (drops[i] == d.ItemId && d.HasTypeObject()) { monsters.Add(ArgUtility.Get(m, 14) ?? ""); break; }
        }
        monsters = monsters.Where(m => m.Length > 0).Distinct().ToList();
        if (monsters.Count > 0) yield return "Dropped by " + Join(monsters, 5) + ".";
        if (Sellers(d.QualifiedItemId) is { Count: > 0 } sold) yield return "Sold by " + Join(sold, 5) + ".";
    }

    static string Join(List<string> names, int most) => string.Join(", ", names.Take(most)) + (names.Count > most ? " and more" : "");

    static Dictionary<string, List<string>> shops;

    static List<string> Sellers(string id)
    {
        if (shops == null)
        {
            shops = new();
            foreach (var (key, shop) in DataLoader.Shops(Game1.content))
            {
                if (key.StartsWith("Festival_") || key.StartsWith("DesertFestival")) continue;
                string name = key switch { "Traveler" => "the traveling cart", "DesertTrade" => "the desert trader", "IslandTrade" => "the island trader", "Joja" => "JojaMart", "Hospital" => "Harvey", "HatMouse" => "the hat mouse", "Casino" => "the casino", "ShadowShop" => "the sewers", "VolcanoShop" => "the volcano shop", "QiGemShop" => "Mr. Qi", "Bookseller" => "the bookseller", _ => null };
                name ??= shop.Owners?.Select(o => o.Name == null ? null : Game1.getCharacterFromName(o.Name)?.displayName).FirstOrDefault(n => n != null);
                if (name == null) continue;
                foreach (var item in shop.Items ?? new())
                    foreach (string sold in item.RandomItemId is { Count: > 0 } many ? many : new List<string> { item.ItemId })
                    {
                        if (string.IsNullOrWhiteSpace(sold) || sold.Contains(' ') || item.IsRecipe) continue;
                        string q = ItemRegistry.QualifyItemId(sold);
                        if (q == null) continue;
                        if (!shops.TryGetValue(q, out var list)) shops[q] = list = new();
                        if (!list.Contains(name)) list.Add(name);
                    }
            }
        }
        return shops.TryGetValue(id, out var found) ? found : null;
    }

    // ---------- making ----------

    static List<(CraftingRecipe recipe, string makes)> recipes;

    static List<(CraftingRecipe recipe, string makes)> Recipes()
    {
        if (recipes != null) return recipes;
        recipes = new();
        foreach (var (names, cooking) in new[] { (CraftingRecipe.craftingRecipes.Keys, false), (CraftingRecipe.cookingRecipes.Keys, true) })
            foreach (string name in names)
                try { var r = new CraftingRecipe(name, cooking); recipes.Add((r, r.GetItemData(useFirst: true)?.QualifiedItemId)); } catch (Exception) { }
        return recipes;
    }

    public static bool Knows(CraftingRecipe r) => (r.isCookingRecipe ? Game1.player.cookingRecipes : Game1.player.craftingRecipes).ContainsKey(r.name);

    public static CraftingRecipe RecipeFor(string id) => Recipes().FirstOrDefault(r => r.makes == id).recipe;

    /// <summary>Recipes you know that take this item.</summary>
    public static List<(CraftingRecipe recipe, string makes)> UsedIn(Item item) =>
        Recipes().Where(r => r.makes != null && Knows(r.recipe) && r.recipe.recipeList.Keys.Any(k => CraftingRecipe.ItemMatchesForCrafting(item, k))).ToList();

    /// <summary>"Furnace, from Copper Ore" for things only a machine makes.</summary>
    public static List<string> MadeIn(string id)
    {
        var list = new List<string>();
        foreach (var (key, data) in DataLoader.Machines(Game1.content))
        {
            if (data.OutputRules == null) continue;
            var from = new List<string>();
            foreach (var rule in data.OutputRules)
            {
                if (rule.OutputItem?.Any(o => o.ItemId != null && !o.ItemId.Contains(' ') && ItemRegistry.QualifyItemId(o.ItemId) == id) != true) continue;
                foreach (var t in rule.Triggers ?? new())
                    if (t.RequiredItemId != null && ItemRegistry.GetData(t.RequiredItemId) is { } need) from.Add((t.RequiredCount > 1 ? t.RequiredCount + " " : "") + need.DisplayName);
                    else from.Add("");
            }
            if (from.Count == 0 || ItemRegistry.GetData(key) is not { } machine) continue;
            from = from.Where(f => f.Length > 0).Distinct().ToList();
            list.Add(machine.DisplayName + (from.Count > 0 ? ", from " + Join(from, 3) : "") + ".");
            if (list.Count == 4) break;
        }
        return list;
    }

    public sealed class Product { public Item Machine, Makes; public string Time; }

    static readonly Dictionary<string, List<Product>> makers = new();

    /// <summary>What the machines you can build would turn this into, asked of the machines' own rules without using anything up.</summary>
    public static List<Product> Products(Item item, FarmData farm)
    {
        if (item is not SObject) return new();
        string key = item.QualifiedItemId;
        if (makers.TryGetValue(key, out var list)) return list;
        makers[key] = list = new();
        foreach (var (id, data) in DataLoader.Machines(Game1.content))
        {
            try
            {
                if (data.OutputRules == null || ItemRegistry.Create(id, allowNull: true) is not SObject machine) continue;
                if (!Game1.player.craftingRecipes.ContainsKey(machine.Name) && !farm.Machines.Any(m => m.Id == id)) continue;
                var one = item.getOne();
                one.Stack = 999;
                var loc = Game1.getFarm();
                machine.Location = loc;
                if (!MachineDataUtility.TryGetMachineOutputRule(machine, data, MachineOutputTrigger.ItemPlacedInMachine, one, Game1.player, loc, out var rule, out _, out _, out _)) continue;
                var output = MachineDataUtility.GetOutputData(machine, data, rule, one, Game1.player, loc);
                if (output == null || MachineDataUtility.GetOutputItem(machine, output, one, Game1.player, probe: true, out int? minutes) is not Item made || made.QualifiedItemId == key && made.Quality == item.Quality) continue;
                int m = minutes ?? rule.MinutesUntilReady;
                string time = minutes == null && rule.DaysUntilReady > 0 ? DaysText(rule.DaysUntilReady) : m <= 0 ? "" : m >= 1440 ? DaysText((int)Math.Ceiling(m / 1600f)) : m >= 60 ? $"{m / 60f:0.#} h" : $"{m} min";
                list.Add(new Product { Machine = machine, Makes = made, Time = time });
            }
            catch (Exception) { /* A machine whose rules need more than an item in hand: leave it out. */ }
        }
        list.Sort((a, b) => Worth(b).CompareTo(Worth(a)));
        return list;
    }

    static int Worth(Product p) => p.Makes.sellToStorePrice() * p.Makes.Stack;
    static string DaysText(int n) => n == 1 ? "1 day" : $"{n} days";
}
