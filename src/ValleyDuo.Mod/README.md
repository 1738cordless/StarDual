# Valley Duo second-screen mod 1.4.8

A second-screen companion for Stardew Valley (1.6.15, SMAPI 4) on dual-screen Android handhelds. It comes with the
[Valley Duo app](https://github.com/1738cordless/ValleyDuo), and was called Stardual in version 1.3.

The clock, gold, energy, health, buffs and toolbar move to the second screen and stay there. The top screen is just
the game: no darkening and no second toolbar popping up. Everything is drawn from the game's own art, straight from
your copy.

## Install

There's nothing to install. Valley Duo puts the mod in its Mods folder and keeps it up to date with the app.

If another dual-screen mod is there (Stardual Valley, Thor Dual Screen or SVDualScreen), or an old `Stardual` folder,
this mod stays off and says so in the SMAPI log. Remove the other one to use it. Nothing is added to your saves.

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

- **Title:** New, Load, Co-op and Exit, and your saves as a list to tap. The stick works these; the D-pad goes between the icons left on the top screen.
- **Almanac:** look up any item, mods' items included: where to get it, when to plant it, what it's made from, what
  machines turn it into and for how much, who loves it, and whether you've shipped, caught, cooked or donated it.
  *What I have* lists everything you own and which chest, fridge or dresser it's in. Works offline.
- **Today**, your collections' progress, and calendar (festivals, the cart, work being done for you, orders due, crops that won't make it before the
  season ends), **Bag** (drag to move or wear), **Map** with everyone you've met (minus and plus under the clock zoom it, and a finger moves it), **People** and
  "who wants this?", **Farm** (crops and fruit trees, animals and pets, machines, what you can still plant this season, and which fish bite where right now), **Journal** and bundles, **Crafting**, **Skills**,
  **Aim** (tap a tile to use what you're holding) and **Settings**.
- Chests, shops, the shipping bin, geodes, the museum, the forge, tailoring, bundles, questions, level-ups and the
  end of the day open here by themselves. The normal menu stays on the top screen, so a controller works as before.
- **Shipping bin:** the amount and *Ship* buttons are down here from the moment the bin opens, instead of on the top screen.
  Pick an item on either screen. With a controller, A picks it and A again ships the amount shown.

Swipe sideways over a page to turn it. On **Aim**, a quick swipe turns the page without using anything; to line up a tile by
sliding, rest your finger on it for a moment first. Tap a toolbar slot to hold it.
Drag things along the toolbar to rearrange them, on any page, or into the trash can under your energy to throw them away. Hold an item for its details. Holding food? *Eat* is next to it; it asks for a second tap.
Stand next to a villager and their hearts, today's gift and whether you've talked show at the side.

## Looking after the screen

After three minutes without a touch or button the second screen dims, and after ten it goes black, so nothing burns in.
Any button or touch wakes it; on a black screen, the touch that wakes it does nothing else. The panels also move by a hair every two minutes.
Settings > "Dim the screen when you're away" switches all of it off.

## With other mods

Every piece is moved separately. If another mod has changed one so much that it can't be moved, that piece stays on
the top screen and the rest still works. Each can also be switched off under Settings.
With "Move the toolbar down here" off, the toolbar is only on the top screen: pages down here grow into its place, and
**Bag**, chests, shops and other menus with your bag show its row together with the rest.

Tested together, on a PC: Better Keyboard, Better Shipping Menu, Better Shop Menu, Carpenter Touch, Cave Levels,
DayTimeMoneyBox, Elevator Scale, Fishing Bar, Horse Hitbox, Tooltips, Zoom Range, CinderTap, Let Me Remap,
SoManyButtons, SoManyElements, SoManyToolbars, UI Info Suite 2 Redux and Console Commands.

- **SoManyToolbars:** toolbars that only show your bag are hidden on top, since the bag bar is down here. Its action
  buttons stay.
- **UI Info Suite 2 Redux:** its energy and health bars are hidden on top; its icons and experience bar stay.
- Menus Valley Duo doesn't know stay on the top screen.

The colours were tested with stand-ins for the recolour mods, not with the mods themselves.

## If something is off

- **Stutter:** Settings > "Faster, softer picture".
- **The game skips or speeds up when you pull a trigger (Retroid Pocket Duo):** set *L2/R2 mode* to *Digital* in the
  Retroid settings. That isn't caused by this mod.
- For a problem report, include the SMAPI log.

## What's new

See the [release notes](https://github.com/1738cordless/ValleyDuo/releases).

## Credits and licence

Ideas, but no code or files, came from Stardual Valley and SVDualScreen by amn-96 (screen protection, "not shipped yet"
notes, planting dates).

GPL-3.0, see `LICENSE`. The source is in
`src/ValleyDuo.Mod` of the [Valley Duo repository](https://github.com/1738cordless/ValleyDuo); how to build it is in `BUILDING.md`.

- [Thor Dual Screen](https://github.com/hung-eggie-do-covergo/stardew-thor-dual-screen) by Hung (GPL-3.0): the title
  screen, and the way frames reach the second screen, come from it. Changed for Valley Duo, December 2026.
- Cinderbox and its mods by Ekyso. SMAPI by Pathoschild. Stardew Valley by ConcernedApe.

No game files are included. Not affiliated with ConcernedApe or Cinderbox, and not the same mod as Stardual Valley, which is by
someone else.
