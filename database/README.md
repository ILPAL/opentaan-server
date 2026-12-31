# Database

PostgreSQL 18 schema for the game server and the admin server.

Both services share one database, so neither of them owns the schema. The
migrations in this folder do: a Flyway container applies them before either
service starts, and each service only checks at startup that the schema is
what it expects. The admin server checks its mappings against the tables; the
game server checks that Flyway has applied the migration it needs, and refuses
to start otherwise.

The game server adds earned medals to the existing character columns in the
same transaction as the match's base payment. The match and character key in
`match_payments` makes those increments once-only on retry.

## Rules

- **One change per file.** Name it `V<next number>__<what_it_does>.sql`.
- **Never edit a migration that has run anywhere.** Flyway stores a checksum
  of every applied file and refuses to start if one changes. Fix a mistake
  with the next migration.
- **Ship the migration with the code that needs it,** in the same pull request.
- **Services never run DDL.** If a service needs a table, it gets a migration
  here.
- **Expand, then contract.** Every migration keeps working with the release of
  each service before it, so the database can be upgraded before the services:
  - add a column with a default, or as nullable;
  - never rename or retype a column in place: add the new one, move the code to
    it, and drop the old one in a later migration, once no release reads it;
  - a constraint added to a table must hold for every row already in it.
- **Values the client is sent fit the client.** A column holding a value the game
  client is sent carries a check that it fits the field it is sent in, so no bug
  can store one the client cannot read.
- **Name every column.** Queries name the columns they read and write, never
  `SELECT *` or an `INSERT` without columns, so a column added later breaks
  nothing.

## Files

| Migration | What it does |
|---|---|
| `V1__initial_schema.sql` | Accounts, characters, state documents, idempotency claims, shop ledger, operators, audit trail, match history |
| `V2__economy_adjustments.sql` | Gold adjustments under four-eyes approval, enforced by constraints; the outbox for events to the game server |
| `V3__audit_trail.sql` | The audit trail: append-only, numbered and hash-chained by triggers, so no service can change an entry or place one outside the chain |
| `V4__accounts_kept_by_the_game_server.sql` | Accounts as the game server keeps them: ids handed out by the database from 1001 and players from 1, cash, a password always given, and every value within what the client can carry |
| `V5__characters_kept_by_the_game_server.sql` | Characters as the game server keeps them: what it changes about each as a column of its own, the parts it wears, when it finished the tutorial, one per account, and the JSON copies of what the client was sent dropped |
| `V6__match_payments.sql` | Matches and the base payment for every character that started one, with each payment kept once alongside its effect on the character |
| `V7__match_cards.sql` | The card offer each character saw and its chosen card, with a picked card credited at most once |
| `V8__character_friends.sql` | Friend lists and pending friend requests with stable record ids |
| `V9__character_soul_mates.sql` | Soulmate relationships, expiring invitations, and EXP and gold bonus preferences |
| `V10__soul_mate_award_weeks.sql` | The UTC week of each pair's weekly battle points |
| `V11__match_soul_points.sql` | The Soul Points each character earned from a match, saved with the payment for safe retries |
| `V12__character_mail.sql` | Character inboxes, read state, and claimable system gold |
| `V13__character_items.sql` | The items each character owns, worn or on its items page, with ids unique across characters, positions and expiries the client can show, and one item to a position |
| `V14__character_purchases.sql` | What each purchase from the shop cost, in which currency, the balance it left and the items it gave, kept when the character or account is deleted |
| `V15__bingo_inventory.sql` | Each character's bingo inventory: the bingo materials it owns, none of which expires |
| `V16__character_bingo_cards.sql` | The bingo cards each character owns, each with the reward drawn for it when it was bought, and the card a purchase sold |
| `V17__character_bingo_play.sql` | The cells filled on each bingo card, and what each completed card gave, kept when the card, character or account is gone |
| `V18__item_options.sql` | The abilities an item was given for itself, such as those drawn for a ring or the ones a bracelet comes with |
| `V19__purchase_gold.sql` | The gold a purchase gave the character that made it |
| `V20__guilds.sql` | Guilds, each with exactly one master among its members, a character in one guild at most, and when a character last left one |
| `V21__character_ranking.sql` | The ranking of characters as its last update made it, one character to a place, and when that was |
| `V22__character_rank_columns_dropped.sql` | The place and score of `V5` dropped, which nothing changed. Servers from before `V21` read them, so apply it once none of those runs |
| `V23__character_quests.sql` | The quests each character was given, how each stands, and how often each of its goals was done |
| `V24__character_quest_claims.sql` | What each claim of a quest's reward gave, with its items |
