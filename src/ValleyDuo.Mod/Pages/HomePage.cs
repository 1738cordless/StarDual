using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;

namespace ValleyDuo;

/// <summary>What to know this morning: luck, tomorrow's weather, what's coming up, birthdays and your land. The other half is the month's calendar.</summary>
public sealed class HomePage : View, IForget
{
    int part;
    readonly ProgressPart progress = new();
    int pickedDay;
    Item can, tv, sprout;

    public void Forget() { part = 0; pickedDay = 0; birthdaysFor = -1; forecastFor = null; progress.Forget(); }

    public override void Tick() { if (part == 0) S.Farm.Refresh(); else if (part == 2) progress.Tick(); }

    public override void Key(ref HashCode h)
    {
        h.Add(part); progress.Key(ref h); h.Add(pickedDay); h.Add(Forecast()); h.Add(Game1.player.DailyLuck); h.Add(S.Farm.Ready); h.Add(S.Farm.Dry); h.Add(S.Farm.ToPet.Count); h.Add(S.Farm.MachinesReady);
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        S.Switch(b, new Rectangle(r.X, r.Y, r.Width + 4, 72), new[] { "Today", "Calendar", "Progress" }, part, i => { part = i; pickedDay = 0; });
        var rest = new Rectangle(r.X, r.Y + 84, r.Width, r.Height - 84);
        if (part == 1) DrawMonth(b, rest); else if (part == 2) progress.Draw(S, b, rest); else DrawToday(b, rest);
    }

    void DrawToday(SpriteBatch b, Rectangle r)
    {
        int gap = 12, half = (r.Width - gap) / 2;

        // Luck and tomorrow.
        var luck = new Rectangle(r.X, r.Y, half, 108);
        Ui.Card(b, luck);
        Ui.Cursor(b, Ui.Dice, luck.X + 28, luck.Y + 30, 5);
        Ui.Text(b, "Luck today", luck.X + 100, luck.Y + 18, Ui.Faint, Ui.Small);
        double l = Game1.player.DailyLuck;
        Ui.Text(b, LuckName(l), luck.X + 100, luck.Y + 44, l > 0.02 ? Ui.Good : l < -0.02 ? Ui.Bad : Ui.Ink);
        var next = new Rectangle(r.X + half + gap, r.Y, half, 108);
        Ui.Card(b, next);
        Ui.Weather(b, WeatherIcon(Forecast()), next.X + 26, next.Y + 34, 5);
        Ui.Text(b, OnIsland ? "Tomorrow, on the island" : "Tomorrow", next.X + 108, next.Y + 18, Ui.Faint, Ui.Small);
        Ui.Text(b, Ui.Fit(WeatherName(Forecast()), half - 130), next.X + 108, next.Y + 44);

        // Your land, one line per thing to do; opens the Farm page.
        int y = r.Y + 120, left = r.Bottom - y, birthdayH = 188;
        var land = new Rectangle(r.X, y, half, left - birthdayH - gap);
        Ui.Card(b, land);
        S.Hot(land, () => S.Open("Farm"));
        int row = Math.Min(60, (land.Height - 36) / 4), ly = land.Y + 18 + Math.Max(0, (land.Height - 36 - row * 4) / 2);
        LandLine(b, land, ref ly, row, sprout ??= ItemRegistry.Create("(O)24"), S.Farm.Ready, "ready to pick", "Nothing to pick", Ui.Good);
        LandLine(b, land, ref ly, row, can ??= ItemRegistry.Create("(T)WateringCan"), S.Farm.Dry, "need water", "All watered", Ui.Bad);
        LandLine(b, land, ref ly, row, milk ??= ItemRegistry.Create("(O)184"), S.Farm.ToPet.Count, S.Farm.ToPet.Count == 1 ? "animal to pet" : "animals to pet", S.Farm.Animals > 0 ? "All petted" : "No animals yet", Ui.Bad);
        LandLine(b, land, ref ly, row, keg ??= ItemRegistry.Create("(BC)12"), S.Farm.MachinesReady, S.Farm.MachinesReady == 1 ? "machine ready" : "machines ready", "No machines ready", Ui.Good);

        // Festivals, the cart and new recipes in the next days.
        var soon = new Rectangle(land.Right + gap, y, half, land.Height);
        Ui.Card(b, soon);
        Ui.Text(b, "Coming up", soon.X + 32, soon.Y + 24, Ui.Faint, Ui.Small);
        int ey = soon.Y + 56, step = Math.Min(66, (soon.Bottom - 20 - ey) / 3);
        int room = Math.Max(3, (soon.Bottom - 20 - ey) / 60);
        step = Math.Min(66, (soon.Bottom - 20 - ey) / room);
        foreach (var (icon, when, what) in Events().OrderBy(e => e.days).Take(room).Select(e => (e.icon, When(e.days), e.what)))
        {
            icon(b, soon.X + 30, ey + (step - 52) / 2);
            Ui.Text(b, when, soon.X + 92, ey, Ui.Faint, Ui.Small);
            Ui.Text(b, Ui.Fit(what, soon.Width - 116, Ui.Small), soon.X + 92, ey + 25, null, Ui.Small);
            ey += step;
        }

        // Birthdays in the next week.
        var days = new Rectangle(r.X, r.Bottom - birthdayH, r.Width, birthdayH);
        Ui.Card(b, days);
        var people = Birthdays();
        int n = Math.Min(people.Count, 3), cell = (days.Width - 32) / 3;
        if (n == 0) { Ui.Text(b, "No birthdays in the next week.", days.X + 28, days.Center.Y - 22, Ui.Faint); return; }
        for (int i = 0; i < n; i++)
        {
            var (npc, inDays) = people[i];
            int cx = days.X + 24 + i * cell;
            Ui.Portrait(b, npc, cx, days.Y + 22);
            int tx = cx + 154, tw = cell - 160;
            Ui.Text(b, Ui.Fit(npc.displayName, tw), tx, days.Y + 28);
            bool gifted = Game1.player.friendshipData.TryGetValue(npc.Name, out var f) && f.GiftsToday > 0;
            Ui.Text(b, inDays switch { 0 => "Today!", 1 => "Tomorrow", _ => $"In {inDays} days" }, tx, days.Y + 76, inDays == 0 && !gifted ? Ui.Bad : Ui.Faint, Ui.Small);
            Ui.Cursor(b, inDays == 0 && gifted ? Ui.CheckOn : Ui.Gift, tx, days.Y + 108, inDays == 0 && gifted ? 4 : 3);
            S.Hot(new Rectangle(cx - 4, days.Y + 14, cell - 8, days.Height - 28), () => S.PageAs<PeoplePage>("People").Show(npc));
        }
    }

