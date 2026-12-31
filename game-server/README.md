# Game server

.NET 10 TCP server for the TAAN game client. Clients connect on port 2180.

## Projects

| Project | What it holds |
|---|---|
| `src/OpenTaan.Transport` | Framing, encryption and handshake keys. No game logic, no database, no hosting. |
| `src/OpenTaan.Protocol` | Packet codecs: the bytes inside a frame, read and written by hand. No framing, no game logic, no database. |
| `src/OpenTaan.GameServer` | The executable: the listener, one session per connection, the packet dispatcher, the handlers, and the stores. Accounts and characters, with whether each has finished the tutorial, are kept in PostgreSQL by the code in `Storage`. The client's tables, in each form the server reads, and the commands that identify and convert them, are in `DataSub`, which depends on `OpenTaan.Protocol` alone. |
| `tests/OpenTaan.Transport.Tests` | Framing, the packet cipher, the seed schedule and handshake keys, including hostile input. |
| `tests/OpenTaan.Protocol.Tests` | Each codec's bytes, built from invented values, and hostile bodies: forged counts, broken text, leftover bytes. |
| `tests/OpenTaan.GameServer.Tests` | Sessions on real loopback sockets: the login flows, and every way a connection is refused or closed. |
| `tests/OpenTaan.GameServer.Storage.Tests` | The stores on a real PostgreSQL 18 with the real migrations: one contract that the in-memory and the PostgreSQL stores both pass, what a match and its picked cards pay kept once however many keep them at once, what only the database refuses, and the check of the schema at startup. Skips with no PostgreSQL to use, except in CI. |
| `tests/OpenTaan.Conformance.Tests` | The reference sessions and the declared layouts, and the sessions played against real connections. Skips when the contract is absent. |
| `tests/OpenTaan.Architecture.Tests` | Dependency rules between projects, enforced as tests. |

More projects are added as the port reaches them, such as `OpenTaan.Game` for the
handlers and game state. Until then the PostgreSQL code lives in `Storage`, and an
architecture test keeps the database driver out of every other part, which works
through the stores' interfaces.

## Packet codecs

Each packet is a record with a `TryRead` for bodies and a `Write`. Reading never
throws on bad input and never trusts a length: a body that is short, carries the
wrong packet, declares more than it holds, or has bytes left over is refused with
a `PacketError`. Credentials are held in `Secret`, which prints as `***`, so a
logged packet does not carry its password with it.

Each packet names itself once, as the client does, in `[WireClass("…")]`; the
name may contain underscores that its C# name drops. The registry id that leads
its bytes is computed from that name by `RegistryIds.Of`, never written down.

Codecs are added one stage of the protocol at a time and written by hand, not
generated from the reference data, so only the layouts this server implements
appear here. So far: the handshake, the account and login packets, the
character packets for creation, name checks, selection and deletion, and the
packets for cash, the channel list, channel moves, entering and leaving the
lobby, the lobby's player list and its changes, the picture the client sends
of a character, the reports it sends while it plays the tutorial, the play time
it is allowed, and the room packets: creating, entering, quick-joining and
leaving a room, the room as a player is sent it, with its slots and its host,
the changes a room is told of, the lobby's room list and the players in a room,
what players do in a room: being ready, changing team and weapon, the host's
options, opening and closing slots, and expelling a player, and a match, a
mission's or one between teams: starting it, how each character starts, loading it,
a mission's levels and its enemies' turns, its turns (a shot,
every kind of step in it and the effects its weapon leaves, a shot played back, the end and start of a turn, a
pass, a walk, a place, a fall and a ghost), its items and ghosts (an item used, the
items a shot spent, an item thrown away, an item in use taken off, a box caught, a
bonus, and where a ghost is sent), giving up, a player leaving it, its end and the
result screen's cards.

A room travels two ways: as a record, which the client sends to create a room
and is sent with each room it enters, and field by field in the lobby's room
list, where a mask names the fields present and they come in an order of their
own. Every room has eight slots, sent all together and in order, because the
client finds some of them by their place in the list; a slot index or a team the
client would use as an index without checking can be neither read nor written,
and the same holds for the slots a team change moves and a slot opened or closed.
A request the server answers even when it refuses it, the host's options, is read
whatever values it carries, so that a refusal is answered rather than closing the
connection.
Each request to create, enter or quick-join a room ends with the client's report
on its own code, which is read and kept but not checked: checking it needs data
from the client's own files.

A shot is read in full, every step of every kind in its first list and every
effect its weapon leaves in its second, and written back exactly as it came, an
effect's two values bit for bit as the floats the client keeps them as, because the server passes it to the other clients unchanged:
a body the codec cannot read is refused rather than passed on to clients that would
read it unchecked. A shot's slots are read as they come, since a mission's enemies
sit in slots of 100 and more; every packet that names a player's character refuses
a slot outside the room.

The item packets are passed on unchanged too, so they are read in full and written
back as they came. A box caught and a bonus each carry the catch as a step of the
catching kind, and the end of a turn, a box caught and a bonus read a change to a
team's gauge the same way. The client looks up a team's item lists by the team an
item packet names without checking it, so that team is one of the three team
numbers, or 0xFF where the client skips a team it is not given.

A match's result and its result screen's cards always carry eight entries, one for
each slot, because the client reads eight of each without checking how many came.
A start lists one entry for each character, no two for the same slot, since the
client looks them up by slot. A result card is a class of its own for each kind of
reward, and also carries its kind as a number, which the codec derives from the
class instead of holding it twice.

Some packets carry data in the client's envelope (`DataEnvelope`): a signature, a
checksum, and contents that may be compressed, scrambled with a key, or both. The
channel list is one, holding a tree of nodes shaped like XML (`DataNode`). Every
form is read, because the client compresses what it builds when that saves space;
the server writes envelopes uncompressed, as the client has always been sent them.
Reading takes a size limit and checks it against the declared size before
allocating anything, stops decompressing at that size, verifies the checksum, and
refuses a tree nested deeper than 32 levels.

## Connections

Every connection gets a session of its own, running as tasks rather than on a
thread: a read loop that answers requests one at a time and in order, and a
write loop that is the only code sending on the socket. A handler queues its
reply and never waits for the network, so a client that stops reading costs its
own connection and nobody else's.

On the game connection, the server speaks first, with the handshake, and every
frame after it is encrypted. What the session does with a packet is a table written out in
`PacketDispatcher`:

| The packet | What happens |
|---|---|
| Has a handler | Decoded and handled. A body that cannot be decoded closes the connection. |
| Is a request whose layout is not settled and whose contents are not needed (the first packet on the login connection) | Answered without being decoded. |
| Is sent without expecting an answer, and is of no use yet (the heartbeat, telemetry) | Dropped. |
| Anything else | Logged by name and the connection is closed. |

Closing is deliberate. The client never re-sends a request, and some of its
screens stay locked until their reply arrives, so a request left unanswered is
lost for good; a closed connection is something the player at least sees. For
the same reason a frame that cannot be read, a reply that would not fit the
client's receive window, and a client that stops reading all end the connection
instead of being skipped.

The client checks or creates an account on one connection, closes it, and logs
in on another, so accounts belong to the server rather than to a connection.

An account keeps only a hash of its password. The client never sends the
password itself: it sends 32 hex digits of an MD5 of it, the same text when it
creates the account and at every login, and that text is all a login needs. The
server keeps a PBKDF2-HMAC-SHA256 hash of it instead, with a random salt for each
account and `Accounts:PasswordIterations` rounds, 600,000 by default and at the
least. The stored value names its scheme and its rounds
(`pbkdf2-sha256$600000$<salt>$<hash>`), so raising the setting applies to new
accounts at once and to each older one at its next login with the right
password, and no stored password stops matching. A hash takes a noticeable
fraction of a second by design, so at most half the processors' worth run at
once, an address already taken is answered without one, and a login that
creates no account hashes nothing.

An account is live on one connection at a time. A login naming one account in
both of the client's slots, or an account another connection holds, is refused
as already in the game, and the client returns to its login form; the
connection already playing is left alone. An account is freed when its
connection closes. A client that vanishes without closing, after a power cut
say, holds its account until the idle timeout (three minutes by default) closes
its connection.

On lobby entry the server advertises `messenger`. Its address and port are
`Channels:Server:PublicAddress` and its port when that is set. Otherwise they are
the address and port the player's own game connection arrived at, which that
client can reach again. The stock client opens a second TCP connection there and
sends `PqLoginAgent` in a plaintext frame. The server links it to the live game
connection using the account, selected character, private player id from login,
and peer address. The client ignores the answer and tries again a minute later, so
the server logs each refused login with its reason. One messenger can be attached
per game connection. Closing the game connection closes its messenger. What the
messenger does with a packet is a table too, in `MessengerDispatcher`. A packet it
does not name is dropped rather than refused, as the client also sends its
keepalive and copies of game broadcasts there, and a body that cannot be decoded
closes only the messenger. Friend requests, accept or decline, delete, block, and
unblock go through the messenger.
The client sends no other friend request until one is answered, and only an answer
or a restart ends that wait, so every friend request is answered, as failed when
it cannot be carried out. The client has messages for a name no character has and for
a friend the player has already, but none for a request the other player refuses:
that one is told as failed too, with whom it was made to. The game connection
carries the initial friend roster and subsequent presence updates.

The state button on the friend panel hides a player from friends, also through the
messenger. Every character of that login then shows as offline to its friends,
with no location, until the player shows itself again, logs out or selects other
characters. Soulmates still see it and whispers still reach it. The answer goes on
the game connection, after any roster sent before it: the client shows its player
as visible whenever its roster starts over, so a later roster is followed by a
reminder that the player is still hidden.

