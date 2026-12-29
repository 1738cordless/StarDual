using System;
using System.Linq;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using StardewValley;
using StardewValley.Menus;
using SObject = StardewValley.Object;

namespace ValleyDuo;

/// <summary>Minus, a number you can type, plus and Max. With <c>none</c> they are greyed out, and a tap runs that instead.</summary>
static class Amount
{
    public static void Draw(Shell s, SpriteBatch b, Rectangle r, int now, int max, Action<int> set, Action none = null)
    {
        int side = 74;
        bool on = none == null;
        s.Button(b, new Rectangle(r.X, r.Y, side, r.Height), "-", none ?? (() => { set(Math.Max(1, now - 1)); Game1.playSound("smallSelect"); }), on);
        var mid = new Rectangle(r.X + side + 6, r.Y, r.Width - side * 2 - 112 - 18, r.Height);
        s.Button(b, mid, now.ToString(), none ?? (() => s.AskNumber("How many?", now, max, set)), on, on: on);
        s.Button(b, new Rectangle(mid.Right + 6, r.Y, side, r.Height), "+", none ?? (() => { set(Math.Min(max, now + 1)); Game1.playSound("smallSelect"); }), on);
        s.Button(b, new Rectangle(mid.Right + side + 12, r.Y, 112, r.Height), "Max", none ?? (() => { set(max); Game1.playSound("smallSelect"); }), on);
    }
}

public sealed class ShopView : BagMenuView
{
    static ShopMenu Shop => Top as ShopMenu;
    readonly Scroll list = new();
    ISalable pick;
    int sell = -1, amount = 1;

    public override string Heading => Storage ? "Storage" : "Shop";
    public override int MarkedSlot => sell;
    public override void Opened() { pick = null; sell = -1; amount = 1; list.Y = 0; }

    bool Storage => Shop != null && S.Helper.Reflection.GetField<bool>(Shop, "_isStorageShop", false)?.GetValue() == true;
    int Tab => Shop == null ? 0 : S.Helper.Reflection.GetField<int>(Shop, "currentTab", false)?.GetValue() ?? 0;

    public override void Key(ref HashCode h)
    {
        var shop = Shop;
        if (shop == null) return;
        h.Add(shop.forSale.Count); h.Add(pick?.QualifiedItemId); h.Add(sell); h.Add(amount); h.Add(Tab); h.Add(ShopMenu.getPlayerCurrencyAmount(Game1.player, shop.currency));
        if (pick != null && shop.itemPriceAndStock.TryGetValue(pick, out var stock)) h.Add(stock.Stock);
        if (shop.forSale.Count > 0) h.Add(shop.forSale[0]?.QualifiedItemId);
    }

    static void Coins(SpriteBatch b, int currency, float x, float y, float scale = 4f)
    {
        switch (currency)
        {
            case 1: Ui.Cursor(b, new Rectangle(338, 400, 8, 8), x, y + 4, scale); break;
            case 2: Ui.Cursor(b, new Rectangle(211, 373, 9, 10), x, y, scale); break;
            case 4: Ui.Icon(b, Game1.objectSpriteSheet, Game1.getSourceRectForStandardTileSheet(Game1.objectSpriteSheet, 858, 16, 16), x, y, scale * 0.6f); break;
            default: Ui.Cursor(b, Ui.Coin, x, y, scale); break;
        }
    }

    static bool CanBuy(ShopMenu shop, ISalable item, int n)
    {
        if (!shop.itemPriceAndStock.TryGetValue(item, out var s)) return false;
        int i = shop.forSale.IndexOf(item);
        return ShopMenu.getPlayerCurrencyAmount(Game1.player, shop.currency) >= (long)s.Price * n && (s.TradeItem == null || shop.HasTradeItem(s.TradeItem, (s.TradeItemCount ?? 5) * n))
            && (shop.canPurchaseCheck == null || i >= 0 && shop.canPurchaseCheck(i));
    }

    static int MostYouCanBuy(ShopMenu shop, ISalable item)
    {
        if (!shop.itemPriceAndStock.TryGetValue(item, out var s)) return 1;
        int most = Math.Clamp(item.maximumStackSize() / Math.Max(1, item.Stack), 1, 999);
        if (item.IsRecipe) most = 1;
        if (s.Stock > 0) most = Math.Min(most, s.Stock);
        if (s.Price > 0) most = Math.Min(most, ShopMenu.getPlayerCurrencyAmount(Game1.player, shop.currency) / s.Price);
        while (most > 1 && s.TradeItem != null && !shop.HasTradeItem(s.TradeItem, (s.TradeItemCount ?? 5) * most)) most--;
        return Math.Max(1, most);
    }