    Item milk, keg;

    static void LandLine(SpriteBatch b, Rectangle card, ref int y, int h, Item icon, int count, string some, string none, Color c)
    {
        Ui.Item(b, icon, card.X + 30, y + (h - 48) / 2, 48, count > 0 ? 1f : 0.4f);
        Ui.Name(b, count > 0 ? $"{count} {some}" : none, card.X + 96, y + h / 2, card.Width - 124, count > 0 ? c : Ui.Faint);
        y += h;
    }

    public static string LuckName(double luck) => luck switch { > 0.07 => "Very good", > 0.02 => "Good", >= -0.02 => "Neutral", >= -0.07 => "Bad", _ => "Very bad" };

    static bool OnIsland => Game1.currentLocation?.GetLocationContextId() == "Island";

    string forecast, forecastFor;

    /// <summary>Tomorrow's weather the way the TV works it out. The game's own note of it is only the day's roll: fixed
    /// days, like the first of a season, summer storms and green rain, replace that overnight.</summary>
    string Forecast()
    {
        var world = Game1.netWorldState.Value;
        bool island = OnIsland;
        string rolled = island ? world.GetWeatherForLocation("Island").WeatherForTomorrow : Game1.IsMasterGame ? Game1.weatherForTomorrow : world.WeatherForTomorrow;
        // Looked at many times a second, but it only changes with the day, the place or a rain totem.
        string key = $"{Game1.stats.DaysPlayed} {island} {rolled}";
        if (key == forecastFor) return forecast;
        forecastFor = key;
        forecast = rolled;
        if (island) return forecast;
        var tomorrow = new WorldDate(Game1.Date);
        tomorrow.TotalDays++;
        try { forecast = Game1.getWeatherModificationsForDate(tomorrow, rolled); }
        catch (Exception ex) { S.Monitor.LogOnce($"Working out tomorrow's weather failed: {ex}", StardewModdingAPI.LogLevel.Warn); }
        return forecast;
    }

