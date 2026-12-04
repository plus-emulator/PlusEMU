# Battle pass

A battle pass with two reward tracks over one line of tiers: a free track for every player and a gold track for players with the gold pass of the season. Players get points for chat, time in rooms, achievements and games. The client part is `examples/plugins/battlepass` in Volt.

## Install

1. Build this folder: `dotnet build examples/plugins/BattlePass`.
2. Copy `bin/Debug/net11.0/battlepass.dll` to the `plugins` folder of the emulator.
3. Install the client part in Volt and add `battlepass` to `plugins.enabled` in `ui-config.json`.

Both parts state `"messages": 2` in `plugin.json`. A client part with another number does not start.

## The first season

When the hotel has no season at all, the plugin adds a small example season at the start: 10 tiers over 30 days, with credits, duckets, diamonds, two badges and some furni on both tracks. A furni that the hotel does not have becomes credits. Set the setting `example_season` to `false` to switch this off. A hotel that has seasons keeps them as they are.

The example season gets its id from the clock: the seconds since 1 January 2020, such as 218000000. So a new example season never takes the id of an old one, also after you deleted the old rows.

## Fill a season

The owner writes the season into the tables of the plugin:

| Table | Columns |
|---|---|
| `plg_battlepass_seasons` | `Id` (1 or more), `Name`, `StartsAt`, `EndsAt` (UTC). The season that has started and ends first runs. |
| `plg_battlepass_tiers` | `SeasonId`, `Level` (1, 2, 3 ...), `XpNeeded` (the points for this tier, from the start of the season). |
| `plg_battlepass_rewards` | `SeasonId`, `Level`, `Slot` (unique in the tier, over both tracks), `Track` (0 free, 1 gold), `Kind` (0 credits, 1 duckets, 2 diamonds, 3 furni, 4 badge), `Amount`, `FurniDefinitionId` (the id in `furniture`), `Badge` (a badge code). |

For example, a gold reward of 5 diamonds at tier 1 of season 2:

```sql
INSERT INTO plg_battlepass_rewards (SeasonId, Level, Slot, Track, Kind, Amount, FurniDefinitionId, Badge) VALUES (2, 1, 1, 1, 2, 5, 0, '');
```

The plugin reads the season again once a minute, and at a restart: `plugins restart battlepass`. When the season or its tiers or rewards changed, the players who are online get the new season. A reward row of an older version has no track and counts as free.

The plugin checks each reward row. It leaves out a row that the hotel would refuse, and writes one warning to the log: an amount below 1, a furni that the hotel does not have, more than 100 furni, or an empty badge code. The client does not show such a row. The plugin reads at most 200 tiers and 800 rewards of a season, and the log gets a warning when a season may have more. Level up buys the next tier in the list, so a gap in the tier numbers does no harm.

Give every season a new id, also after you delete an old season. A reward is paid once per season id, tier, slot and player, for ever, so a reused id does not pay the rewards that were paid before. Your own seasons can use small ids such as 1, 2 and 3.

Two seasons may overlap. Each season keeps its own XP, gold passes and claims. When a short season runs inside a long one, the long one waits: players get XP for the short season only, and the XP of the long season comes back when it runs again.

The plugin keeps the progress of the players in its own tables: `plg_battlepass_xp` (the XP of a player in a season), `plg_battlepass_claims` and `plg_battlepass_gold_claims` (the claimed tiers), and `plg_battlepass_gold_passes`. An older version kept the XP of one season in `plg_battlepass_progress`. The plugin still reads that XP for its season, and stores it in `plg_battlepass_xp` at the next gain.

The plugin keeps the progress of each player who is online in memory, so points for chat and the other actions read no table. It reads the tables again at the next login, after a claim or a gold pass, and when the season or its tiers change. So a row that you change by hand in these tables reaches a player who is online at the next login.

## Settings

The settings are in `server_settings` with the key `plugin.battlepass.<name>`. After a change, type `:update settings`. A new price reaches the players who are online at once.

| Setting | Default | What it does |
|---|---|---|
| `gold_pass_price`, `gold_pass_currency` | 25, 5 | The price of the gold pass in the client. A currency is a type: -1 credits, 0 duckets, 5 diamonds or 103 points of the week. The hotel takes no other type, so a price in another type is not for sale, and the log gets a warning. A price of 0 stops the sale in the client. A season without gold rewards still sells the gold pass, so set the price to 0 for such a season. |
| `level_price`, `level_currency` | 5, 5 | The price of the next tier, in the same currency types. A price of 0 hides the "Level up" button. |
| `xp_per_chat`, `xp_per_minute_in_room`, `xp_per_achievement`, `xp_per_game_score` | 2, 5, 50, 10 | The points for each action. |
| `example_season` | true | Adds the example season when the hotel has no season. |

The texts of the server part are in `server_locale` with the key `plugin.battlepass.<name>`.

A text names its placeholders: `{level}` in `tier_reached`, `{season}` in `season_ended`, `{player}` and `{xp}` in `xp_given`, and `{player}` in `not_online`, `gold_pass_given`, `gold_pass_already` and `unknown_player`. Up to version 2.1.0 these texts used `{0}` and `{1}`. A hotel that ran an older version keeps its stored texts, so change `{0}` and `{1}` in those rows to the new names, then type `:update locale`.

## The gold pass

A player has the gold pass for one season. It ends with the season. A player who gets it later can claim the gold rewards of every tier already reached. There are three ways to get it:

- The player buys it in the client. The client asks first and names the price that the player confirmed. The plugin takes the price with a once-only key before it gives the gold pass, so a request that is repeated after a crash never takes twice. Both purchases close 60 seconds before the season ends, so a payment never crosses the end of its season.
- Staff type `:givegoldpass <name>`. It needs the permission key `battlepass.staff`. The player may be offline.
- A website runs the RCON command `battlepass.give_gold_pass` with the player id, for example after a payment on the website:

  ```json
  {"secret": "...", "command": "battlepass.give_gold_pass", "parameters": ["42"]}
  ```

  The answer is `given`, `already_active`, `no_season` or `unknown_player`.

## Staff commands

- `:givepassxp <name> <amount>` gives points to a player who is online. The amount is 1 or more, and a season must run.
- `:givegoldpass <name>` gives the gold pass.

## Messages

| Name | Direction | Content |
|---|---|---|
| `battlepass.season` | to the client | The season, its end, the tiers with the rewards of both tracks, the price of the gold pass and of a level. |
| `battlepass.state` | to the client | The points, the tier, the gold pass, and the claimed tiers of each track. |
| `battlepass.claim` | request | A tier and a track. The answer is a `ClaimResult`. |
| `battlepass.buy_gold_pass` | request | The confirmed price. The answer is a `PurchaseResult`. |
| `battlepass.buy_level` | request | The next tier and the confirmed price. The answer is a `PurchaseResult`. |

A refused request answers with a code: `season_over`, `unknown_tier`, `not_reached`, `already_claimed`, `no_gold_pass`, `not_for_sale`, `price_changed`, `not_enough`, `already_active`, `already_reached`, `last_tier` or `reward_failed`.

`reward_failed` means that the hotel refused a reward of the claim, or did not give a gold pass that the player paid for. The log has the reason. The player can try again: a new try gives only what is still missing and takes no price twice.