    public override void Draw(SpriteBatch b, Rectangle r)
    {
        var shop = Shop;
        if (shop == null) return;
        if (pick != null && !shop.itemPriceAndStock.ContainsKey(pick)) pick = null;
        if (S.BagItem(sell) == null) sell = -1;
        int bottom = shop.readOnly ? r.Bottom : BackRows(b, r, Storage ? "Your bag. Tap something to put it away." : "Your bag. Tap something to sell it.") - 6;

        // Catalogues sort their goods with these.
        int left = r.X;
        if (shop.tabButtons is { Count: > 0 } tabs)
        {
            int th = Math.Min(68, (bottom - r.Y) / tabs.Count);
            for (int i = 0; i < tabs.Count; i++)
            {
                int k = i;
                var t = tabs[i];
                var c = new Rectangle(r.X, r.Y + i * th, 64, th - 4);
                float ts = Math.Min(4f, (th - 4f) / Math.Max(1, t.sourceRect.Height));
                Ui.Icon(b, t.texture, t.sourceRect, c.X + (Tab == i ? 8 : 0), c.Y, ts);
                S.Hot(new Rectangle(c.X, c.Y, 72, th), () => { shop.switchTab(k); pick = null; list.Y = 0; Game1.playSound("shwip"); });
            }
            left += 76;
        }

        const int rowH = 98;
        var view = new Rectangle(left, r.Y, r.X + 500 - left, bottom - r.Y);
        if (shop.forSale.Count == 0) Ui.Wrap(b, Storage ? "Nothing in here yet." : "Sold out.", view.X + 14, view.Y + 14, view.Width - 24, 2, Ui.Faint);
        S.List(b, list, view, shop.forSale.Count * rowH, off =>
        {
            for (int i = 0; i < shop.forSale.Count; i++)
            {
                var item = shop.forSale[i];
                var row = new Rectangle(view.X, view.Y + i * rowH - off, view.Width - 4, rowH - 6);
                if (item == null || !S.Visible(row) || !shop.itemPriceAndStock.TryGetValue(item, out var s)) continue;
                bool ok = CanBuy(shop, item, 1);
                Ui.Card(b, row, item == pick ? Ui.Lit : ok ? Color.White : Ui.Off);
                if (item is Item it) Shell.DrawStack(b, it, new Rectangle(row.X + 20, row.Y + 14, 64, 64), 0.9f, ok ? 1f : 0.5f); else Ui.Item(b, item, row.X + 20, row.Y + 14);
                Ui.Text(b, Ui.Fit(item.DisplayName, row.Width - 126, Ui.Small), row.X + 98, row.Y + 19, ok ? Ui.Ink : Ui.Faint, Ui.Small);
                float px = row.X + 98;
                if (s.Price > 0) { Coins(b, shop.currency, px, row.Y + 49, 2.5f); string price = Utility.getNumberWithCommas(s.Price); Ui.Text(b, price, px + 28, row.Y + 47, ok ? Ui.Ink : Ui.Bad, Ui.Small); px += 44 + Ui.Size(price, Ui.Small).X; }
                if (s.TradeItem != null) { var need = ItemRegistry.GetDataOrErrorItem(s.TradeItem); Ui.Icon(b, need.GetTexture(), need.GetSourceRect(), px, row.Y + 46, 1.8f); Ui.Text(b, $"x{s.TradeItemCount ?? 5}", px + 34, row.Y + 47, ok ? Ui.Ink : Ui.Bad, Ui.Small); }
                if (s.Stock != int.MaxValue && !Storage && !item.IsInfiniteStock()) Ui.Right(b, $"{s.Stock} left", row.Right - 28, row.Y + 47, Ui.Faint, Ui.Small);
                S.Hot(row, () => { pick = item; sell = -1; amount = 1; Game1.playSound("smallSelect"); }, () => S.ShowInfo(item as Item));
            }
        });

        var card = new Rectangle(r.X + 512, r.Y, r.Width - 512, bottom - r.Y);
        Ui.Card(b, card);
        if (S.BagItem(sell) is Item selling) DrawSell(b, card, shop, selling);
        else if (pick != null) DrawBuy(b, card, shop);
        else
        {
            Ui.Wrap(b, shop.readOnly ? "Just looking." : Storage ? "Tap something to take it out." : "Tap something to buy it, or something in your bag to sell it.", card.X + 24, card.Y + 22, card.Width - 56, 5, Ui.Faint);
            if (shop.currency != 0) { Coins(b, shop.currency, card.X + 24, card.Bottom - 68); Ui.Text(b, $"You have {Utility.getNumberWithCommas(ShopMenu.getPlayerCurrencyAmount(Game1.player, shop.currency))}", card.X + 72, card.Bottom - 70); }
        }
    }