    static string WeatherName(string w) => w switch
    {
        "Rain" => "Rain", "Storm" => "Storms", "Snow" => "Snow", "Wind" => "Windy", "GreenRain" => "Green rain", "Festival" => "Festival", "Wedding" => "Wedding", _ => "Sunny",
    };

    // The same icons the game's clock uses.
    static int WeatherIcon(string w) => w switch
    {
        "Rain" => 4, "Storm" => 5, "Snow" => 7, "Wind" => Game1.IsFall ? 6 : Game1.IsWinter ? 7 : 3, "Festival" => 1, "Wedding" => 0, "GreenRain" => 999, _ => 2,
    };

    static string When(int days) => days switch { <= 0 => "Today", 1 => "Tomorrow", _ => $"In {days} days" };

    static readonly Rectangle QuestMark = new(383, 493, 11, 14), Hammer = new(64, 368, 16, 16);

    /// <summary>Everything with a date on it: festivals, the cart, recipes, work being done for you, orders and the season's end.</summary>
    IEnumerable<(Action<SpriteBatch, int, int> icon, int days, string what)> Events()
    {
        var p = Game1.player;
        for (int i = 0; i <= 6; i++)
        {
            int day = Game1.dayOfMonth + i;
            if (day > 28) break;
            if (FestivalOn(day) is string name) yield return ((b, x, y) => Ui.Weather(b, 1, x, y + 8, 4), i, name);
            if (i <= 2 && day % 7 is 5 or 0) yield return ((b, x, y) => Ui.Cursor(b, Ui.Coin, x + 6, y + 4), i, "Traveling cart in the forest");
            if (i == 0 && day % 7 == 0) yield return ((b, x, y) => Ui.Item(b, tv ??= ItemRegistry.Create("(F)1466"), x, y, 48), i, "New Queen of Sauce recipe");
        }
        if (p.toolBeingUpgraded.Value is Tool tool) yield return ((b, x, y) => Ui.Item(b, tool, x, y, 48), Math.Max(0, p.daysLeftForToolUpgrade.Value), $"{tool.DisplayName} at Clint's");
        if (p.daysUntilHouseUpgrade.Value > 0) yield return ((b, x, y) => Ui.Cursor(b, Hammer, x, y, 3), p.daysUntilHouseUpgrade.Value, "Your house is finished");
        foreach (var building in Game1.getFarm().buildings)
        {
            int left = Math.Max(building.daysOfConstructionLeft.Value, building.daysUntilUpgrade.Value);
            if (left > 0) yield return ((b, x, y) => Ui.Cursor(b, Hammer, x, y, 3), left, $"{BuildingName(building)} is finished");
        }
        foreach (var order in p.team.specialOrders)
            if (order.questState.Value == StardewValley.SpecialOrders.SpecialOrderStatus.InProgress) yield return ((b, x, y) => Ui.Cursor(b, QuestMark, x + 8, y + 3, 3), Math.Max(0, order.GetDaysLeft()), $"Due: {order.GetName()}");
        foreach (var quest in p.questLog)
            if (quest.IsTimedQuest() && !quest.completed.Value) yield return ((b, x, y) => Ui.Cursor(b, QuestMark, x + 8, y + 3, 3), Math.Max(0, quest.daysLeft.Value), $"Due: {quest.GetName()}");
        int rest = 28 - Game1.dayOfMonth;
        int late = rest <= 13 ? S.Farm.AllCrops.Where(c => c.Outdoors && c.Growing > 0 && c.NextIn > rest).Sum(c => c.Growing) : 0;
        if (late > 0) yield return ((b, x, y) => Ui.Item(b, sprout ??= ItemRegistry.Create("(O)24"), x, y, 48), rest, $"{late} {(late == 1 ? "crop" : "crops")} won't be ready");
        yield return ((b, x, y) => Ui.Cursor(b, new Rectangle(406, 441 + (Game1.seasonIndex + 1) % 4 * 8, 12, 8), x + 6, y + 10, 3), rest + 1, $"{Utility.getSeasonNameFromNumber((Game1.seasonIndex + 1) % 4)} begins");
    }

    static string BuildingName(StardewValley.Buildings.Building building)
    {
        string name = null;
        try { name = StardewValley.TokenizableStrings.TokenParser.ParseText(building.GetData()?.Name); } catch (Exception) { }
        return string.IsNullOrWhiteSpace(name) ? building.buildingType.Value : name;
    }

