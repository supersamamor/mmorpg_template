# ADR-008 — Earning money: what the game sells and what it never sells

| Field | Value |
|-------|-------|
| Status | Accepted (rules). Nothing in it is built yet: T-1053 to T-1060 build it and cite the rule numbers below. What is open is listed under "Not decided" |
| Date | 2026-12-26 |
| Decided by | Project owner, 2026-12-23: "i agree with all your suggestion, can you add those tasks for me?" (sell looks and convenience, never power; cosmetics and a season pass first, a subscription second, rewarded ads for players who never pay; no paid power, no loot boxes). Go for this ADR 2026-12-26: "i approve all your reco". Recommendations made here and not yet confirmed are marked **(to confirm)** |
| Applies to | The game on the branch `extend/job-based-mmorpg` (ADR-005). The template's §13 non-goal "cash shop / in-app purchases" stays true for the template until T-1053 is built |
| Builds on | Hard rules 1, 2, 10 and 11 (CLAUDE.md); ADR-004 (one account, many worlds); D-1094 (rare loot, approved: guardrail G5 and Q3 B); D-1095 / #1096 (the equipment tiers) |
| Options considered | What to sell: A power (stats, gear, rates, draws), B looks and convenience only. Premium currency: A one currency with pesos (buyable pesos), B a separate currency that belongs to the account and never meets pesos. Rare loot: A all tradeable, B boss uniques bound, cards and named weapons tradeable, C bind on equip |

## Context
What the code and the plans had on 2026-12-26 (HEAD `0c64e71`), read from the code and documents, not from memory:

- **One currency, pesos.** `currency` (engine id), `currency_name: pesos` in `balance.yaml`; one balance per character, kept with the bag
  (`InventoryState.Currency`, ARCHITECTURE §6.8). Earned from quests, NPC sales, map clear rewards and stall sales; spent on shops (the Procurement
  Catalogue sells the tier 22-35 and 35-50 gear for 1,200 to 9,500 pesos, BALANCING §16), skill costs (T-1009), storage and stall fees.