    void Header(SpriteBatch b, Rectangle c, ISalable item, string line, Color lineColor)
    {
        Ui.SlotFrame(b, new Rectangle(c.X + 20, c.Y + 20, 84, 84));
        Ui.Item(b, item, c.X + 30, c.Y + 30);
        Ui.Wrap(b, item.DisplayName, c.X + 116, c.Y + 16, c.Width - 132, 2, null, Ui.Size(item.DisplayName).X > (c.Width - 132) * 1.9f ? Ui.Small : Ui.Big);
        Ui.Text(b, Ui.Fit(line, c.Width - 44, Ui.Small), c.X + 24, c.Y + 118, lineColor, Ui.Small);
    }

    void DrawBuy(SpriteBatch b, Rectangle c, ShopMenu shop)
    {
        var s = shop.itemPriceAndStock[pick];
        int most = MostYouCanBuy(shop, pick);
        amount = Math.Clamp(amount, 1, most);
        bool ok = CanBuy(shop, pick, amount) && !shop.readOnly;
        int own = pick is Item it && !pick.IsRecipe ? Game1.player.Items.CountId(it.QualifiedItemId) : 0;
        Header(b, c, pick, own > 0 ? $"You have {own}" : "", Ui.Faint);
        int y = c.Bottom - 174, text = y - (c.Y + 150);
        string about = "";
        try { about = pick.getDescription().Replace("\r", "").Replace('\n', ' '); } catch (Exception) { }
        int top = c.Y + 150;
        if (Planting(pick) is var (advice, good) && advice != null && text > 28)
        {
            int lines = Ui.Lines(advice, c.Width - 56, Ui.Small).Length, used = lines * Ui.Small.LineSpacing + 6;
            Ui.Wrap(b, advice, c.X + 24, top, c.Width - 56, lines, good ? Ui.Good : Ui.Bad, Ui.Small);
            top += used; text -= used;
        }
        if (text > 28) Ui.Wrap(b, about, c.X + 24, top, c.Width - 56, text / Ui.Small.LineSpacing, Ui.Faint, Ui.Small);
        if (pick is Item info) S.Hot(new Rectangle(c.X, c.Y, c.Width, y - c.Y - 6), () => S.ShowInfo(info));
        if (shop.readOnly) return;
        if (most > 1) Amount.Draw(S, b, new Rectangle(c.X + 12, y, c.Width - 24, 78), amount, most, n => { amount = n; S.Redraw(); });
        string label = Storage ? "Take" : s.Price > 0 ? $"Buy for {Utility.getNumberWithCommas(s.Price * amount)}" : s.TradeItem != null ? "Trade" : "Take";
        S.Button(b, new Rectangle(c.X + 12, c.Bottom - 92, c.Width - 24, 80), label, () => Buy(shop, pick, amount), ok, s.Price > 0 ? (sb, x, iy) => Coins(sb, shop.currency, x + 8, iy + 4) : null);
    }

    /// <summary>Whether a seed bought now still ripens outdoors this season. Nothing to say about anything else.</summary>
    static (string, bool) Planting(ISalable item)
    {
        if (item is not SObject o || o.IsRecipe || o.bigCraftable.Value || !Game1.cropData.TryGetValue(o.ItemId, out var crop)) return default;
        if (Game1.currentLocation?.GetLocationContextId() == "GingerIsland") return default;
        int days = ItemFacts.Days(crop), last = ItemFacts.LastDay(crop);
        if (!crop.Seasons.Contains(Game1.season)) return ($"Doesn't grow outdoors in {ItemFacts.Season(Game1.season)}.", false);
        if (last < Game1.dayOfMonth) return ($"Too late: ripens in {days} days.", false);
        return ($"Ripens in {days} days{(crop.RegrowDays > 0 ? $", then every {crop.RegrowDays}" : "")}. {(last >= 28 ? "Plant it any day." : last == Game1.dayOfMonth ? "Today is the last day to plant it." : $"Plant it by day {last}.")}", true);
    }