Viewing another player's info, from a player list or the friend list, goes through
the messenger too. Any character can be viewed, online or not and hidden from
friends or not: its whole record and its look, as kept. The client asks one at a
time and sends no other request until the answer arrives, so every request is
answered once, as not found when there is no such character or it cannot be read.
The answer goes on the game connection, which the client takes it from as well, so
it arrives even if the messenger is lost meanwhile. Each answer opens or closes the
client's view of the player, so none is sent unasked. It names the character's guild,
and shows its place in the [ranking](#ranking) from level 71. The line for a team of
the league stays empty, as there are no teams.

Mail is kept per selected character. Player letters can reach offline characters.
Postage is 100 gold for a normal letter and 200 for a love or battle letter.
After the messenger logs in, the game connection receives an inbox for each
selected slot. New deliveries refresh the online recipient's inbox, and both
read state and deletions survive reconnecting. System mail can carry gold
through the game server's internal delivery service. Postage and delivery
commit together, as do accepting a gold letter and crediting its gold.

Soulmate invitations, replies and removal also use `messenger`. Each character
can have two soulmates. Invitations expire after two minutes and both sides of
an accepted relationship are stored together. The lobby restores saved soulmates,
their presence, and persisted soul-point balances and bonus preferences. The day two
characters became soulmates is shown in the time zone of the host, as
[every other time](#items-and-the-shop) is. The game connection accepts changes to the
EXP and gold bonus preferences.

When both soulmates finish on the same team, their shared total and weekly
counters gain `Rewards:SoulMateWinPoints` for a win or `Rewards:SoulMateLossPoints`
for a loss. Both characters receive the same amount in their personal Soul Point
balance for each qualifying soulmate.
The pair and both characters are credited together once per match. The client
gets its new personal balance as soon as the payment is kept. A week starts on
Monday at 00:00 UTC. The stock client shows the shared counters when it starts a
fresh process and loads its soulmate list.

## Characters

An account has one character, as in the client, which offers to create one only
for an account without. Names follow the client's own rules, 4 to 16 characters
from its Latin and Vietnamese set, and two names that differ only in case are one
name. Checking that a name is free and taking it are one step, so of two players
creating the same name at once, one gets it.

The client stores the characters a creation or deletion answer carries at the
account slot the answer names, without checking it. A slot the connection does
not hold is never echoed: the answer goes to slot 0. A selection or deletion
naming a character the account does not own is refused, and since a selection's
answer cannot say no, that one closes the connection. A new character keeps only
the appearance parts the client's creator offers (`Characters:CreatorParts`), so
a modified client cannot give itself items or a partner at creation.

## Items and the shop

Each character's items are kept in PostgreSQL, in three inventories: what it wears, one
item to each of the 16 parts of its appearance; its items page of 80 places; and its
bingo inventory, which holds its bingo materials, such as gems, one stack to each. The
client is sent all three when the player selects the character. It lists the bingo
inventory in the player's information and offers no way to move or throw away what is
in it.

- **Expiry.** An item bought for some days expires when they are over. The client
  looks for expired items on its own clock when the player opens their information,
  in the lobby, a room or the shop, and asks about them; the server takes them away
  and tells the client which went.
- **The shop.** A buy names a row of the client's shop table and the price the client
  shows. The server sells what the row says, for gold or league money, which are the
  character's, or for cash, which is the account's, and refuses a price that is not the
  row's. Several of an item that never expires join a stack of that item on the items
  page. A bingo material a row gives, such as the gems most rows paid in cash give with
  their item, goes in the bingo inventory, whatever inventory the client names for it,
  and joins the stack of the same material. A row may also give gold at once, as most rows
  paid in cash do: it is the character's, in the same transaction as the purchase, and a
  buyer who wears a necklace that has not expired gets a tenth more of it on a cash
  purchase. The item table (`Items:DefinitionsFile`)
  says which items are bingo materials, so the shop needs it. With no shop table
  (`Shop:CatalogFile`) the shop sells nothing. A row for characters of some level and
  up is refused to a lower one.
- **Bingo cards.** A row may sell a bingo card, which the client's bingo card table
  (`Bingo:CardsFile`) describes; without that table the shop leaves those rows out. A
  character has 10 cards at most. What a card gives is drawn when it is bought and kept
  with it, as the client shows it before the player claims it. The player picks a gem or
  a ring, the client picks an empty cell that takes it, and the server fills that cell
  with all it requires, taken from one stack. A card is complete once it has as many full
  lines as it takes and every ring cell is full. Claiming gives the reward, takes the
  card and records both, in one transaction: an item goes on the items page, or in the
  bingo inventory if it is a bingo material. With no room for the item the card stays, to
  be claimed later. The client shows no message for a refused fill or claim, so the
  server's log is where the reason is.
- **Rings, bracelets and necklaces.** An item the shop sells or a bingo card gives comes
  with abilities if the item table (`Items:DefinitionsFile`) has groups of abilities for
  it: it is given one of each group, and for an empty group one more of its own, never
  the same one twice. Every ability of a group and every value in its range is as likely
  as another. They are kept with the item and never drawn again. An item that has none,
  given before the server drew them, is given them once, when its character is next
  selected. The server sends them with the item, and those of what a character wears with
  its slot in a room, so that every other player's client has them.
  - A ring's are drawn from many, such as more damage or a better form of one weapon, and
    the client applies them itself. Two of them only shorten what its wearer's turns take,
    by which the server orders the turns; see [Matches](#matches).
  - A bracelet or a watch always has the same ones: a bonus to what a match pays, which
    the client only describes and the server pays. See "What accessories pay" under
    [Matches](#matches).
  - A necklace gives its wearer a fourth item slot in a match, which the client adds
    itself, and doubles the gold of its result card. It also adds a tenth to the gold a
    cash purchase gives. The better necklace makes its wearer's room a Super room; see
    [In a room](#in-a-room).
- **Sets of clothes.** The item table says of each piece of clothing whether it is normal
  or premium, and wearing several of one kind gives bonuses, which the client's item
  option table (`Items:SetBonusesFile`) holds. As the client counts them, each of a normal
  set's six bonuses takes one piece more, from one to six, and a premium set's take 1, 2,
  2, 3, 4 and 4 pieces. Of two bonuses that change the same thing only the first counts, a
  normal set's before a premium one's.
  - The shooter's client adds what its own set does to its shots. Everything else, such as
    how far a character walks, the clients read off the character's slot in the room, so
    the server sends the set's bonuses there, before the abilities of the items.
  - The client leaves two to the server, which gives them as a match starts, a mission too:
    more health than `Matches:StartingHp`, and a gauge of the special shot that starts
    partly filled, once.
  - With no option table the server gives none of these.
- **Moving and throwing away.** The player drags items between the items page and the
  parts they are worn as, puts them on and takes them off, and throws a whole stack
  away. Everyone who sees the character is shown what it wears now. An item is worn only
  as the part the item table makes it for: a move that would put one on another part,
  either item of a swap, or a purchase to wear it there, is refused. One that was worn so
  before the server checked stays until it is taken off, and gives nothing. With no item
  table the server takes the client's word.
- **Using an item.** Two kinds of items do something when used, which takes one of their
  stack. One renames its owner's character: the new name follows the rules of a new
  character's, and the item is used only if no other character has the name. The client
  then says the name has changed and quits when the player presses OK, so the player
  logs in again under the new name. The other gives the character Soul Points, as many as
  the item says, unless the character would then have more than 10,000. Which item is
  which comes from the client's item table (`Items:DefinitionsFile`). Without it every
  item a player uses is refused, as is an item that has expired.

Gifts and lottery tickets are not there yet.

The times the client is shown, such as when an item expires, are in the time zone of
the host the server runs on: the client shows them as they are sent, and the protocol
names no zone. A container keeps UTC unless its `TZ` is set, as
[the client data README](../client-data/README.md#with-docker) shows. The server
compares instants, so a change of the clocks, such as the end of summer time, never
makes an item expire early; until the client connects again, only the times it shows
are off.

[`client-data/README.md`](../client-data/README.md) explains how to give the server the
five tables it reads from the client's files, the files of the client's missions, and the
commands that identify and convert them.

## Guilds

A player founds a guild from the client's guild panel, invites others into it, and
sees who is in it, who is online and where. A guild is its first character's: the
client has no guild for the second character of a connection, so that one can be
seen in a guild it joined before, but not invited into one.

**Founding and joining.** Founding takes a level (`Guilds:MinimumLevel`) and gold
(`Guilds:FoundingCost`), which is taken with the guild made or not at all. A name has
4 to 18 characters, from those of character names, and two names that differ only in
case are one name. A guild holds at most `Guilds:MostMembers`. A character that leaves
by its own choice waits `Guilds:RejoinWait` before it can join another; one that was
expelled need not, and either may found one at once. The client's messages state the
shipped level, gold and three days, and go on doing so when the settings differ.

**Grades.** The client lists the members under three groups, whose names are settings
(`Guilds:GroupNames`):

| Grade | May |
|---|---|
| Master, exactly one | Everything: invite, expel, change grades, change the notice, and hand the guild over |
| Officer | Invite, expel members, change the notice |
| Member | Nothing of these |

Expelling and changing a grade also need a higher grade than the other member's. A
master who hands the guild over becomes an officer. A master cannot leave the other
members before that, and is answered with the client's message that a master cannot be
expelled, the nearest it has. The guild closes when its last member leaves.

**Invitations.** The client asks its player about an invitation in a dialog, and drops
the dialog unanswered when it changes screen. So the server keeps each player's
invitations, one for each guild, until the player answers or logs out. It asks about
the first alone, and again in every lobby or room the player comes to. During a match
and on its result screen it asks nothing, and tells a player nothing in a dialog but the
answers to its own requests: the panel shows the rest, and an expelled player's guild is
gone from it. Whether the guild has room, and whether the player left another too
lately, is found when it accepts, and both sides are told.

**What members are told.** A member is sent its guild on its first lobby entry, and
from then on whatever changes: members, grades, names, levels, the notice, the guild's
place and points, and who is online, in the lobby, a room or a match. A player who hides
from friends is not hidden from its guild. The client fails on some of these while it has
no guild, so they are sent only to connections shown one, all on the game connection and
in order. A player in no guild is told so on its first lobby entry, as the client would go
on showing the guild of a character played before. A guild's name shows in profiles,
lobbies and rooms. The client shows no guild names in the friend list, so none is sent.

**Chat.** A line typed to the guild goes to every other member online. The client shows
its player's own line as it is typed, in a guild or not, so the speaker is sent no copy,
and one who is in no guild is sent the client's general error, as nobody got the line.

**Requests.** Everything a player asks about guilds goes through the messenger. The client
sends one request at a time and waits for its answer, so each is answered once, whatever
fails, on the game connection.

Guilds earn points from matches; see [Matches](#matches).

## Ranking

A player opens the ranking from the lobby, with its button or the K key. The client has
both only when its own server file turns the ranking on.

**The order.** The higher level comes first, then the more experience, force medals, kill
medals and support medals, in that order, and of two characters with as many of each the
older. The level follows from the experience, so medals decide only between characters
with exactly the same experience. Every character is ranked, from level 1.

**Updates.** The characters are ranked again once a day, at 3 in the morning, as the
client's page says. For an update every hour, on the hour, set `Ranking:UpdateEvery` to
`01:00:00`. The page still says 3 in the morning then: that text is the client's own, and
does not follow the setting. The time is that of the host's clock, which a container keeps
in UTC unless its `TZ` is set, as [the client data README](../client-data/README.md#with-docker)
shows. Where the clocks change at 3 in the morning, the update is made as they go forward,
and only the first time they show 3 as they go back.

Until the next update a character's place, level and experience in the ranking stay as they
were found, so the order always agrees with the numbers beside it. The change of place is
the one since the update before. A character made since has no place yet, and one that is
deleted leaves its place empty. A server that starts makes the update that was due last,
unless it was made already, and one whose computer slept through an update makes it within
a minute. An update that fails is logged and tried again a minute later.

**The page.** It opens with the player's own place, on the page that place is on, ten
characters to a page. The client asks for pages past the end, from its button for the last
page and from the one that goes on, and is shown the last. How many pages there are is
sent with each, as an update can change it while the page is open. A search, by name or by
place, shows the page the character is on and marks its row; the page is sent first, since
the client marks the row without checking that it has it. A character that is picked is
shown with the level, experience and place it was ranked with, and its medals, looks and
guild as they are now.

**Teams.** The client can rank the teams of a league as well, on a tab it has only when its
server file turns the league on. There are no teams, so it is told of none, and a search
for one finds nothing.

The client asks on the messenger, and is answered on the game connection. A ranking that
cannot be read is logged and answered with nothing to show. Below level 71 the client says
"not ranked" in profiles and in the player's own panel, whatever place the character has;
its ranking page has no such limit.

## Quests

What quests there are is up to the host: the client has no list of them, and shows the
texts, goals and rewards the server sends. They come from the file `Quests:File` names.
The one in this repository, [`quests.json`](src/OpenTaan.GameServer/quests.json), offers a
daily check-in, three more daily quests and nine that are done once, in Vietnamese.

**Getting quests.** A character is given every quest its level allows, once it has claimed
the one before it, if there is one. That happens when it enters a lobby, claims a reward,
reaches a level or finishes a match. A daily quest is given once a day, from midnight on the
host's clock. One left undone stays and is not doubled, and a day missed gives nothing. The
player may drop a quest, a daily one only from the day after it was given: it comes back
the next day and starts from nothing.

**What counts.** A match counts for those who play it to the end, once, in the same
transaction as its pay. One who leaves or gives up gains nothing.

How often is `times` for every goal but the points and the level.

| Goal in the file | What it asks for |
|---|---|
| `playMatches` | Matches played, or won with `mustWin`. With a `mode` (`items`, `noItems`, `captainItems` or `captainNoItems`) or a `teamSize` only matches between teams, both teams of that size. With neither, missions too, and a cleared one is won. |
| `playMap` | Matches between teams on a `map`. A random pick counts both as the pick, 200 to 203, and as the map it drew. |
| `playWeapon` | Matches with a `weapon`, 0 to 11. The random pick counts as the weapon it drew. |
| `playWithFriend` | Matches with a friend on either team, who also plays to the end. Each must have the other as a friend. |
| `kill` | Other players killed, and enemies in missions. |
| `catchItemBoxes` | Item boxes caught between teams, `by` a `shot` or a `ghost`. |
| `earnGuildPoints` | `points` earned for the character's guild. |
| `reachLevel` | A `level`, by the character's own, so one reached before counts at once. |
| `showEmotion` | An `emotion` (`tell`, `smile`, `cry`, `love`, `ooh` or `think`) shown by several `players` together in a waiting room. |

An emotion is a word in a line of room chat, such as `:)` for a smile. Only the client knows
the words, and it reports an emotion once enough characters have shown it within two
seconds, at most every three minutes. The server checks that so many characters are in the
room and that their players have just spoken. A player with two characters counts as two.
The client adds up the emotions of all its quests, so a file should not have two such quests
open at once.

**Rewards.** A quest gives all its `rewards` and, where it offers `choices`, the one the
player picks. They are experience, gold, experience that rises with the character's level
(`levelExperience`), and items, which need the item table (`Items:DefinitionsFile`). The
reward, the quest claimed and a record of both are kept in one transaction, so a claim pays
once. When the items do not fit, nothing is paid and the quest stays. A daily quest pays
twice over to a character that wears a necklace that has not expired.

The client opens its window of quests by itself when a quest is finished, in the lobby or a
room. Once the player closes it, it stays closed until another quest is finished. The
check-in has no goals, so it is finished as it is given and opens the window on the lobby
entry that gives it.

**Writing the file.** Each quest has an `id`, a `title`, a `description` and its `rewards`
or `choices`. `daily`, `after` (the id of the quest before it), `minimumLevel` and `goals`
are optional, but only a daily quest may have no goals.

```json
{
  "quests": [
    {
      "id": 301,
      "title": "Ba trận thắng",
      "description": "Thắng 3 trận 2 đấu 2.",
      "minimumLevel": 5,
      "goals": [ { "kind": "playMatches", "times": 3, "mustWin": true, "teamSize": 2 } ],
      "rewards": [ { "kind": "gold", "amount": 1000 }, { "kind": "levelExperience", "amount": 200 } ]
    }
  ]
}
```

A file holds up to 64 quests, each with up to 8 goals, 8 rewards and 8 choices, a title of
40 characters and a description of 200. The server does not start with a file the client
could not show, and says which quest is wrong and why. What a character has done is kept by
the quest's id, so give a new quest a new id. One taken out of the file is no longer shown,
and is there again, as it was, if it is put back.

The client's quests can also ask a player to buy an item or to collect letters. The server
offers neither.

## Channels and the lobby

The channels are configured (`Channels`), all served by this server: a move to
one is answered as entered, and the player stays on the connection it already
has. The client lists them under one group, which it calls a server, and shows
how full each is; a full or closed channel is refused, and the client does not
try one it is told is either. Channels have no level range. Checking that a
channel has room and taking the place are one step, so two players cannot both
take its last place, and a place is freed when its connection closes.

The client is told an address for the channels, which it would connect to only
to move to a channel on another server. It is `Channels:Server:PublicAddress`
when set; otherwise the bind address when that names one; otherwise the address
of the network interface this machine sends from, which is right on a local
network but not behind a router or in a container. The address and how it was
chosen are logged at start-up.

A lobby entry goes to the channel the connection moved to, or the first one when
it moved nowhere. The player is listed everyone in that lobby, itself included,
and everyone already there is told it came in; when it leaves, by leaving the
lobby, by moving to a channel or by its connection closing, everyone left is told
it went. The client adds a player for every add and removes one for every removal
without checking what it shows, so each player is added once and removed once,
and listing a lobby, adding a player and telling the others are one step under
one lock. A lobby too large for one frame is listed in as many frames as it
needs. The lobby also lists its channel's rooms; see the next section.

Cash is the account's, and starts at `Accounts:Start:Cash`; a cash request for a
slot the connection does not hold is answered for slot 0, as the character
requests are.

On entering the lobby the client sends a PNG picture of each selected character.
It is kept only when `Portraits:Folder` is set (Development sets `portraits`),
as one file per character named by its id; a picture of a character the
connection has not selected is dropped, and one that is not a PNG file is kept
apart with a `.bin` extension.

## Rooms

From its channel's lobby a player creates a room, enters one, has one picked for
it, or leaves; a room belongs to one channel. Every room has eight slots on two
teams, the left two columns of the client's room screen against the right two. A
connection plays one character per account it logged in with, one or two, and its
characters always sit together on one team. Every slot they take carries the one
player id the connection's login was answered with, since the client tells its own
slots, and the host's, by that id.

- **Creating:** the request is checked as the client's own create dialog checks it
  (a name, a password when one is asked for, a game mode the room's type allows),
  and the server sets the rest: the status, the player counts and the map. The host
  takes the first slots of the first team. A mission room keeps the second team's
  slots closed: that side is the mission's own enemies, which every client plays
  from its own copy of the mission. A channel
  holds at most `Rooms:MaxPerChannel` rooms. Room numbers rise from 1 and a freed
  one is not given to the next room at once.
- **Entering:** the player sits on the team with fewer characters when all of its
  characters fit there, otherwise on the other team. When neither team can take
  them all, it is refused: as full when the room has fewer free slots than it has
  characters, and for lack of a slot when they are free but split between the
  teams. A wrong password, a room in another channel, and a player already in a
  room are refused with the client's own reasons.
- **Quick join:** the fullest waiting room in the channel that has no password,
  plays no mission and can seat all of the player's characters together, and of
  those the lowest numbered.
- **Leaving:** leaving, or the connection closing for any reason, frees the
  player's slots, and everyone left is told. When the host goes, the player in the
  lowest slot hosts, and the room is told that player is not ready before it is told
  who hosts. The last player out closes the room. A lobby entry or channel move
  from a room leaves the room first.

The client sends none of the four requests while one is unanswered, so every one
is answered exactly once, refusals included. The lobby is listed its rooms on
entry, never with their passwords, and is told of every room that opens, changes
or closes. One lock covers every room, so two players cannot both take a room's
last slot, and a player entering a lobby as a room opens sees it exactly once.

### In a room

While a room waits for its match, its players act on it, and everyone in the room
is told of each change, the player acting included. The client waits for an answer
to none of these requests but the host's options, so a request the rules below do
not allow is dropped, and logged. Each change is one step under the rooms' lock, so
everyone is told the same changes in the same order, and a player entering at that
moment sees each change exactly once: in the room it is sent, or after it.

- **Super room:** a room whose host wears the better necklace, on any of its characters,
  is a Super room: the lobby lists it above the others with its own icon, and the room has
  another background. It follows its host: it changes for everyone when the host puts the
  necklace on or takes it off, or another player becomes the host, and a necklace that has
  expired does not count. A match keeps the grade its room had when it started, and in a
  Super room, missions included, it pays everyone who plays to the end a tenth more of its
  own experience and gold, rounded down. The result shows that as an accessory bonus, as
  the client has no picture for a Super room.
- **Ready:** a guest is ready to start, or no longer, with all of its characters.
  The host starts the match instead, so it is never ready.
- **Team:** a player moves to the other team when that team has an open slot for
  each of its characters, taking the lowest ones; not in a mission room, whose
  players are all on one side, and not while ready.
- **Weapon:** a player picks the weapon each of its own characters takes into the
  match. Any weapon is kept as the client sends it, its random pick included: the
  weapons come from the client's own files, and each match draws what a random
  pick is played as.
- **Options:** the host changes the room's game mode, chances and map, or a mission's
  difficulty, within what the client's options dialog offers: in a room of teams a
  map the client lists for the channel's mode (`Rooms:MapsByChannelMode`), its
  random picks included, which stay as picked until the match decides them; in a
  mission room one of the missions the client lists (`Rooms:Missions`), at a
  difficulty from 0 to 2. The host's dialog waits
  for an answer, so a refused change is answered too, with the room as it is, to
  the host alone. The lobby is told of every change.
- **Slots:** the host closes an empty slot to players entering, or opens it again.
  Entering and quick join pass closed slots over, and the lobby's maximum for the
  room follows them. A mission room's other side stays closed.
- **Expel:** the host sends a player out. Everyone in the room, that player
  included, is told the player's id, by which each client finds its slots, and the
  player then leaves as it would on its own, all of its characters at once. Nothing
  stops it coming back.

The slots keep every change, so a player entering later is shown who is ready, on
which team, with which weapon.

A room's game mode sets the rules its matches are played by. The client sends it as
a number, and the server's code names each one (`GameMode`):

| Mode | Name | Rules |
|---|---|---|
| `0` | `Items` | Items in play. |
| `1` | `NoItems` | No items: a team gauge instead. |
| `2` | `CaptainItems` | Items in play, and each team has a captain. |
| `3` | `CaptainNoItems` | No items, a team gauge instead, and each team has a captain. |

A mission room plays `Items` alone, the only mode the client's mode picker offers
it. A room of teams may have any of the four.

In `CaptainItems` and `CaptainNoItems` (modes 2 and 3), each team has a captain. The
client fires every shot a captain fires twice, and on a captain's turn lets its
teammates give it their items. It takes the captains from the start of the match, in
any game mode, so the start names one for each team in these two modes, and none in
the others: a captain for one side alone would give it an edge. The captains are
chosen in the room before the match:

- **Asking:** the host's Start asks for the captains instead, once every guest is
  ready. Everyone in the room is told, the host included, and every client shows the
  choice for five seconds: its player's team, each character with a light, and for
  each of the player's own characters a button to volunteer and one to withdraw. The
  server keeps no time of its own: the host's client asks for the start when its
  five seconds are over. Asking again forgets every volunteer before.
- **Volunteering:** a player volunteers or withdraws one of its own characters, and
  everyone is told, which lights the character up or puts its light out. Both
  characters of a two-account connection may volunteer. Volunteering anything else,
  another player's character, or outside the choice, is not taken, and the player
  alone is told, which leaves the light out. A withdrawal that changes nothing is
  dropped.
- **Drawing:** as the match starts, each team's captain is drawn evenly from its
  characters that volunteer, or, when none does, from all of its characters, so
  both teams always have one, even when the host started without asking. The choice
  ends with the start, with a change of the room's game mode, and for a player's
  characters when it leaves; the host leaving keeps everyone else's.
- **In the match:** the client sets the captains only at the start. A team whose
  captain's player leaves plays on without one, and a dead captain is given no turn.
  Item gifts are passed on as the clients send them, for now.

Item boxes drop in every mode. With items, a box caught, or a bonus at the end of a
turn, gives the character an item. Without them, it fills the character's team
gauge instead, as hitting well does, and the higher the gauge's grade, the more
bonuses the team's shots get. Every client works its team's gauge out itself, from
the shots, catches and bonuses the server passes on.

## Matches

A match, a mission's or one between teams, is played from its start to its result
screen, turn by turn. The clients play the game: the shooter's client works a shot out and plays
it, every other client plays it back from what it sends, and each client walks and
places its own characters and reports their deaths. The server keeps the turns:
whose turn it is, what the turn's character may do, when the turn ends and who has
the next, and when the match is over. What a client tells of how its own characters
play goes to every other client in the match as it came, and never back to its
sender: a client sends on any shot, pass or fall it is given that names one of its
own slots, so a copy back would come round again. Items go the other way, as below.
A mission's enemies never attack, but take a turn of their own after every shot.

- **Starting:** the host starts once every guest is ready. Everyone in the room is
  told how each character starts, and only the characters. A random weapon is
  played as one drawn evenly at every start, for each character on its own, from
  `Rooms:RandomWeapons`; the room still shows the pick. The start names a captain for
  each team in the modes with captains, and none in the others, as above. The lobby
  shows the room playing, and no one enters it until it waits again. A start the
  rules do not allow is not answered: the client waits on none.
  - A mission room's host alone may start. The mission is laid out from a seed drawn
    for this match, from which every client lays it out alike. A mission the client
    might not have is never started: it would leave every client in the room without
    a map, which is why the host's options take only `Rooms:Missions`.
  - A match between teams starts whatever the size of each team, one of them even
    empty: the host's client lets a game master start one so, and the server takes
    any host's start alike. The teams still take turns, a team with no character is
    passed over, and in the modes with captains such a team has none. It is played on
    the room's map.
    The client cannot load one of its own random picks, `200` to `203`, so a room on
    one is played on a map drawn evenly at every start from the pick's group among
    the maps of the channel's mode (`Rooms:RandomMaps`) and the extras every pick
    may draw (`Rooms:RandomMapExtras`). The room still shows the pick, and its next
    match draws again.
    Each character starts at a place drawn for it from the map's own, its team's before
    those for either team, facing the middle of the map. The server knows the places from
    `Matches:StartPlacesFile`; without that file everyone starts in one place, as a
    mission's characters always do. See
    [The start places](../client-data/README.md#the-start-places).
- **Loading:** a client reports a match between teams loaded once its camera has
  toured every character, two seconds each, and a turn reaching it before that sets
  its tour going again over the turn. So the match's first turn waits until every
  client has reported, but no longer than `Matches:LoadWait` once the first has,
  since every client tours the same characters at the same pace, and no longer than
  `Matches:LongestLoad` from the start in all. It goes to the lowest character still
  in the match. A report counts for its client whatever slots it names, since only
  the client knows it has loaded; where it says characters stand is taken only when
  they are its own. A mission's first turn waits for its first level instead.
- **Levels:** every client asks for each level: the first once it has loaded, each
  next one as it finishes playing back the shot that brings its own count of kills
  to the level's target, and one past the last once the mission is cleared. Only
  the next level begins, once, and only while the last level runs is the mission
  cleared: the server cannot count the kills, which happen in each client's play of
  a shot, but it holds every client to the order and the number of the levels. A
  later level and the clear are taken only while a shot is played, and held until
  every client has played it back: announced at once, the level's opening would
  start on a client still in the shot, and the end would cut its shot short. A
  level begins with an opening of about two and a half seconds on every client,
  which places its enemies, and no end or start of a turn goes with it: the client
  changes level by itself, and either would break that. Its first turn waits until
  every client in the match reports the opening over, since a turn that reaches a
  client still in it would leave that client without the level's enemies, or for
  `Matches:LevelReadyWait` at most, so one stuck client cannot hold up the rest. The
  first level's goes to the lowest character still in the match, a later level's to
  the next character after the one whose shot finished the level before.
- **Turns:** the teams take turns, each going round its characters still in the match:
  everyone has one turn before anyone has another. The first round goes in slot order: two
  against two in slots 0 and 1 against 2 and 3 play 0, 2, 1, 3. In every later round the
  character whose turns have taken the least so far goes first, and the lowest slot of
  several. The client counts what a turn takes, from the time and the walk it used and the
  shot, less what a ring takes off, and reports it with the shot or the pass; a turn the
  server passes counts as its whole time. A team with nobody left in play is passed over. A
  mission's players, all on one team, always go in slot order. The turn's character may
  walk and be placed, which goes to the others, then shoot once or pass. A shot is taken
  only for the turn's character, from its own client: any other would play on every other
  screen while no turn was its. It goes to the others, and the turn ends once every
  client in the room has reported it played back, since the start of a turn does not
  wait for a shot a client is still playing. Each client reports a shot twice, and
  is counted once. The others are given `Matches:ShotWait` once the first has
  finished, and a shot no client reports ends `Matches:LongestShot` after it
  arrived. A pass goes to the others and the turn ends at once. The client passes
  for its player after a turn of 15.9 seconds; a turn with neither a shot nor a pass
  within `Matches:TurnWait` is passed by the server, for a client that has stopped
  answering. A turn ends with the end of the turn, then the start of the next
  character's, both to everyone; in a mission, the enemies' turn comes between the
  two after a shot, as below. In a mission, the start of every turn also carries
  the level's turn count, which the client shows against the level's turn limit: it
  goes up by one with every shot a player fires, a pass adds nothing, and every level
  starts again from none.
- **Running out of turns:** a mission is lost once every client has played back the shot
  that used a level's last turn, unless that shot cleared the level or the mission: each
  client asks for the next level just before it reports the shot played back, so the
  request is always in time. A last shot that no client reports within
  `Matches:LongestShot` loses the mission too. The enemies take no turn after it, and the
  pay is that of any lost mission. The client only shows the limit and ends nothing itself. How many
  turns a level allows is what the client's own file of the mission says, where
  `Rooms:MissionFiles` names it: turns of the level's own, and turns for each character
  that started the match, up to four, both scaled by the difficulty and rounded down each
  by itself. For a mission with no file it is the number in the request that began the
  level, which every client works out the same way; a request that gives none, or 0, sets
  no limit. With the file, a client that says another number is logged, and the file's
  counts. See [The missions' files](../client-data/README.md#the-missions-files).
- **Enemies' turns:** a mission's enemies never attack. After every shot in a level
  whose enemies take turns, as the request that began the level says and every
  level the client ships does, the shooter's turn ends once every client has played
  the shot back, then the enemies take their turn: not after a pass or a turn the
  server passes, and not after a shot that begins the next level or clears or loses
  the mission. Each client moves its own copy of the enemies: most walk a little only if
  a shot hit them since their last turn, some walk every turn, each by an amount
  drawn from the match's seed. It also places the level's next wave of enemies, if
  it has one for that turn, and applies the damage over time the enemies carry.
  Every client moves them alike only if it is sent every enemies' turn exactly once,
  so each goes to every connection in the match once, however many characters it
  plays, the players who gave up or whose characters are ghosts included: their
  clients still show the field. It carries the level's turn count, which a shot has
  raised above 0: the client keeps the two in one place, and 0 would place the
  level's first enemies again. Each client reports it over once its enemies stand
  still, once however many characters it plays, and the next character's turn
  starts once every client in the room has, or `Matches:EnemyTurnWait` after the
  first did, or `Matches:LongestEnemyTurn` after it was sent. Meanwhile no character
  has the turn: shots, passes, walks and requests for a level are dropped.
- **Weapon effects:** a weapon whose missiles carry an effect, as some do in the
  client's own data, has its client put each in the shot it sends. Every client
  playing the shot gives the effects to each character the shot hurts, other than
  the shooter, and counts them down itself at the end of every turn, so the server
  only passes them on. The client applies damage over time to a mission's enemies
  on their turns, and to a player's character only from the health changes the
  start of a turn carries, which this server does not send yet: on a player's
  character such an effect shows but takes no health.
- **Deaths:** a character that dies in a shot is reported by its own client as it
  plays the shot back, before it reports the shot played back; one that falls while
  walking is reported by its own client, and the fall goes to the others. Everyone
  is told the character is a ghost of its team, once, where its client last
  reported it standing: once loaded, walking, placed or passing. A turn whose character is out
  of the match passes on at once, but during a shot nothing is decided until every
  client has played it back, since the shot may kill more.
- **Items:** the start of every turn tells the clients how many item boxes the
  turn's shot may drop, `Matches:ItemBoxesPerTurn`, in every mode, and how good the
  items they draw are, `Matches:ItemDropQuality`; the shooter's client places the
  boxes along its missiles' paths. In a match without items (`NoItems` or
  `CaptainNoItems`, modes 1 and 3), a box caught or a bonus fills the team's gauge
  instead, names no item, and carries the gauge's change. A box a missile catches is
  a step of its shot, whose item the shooter's client draws as it works the shot out;
  a box a ghost catches is sent on its own. A client acts on an item used, the items
  a shot spent, an item thrown away or taken off, a box its ghost caught and a bonus
  only when the server's copy comes back, and gives no item of its own accord, so
  each goes to everyone in the match, its sender included. Where an item went goes
  back to its sender alone, as in the recorded sessions. A player may also give its
  items to the teammate whose turn it is: a ghost to whoever has its team's turn, and
  in the modes with captains a living character to its captain on the captain's
  turn. A gift names the giver's own slot. Each is passed on only for one of the
  sender's own characters, the only ones the client sends them for, whoever has the
  turn and during a shot too, since a step of a shot can have a client use an item
  as it plays the shot back.
  - In a mission, the clients decide every item, and each is passed on as it came.
  - Between teams, the server decides what it can. Before every start of a turn it
    places `Matches:PlacedItemBoxesPerTurn` boxes of its own, in a shot sent for no
    character's slot: a client lets no item be used after any shot until the next
    start of a turn, so the start comes right after it. Each box goes at a random
    spot of the strip from the leftmost character in play to the rightmost,
    `Matches:ItemBoxLowest` to `Matches:ItemBoxHighest` above the character nearest
    to it, and never nearer another box than 70, twice the reach a character catches
    a box from. A strip too narrow for the boxes side by side is widened about its
    middle, and where no spot is left, fewer boxes are placed. Every client reports
    the server's shot played back, and those reports change nothing.
  - The server keeps every box on the field until a catch of it: its own, and those
    a shooter's shot drops, as many as the start of its turn let it. At most
    `Matches:MostItemBoxes` are on the field at once; once it is full, the server
    places none and the start of a turn lets the shot drop none, until boxes are
    caught.
  - A box a ghost catches counts only from the ghost's own client, for a box on the
    field, once; a bonus counts once for each shot, for its shooter, in a room whose
    chances give one, until the shooter's next turn starts. Anything else is dropped,
    and no screen gives it. The server draws from `Matches:ItemBoxItemIds` with
    equal odds for each item. A catch or bonus that names no item, as in a mode
    without items, keeps its client's none.
  - A box a missile catches is the shooter's client's to draw, since it has played
    the shot before the server sees it: the server takes the box off the field, and a
    catch of a box not on it, or of an item no box gives, is only logged, the shot
    going on as it came. Checking what each character holds and uses comes next, as
    its own step.
- **Ghosts:** the player of a dead character may send its ghost somewhere, which goes
  to everyone in the match, its sender included. The start of every turn after that
  moves the ghost from where its client last reported it to where it was sent, until
  its client reports it there; where a ghost stopped goes to everyone else. Only a
  client's own dead character has a ghost to send or report. A player who leaves
  takes its ghost off every field, and no turn moves it again.
- **Giving up and leaving:** the client lets a player give up once a match has run
  for two minutes, for all of its characters at once; the player stays and sees
  the match end. A player leaving, or its connection closing, is taken off everyone
  else's field, then out of the room as it would be from a waiting room, and is no
  longer waited for. Either way a turn that was theirs passes on. A team whose
  every character has given up, left or died loses. The other clients are not told
  of a give-up, since the client does nothing with one: the character stays on
  their fields, and its turns pass on at once.
- **The end:** a cleared mission is won, even by a shot that also killed the last
  player, and a lost one is the mission's. A match between teams is won by the
  other team once one has nobody left in play, and when one shot takes the last of
  both teams out, by the team whose character fired it: the client shows no draw. A
  shot's outcome is decided once every client has played it back. Everyone still
  in the room is sent the result screen's cards, then the result, which builds the
  screen from the cards, so the cards always come first. Nothing about the match's
  turns is answered once it is over, since the client would act on it and leave its
  result screen. Every guest is no longer ready, as the client shows by itself.
- **Scoreboard.** One accepted shot counts as fired. Positive damage to an opponent
  in play counts as damage dealt and makes the shot a hit. Hit rate is hits divided
  by shots fired, or zero with no shots. Between teams, a kill needs a death step
  in the current shot and a report from the victim's client. A teammate still in
  the match who damaged that opponent gets one assist. In missions, a shot's enemy
  death steps count once per enemy per level. The scoreboard shows the assist count
  in its support field. Each assist earns `Rewards:AssistSupportPoints` toward a
  Support medal. A ghost or captain gift earns `Rewards:ItemGiftSupportPoints`
  when its giver, team and turn match, once per item slot that giver uses on that turn:
  one of three, or of four for a giver who wears a necklace.
- **What a match pays.** The result shows, for each character still in the room,
  the experience and gold the match pays it: its experience bar from where it stood
  to where the pay takes it, a level gained included, which the client also puts in
  the room for everyone in it. A character whose player saw the match to its end is
  paid, alive or a ghost. Between teams, start with `Rewards:TeamMatchExperience`
  and `Rewards:TeamMatchGold`. Each kill adds `Rewards:TeamMatchExperiencePerKill`
  and `Rewards:TeamMatchGoldPerKill`. Damage adds EXP and gold at
  `Rewards:TeamMatchExperiencePerThousandDamage` and
  `Rewards:TeamMatchGoldPerThousandDamage`, prorated with fractions dropped. A win
  multiplies both totals by `Rewards:WinMultiplier`, with fractions dropped again.
  Base gold is capped at `Rewards:TeamMatchGoldCap`. A player can earn one medal
  of each type by meeting its threshold for damage, kills or support points.
  The MVP earns `Rewards:MvpBonusExperience` and `Rewards:MvpBonusGold` on top of
  base pay, shown with the medal bonus icon. Among players who finish, the most
  damage wins, then the most kills and then the most assists break ties. A full
  tie for first or a match with no eligible player who scored damage, kills or
  assists awards no MVP bonus.
  Each confirmed friend who finishes on the same team adds
  `Rewards:FriendshipBonusExperience` and `Rewards:FriendshipBonusGold` to both
  characters' pay. The result shows their combined friendship bonus in one row.
  A mission awards zero medals and pays the same base amount to every player, by its own
  number and difficulty (`Rewards:MissionExperience`), a share of that when lost
  (`Rewards:MissionLostShare`), and gold for each unit of experience
  (`Rewards:MissionGoldPerExperience`). Fractions are dropped, and base experience
  is capped at the cost of the first level. A player who gave up sees their stats,
  earns no medals or match pay, and counts their team's result. A player who left
  earns no medals or match pay and counts the match lost on the server. The client
  adds wins, losses and medals
  from the result and takes experience and gold from the balance updates after it.
- **What a match earns a guild.** Each character whose player saw the match to its end
  earns points for the guild it is in when the match is paid: `Rewards:GuildWinPoints`
  for a win or a cleared mission, `Rewards:GuildLossPoints` for a loss, and
  `Rewards:GuildMedalPoints` for each medal the match awarded it. They are kept with the
  match's pay, all or none, and once. The player who earned them is told how many in a
  chat line, and every member online of a guild whose place or points changed sees where
  it stands. Of guilds with as many points, the older comes first. The client shows
  points and places only when its own server file turns guild points on.
- **What accessories pay.** The abilities of a bracelet or a watch are per cent of the
  match's base pay, for experience and gold apart, whether the match is between teams or
  a mission. They are added together, then a fraction is dropped, and the result shows
  them in one row with the accessory icon. They are for a character that plays the match
  to its end:

  | Bonus | Paid |
  | --- | --- |
  | For playing | Always |
  | For winning, for losing | When its team won, or lost |
  | For each medal | Once for each medal the match awards it, so never in a mission |
  | For each kill | Once for each kill between teams; a mission's kills pay nothing |
  | For winning as the captain | When it is the captain of the team that won |
  | For staying alive | When it is alive at the end, not a ghost |

  What a character wears when the match starts is what counts. An expired item stays
  worn until its client asks about it, but one that had expired by the start pays
  nothing.
- **Keeping it:** the result is sent at once, as the client times its result screen
  from it, and what the match paid is kept after, away from the rooms' lock, in one
  transaction: the match, and a payment row for each character that started it,
  keyed by the match and the character. Experience, gold, the win or loss and the
  displayed medal awards are applied together once. Each character's row is locked
  during the update so concurrent matches both count. A try that fails is made again,
  `Rewards:PayoutAttempts` times in all, `Rewards:PayoutRetryDelay` apart, and a
  payment never kept is logged with what it would have paid. Once it is kept, each
  character still in a room is put back there as it is kept now, so a player
  entering later sees its level, and each character paid is told its experience and
  gold, as its account's slot on the connection, which the client keeps in place of
  its own. A character's level is the one its experience reaches in the table of
  levels (`LevelTable`): 109 of them, the first taking 300 and each more than the
  last, 17,519,999 in all to reach the last. The client has no such table: it draws
  the bar from what it is told. The card chosen after the result pays separately.
- **The cards:** before the result, each character still in the room is offered
  either gold or experience, drawn from its own base match pay. Gold and experience
  have weights `Rewards:CardGoldWeight` and `Rewards:CardExperienceWeight`; each
  amount is drawn evenly between `Rewards:CardMinimumPercent` and
  `Rewards:CardMaximumPercent` of that pay, with a floor for its kind. A
  character whose match paid nothing can still draw the floor. A gold card of a
  character that wears a necklace is worth double: the client shows half of what it is
  sent for one, with a badge, so the server sends and pays the doubled gold. The client
  does so for as long as the necklace is worn, expired or not, and so does the server.
  Eight non-null
  rewards are sent, one per room slot; an empty slot has a zero-gold card.
  Each character turns over one card of the first eight, which then belongs to
  no one else. The picked position only decides which card opens: the reward
  belongs to the character named in it. A card another character took first is
  refused to the picker alone, who may try again; a client's timed pick takes one
  of the cards left. A player who leaves before picking gets no card pay; one who
  gave up but stayed in the room may still pick. The room waits for players again
  once every character in it has its card, or `Matches:ResultWait` after the end.
- **Keeping a card's pay:** the offers are kept with the match. A successful
  pick records its card and adds its gold or experience in one transaction,
  after the match's own payment is kept, so trying the pick again pays nothing
  twice. The card is revealed after that transaction, away from the rooms'
  lock; the picker is then told the absolute balance in its account slot.
  Experience can raise its level and stops at the last level, as match
  experience does. A card changes neither wins nor losses. If a player leaves
  after a successful pick, the card stays paid.

A match lives under the rooms' lock, so a level begun, a shot, a death, a player
leaving and the end happen in one order for everyone. Its waits run as timers on
the server's clock, one at a time, each armed before anyone hears of what it waits
on, and a timer that fires for a match that has moved on finds nothing to do.

## Play time

Some regional builds of the client, the Vietnamese one among them, limit how long
a player may play. As such a client builds a lobby it checks every character slot,
and quits, after a notice, for any slot that has played as long as it is allowed;
it knows neither number until the server says, and both start at 0, so told
nothing it quits at its first lobby. So every channel move that is entered is
preceded by the play time: the limit for each account slot, then the played time
for each selected character, with the client counting it from then on, then a
reset to 0. It goes ahead of the move's answer because the client builds the
lobby before it asks to enter it. The limit is `PlayTime:AllowedSeconds`, none by
default. The client keeps the count and enforces it; this server does not store
played time yet, so the count starts again at every channel entry. A client
counting play time shows in chat, from the first hour, how long is left.

## The tutorial

The client plays the tutorial by itself, before the first lobby, for a character
below level 2 whose selection says it has not finished it. It waits on nothing
from the server, but it still reports some of what happens: an item picked up,
where its ghost stopped, and the tutorial's end. The first two are a match's
reports, and from a client in no match they change nothing and are logged. The last is recorded
against the character selected in the connection's first slot, never the one the
report names, which the client fills with the first character it selected since
it started. The client keeps no record of its own, so this record is all that
stops the tutorial coming back at every selection. It is kept in the database
with the character, as when it was finished, so a restart does not bring the
tutorial back either. Nothing answers the report, and a repeat changes nothing.

## Protocol reference data

The packet layouts and reference sessions this server is checked against are
derived from the game client's own files, so they are not committed. Supply
them locally under `contracts/wire/` and the conformance tests pick them up from
there; without them those tests skip, naming what they would have checked, and
the rest of the suite runs as usual.

## Build and test

```sh
dotnet test --solution OpenTaan.GameServer.slnx
```

The storage tests need a PostgreSQL 18. Where Docker runs, as in CI, they start one
in a container and apply `database/migrations` with Flyway, both in the images
`docker-compose.yml` runs. Without Docker, name a server on which the tests may
create and drop databases, and they apply the migrations to databases of their own:

```sh
OPENTAAN_TEST_POSTGRES="Host=127.0.0.1;Port=5432;Username=$USER;Database=postgres" \
  dotnet test --solution OpenTaan.GameServer.slnx
```

With neither, they skip and say why, except in CI, where they fail instead.

The tests that read the client's own data files need a copy of them, which never comes
with the repository. `OPENTAAN_TEST_CLIENT_DATA` names the full path of a folder that
holds one, under any names; without it they skip, in CI too:

```sh
OPENTAAN_TEST_CLIENT_DATA="$PWD/../client-data" dotnet test --solution OpenTaan.GameServer.slnx
```

## Run

The server keeps its accounts and characters in PostgreSQL, and starts only on a database that
has the migrations it needs (`database/migrations`, applied by Flyway). In
Development it uses the database `opentaan` on `127.0.0.1:5432` as the user
`opentaan`. Besides the .NET SDK named in `global.json`, running it needs:

- a PostgreSQL 18 server on `127.0.0.1:5432`, such as [Postgres.app](https://postgresapp.com)
  on macOS, whose command-line tools are in
  `/Applications/Postgres.app/Contents/Versions/latest/bin` (add that folder to `PATH`).
- Flyway, the command-line tool that applies the migrations (`brew install flyway` on macOS).

Run the commands below from this folder (`game-server/`). Once on each machine,
create the user and the database, as a PostgreSQL superuser (on Postgres.app, your
own login):

```sh
createuser -h 127.0.0.1 opentaan
createdb -h 127.0.0.1 --owner=opentaan --encoding=UTF8 \
  --locale-provider=libc --locale=C --template=template0 opentaan
```

That is the encoding and collation `docker-compose.yml` gives its database, so names
sort the same here as in Docker and CI. Leave out `--locale-provider=libc` on a server
that collates with ICU by default, as Postgres.app does, and it warns that `C` is no
ICU locale and sorts by different rules.

Then apply the migrations, now and again each time one is added to
`database/migrations`:

```sh
flyway -url=jdbc:postgresql://127.0.0.1:5432/opentaan -user=opentaan \
  -locations=filesystem:../database/migrations migrate
```

Postgres.app lets local users in without a password. A server that asks for one,
as PostgreSQL in Docker does, needs the user created with `createuser --pwprompt`,
the password given to Flyway (its `-password` option, or `FLYWAY_PASSWORD`), and
the password given to the game server once, as a user secret:

```sh
dotnet user-secrets set db_password '<the password>' --project src/OpenTaan.GameServer
```

A startup error saying `role "opentaan" does not exist` or
`database "opentaan" does not exist` points to the database setup above. If the
schema is missing or the migration version is too old, apply the migrations with
Flyway. Once the database is ready, start the game server.

```sh
dotnet run --project src/OpenTaan.GameServer
```

From the repository root, the project is `game-server/src/OpenTaan.GameServer`.
The server is up when it logs `Listening for game clients on 0.0.0.0:2180`. Just
before that it logs the address it gives clients for the channels, for example
`Clients are told the channels are at 192.168.1.20:2180 (Detected)`, and where they
are told the messenger is. Point the client at any address of this machine it can
reach: this machine's own, the local network's, or a VPN's. Stop the server with Ctrl+C.

### Hosting over a VPN

Players who reach the host over a VPN, whatever its software, dial the host's
address on that network. Leave `Channels:Server:PublicAddress` unset. Each player
is then told that the messenger is at the address their own game connection
arrived at. Friends, whispers, soulmates, guilds and the ranking go through the messenger. Players over
the VPN, on the host's local network and on the host itself can all use them at
the same time.

Set `Channels:Server:PublicAddress`, and `PublicPort` when it differs, only when
clients reach the server through a router's port forward, a container or a cloud
provider's public address. The address they dial is then on no network interface
of this machine. Every client is told the configured address instead.

The client opens the messenger at the address it is told and reports no error when
it cannot. A friend request then goes nowhere, and the client sends no other
friend request until it is restarted. Viewing a player's info is the same: asked
with no messenger, it shows nothing again until the client is restarted.

`dotnet run` picks up `Properties/launchSettings.json`, which sets
`DOTNET_ENVIRONMENT=Development` and with it `appsettings.Development.json`.
Without the launch profile (`--no-launch-profile`, the published
`OpenTaan.GameServer.dll`, or the Docker image), the server runs in Production,
where registration is required and unhandled packets close the connection. The
content root is the project folder, so in Development the portraits clients send
are kept in `src/OpenTaan.GameServer/portraits/`.

This runs in the Development environment, where any login creates the account
it names (`Accounts:RequireRegistration` is off). A real client can log in,
create and select a character, pick a channel, enter its lobby, create, enter and
leave rooms, do everything a waiting room offers, start a mission or a match
between two teams of any size and play it turn by turn: walk, shoot, pass,
die, see each level begin, clear the mission or lose it, win or lose against the
other team, catch, use and throw away items, send its ghost about, give up or
leave, and see its result screen and pick a card, with a captain for each team in
the modes with captains. The server
refuses to start with registration off in any other environment. Accounts and
characters are kept in PostgreSQL, so they are there after the server restarts;
rooms and matches live in memory.

Settings live in `appsettings.json`. You can override them with environment
variables, or on the command line after `--`:

```sh
GameServer__Port=2181 dotnet run --project src/OpenTaan.GameServer
dotnet run --project src/OpenTaan.GameServer -- --GameServer:Port=2181 --PlayTime:AllowedSeconds=3600
```

| Setting | Default | What it does |
|---|---|---|
| `GameServer:Port`, `GameServer:BindAddress` | `2180`, `0.0.0.0` | Where clients connect. |
| `GameServer:MaxConnections`, `GameServer:MaxConnectionsPerAddress` | `1000`, `32` | Connections past either are closed at once. |
| `GameServer:IdleTimeout` | `00:03:00` | Silence before a connection is closed; the client sends a heartbeat every minute. |
| `GameServer:SendTimeout`, `GameServer:SendQueueCapacity` | `00:00:10`, `256` | How long a frame may take to leave, and how many replies may wait, before a client that stopped reading is closed. |
| `GameServer:PacketNamesFile` | none | A JSON file naming packets by id, so logs name packets this server does not handle. Development points it at the local reference data. |
| `GameServer:DropUnhandledPackets` | `false` (Development: `true`) | Logs and drops a packet this server has no handler for instead of closing the connection, so one run of a real client shows everything a screen sends. Allowed only in Development: a request dropped this way is never answered. |
| `ConnectionStrings:Game` | none (Development: `opentaan` on `127.0.0.1:5432`) | The PostgreSQL database accounts and characters are kept in. Its password, when the database asks for one, is the setting `db_password`: in a container the secret file of that name, in Development a user secret. The server does not start without a database named here, or on a schema older than it needs. |
| `Accounts:RequireRegistration` | `true` | Whether an account must be created, with its password, before it can log in. |
| `Accounts:PasswordIterations` | `600000` | PBKDF2 rounds for each new password hash. The server refuses to start with fewer; raising it hashes each account again at its next login with the right password. |
| `Accounts:GameMasters` | none | Addresses of the accounts that log in as game masters. |
| `Characters:Start` | gold and counters `0` | What a new character starts with. Every character starts at level 1 with no experience, its bar that of the table of levels. |
| `Guilds:MinimumLevel`, `Guilds:FoundingCost` | `11`, `2000` | The level a character needs to found a guild, and the gold it takes. The client's messages state the shipped values. |
| `Guilds:MostMembers` | `50` | The most members a guild may have, its master included, from 1 to 500. A guild that has more keeps them. |
| `Guilds:RejoinWait` | `3.00:00:00` | How long a character that left a guild by its own choice waits before it can join another. `00:00:00` for no wait. |
| `Guilds:GroupNames` | `Chủ guild`, `Phó guild`, `Thành viên` | What the client lists the members under, by grade: `Master`, `Officer` and `Member`, each of 1 to 32 characters. |
| `Ranking:UpdateEvery` | `1.00:00:00` | How often the characters are ranked again: `1.00:00:00` is once a day, `01:00:00` every hour. At least a minute, and a day must hold a whole number of them. `24:00:00` means 24 days, and is refused. |
| `Ranking:UpdateAt` | `03:00` | The time of day they are ranked at, on the host's clock. Of several updates a day the others are counted from it, so every hour is on the hour. |
| `Quests:File` | `quests.json` | The quests the host offers; see [Quests](#quests). A relative path is looked for in the content root and then in each folder above it. Empty for no quests; set to a file that is missing or that the client could not show, the server does not start. |
| `Accounts:Start:Cash` | `0` | The cash a new account starts with. |
| `Channels:Server:Name`, `Channels:Server:Type` | `Alpha`, `1` | The group the channels are listed under. The client uses the type only to pick the group it shows first, by level. |
| `Channels:Server:PublicAddress`, `Channels:Server:PublicPort` | none, `GameServer:Port` | The IPv4 address and port the client is told the channels and the messenger are at. With no address set, the channels use the one worked out at start-up and the messenger each connection's own; see above. |
| `Channels:List` | `Channel 1` to `Channel 5`, room for 100 each | Each channel's `Id`, `Name`, `Capacity`, and optionally `Disabled` and `Mode` (`6`, ordinary; arena modes are not served yet). |
| `PlayTime:AllowedSeconds` | none | How long a player may play, in seconds, as the client is told on entering a channel; none means no limit. Must be above 0: with no time allowed, the client quits at every lobby. |
| `Rooms:MaxPerChannel` | `500` | Rooms one channel may hold at once; a request to create one more is refused. |
| `Rooms:MaxNameLength` | `128` | The longest room name, in UTF-16 code units, a request to create a room may carry. At most 1000, so every room reply fits a frame. |
| `Rooms:MapsByChannelMode` | mode `6`: maps `1` to `21` and the random picks `200` to `203` | The maps the host of a room of teams may pick, by the mode of the room's channel: those the client's own map list offers in that mode. Every mode `Channels:List` uses needs a list, or the server refuses to start. |
| `Rooms:RandomMaps` | `200`: maps `1` to `21`; `201`: `7, 8, 12, 14, 19, 20`; `202`: maps `1` to `21` but `3, 6, 12, 15`; `203`: `3, 6, 12, 13, 15, 21` | For each of the client's random picks, its group of maps, as the client's own map table has them: a match on the pick is played on a map drawn evenly from the group's maps that the channel's mode offers, and the extras. The server refuses to start if a random pick a mode offers has no map to draw from there, if a map that is no random pick has a group, or if a group or the extras hold a random pick. |
| `Rooms:RandomMapExtras` | `300, 500` | Maps every random pick may also be played on: maps the client can load but never offers a host. |
| `Rooms:RandomWeapons` | `0` to `11`, `100`, `300` | The weapons a random pick of weapon is played as, by the ids of the client's own weapon table: one of them, drawn evenly for each character at every start, so one listed twice is drawn twice as often. The shipped ones are the twelve a player may pick and two the client never lists: `100`, the nuclear, whose special shot fires nothing, and `300`, the dragon. The server refuses to start with none, or with `200`, the random pick itself, among them; it does not check that the client has the others, and a character given a weapon it does not have starts with none. |
| `Rooms:Missions` | mission `0`, of `4` levels, and `1`, of `5` | The missions a mission room may play, by number, each with its number of levels: those the client's own mission list offers. Must hold mission `0`, which every new mission room plays until its host picks another, and give each mission 1 to 254 levels. |
| `Rooms:MissionFiles` | none | Optional path to the client's own file of each mission, by the mission's number, such as `Rooms:MissionFiles:0`. The server takes from it how many turns the mission's levels allow. A mission with none goes by what the clients say. The server refuses to start with a file that is missing or is no mission, one of another number of levels than `Rooms:Missions` gives the mission, or one named for anything but the number of a mission listed there. See [`client-data/README.md`](../client-data/README.md#the-missions-files). |
| `Matches:LevelReadyWait` | `00:00:10` | How long a mission level's first turn waits for every client to report the level's opening over. |
| `Matches:LoadWait` | `00:00:05` | How long the first turn of a match between teams waits, once the first client has reported the match loaded, for every other client to report it too. |
| `Matches:LongestLoad` | `00:00:30` | How long the first turn of a match between teams may wait in all, from the start, in case no client reports the match loaded. Must be longer than the client's tour of a full room's characters, 16 seconds, or the server refuses to start: every full match would start before any client had loaded it. |
| `Matches:TurnWait` | `00:00:25` | How long a turn waits for its character to shoot or pass before the server passes it. Must be longer than the client's own turn of 15.9 seconds, after which it passes for its player, or the server refuses to start: a turn cut while its client still counts would leave a last-second shot on its shooter's screen alone. |
| `Matches:ShotWait` | `00:00:05` | How long a shot waits, once the first client has played it back, for every other client to finish it. |
| `Matches:LongestShot` | `00:01:00` | How long a shot may wait in all, from its arrival, in case no client reports it played back. |
| `Matches:EnemyTurnWait` | `00:00:05` | How long a mission's enemies' turn waits, once the first client has reported it over, for every other client to report it too. |
| `Matches:LongestEnemyTurn` | `00:00:30` | How long a mission's enemies' turn may wait in all, from the moment it is sent, in case no client reports it over. |
| `Matches:ResultWait` | `00:00:25` | How long after a match's end its room waits for every player's result card before it waits for players again. |
| `Matches:StartPlacesFile` | none | Optional path to a JSON file of the places where characters start on each of the client's maps. When set, each character of a match between teams starts at a place drawn from its map's own. Unset, and on a map the file does not list, every character starts at the same place, 200 across and 982 down; set to a file that is missing or does not hold such places, the server refuses to start. See [`client-data/README.md`](../client-data/README.md#the-start-places). |
| `Matches:StartingHp` | `1000` | Each character's starting and maximum health, before what a set of clothes adds (`Items:SetBonusesFile`). Must be positive. |
| `Matches:MaxAmmo` | `100` | Maximum ammunition for each character's weapon, which is how much the gauge of its special shot takes to fill. Must be positive. |
| `Matches:TurnAmmo` | `10` | Ammunition granted at the start of a character's turn. Must be at most `Matches:MaxAmmo`. |
| `Matches:TurnWindMin`, `Matches:TurnWindMax` | `-100`, `100` | Inclusive bounds for the wind drawn uniformly at the start of each player turn. Bounds must be ordered and within `-100` to `100`. The client shows the magnitude divided by ten, with an arrow for direction. |
| `Matches:TurnWind` | none | Optional fixed wind within `-100` to `100`. Takes precedence over the range when set. |
| `Matches:ItemBoxesPerTurn` | `1` | How many item boxes each turn's shot may drop, as the start of the turn tells every client; the shooter's client places them. The same in every mode: without items, a box caught fills the team's gauge. `0` lets none drop. Between teams, the start of a turn lets fewer drop once the field is nearly full: see `Matches:MostItemBoxes`. |
| `Matches:PlacedItemBoxesPerTurn` | `3` | How many item boxes the server places before every start of a turn in a match between teams, as many as the field has room for. `0` places none. |
| `Matches:MostItemBoxes` | `28` | How many item boxes, the server's and the shooters', may be on the field of a match between teams at once. Once it is full, no more are placed or dropped until boxes are caught. |
| `Matches:ItemBoxLowest`, `Matches:ItemBoxHighest` | `100`, `300` | How high above the character nearest to it the server places an item box: a height drawn from this range. Heights from 0 to 1000, the lowest first, or the server refuses to start. |
| `Matches:ItemBoxItemIds` | 16 item IDs in `appsettings.json` | The pool for server-drawn ghost box catches and bonuses in team matches. Each distinct ID is equally likely. |
| `Matches:ItemDropsFile` | none | Optional path to a local copy of the client's item drop table: the client's own file, its XML or the JSON of its rows, told apart by their content. When set, the file supplies the pool in place of `Matches:ItemBoxItemIds`. See [`client-data/README.md`](../client-data/README.md). |
| `Matches:ItemDropQuality` | `20` | How good the items the clients draw are, from `0` to `100`, as the start of every turn tells them: higher makes the rarer items likelier. Above `100` the server refuses to start, since the client would hold it to `100`. The server's own draws, between teams, take every item as likely as another, whatever the quality. |
| `Rewards:TeamMatchExperience`, `Rewards:TeamMatchGold` | `40`, `120` | Participation pay for characters who finish a match between teams, before adding pay for kills and damage. |
| `Rewards:TeamMatchExperiencePerKill`, `Rewards:TeamMatchGoldPerKill` | `25`, `60` | EXP and gold added per kill in a match between teams. |
| `Rewards:TeamMatchExperiencePerThousandDamage`, `Rewards:TeamMatchGoldPerThousandDamage` | `10`, `25` | EXP and gold added per 1,000 damage dealt in a match between teams. The amounts are prorated, then rounded down to whole units. |
| `Rewards:WinMultiplier` | `1.5` | What a win multiplies the team-match EXP and gold subtotals by, any fraction dropped. From 0 up. |
| `Rewards:TeamMatchGoldCap` | `1000` | The most base gold one team match can pay a character after the win multiplier. Match bonuses and result cards have their own amounts. |
| `Rewards:AssistSupportPoints`, `Rewards:ItemGiftSupportPoints` | `100`, `50` | Support points earned for an assist or an eligible item gift, respectively. |
| `Rewards:ForceMedalDamageThreshold` | `3000` | Minimum damage dealt in a match between teams to earn one Force medal. |
| `Rewards:KillMedalKillsThreshold` | `3` | Minimum kills made in a match between teams to earn one Kill medal. |
| `Rewards:SupportMedalPointsThreshold` | `500` | Minimum support points earned in a match between teams to earn one Support medal. |
| `Rewards:MvpBonusExperience`, `Rewards:MvpBonusGold` | `100`, `100` | Extra EXP and gold for the MVP of a match between teams. Set both to `0` to omit the bonus. |
| `Rewards:FriendshipBonusExperience`, `Rewards:FriendshipBonusGold` | `10`, `30` | Extra EXP and gold per confirmed friend who finishes the match on the same team. Set both to `0` to omit the bonus. |
| `Rewards:SoulMateWinPoints`, `Rewards:SoulMateLossPoints` | `100`, `50` | Soul Points for each qualifying soulmate pair on a win or loss. Set either to `0` to omit the corresponding award. |
| `Rewards:GuildWinPoints`, `Rewards:GuildLossPoints`, `Rewards:GuildMedalPoints` | `10`, `5`, `2` | The points a character that played a match to its end earns its guild for a win or a cleared mission, for a loss, and for each medal on top. |
| `Rewards:MissionExperience` | `0`: `40`, `50`, `60`; `1`: `80`, `100`, `120` | For each mission `Rooms:Missions` lists, and only those, the experience clearing it pays at each difficulty, easiest first, one for each. The server refuses to start otherwise. |
| `Rewards:MissionLostShare` | `0.25` | The share of a clear's experience a lost mission pays, from 0 to 1. |
| `Rewards:MissionGoldPerExperience` | `1.5` | The gold a mission pays for each unit of experience it pays. From 0 up. |
| `Rewards:CardGoldWeight`, `Rewards:CardExperienceWeight` | `60`, `30` | The relative chances of a gold or experience result card; both together must be above 0. Item and quest cards are not offered yet. |
| `Rewards:CardMinimumPercent`, `Rewards:CardMaximumPercent` | `40`, `120` | The inclusive range, as percentages of the character's own match pay, from which a card's amount is drawn. Fractions are dropped before the draw. |
| `Rewards:CardGoldFloor`, `Rewards:CardExperienceFloor` | `50`, `20` | The least gold or experience a card offers, even when the match itself paid nothing. |
| `Rewards:PayoutAttempts`, `Rewards:PayoutRetryDelay` | `3`, `00:00:02` | How many times the server tries to keep a match payment or a picked card, and how long it waits between tries, before it gives up and logs the payment as lost. |
| `Portraits:Folder` | none | Where the pictures clients send of their characters are kept. A relative path is taken from the content root. |
| `Characters:CreatorParts` | `1, 3, 5, 8` | The appearance parts the client's character creator offers; a new character keeps only these. |
| `Shop:CatalogFile` | none | Optional path to a local copy of the client's shop table: the client's own file, its XML or the JSON of its rows, told apart by their content. The client's buy requests name a row and the price it shows, so the server needs the same rows. It needs `Items:DefinitionsFile` too, which says which items the rows give are bingo materials: those go in the bingo inventory. Unset, the shop sells nothing; set to a file that is missing or not the shop's table, or without `Items:DefinitionsFile`, the server refuses to start. The rows that sell a bingo card are left out unless `Bingo:CardsFile` is set. See [`client-data/README.md`](../client-data/README.md). |
| `Items:DefinitionsFile` | none | Optional path to a local copy of the client's item table: the client's own file, its XML or the JSON of its items, told apart by their content. It says what kind of item each one is. A request to use an item names only the item, so the server needs the same table to know what using it does; today that is renaming the character or giving it Soul Points, and the shop puts the bingo materials it sells in the bingo inventory, rings, bracelets and necklaces are given their abilities, and an item is worn only as the part it is made for. Unset, every item a player uses is refused, no item is given abilities and the server takes the client's word for the part; set to a file that is missing or not the item table, the server refuses to start. See [`client-data/README.md`](../client-data/README.md). |
| `Items:SetBonusesFile` | none | Optional path to a local copy of the client's item option table: the client's own file, its XML or the JSON of its sets, told apart by their content. It says what wearing several normal or premium clothes gives. It needs `Items:DefinitionsFile` too, which says which clothes are which. Unset, the server gives no set bonuses, and a set gives only what its wearer's client adds to its own shots; set to a file that is missing or not the option table, or without `Items:DefinitionsFile`, the server refuses to start. See [`client-data/README.md`](../client-data/README.md). |
| `Bingo:CardsFile` | none | Optional path to a local copy of the client's bingo card table: the client's own file, its XML or the JSON of its cards, told apart by their content. A row of the shop names only the card it sells, so the server needs the same table to know what fills the card and what it gives. It needs `Items:DefinitionsFile` too, which says which rewards are bingo materials. Unset, there are no bingo cards and the shop leaves out the rows that sell one; set to a file that is missing or not the bingo card table, or that holds a card that cannot be played, or without `Items:DefinitionsFile`, the server refuses to start. See [`client-data/README.md`](../client-data/README.md). |