- **Pesos move between players** by trade (§6.10, currency in an offer), vending stalls (§6.18: up to 1,000,000 a unit, 5,000,000 a stall, 5% tax), guild
  storage (§6.11) and personal storage (§6.8.1, per account per world). Every one of these refuses an item marked `tradeable: false`; dropping one on the
  ground still makes it a ground item anyone may pick up (D-1094 finding, fixed by #1096).
- **So pesos buy power.** Catalogue gear, the cards and named weapons other players sell in stalls (tradeable by D-1094 Q3 B), skill costs. Anything that
  turns real money into pesos turns real money into power.
- **Outfits** (§7.5.2, T-708) are looks only: an `OutfitDef` cannot carry modifiers, effects, a price or a drop, has no item form, and belongs to a character
  (`WardrobeRules.Grant`, idempotent). §7.5.2 already says a store must keep purchases per account and deliver each to a character.
- **Accounts and worlds** (ADR-004): accounts, sessions, bans and staff are shared in one database; a character belongs to one world; "anything else that
  hangs off the account but lives in the game is per account per world" (point 4); things about the person stay account-wide.
- **Equipment tiers** (D-1095, #1096 batch A): Standard Issue (shop and starter gear), Upgraded (turn-in and quest gear), Premium (elite drops), Executive
  (the "Pro" named weapons), C-Suite (the boss uniques). A display field and an attribute budget per tier; where an item drops stays on the server.
- **No payments today.** STORE_COMPLIANCE §2 lists payments as "Not collected"; no third-party SDK is in the client. The backlog row T-709 (a cosmetics store
  for the template) is the older, smaller form of this plan.

## Decision
The game sells **looks and convenience, never power**. "Power" is anything that changes what a character can do in a fight or how fast it grows: stats,
gear, cards, refine results, EXP, drop rates, and pesos (because pesos buy those). Each rule has a number; later tasks cite it.

### What is sold
- **R1. Cosmetics.** Outfits (`outfit.*`, §7.5.2) and later other looks that have no effect on play (emotes, stall sign styles, name plates: each a new
  look-only primitive with the same "cannot carry modifiers" loader rule as outfits). Bought with premium currency in the premium shop (T-1055).
- **R2. Season pass "Performance Review"** (T-1056). A season is a track with a start and an end and two lanes. The free lane is for everybody and follows
  the ordinary reward rules. The paid lane is unlocked by an entitlement bought with premium currency **(to confirm: premium currency, not a separate store
  product; one priced product set is simpler to keep and to review)** and holds only cosmetics and premium currency. Buying mid-season grants the paid rewards
  of the levels already reached. **Pass levels are not sold.** No countdown or "last chance" pressure in the client beyond the season's end date (D-1052).
- **R3. Subscription "HMO Plan"** (T-1057). A store subscription (Google Play and Apple subscription products; the stores require it). Its perks are limits
  only, read from data (`balance.yaml`, a perk set by entitlement) where the limits are checked today:
  - more personal storage entries (`storage.max_entries`, §6.8.1);
  - more stall listings (`vending.max_listings`) **(to confirm: "more stall slots" is read as more listings in the one stall a character may open; one
    standing stall per account stays, because logging in another character already ends the stall, §6.18; the 12 listings were sized to the smallest
    phone's stall window, so D-1052 must show the window with more)**;
  - longer offline stall time (`vending.offline_limit_seconds`, 8 hours today).

  A perk never lowers a fee, a tax or a price (that would be pesos), and never touches EXP, drops or anything in a fight. On lapse nothing is deleted or
  lost: entries over the limit can be taken out but not added, a stall already standing keeps the time it opened with.
- **R4. Convenience purchases** (T-1058), with premium currency: extra personal storage entries, extra character slots (`max_slots`, 3 today, per account
  per world), a name change (through the existing name rules and moderation, with an audit row) and an appearance change (through `AppearanceDef` and the
  creation panel). Each is a catalogue entry in content with its limit. Anything else "convenient" (warp items, auto-loot, extra bag weight, faster travel)
  is **not** sold without an amendment to this ADR: those speed up farming, which is power.
- **R5. Rewarded ads** (T-1059), for players who never pay. Opt-in only: a player chooses to watch an ad for a small bonus. The bonus is granted by the
  server from the ad network's server-to-server callback (never from the client's word), capped per account per day (data), and is premium currency or a
  cosmetic: **never** EXP, drop rate, pesos or an item. **No interstitial or banner ads** **(to confirm)**. Built last.
- **R6. Premium currency packs** (T-1054). Real money buys premium currency only, through Google Play Billing and Apple in-app purchase (both stores require
  their own payment for digital goods). The price is always the store's, shown from the store's answer in the player's currency; the content names the
  product ids and how much each grants (server side), never a price.

### What is never sold
- **R7. Never sold, for real money or for premium currency, directly or through anything sold:**
  1. stats, stat or skill points, or anything with stat modifiers or effects in a fight (including consumables that heal, buff or protect);
  2. equipment of any tier: no Standard Issue gear either (it costs pesos in the game, and selling it for premium currency is selling pesos), and never
     Upgraded, Premium, Executive or C-Suite pieces;
  3. boss uniques, cards, named ("Pro") weapons, materials, or any item that a monster drops or a requisition asks for;
  4. refine success, protection from a failed refine, or a re-roll;
  5. EXP, job EXP, drop rate, kill speed, or any boost of them (the free live events' bonuses stay free and capped, `events.max_bonus_percent`);
  6. **random paid draws**: no loot boxes, capsules, gacha or mystery bundles, whether paid with real money, premium currency or ads. Everything sold
     says exactly what it gives;
  7. **pesos, in either direction** (see R8);
  8. skipping content: dungeon entries, war places, quest completions, pass levels.
- **R8. Premium currency and pesos never convert, either way.** Checked against the context: pesos buy catalogue gear, stall cards and named weapons and pay
  skill costs, so **buying pesos is power** and is not sold, not as a pack, not as a premium shop entry, and not indirectly as something sold that an NPC
  buys back for pesos or that can be put in a stall or trade (R10). The other direction is refused too: pesos cannot buy premium currency or anything in the
  premium shop. Otherwise the pesos of gold sellers get a fixed price in real money, and a "token" market (premium time bought with pesos) is the same
  conversion by another road. No such market is built.

### The premium currency
- **R9. It belongs to the account, not to a character, and across every world.** It is paid by the person, so like bans and deletion it is account-wide
  (ADR-004 point 2) **(to confirm)**. What is bought with it acts in the world it was bought in (ADR-004 point 4): an outfit is unlocked for the account on
  that world and delivered to each of its characters there, now and later (`WardrobeRules.Grant`, idempotent, as §7.5.2 asks); storage entries and
  character slots count per account per world. Entitlements bought at a store (the subscription) are account-wide.
- **R10. It has no item form and never moves between accounts.** It can never enter a trade, a stall, a drop, guild or personal storage, mail, or any message
  or event that moves pesos; it is not the `currency` of the bag and no reward type, shop or formula reads it except the premium shop, the pass, the
  convenience purchases and the ledger. Nothing bought with it can enter those either: outfits, unlocks and entitlements have no item form; if an item is ever
  sold (R15) it is `tradeable: false`, has `sell_price` 0 and cannot be dropped. **No gifting** between accounts in v1 (gifts are the usual road for stolen
  cards and laundering). T-1053 tests every one of these doors.
- **R11. It never expires** (Apple asks this of purchased currency) and is never taken by the game except by a spend the player confirmed, a refund (R17) or
  staff with a reason (R14). Each ledger row records whether the amount was **paid** (a store order) or **earned** (ads, the pass, staff); the client shows one
  balance. The order in which a spend uses paid and earned amounts is T-1053's, with T-1060's accounting questions.

### The ledger and orders
- **R12. The server grants everything** (hard rules 1 and 11). The client sends only an intent (buy entry X, request id) or a store receipt / purchase token.
  The client never sends a price, an amount or a result. The server checks the receipt with the store's server API (T-1054), grants, then acknowledges or
  consumes the store purchase. A fake verifier is used locally and in tests; no test calls a real store.
- **R13. Every grant and every spend is one row in an append-only ledger**: account, world where it applies, kind (grant, spend, revoke), amount, paid or
  earned, reason (store order, ad reward, pass, staff grant, staff revoke, refund, purchase of a catalogue entry), the order or request id, the balance after,
  the staff member when staff did it, the time. Rows are never updated or deleted; a correction is a new row. The balance never goes below zero (a database
  check). **An order never pays twice**: a store order id, an ad callback id and a client request id are unique per source, and the second arrival of one
  answers with the first result and grants nothing. A spend and the delivery of what it bought are **one transaction** (hard rule 10): both or neither.
- **R14. Staff** read an account's balance and ledger in the admin API and panel, and may grant or revoke with a written reason (support and refunds).
  Every such command is an audit row (ARCHITECTURE §12.3) and a ledger row.

### Content validation
- **R15. The premium catalogue is an allow-list, checked at load** (a missing or wrong entry is a load error, hard rule 5). A premium catalogue entry, a
  paid pass lane reward and an ad reward may grant only: outfits and other look-only primitives (R1), premium currency, the account unlocks of R4, and
  the pass entitlement. If a later amendment allows an item, the loader refuses one that has stat modifiers, effects (use, worn or trigger), card slots,
  refining, a tier above Standard Issue (#1096's tier field), a `sell_price` above 0, `tradeable: true`, or that appears in a drop table, a requisition,
  an NPC shop or a recipe. A test reads every premium entry against these rules (T-1055, T-1056, T-1058, T-1059).

### Rare loot and real-money trading (D-1094 G5, Q3 B, approved)
- **R16. Boss uniques (C-Suite) are bound to the finder** (`tradeable: false`): no trade, stall, guild or personal storage, and (#1096) no drop on the
  ground that another player could pick up. **Cards and named weapons (Executive) stay tradeable**, as do the lower tiers, so a small server keeps a market;
  the Aguinaldo Envelope stays tradeable as a gift. Why this stops most real-money trading of power: the strongest gear cannot change hands at all, so no
  amount of pesos bought from a gold seller reaches it; what can change hands is bounded by D-1094's ceiling (a whole rare kit at most +50% kill speed and
  -30% damage taken against the tier kit) and by the stall limits, tax and `[stall]` / `[trade]` logs (§6.10, §6.18). The game itself never sells pesos (R8),
  so it does not compete with gold sellers or legitimise them. Buying or selling pesos or items for real money outside the game is against the terms
  (T-1060 writes them) and policed with those logs; staff act on accounts.

### Refunds and chargebacks
- **R17. A refund revokes what the order granted, never below zero.** A store refund or chargeback (Google voided purchases, Apple's refund notification)
  revokes through the ledger by the order id (idempotent: a second notice does nothing). Premium currency: what is left is taken, down to zero, never
  negative; a shortfall (already spent) is written on the revoke row as unrecovered and flagged for staff, who decide (for example, after repeated
  chargebacks, restrict further purchases or act under the terms). Things bought earlier with the currency are not taken back automatically. A store
  entitlement (the subscription) ends with the refund. The player is told what was revoked.

### Open items for T-1060 (compliance), not decided here
- **R18.** Age and minors: the stores' rating questionnaires (in-app purchases: yes; ads: yes once T-1059 lands), whether to limit spending or ads for young
  players, and the stores' family programmes if a younger rating is aimed at. Region: consumer refund rights, tax on digital sales (Philippines and every
  country the stores sell in), business registration and the stores' merchant and tax forms. Privacy: purchase records stored (what, why, how long; kept after
  account deletion only as the law requires, without the rest of the account), the new Data safety and privacy label answers, the privacy text, and an ad
  SDK's device identifiers and consent. **No legal advice is given here**: T-1060 writes the checklist of questions for an accountant or lawyer.

## Consequences
What each task must do (and cite):

| Task | Must |
|------|------|
| D-1052 screens | Show only R1-R6 for sale; the store's price, restore purchases, no pressure timers (R2); the HMO Plan perks as limits (R3) and the stall window with more listings; ads as an opt-in offer with its daily cap (R5); name the premium currency |
| T-1053 ledger | R9-R14 and R17's revoke: account-wide balance, append-only ledger, unique order and request ids, spend plus delivery in one transaction, balance never negative; tests that the currency cannot enter a trade, stall, drop, storage or any peso message (R10); staff read, grant and revoke with audit; the engine id and its terms in VOCABULARY |
| T-1054 billing | R6, R12, R17: store verification on the server, consume or acknowledge after the grant, refund and chargeback notices revoke |
| T-1055 cosmetic shop | R1, R10, R15: extend the existing shop mechanism, allow-list validation, delivery per account per world to every character |
| T-1056 pass | R2, R15: paid lane cosmetics and premium currency only, no level sales, mid-season purchase grants earlier levels |
| T-1057 subscription | R3: perks as limits from data, no fee, tax or price change, nothing lost on lapse |
| T-1058 convenience | R4, R15: the four unlocks only, each with its limit |
| T-1059 ads | R5: server callback, daily cap, reward never power, opt-in only |
| T-1060 compliance | R18, and the STORE_COMPLIANCE, privacy and refund procedure for what T-1053/T-1054 store |
| #1096 rare loot | R16: uniques bound, the dropped-bound-item hole closed, no rare in any premium entry (R7.3, R15) |

- STORE_COMPLIANCE §5's note "an item bought with real money must then be marked not tradeable" is met more strictly: nothing bought has an item form (R10).
- ARCHITECTURE §6.8 points here; §13's "cash shop / in-app purchases" non-goal is lifted for this branch by this ADR, once T-1053 is built.
- No vocabulary term is added by this ADR: it introduces no id. T-1053 adds the premium currency's engine id and display-name field (recommended:
  `premium_currency`, `premium_currency_name` in `balance.yaml`, beside `currency_name`) and the ledger's reason terms.

## Not decided
- The premium currency's display name and the price tiers (D-1052, T-1054).
- Whether the pass is also sold as a store product (R2 recommends premium currency only).
- Gifting between accounts, a family or shared purchase, and premium items that can be traded: all refused for v1 (R10).
- The spend order of paid and earned amounts (R11, T-1053 with T-1060).
- Everything under R18.
