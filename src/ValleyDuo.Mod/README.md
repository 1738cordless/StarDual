# Stardual 1.3.0

*Called Valley Duo until version 1.2.1.*

A second-screen companion for Stardew Valley on dual-screen Android handhelds, for
Cinderbox (Stardew Valley 1.6.15 with SMAPI 4).

The clock, gold, energy, health, buffs and toolbar move to the second screen and stay there. The top screen is just
the game: no darkening and no second toolbar popping up. Everything is drawn from the game's own art, straight from
your copy.

## Install

1. Back up your saves.
2. Coming from Valley Duo? Delete its `ValleyDuo` folder. To keep your settings, first copy `config.json` from it into
   the new `Stardual` folder.
3. Remove (or move out of the Mods folder) any other dual-screen mod: Stardual Valley, Thor Dual Screen or SVDualScreen. If one is
   still there, Stardual stays off and says so in the SMAPI log.
4. Unzip, and copy the `Stardual` folder into Cinderbox's Mods folder:
   `StardewValley/desktop/Mods/Stardual`
5. Start the game.

To remove it, delete the `Stardual` folder. Nothing is added to your saves.

## Colours and recolour mods

Settings > "Colours down here":

- **Automatic** (default): follows your mods. If one recolours the menus (such as Earthy Interface), the second screen
  takes its colours from that art, text included. If only the world is recoloured by an Earthy mod (Earthy Recolour,
  Earthy Interiors), the second screen gets matching colours of its own: weathered wood, parchment, moss and dusk blue.
- **Game's own**: the menu art exactly as it is.
- **Earthy**: always the earthy look, with or without the mod.
- **Night**: dark wood and light letters, easier on the eyes and on an OLED battery.

Only the second screen is toned; the top screen is never changed. The title screen keeps the colours it has on top.
Earthy Recolour itself needs [Content Patcher](https://www.nexusmods.com/stardewvalley/mods/1915); without it, SMAPI
skips it and nothing is recoloured. No files from those mods are included here.

## Bumpers

| Setting | Tap LB / RB | Hold LB / RB |
|---|---|---|
| **Pages + rows** (default) | turn the page | swap the toolbar row |
| Pages only | turn the page the moment you press | same |
| Toolbar rows | the game's own behaviour | same |

While a menu is open on the top screen the bumpers belong to that menu. LT and RT are never touched.

## What's on it

- **Title:** New, Load, Co-op and Exit, and your saves as a list to tap.
- **Almanac:** look up any item, mods' items included: where to get it, when to plant it, what it's made from, what
  machines turn it into and for how much, who loves it, and whether you've shipped, caught, cooked or donated it.
  *What I have* lists everything you own and which chest, fridge or dresser it's in. Works offline.
- **Today**, your collections' progress, and calendar (festivals, the cart, work being done for you, orders due, crops that won't make it before the
  season ends), **Bag** (drag to move, wear or trash), **Map** with everyone you've met (minus and plus under the clock zoom it, and a finger moves it), **People** and
  "who wants this?", **Farm** (crops and fruit trees, animals and pets, machines, what you can still plant this season, and which fish bite where right now), **Journal** and bundles, **Crafting**, **Skills**,
  **Aim** (tap a tile to use what you're holding) and **Settings**.
- Chests, shops, the shipping bin, geodes, the museum, the forge, tailoring, bundles, questions, level-ups and the
  end of the day open here by themselves. The normal menu stays on the top screen, so a controller works as before.

Swipe sideways over a page to turn it. Tap a toolbar slot to hold it. Hold an item for its details. Holding food? *Eat* is next to it; it asks for a second tap.
Stand next to a villager and their hearts, today's gift and whether you've talked show at the side.

## Looking after the screen

After three minutes without a touch or button the second screen dims, and after ten it goes black, so nothing burns in.
Any button or touch wakes it; on a black screen, the touch that wakes it does nothing else. The panels also move by a hair every two minutes.
Settings > "Dim the screen when you're away" switches all of it off.

## With other mods

Every piece is moved separately. If another mod has changed one so much that it can't be moved, that piece stays on
the top screen and the rest still works. Each can also be switched off under Settings.

Tested together, on a PC: Better Keyboard, Better Shipping Menu, Better Shop Menu, Carpenter Touch, Cave Levels,
DayTimeMoneyBox, Elevator Scale, Fishing Bar, Horse Hitbox, Tooltips, Zoom Range, CinderTap, Let Me Remap,
SoManyButtons, SoManyElements, SoManyToolbars, UI Info Suite 2 Redux and Console Commands.

- **SoManyToolbars:** toolbars that only show your bag are hidden on top, since the bag bar is down here. Its action
  buttons stay.
- **UI Info Suite 2 Redux:** its energy and health bars are hidden on top; its icons and experience bar stay.
- Menus Stardual doesn't know stay on the top screen.

The colours were tested with stand-ins for the recolour mods, not with the mods themselves.

## If something is off

- **Stutter:** Settings > "Faster, softer picture".
- **The game skips or speeds up when you pull a trigger (Retroid Pocket Duo):** set *L2/R2 mode* to *Digital* in the
  Retroid settings. That isn't caused by this mod.
- For a problem report, include the SMAPI log.

## What's new in 1.3.0

- New name.
- Seeds in a shop say how long they take and whether there's still time to plant them.
- Smoother with big farms and lots of chests; tidier labels and lists.

## What was new in 1.2.1

- Fixed a thin line at the left edge of the second screen, most visible on the title screen.
- The second screen no longer shows an empty first frame when the game starts.

## What was new in 1.2.0

- The Almanac: item lookup with search, and a finder for everything you've stored.
- Progress for your collections, a Plant list, fruit trees, pets and hay.
- Night colours, swiping between pages, the villager next to you, and protection for OLED screens.
- Stays off next to more dual-screen mods.

## What was new in 1.1.0

- Colours that follow your interface mod, or match Earthy Recolour.
- A Fish list on the Farm page, an Eat button, and a fuller "Coming up".
- Hills in the colours of the season, soft shadows, and easier-to-read tabs.

## Credits and licence

Ideas, but no code or files, came from Stardual Valley and SVDualScreen by amn-96 (screen protection, "not shipped yet"
notes, planting dates).

GPL-3.0, see `LICENSE`. The source is in `Stardual-source.zip`; how to build it is in `BUILDING.md`.

- [Thor Dual Screen](https://github.com/hung-eggie-do-covergo/stardew-thor-dual-screen) by Hung (GPL-3.0): the title
  screen, and the way frames reach the second screen, come from it. Changed for Stardual, December 2026.
- Cinderbox and its mods by Ekyso. SMAPI by Pathoschild. Stardew Valley by ConcernedApe.

No game files are included. Not affiliated with ConcernedApe, and not the same mod as Stardual Valley, which is by
someone else.