    static string FestivalOn(int day)
    {
        try
        {
            if (DataLoader.Festivals_FestivalDates(Game1.temporaryContent).TryGetValue($"{Game1.currentSeason}{day}", out var name)) return name;
            foreach (var p in DataLoader.PassiveFestivals(Game1.content).Values)
                if (p.ShowOnCalendar && p.Season == Game1.season && day >= p.StartDay && day <= p.EndDay) return StardewValley.TokenizableStrings.TokenParser.ParseText(p.DisplayName);
        }
        catch (Exception) { }
        return null;
    }

    int birthdaysFor = -1;
    readonly Dictionary<int, List<NPC>> birthdays = new();

    /// <summary>This season's birthdays by day, looked up once a day.</summary>
    Dictionary<int, List<NPC>> SeasonBirthdays()
    {
        int today = (int)Game1.stats.DaysPlayed;
        if (birthdaysFor == today) return birthdays;
        birthdaysFor = today;
        birthdays.Clear();
        Utility.ForEachVillager(n =>
        {
            if (n.CanSocialize && n.Birthday_Season == Game1.currentSeason)
            {
                if (!birthdays.TryGetValue(n.Birthday_Day, out var list)) birthdays[n.Birthday_Day] = list = new();
                if (!list.Any(o => o.Name == n.Name)) list.Add(n);
            }
            return true;
        });
        return birthdays;
    }

    List<(NPC npc, int inDays)> Birthdays() =>
        SeasonBirthdays().Where(p => p.Key >= Game1.dayOfMonth && p.Key <= Game1.dayOfMonth + 7).OrderBy(p => p.Key).SelectMany(p => p.Value.Select(n => (n, p.Key - Game1.dayOfMonth))).ToList();

    void DrawMonth(SpriteBatch b, Rectangle r)
    {
        int noteH = 64, cw = r.Width / 7, ch = (r.Height - noteH - 8 - 32) / 4;
        int x0 = r.X + (r.Width - cw * 7) / 2;
        for (int d = 0; d < 7; d++) Ui.Centered(b, Game1.shortDayDisplayNameFromDayOfSeason(d + 1), new Rectangle(x0 + d * cw, r.Y, cw, 30), Ui.Faint, Ui.Small);
        var born = SeasonBirthdays();
        for (int day = 1; day <= 28; day++)
        {
            var c = new Rectangle(x0 + (day - 1) % 7 * cw, r.Y + 32 + (day - 1) / 7 * ch, cw - 4, ch - 4);
            bool past = day < Game1.dayOfMonth, today = day == Game1.dayOfMonth;
            Ui.Card(b, c, today ? Ui.Lit : past ? Ui.Off : day == pickedDay ? new Color(230, 246, 255) : Color.White);
            Ui.Text(b, day.ToString(), c.X + 16, c.Y + 12, past ? Ui.Ink * 0.6f : Ui.Ink, Ui.Small);
            float alpha = past ? 0.5f : 1f;
            if (FestivalOn(day) != null) Ui.Weather(b, 1, c.Right - 52, c.Y + 14, 3);
            else if (day % 7 is 5 or 0) Ui.Cursor(b, Ui.Coin, c.Right - 36, c.Y + 14, 2, Color.White * alpha);
            if (born.TryGetValue(day, out var list))
                for (int i = 0; i < Math.Min(2, list.Count); i++) Ui.Head(b, list[i], c.Center.X - (list.Count > 1 ? 52 : 28) + i * 52, c.Bottom - 62, 3.5f);
            int which = day;
            S.Hot(c, () => { pickedDay = which; Game1.playSound("smallSelect"); });
        }
        int show = pickedDay == 0 ? Game1.dayOfMonth : pickedDay;
        var parts = new List<string>();
        if (FestivalOn(show) is string f) parts.Add(f);
        if (born.TryGetValue(show, out var who)) parts.Add(string.Join(" and ", who.Select(n => n.displayName)) + (who.Count > 1 ? "'s birthdays" : "'s birthday"));
        if (show % 7 is 5 or 0) parts.Add("traveling cart");
        string note = (show == Game1.dayOfMonth ? "Today: " : $"Day {show}: ") + (parts.Count > 0 ? string.Join(", ", parts) : "nothing special");
        Ui.Text(b, Ui.Fit(note, r.Width - 16), r.X + 8, r.Bottom - noteH + 14);
    }
}