    /// <summary>Buys through the shop's own purchase code, then puts it in your bag instead of leaving it on the cursor.</summary>
    void Buy(ShopMenu shop, ISalable item, int n)
    {
        if (Shop != shop || !shop.itemPriceAndStock.TryGetValue(item, out var stock)) return;
        if (shop.heldItem != null)
        {
            if (shop.heldItem is Item held && Game1.player.addItemToInventoryBool(held)) shop.heldItem = null;
            else { S.Say("Your bag is full"); return; }
        }
        if (!CanBuy(shop, item, n))
        {
            Game1.playSound("cancel");
            S.Say(ShopMenu.getPlayerCurrencyAmount(Game1.player, shop.currency) < (long)stock.Price * n ? "You can't afford that" : stock.TradeItem != null ? "You don't have what they want for it" : "You can't buy that right now");
            return;
        }
        if (item is Item real && !item.IsRecipe && real.QualifiedItemId != "(O)858")
        {
            var whole = item.GetSalableInstance() as Item;
            if (whole != null)
            {
                whole.Stack = n * Math.Max(1, item.Stack);
                if (!Game1.player.couldInventoryAcceptThisItem(whole)) { Game1.playSound("cancel"); S.Say("Your bag is full"); return; }
            }
        }
        if (S.Helper.Reflection.GetMethod(shop, "tryToPurchaseItem").Invoke<bool>(item, null, n, 0, 0))
        {
            shop.itemPriceAndStock.Remove(item);
            shop.forSale.Remove(item);
        }
        if (shop.heldItem is Item bought && Game1.player.addItemToInventoryBool(bought)) shop.heldItem = null;
        if (Shop != shop) return;
        // The list on top may be shorter now; keep it inside its range, as the shop does after its own clicks.
        shop.currentItemIndex = Math.Max(0, Math.Min(shop.forSale.Count - 4, shop.currentItemIndex));
        shop.updateSaleButtonNeighbors();
        amount = 1;
    }

    // ---------- selling ----------

    int Price(ShopMenu shop, Item item) => (int)(item.sellToStorePrice(-1L) * S.Helper.Reflection.GetField<float>(shop, "sellPercentage").GetValue());

    public override void TapSlot(int i)
    {
        if (Shop is not ShopMenu shop || S.BagItem(i) is not Item item || shop.readOnly) return;
        if (!Usable(item)) { S.Say(Storage ? $"{item.DisplayName} doesn't go in here" : $"They don't buy {item.DisplayName} here"); return; }
        sell = i; amount = item.Stack; pick = null;
        Game1.playSound("smallSelect");
    }

    void DrawSell(SpriteBatch b, Rectangle c, ShopMenu shop, Item item)
    {
        amount = Math.Clamp(amount, 1, item.Stack);
        int unit = Price(shop, item);
        bool gives = shop.onSell == null && !Storage;
        Header(b, c, item, gives ? $"{Utility.getNumberWithCommas(unit)} each, you have {item.Stack}" : $"You have {item.Stack}", Ui.Faint);
        int y = c.Bottom - 174, slot = sell;
        S.Hot(new Rectangle(c.X, c.Y, c.Width, y - c.Y - 6), () => S.ShowInfo(item));
        if (item.Stack > 1) Amount.Draw(S, b, new Rectangle(c.X + 12, y, c.Width - 24, 78), amount, item.Stack, n => { amount = n; S.Redraw(); });
        S.Button(b, new Rectangle(c.X + 12, c.Bottom - 92, c.Width - 24, 80), gives ? $"Sell for {Utility.getNumberWithCommas(unit * amount)}" : "Put away", () => Sell(shop, slot, item, amount), icon: gives ? (sb, x, iy) => Coins(sb, shop.currency, x + 8, iy + 4) : null);
    }

    /// <summary>Sells part of a stack with the shop's own steps, minus the flying coins.</summary>
    void Sell(ShopMenu shop, int index, Item item, int n)
    {
        var items = Game1.player.Items;
        if (Shop != shop || shop.readOnly || shop.heldItem != null || S.BagItem(index) != item || !Usable(item)) return;
        n = Math.Clamp(n, 1, item.Stack);
        Item sold;
        if (n == item.Stack) { sold = item; items[index] = null; }
        else { sold = item.getOne(); sold.Stack = n; item.Stack -= n; }

        if (shop.onSell != null) shop.onSell(sold);
        else
        {
            int unit = Price(shop, sold);
            ShopMenu.chargePlayer(Game1.player, shop.currency, -unit * n);
            ISalable buyback = shop.CanBuyback() ? shop.AddBuybackItem(sold, unit, n) : null;
            // Shops sell on food you sold them the day after.
            if (sold is SObject o && o.edibility.Value != -300)
            {
                var one = o.getOne();
                one.Stack = n;
                if (buyback != null && shop.buyBackItemsToResellTomorrow.TryGetValue(buyback, out var there)) there.Stack += n;
                else if (Game1.currentLocation is StardewValley.Locations.ShopLocation place)
                {
                    if (buyback != null) shop.buyBackItemsToResellTomorrow[buyback] = one;
                    place.itemsToStartSellingTomorrow.Add(one);
                }
            }
            Game1.playSound("sell");
            Game1.playSound("purchase");
        }
        if (Shop == shop) shop.updateSaleButtonNeighbors();
        sell = items[index] == null ? -1 : index;
        if (sell >= 0) amount = Math.Min(amount, items[index].Stack);
    }
}
