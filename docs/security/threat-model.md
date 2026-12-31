# Threat model

What OpenTaan protects, from whom, and how. Each threat names the control that
addresses it and where that control is tested, or says plainly that it is
open. Last reviewed 2026-11-11. Review again when a new entry point is added
(the game server transport, the control channel, the operator portal) or
before any deployment beyond a local machine.

## Scope

The stack in `docker-compose.yml`: the admin server, Keycloak, PostgreSQL,
Flyway and the game server, plus the CI that builds them. The game server
serves the login, character, tutorial, channel and lobby stages, rooms, and a match, a mission's or one between two teams, from its start to its result screen, turn by turn, with a mission's enemies' turns and its items and ghosts, and what it pays each character, kept once; its threats are listed
with the controls in place and those planned for the stages still to come. A production
deployment (TLS termination, networks, backups, monitoring) is not designed
yet and is out of scope, except where the local setup would be unsafe to copy.

## Assets

| Asset | Where it lives | Why it matters |
|---|---|---|
| In-game currency | `economy_adjustments`, later the game server's state | Changing it creates value; the economy depends on it being scarce |
| Players' personal data | `accounts.email`; `accounts.hashed_password` | Privacy obligations; password hashes enable offline cracking |
| The audit trail | `audit_entries` | The evidence of who did what; worthless if it can be edited |
| Operator identities | Keycloak realm `opentaan` | An operator's token can do whatever their roles allow |
| Secrets | `secrets/` files, mounted as Docker secrets | Database and Keycloak admin passwords |
| Approved adjustments in flight | `outbox_events` | Losing one loses a player's money; sending one twice creates it |

## Actors

| Actor | Trust |
|---|---|
| Operator | Authenticated; limited to the permissions of their roles; may make mistakes or act dishonestly alone |
| Two operators together | Can pass dual control; the system cannot stop collusion, only record it |
| Auditor | Authenticated; reads the audit trail and the ledger; changes nothing |
| Player, through the game client | Untrusted; anything the client sends may be crafted |
| Anyone on the network | Untrusted; can connect to every published port |
| Whoever administers the database | Trusted with the data, but the audit trail must show what they changed |
| Third-party code | Dependencies, base images and CI actions run with the privileges of what includes them |

## Trust boundaries

```mermaid
flowchart LR
    subgraph internet["Untrusted"]
        client["Game client"]
        operator["Operator<br/>browser or CLI"]
    end
    subgraph stack["Docker network"]
        game["game-server<br/>:2180"]
        admin["admin-server<br/>:8080"]
        keycloak["Keycloak<br/>:8081"]
        db[("PostgreSQL<br/>not published")]
        flyway["Flyway"]
    end
    client -- "B1: binary protocol" --> game
    operator -- "B2: sign-in" --> keycloak
    operator -- "B3: REST + bearer token" --> admin
    admin -- "signing keys" --> keycloak
    admin -- "B4: SQL" --> db
    game -. "B4 (planned)" .-> db
    flyway -- "DDL" --> db
    admin -. "B5: control channel (planned)" .-> game
```

- **B1:** the internet-facing game port. Everything the client sends is input
  to validate.
- **B2, B3:** operators sign in to Keycloak and present its tokens to the admin
  server.
- **B4:** the services' access to the database. Today both use the database
  owner role (see T-D1).
- **B5:** the admin server's future commands to the game server.

## Threats and controls

Status: **Mitigated** (control in place and tested), **Partly** (control in
place with a known gap), **Open** (no control yet), **Planned** (the component
does not exist yet; the control comes with it).

### Admin API and operators

| Id | Threat | Control | Status |
|---|---|---|---|
| T-A1 | A request without a valid token reaches an operation | Every `/api` route requires a bearer token signed by the realm's keys, from the expected issuer; tokens live five minutes | Mitigated: `AccountsControllerTest`, stack job (401) |
| T-A2 | An operator calls an operation their job does not allow | Each operation requires exactly one permission; roles map to permissions in `application.yml`; unknown permissions stop startup; an architecture test fails the build if an endpoint has no check | Mitigated: `ArchitectureTest`, `OperatorRolesTest`, controller tests (403) |
| T-A3 | A token issued to another client of the realm is accepted | Tokens are not checked for audience; the realm has only operator clients | Open, low: check `aud` once the portal client exists |
| T-A4 | Operator passwords are guessed | Keycloak brute-force protection (5 failures), no self-registration, no password reset | Partly: no MFA yet |
| T-A5 | The password-grant client is used outside development | `opentaan-cli` is labelled local-only; the browser client uses authorization code with PKCE | Open: disable the client in any shared realm |
| T-A6 | One operator moves a large amount alone | Dual control above the threshold, in the entity and as the `decider_is_not_requester` constraint | Mitigated: `EconomyAdjustmentTest`, `EconomyAdjustmentServiceIT`, stack job |
| T-A7 | Two operators collude | Out of the system's reach; both are recorded in the audit trail | Accepted: detect through audit review |
| T-A8 | A retry or double-click credits twice | Idempotency key unique per operator, with a hash of the request; concurrent duplicates resolved by the unique constraint | Mitigated: race test in `EconomyAdjustmentServiceIT`, stack job |
| T-A9 | Two operators decide the same adjustment at once | Optimistic locking; the second decision gets 409 | Mitigated |
| T-A10 | A player's personal data is read without trace | `accounts:read` required; every read is written to the audit trail in the same transaction; the password hash column is not mapped at all | Mitigated: `AccountQueryServiceIT`, `AccountsControllerTest` |
| T-A11 | Errors leak internals | Problem details with fixed titles; no stack traces in responses | Mitigated |
| T-A12 | The operator API is flooded | Only authenticated callers reach it; no rate limiting | Open, low while operators are few and internal |

### Audit trail and records

| Id | Threat | Control | Status |
|---|---|---|---|
| T-R1 | An operator denies an action | Every change and every account read is recorded in the action's transaction, with the actor taken from the token | Mitigated: `EconomyAdjustmentServiceIT`, `AccountQueryServiceIT`, stack job |
| T-R2 | A refused attempt, such as approving one's own adjustment, leaves no record | Refused actions roll back with their entry | Open: record refusals in a separate transaction |
| T-R3 | An entry is changed or deleted through SQL | Trigger refuses `UPDATE`, `DELETE` and `TRUNCATE` for every role | Mitigated: `AuditTrailIT`, stack job |
| T-R4 | The table owner switches the trigger off and edits an entry | Hash chain; `GET /api/audit/verification` finds the entry | Mitigated: `AuditTrailIT` |
| T-R5 | The table owner edits an entry and rebuilds every later hash | The chain verifies again; only a copy of an earlier chain head kept elsewhere reveals it | Partly: auditors can record `lastHash` by hand; automatic anchoring is open |
| T-R6 | The newest entries are deleted | The chain stays valid without them | Partly: same control as T-R5 |

### Database and secrets

| Id | Threat | Control | Status |
|---|---|---|---|
| T-D1 | A flaw in a service is used to change the schema, switch triggers off or read everything | The services connect as the database owner, which can do all three | **Open, highest priority:** a login role per service with only the table privileges it needs |
| T-D2 | The database is reached from outside | Its port is not published; only containers on the compose network reach it | Mitigated locally |
| T-D3 | Passwords leak through the repository, an image or `docker inspect` | Secrets are files, git-ignored, mounted as Docker secrets and read inside each container; CI generates its own | Mitigated: see [ADR 0009](../adr/0009-secrets-are-files.md) |
| T-D4 | A leaked password stays valid | Rotation is a manual procedure in `secrets/README.md` | Partly |
| T-D5 | A schema change bypasses review | Only Flyway runs DDL, from reviewed migration files; the admin server refuses to start on a mismatch | Mitigated |

### Game server

| Id | Threat | Control | Status |
|---|---|---|---|
| T-G1 | Oversized or malformed frames exhaust memory or crash the server | Hard size limits before allocating; parsers that reject input instead of trusting lengths; transport tests with hostile input | Mitigated for the login and character stages: the transport and the codecs refuse impossible lengths and counts before allocating (`FrameReaderTests`, `PacketReaderTests`); each connection reads into one fixed buffer the size of the receive window, and a frame that cannot be read or a body that cannot be decoded closes the connection at once (`SessionTests`). Each new codec brings its own hostile tests. Data envelopes are unwrapped against a size limit checked before allocating, decompression stops at the declared size so a small envelope cannot expand without bound, and data trees nested past 32 levels are refused (`DataEnvelopeTests`, `DataNodeTests`). The room codecs also refuse a slot index outside a room and a team other than 1 or 2, both of which the client uses as an index without checking, and will not write a room reply that leaves out a slot or lists them out of order, since the client finds some slots by their place in that list (`RoomCodecTests`) |
| T-G2 | Connection floods, or clients that hold connections and memory without using them | Limits per address and overall; an idle timeout; a bounded send queue and a send timeout, so a client that stops reading costs only its own connection | Partly: all four (`ConnectionLimiterTests`, `GameListenerTests`, `SessionTests`); no limit on packets per second yet |
| T-G3 | A crafted client gives itself items or currency, or acts on characters that are not its own | The server owns all game state; client input states intent and is checked against it; currency changes only through the server's own rules and approved adjustments. A character is selected or deleted only by its own account; a new character's starting values come from configuration, never the request, and it keeps only the appearance parts the client's creator offers. A finished tutorial is recorded for the connection's own selected character, never the one the report names, and earns nothing | Partly: ownership, creation and the tutorial (`CharacterFlowTests`, `CharacterStoreContract`, on the in-memory and PostgreSQL stores); appearance item ids are not checked against the client's item data yet, and the rest comes with game logic |
| T-G4 | Traffic between client and server is read | The client fixes the protocol, including its encryption, and the server cannot change it; nothing is sent to the client that it may not see | Accepted: a property of the client |
| T-G5 | Game account passwords are cracked from a database copy | The game server keeps only a PBKDF2-HMAC-SHA256 hash of what the client sends, with a random 16-byte salt for each account and 600,000 rounds, OWASP's figure; it refuses to start with fewer. The stored value names its scheme and rounds, so a higher setting applies to new accounts at once and to each older one at its next login with the right password, and text in any other form, an unhashed digest among it, is refused rather than compared. The admin server never reads the column | Mitigated: hashed and checked (`StoredPasswordTests`, against RFC 7914's published values; `PasswordHasherTests`, `LoginFlowTests`, `AccountSettingsTests`), and kept in PostgreSQL only in that form (`PostgresAccountStoreTests`), where a password not in it is refused rather than compared. The client hashes the password with unsalted MD5 before sending it, which the server cannot change (T-G4) |
| T-G6 | A handshake switches encryption off, or one client predicts another's seeds | Handshake values that derive the plaintext seed cannot be constructed; generation re-draws them and fails loudly rather than fall back; values come from a cryptographic generator | Mitigated: `HandshakeKeysTests` |
| T-G7 | Credentials from login packets reach logs | Password hashes are held in a type that prints as `***`, as clients send them and as the server keeps them; the handshake prints its shift, never its seeds | Mitigated: `SecretTests`, `StoredPasswordTests`, `HandshakeCodecTests`; email addresses are not logged either |
| T-G8 | Game account passwords are guessed, or any account is logged in to | Outside Development an account must be created before it logs in, with the password it was created with, checked against its hash, compared in constant time; the server refuses to start with that switched off; hashes are made and checked a few at a time, so a burst of attempts slows only other logins; a throttle per account and per address. An unknown address is refused before any hashing and a wrong password after it, which tells an attacker nothing new: the client is told which of the two it is, and can ask whether an address exists | Partly: registration and passwords enforced (`LoginFlowTests`), and the start-up check; no throttle yet (planned with persistence) |
| T-G9 | A player gets the game master console | Only configuration names game master accounts, never a packet; the flag opens the client's console and nothing more, and every game master request is checked again by the server | Partly: the flag comes only from configuration (`LoginFlowTests`); no game master requests are handled yet |
| T-G10 | One account is played twice at once, by two clients or by one client naming it in both of its slots: each copy spends the same items, messages reach the wrong copy, and a match pays twice | An account is live on one connection at a time. A login naming an account twice, or an account another connection holds, is refused; the connection already playing is never closed for it. The check follows the password check, so it cannot tell anyone whether an account is online, and it is one step with the claim, so of two logins at once exactly one succeeds. An account is freed when its connection closes, including by the idle timeout; a match pays each character once whatever seats it holds, its payments keyed by the match and the character (T-G36) | Mitigated: login refuses both (`LoginFlowTests`, `LoggedInAccountsTests`); a match keeping a character twice pays it once (`CharacterStoreContract`) |
| T-G11 | A crafted request makes the server echo an account slot the client then writes through: the client stores the characters a creation or deletion answer carries at the slot it names, without checking it, so an echoed slot of the attacker's choosing is a write into the client's memory at an offset they pick | Only a slot the connection holds is ever echoed; any other is answered for slot 0, and the request still gets an answer, since the client waits for it with no time limit | Mitigated: `CharacterFlowTests` (slots 1, 7 and 255 on a one-account connection, for creation and deletion); the cash answer, whose slot is a full 32-bit value, the same way (`ChannelAndLobbyFlowTests`) |
| T-G12 | Character names are listed by asking about each one: the name check and the in-game lookup both say whether a name is taken | A name no client could create is answered without a lookup; a throttle per connection, and collapsing the copies of one request the client sends on each of its connections, come with the second connection of the game stage | Open: no throttle yet |
| T-G13 | Pictures the client sends of its characters fill the disk, or are written outside their folder | Kept only when a folder is configured; named by the character's id alone, so nothing the client sends reaches the path; only for a character the connection has selected, one file per character, each replacing the last; each bounded by the frame size | Mitigated: `ChannelAndLobbyFlowTests`; no limit on how often a client sends one, which waits for the per-connection packet limit (T-G2) |
| T-G14 | A modified client enters and leaves a lobby over and over, and each time the server tells everyone in it | Each entry and leave is one small update to each player in the lobby, which is bounded by the channel's capacity; a player is added once however often it enters | Open: no limit on how often a client enters or leaves, which waits for the per-connection packet limit (T-G2) |
| T-G15 | A development setting reaches production and leaves clients waiting: with unhandled packets dropped instead of refused, a request this server cannot answer is never answered | The server refuses to start with the setting on outside Development, as it does with registration off (T-G8) | Mitigated: the start-up check; the drop itself is tested in `SessionTests` |
| T-G16 | A modified client creates rooms without end, filling the server's memory and the room list every player in the lobby is sent | A connection is in one room at a time; a channel holds at most `Rooms:MaxPerChannel` rooms, checked and taken in one step so that rooms created at once cannot pass it; a room's name is bounded by `Rooms:MaxNameLength`; the connection limits (T-G2) bound who can create; a room list too large for one frame is sent in frames that fit | Mitigated: `RoomFlowTests`, `RoomRaceTests`, `RoomRulesTests`; no limit on how often one connection creates and leaves, which waits for the per-connection packet limit (T-G2) |
| T-G17 | A room's password is read or got round, through the room list every player in a lobby is sent | The lobby is told only whether a room has a password, never what it is; only a player who entered with it is sent it, in the room it is sent; a request to enter is compared with it in constant time; quick join never picks a room with a password, as its request carries none; the view of a room shows only who is in it | Partly: `RoomFlowTests`; no limit on wrong guesses, which waits for the per-connection packet limit (T-G2) |
| T-G18 | A crafted request acts on someone else's place in a room: takes a chosen slot, seats another player's character, makes another player leave, or changes the room in its host's stead | Room requests to enter or leave name no slot and no player: the server seats a connection's own selected characters in slots it chooses, and a leave takes out the connection that sent it, whatever room number it names; a connection is in one room at a time, and a request to create or enter one from a room is refused. In a room, a request counts only from a connection in it while it waits for its match: a player readies, changes team and picks weapons only for its own characters, and only the host changes the room's options, opens and closes slots, and sends a player out; a slot is opened or closed only while empty, since the client sets a slot's status without checking what it holds; a team change moves all of a connection's characters or none; an expulsion never takes the host's own characters. Anything else is dropped. The report on its own code that the client adds to each room request is not checked, and nothing is decided by it | Mitigated: `RoomFlowTests`, `TwoAccountRoomTests`, `RoomActionFlowTests`, `RoomRaceTests`, `RoomRulesTests` |
| T-G19 | A player who is gone keeps a seat, so the room can never start and its host is never replaced | A connection that closes, for any reason including the idle timeout, leaves its room before anything else is released, and the room is told; when the host goes, the player in the lowest slot hosts; a lobby entry or channel move from a room leaves the room first; a member that stops reading is closed once its send queue is full, and leaves its room like any other | Mitigated: `RoomFlowTests`, `TwoAccountRoomTests`, `RoomRaceTests` |
| T-G20 | A modified host picks a map, a mission or a player a weapon, that the client never offers, so that every player's client is sent something it cannot draw or play. A match started with a mission the client does not have leaves every client in the room without a map | In a room of teams the host's map must be one the client's own map list lets a host pick in the channel's mode, its random picks included (`Rooms:MapsByChannelMode`), and every mode in use needs such a list or the server does not start; in a mission room the host's mission must be one the client lists (`Rooms:Missions`), which must hold the mission every new mission room plays; a match starts only with one of those; a refused change is answered with the room as it is. A random pick of map, which the client cannot load, is played on a map drawn at the start from the pick's group and `Rooms:RandomMapExtras`, every one a map the client loads; the server does not start with a random pick a mode offers that has nothing to draw from, or with a random pick in a group. Every player picks a weapon from the client's own files, which this server does not read yet, so it is kept as sent; the random pick is played as a weapon drawn at the start from `Rooms:RandomWeapons`, which the server does not start without, or with the pick itself in | Partly: maps and missions by `RoomActionFlowTests`, `RoomRulesTests`, `RoomSettingsTests`, `MatchFlowTests`, `TeamMatchFlowTests`; weapons are not checked until the server reads the client's data |
| T-G21 | A modified client clears a mission at once, or skips its levels, for whatever a cleared mission earns | A level begins only when it is the next one and the mission has it, as many as `Rooms:Missions` gives it, and a later level or the clear only while a shot is played; the mission is cleared only while its last level runs; every other request, the copies every other client sends included, changes nothing | Partly: `MissionLevelsTests`, `MatchFlowTests`, `TurnFlowTests`; the kills that end a level happen in each client's play of a shot, which the server does not see, so a client can still ask for the next level after a shot that killed nothing, and earn a clear's pay: at most the first level's cost in experience a match (`RewardSettingsTests`) |
| T-G22 | A client that stops answering, or never reports, holds up a match for everyone: a match's or a level's first turn waits for it, or its room waits for its result card | Every such wait is bounded, as timers on the server's clock (`Matches:LoadWait` once the first client has loaded a match between teams and `Matches:LongestLoad` in all, `Matches:LevelReadyWait`, `Matches:ResultWait`), which find nothing to do once the match has moved on; a player who leaves or whose connection closes is no longer waited for, and its leaving starts a first turn that waited only for it; a team every character of which has left or given up loses. A report of a match loaded counts only for the client that sends it, so no client can hurry another's | Mitigated: `MatchFlowTests` and `TeamMatchFlowTests` (on a manual clock), `MatchRaceTests` |
| T-G23 | A packet about a match reaches a client after the match ended: the client acts on it whatever screen it shows, and leaves its result screen | The end is sent once, under the rooms' lock, and nothing about a match's turns is answered once it is over; a start, level, report or give-up arriving then changes nothing | Mitigated: `MatchFlowTests`, `MatchRaceTests` |
| T-G24 | The server sends a match start, result or set of cards the client cannot read safely: it reads a result's rows and the cards by position without checking how many came, and looks the starts up by slot | The codecs build a result with a row for each of the room's eight slots, in order, and exactly eight non-null cards, never a card past the eighth or a slot outside the room, and a start naming each slot at most once; anything else cannot be written | Mitigated: `MatchCodecTests`, `ResultCodecTests` |
| T-G25 | A modified client acts out of turn: it shoots, passes or walks for a character whose turn it is not, or for another player's, so every other client plays a shot no turn was given to | A shot, a pass, a walk or a place is taken only for the character whose turn it is, from the client that plays it, and a shot once in a turn; a death only for the client's own character, once; anything else is dropped and logged | Mitigated: `TurnFlowTests` |
| T-G26 | A modified client sends a malformed shot or reports fabricated damage to inflate its score and pay | Every shot is decoded in full before relay, with each kind in its own list, counts bounded by bytes left and no trailing bytes. The server closes the sender of an unreadable shot. Stats use one accepted shot per turn and damage to opponents in play. A team kill needs a matching death step and the victim owner's first death report. Team EXP and gold are capped, and card amounts draw from the capped base pay. | Partly, covered by `TurnCodecTests`, `ProtocolReplayTests`, and `MatchStatisticsFlowTests`. The shooter's client still decides the hits and damage in a well-formed shot. |
| T-G27 | A client that stops answering holds up every turn: a turn waits for a shot or a pass that never comes, or a shot for a report that never comes | Every wait is bounded: `Matches:TurnWait`, after which the server passes the turn, longer than the client's own turn so it never cuts one short; `Matches:ShotWait` once the first client has played a shot back, and `Matches:LongestShot` in all; a player who leaves or whose connection closes is no longer waited for, and a turn of theirs passes on | Mitigated: `TurnFlowTests` (on a manual clock), `MatchRaceTests` |
| T-G28 | A shot, a pass or a fall sent back to its sender comes round again for ever: the client sends on any it is given that names one of its own characters | Those go to every other client in the match and never back to their sender. Items are the other way round: a client acts on an item only in the server's copy and sends none on, so each goes to everyone, its sender included | Mitigated: `TurnFlowTests`, `ItemFlowTests` |
| T-G29 | A modified client gives its characters any item it likes, catches boxes no shot dropped, or draws only the rarest items | An item packet is passed on only for one of the sender's own characters, only while a match runs. In a mission the clients decide items, and each packet goes on as it came. Between teams the server keeps the boxes on the field, places boxes of its own, and draws the item of every box a ghost catches and of every bonus, which every client gives only from the server's copy: a catch counts only from the ghost's own client, for a box on the field, once, and a bonus once for each shot, for its shooter; anything else is dropped, and no screen gives it. A box a missile catches is the shooter's client's to draw, since it has played the shot before the server sees it: the server takes the box off the field and logs a catch of a box not on it, or of an item no box gives, but passes the shot on. Items last only as long as their match and earn nothing | Partly: `TeamItemFlowTests`, `ItemFieldTests`, `ItemDropsTests`, `ItemFlowTests`; a mission's items, and between teams what a missile catches, are still the clients' |
| T-G30 | A crafted item or ghost packet crashes every client it reaches: the client looks characters up by its slot, and a team's item lists by its team, without checking either | Every item and ghost packet refuses a slot outside the room, and a team other than one of the three team numbers or, where the client skips a team, 0xFF; a body the codec refuses closes its sender's connection and goes nowhere. A ghost is sent off or reported only by its own client, once its character is dead | Mitigated: `ItemCodecTests`, `ItemFlowTests`, `ProtocolReplayTests` |
| T-G31 | A modified host starts a match between teams of different sizes, so that one team plays outnumbered | A match between teams starts whatever the size of each team, one of them even empty, as the client lets a game master start one; the server takes any host's start alike, so a game master or moderator can start one from any client. A match still starts only once every other player in the room is ready, so no one plays outnumbered without having readied with the teams in view | Accepted: `TeamMatchFlowTests`, `MatchFlowTests`; keeping uneven starts to game masters is a later step |
| T-G32 | One side plays with a captain and the other without: the client fires every shot of a captain twice, in any game mode, so a match naming a captain outside the modes with captains, or for one team alone, gives that side an edge. A modified client volunteers another player's character, asks for the captains as a guest, or starts without asking, to steer who captains | The start names a captain for each team in `CaptainItems` and `CaptainNoItems` (modes 2 and 3) and none in the others; each is drawn evenly from its team's volunteers, or from all its characters when none volunteers, so a start without asking still names one for each team with a character, and a team with none has none. Only the host asks for the choice, only in those modes, and only a player's own characters volunteer or withdraw, while the choice lasts; anything else is refused or dropped and logged | Mitigated: `CaptainFlowTests`, `TeamMatchFlowTests`, `MatchFlowTests` |
| T-G33 | A modified client fires extra shots, or uses items given to a captain, as if its character captained its team | A shot is the shooter's client's own work (T-G26), and its client decides whose shots are doubled from the captains the start named; the server names them, but does not yet count a shot's missiles or check an item gift against the turn, the team and the captain | Accepted for now: checking shots and gifts on the server is a later step |
| T-G34 | A client is told that what it did was kept when it was not: an account, a character or a finished tutorial that a restart, a failed write or a database outage loses | The database is the game server's only copy of what lasts beyond a connection: every request reads it and waits for each write, and a write that fails ends the request and its connection, so no answer reports anything the database did not keep; ids are handed out by the database; the server does not start on a schema older than it needs | Mitigated: `AccountStoreContract` and `CharacterStoreContract` on the in-memory and PostgreSQL stores, each read again over new connections; `ProgressAcrossARestartTests`, where a second server over the same database lists the account's character with its tutorial finished; `SessionTests` for a store that fails; `SchemaCheckTests` |
| T-G35 | A mission's enemies stand in different places on different clients, so one shot hits other enemies on each screen, and the clients' counts of the enemies killed, by which each asks for the next level, drift apart: a client is sent an enemies' turn twice, misses one, or is sent one that places the level's first enemies again; or a client that never reports the enemies' turn over holds up every turn | Every client moves its own copy of the enemies, alike only if each is sent every enemies' turn once: each goes to every connection in the match exactly once, however many characters it plays, ghosts and players who gave up included, after every shot in a level whose enemies take turns, and never after a pass, a turn the server passes, a shot that begins the next level or one that clears the mission; it carries the level's turn count, which a shot has raised above 0, never the 0 that places a level's first enemies; a report counts once for each connection and only for the enemies' turn running; no character has the turn meanwhile; the next turn waits for every client, but no longer than `Matches:EnemyTurnWait` once the first has reported and `Matches:LongestEnemyTurn` in all, and a player who leaves is no longer waited for | Mitigated: `EnemyTurnFlowTests` (on a manual clock), `MatchRaceTests`, `MissionLevelsTests`; whether a level's enemies take turns is what the request that began the level says, so a modified client can stop them for everyone, as it can clear a level early (T-G21) |
| T-G36 | A match applies pay or medals twice, loses them, or applies only some of them after a crash, retry or concurrent update | The server computes the payment and awards under the rooms' lock and saves them outside it. The match and its payment rows share one transaction with the character updates. A payment row keyed by match and character gates EXP, gold, the win or loss, and all three medal increments. The transaction locks each character's row so concurrent matches both count. It retries failed writes up to `Rewards:PayoutAttempts` and logs lost payments and medal awards. Absolute EXP and gold are sent after commit. The client adds medals when it receives the result. | Mitigated by `CharacterStoreContract`, `PostgresCharacterStoreTests`, `MatchPayoutsTests`, and `RewardFlowTests`. A failed payment can leave the client's medal counts ahead of the database until re-login. |
| T-G37 | A card shows a reward for one character but pays another, pays twice on a replay, pays when a pick was refused, or is shown before its payment is kept | The eight non-null offers are fixed at the match's end by character id, not by card position, and kept with the match. A pick can reserve only one free card for one of the connection's own characters; a taken card is refused to a manual picker, while a timed pick chooses a card left. A picked card and its gold or experience are kept in one transaction under the character's row lock, keyed by match and character, with each card index unique within the match. The card is revealed and its absolute balance is sent only after the write commits. A player leaving before a pick earns no card | Mitigated: `CardRewardFlowTests`, `CharacterStoreContract`, `PostgresCharacterStoreTests`; cards' base pay still depends on the match outcome (T-G26) |
| T-G38 | A modified client wears several bracelets at once, as parts of its appearance they are not made for, and is paid the bonus of each after every match | What a character wears is read from the items kept for it, never from the client, so every bracelet was bought or won. An item is worn only as the one part the client's item table makes it for, checked for a move, for the other item of a swap and for a purchase to wear, and one left on another part from before gives no bonus, ability or set. Each bonus is a share of the match's own capped pay, and one that has expired pays nothing | Mitigated where the host has the client's item table (`Items:DefinitionsFile`), without which no new bracelet is given a bonus and the client's word for the part is taken: `InventoryFlowTests`, `ShopFlowTests`, `CharacterStoreContract`, `AccessoryBonusesTests` |
| T-G39 | A modified client gives its mission's levels as many turns as it likes, so that they never run out, or a single one, so that the mission is lost for every player in the room | Where the host names the client's own file of the mission (`Rooms:MissionFiles`), the server works the number out itself, and a client that says another is logged. Without the file only the request that begins a level counts, once | Partly: `MissionTurnLimitsTests`, `TurnLimitFlowTests`, `MissionLevelsTests`; without the file the first client to ask for a level is believed |
| T-G40 | A modified client reports that its turns take no time, to have the turn before its teammates, or more often than the other team | The teams take turns whatever anyone reports, and everyone in a team has one turn before anyone has another, so a false report moves a player only within its own team's round. Delays are added up in more bits than they are sent in, so a huge one cannot wrap round to a small one, and a turn the server passes for a silent client counts as its whole time | Accepted: `TurnOrderTests`, `TeamMatchFlowTests`; the time and the walk a turn takes are counted by the client alone |
| T-G41 | A modified client acts on a guild without the right to: it invites, expels, changes grades or the notice, or takes the guild over, in its own guild or another; or it speaks to a guild it is not in, or under another member's name | The character asking is the one the connection selected and its messenger was opened for, never one the packet names, and the guild is the one that character is in. Its grade, the other member's and every limit are checked under the guild's row lock, in one step with the change, and the database itself keeps each guild one master who is its member and each character one guild. A chat line goes to the members of the speaker's guild alone, with the name and ids the server has; the private login id is never sent to anyone else | Mitigated: `GuildStoreTests`, `GuildFlowTests`, `GameListenerTests` |
| T-G42 | A guild is given points its members did not earn, or the same match counts twice | The server works the points out from the match's own result, only for characters whose players saw it to its end, and keeps them in the transaction that pays the match, once however often it is kept, with the characters locked before the guilds as in every other change that takes both. Points stop at the most the client can be sent | Partly: `GuildStoreTests`, `MatchPayoutsTests`, `RewardSettingsTests`; the damage a Force medal is given for is the shooter's word (T-G26) |
| T-G43 | Guild packets are used against another player's client: it fails on some of them while it has no guild, and an invitation takes its player's attention | What the client needs a guild for is sent only to connections shown one, on the game connection and in order, and stops before a player is told it left or was expelled. A player is asked about one invitation at a time, one for each guild however many members invite, and none during a match | Partly: `GuildFlowTests`; a player who refused can be invited again at once |
| T-G44 | A player rises in the ranking without earning it, or a failed or repeated update leaves places missing, doubled or compared with the wrong ones | Nothing a client sends goes into the ranking: an update reads each character's level, experience and medals as the matches it was paid for left them. It is made in one transaction, once for each time it is due however many servers ask, and holds the characters' rows in the order matches take them. The database itself keeps one character to a place | Partly: `RankingStoreTests`, `RankingUpdatesTests`, `RankingTimesTests`; the experience and medals rest on the damage clients report (T-G26) |
| T-G45 | The ranking is used against a client or the server: a page of more rows than the client has room for, or a row marked that its page does not have, makes the client fail; or a modified client asks for pages, names and places without end | A page of more than ten rows can be neither built nor read, and a search marks only a row it found on the page it sent just before. The place shown as the player's own is that of the character its connection selected, never one the packet names. What is no character's name is not looked for. Each request is one or two reads by an index, and the ranking shows only what any profile does | Partly: `RankingCodecTests`, `GameListenerTests`; requests are not limited until connections have a packet limit (T-G2) |
| T-G46 | A player is paid for a quest that is not done, is paid for one twice, or has a match counted that it did not finish | A claim names only the quest and the reward picked. Whether every goal is done, what the quest pays and whether a necklace doubles it come from what the server holds when the claim's turn comes. The reward, the quest claimed and a record of both are kept in one transaction, under the character's lock, and the database keeps one claim for each time a quest is given. A match counts in the transaction that pays it, once however often it is kept, and only for characters whose players saw it to its end | Partly: `QuestClaimFlowTests`, `QuestMatchFlowTests`, `PostgresCharacterStoreTests`; kills and the boxes a shot catches are the shooter's word (T-G26, T-G29) |
| T-G47 | A modified client reports an emotion its waiting room never showed, for a quest that asks for one | The report counts only in a room that waits, for a quest the character has that asks for that emotion, and only when the players of so many characters there spoke in the last five seconds. The same lines count once for each character that reports them | Partly: `QuestEmotionFlowTests`; only the clients know which words are emotions, so any line counts as one |

### Supply chain and CI

| Id | Threat | Control | Status |
|---|---|---|---|
| T-S1 | A vulnerable dependency or base image ships | Versions are pinned; Dependabot proposes updates weekly for Maven, NuGet, base images, compose images and actions; the `security` workflow scans both images on every change and weekly, fails on fixable HIGH or CRITICAL findings, and keeps an SBOM of each | Partly: no static analysis of our own code yet (CodeQL) |
| T-S2 | A compromised CI action reads the repository or its secrets | Workflows grant `contents: read` only; every action is pinned to a full commit hash, so a moved tag cannot change what runs; Dependabot updates the pins | Mitigated |
| T-S3 | Containers run with more privilege than they need | Both server images run as non-root users | Mitigated |
| T-S4 | The local Keycloak setup is copied to a shared environment | It runs `start-dev`: HTTP, an embedded database, a bootstrap admin | Open: production configuration not written |

## Open risks, in order

1. **T-D1:** the services run as the database owner. This makes T-R4 and
   T-R5 reachable through a single service flaw.
2. **T-R5 and T-R6:** no automatic copy of the chain head outside the
   database.
3. **T-S1:** no static analysis of our own code yet.
4. **T-A4:** no MFA for operators.
5. **T-R2:** refused attempts are not recorded.
6. **T-G8:** no login throttle, so passwords can be guessed as fast as the
   server hashes them, a few at a time, and every other login waits behind the
   guesses.
7. **T-G12:** no throttle on name checks, so character names can be listed.
8. **T-A3, T-A5 and T-S4:** local-only settings that need changing before any
   shared deployment.
9. **T-G20:** weapons are kept as the client sends them, so a modified client
   can send its room one that the other players' clients do not have, until the
   server reads the client's own data.
10. **T-G21 and T-G35.** The client requests the next mission level and says
    whether its enemies take turns. A modified client can clear a level early or
    stop the enemies taking turns. Base EXP is capped at the first level's cost.
    It also says how many turns the level allows, which counts only for a mission
    whose file the host has not given the server (T-G39).
11. **T-G26.** The shooter reports damage, so a modified client can inflate its
    score, Force medals, base pay and card amounts. The base limits also bound
    the card amounts derived from them, and the share of base pay a bracelet
    adds, but not how many kills it is paid for. Checking hits requires
    server-side health and shot validation.
12. **T-G29:** the clients still decide a mission's items, and between teams the
    item a missile catches, so a modified client can give its characters any item
    that way. Between teams, the boxes a ghost catches and every bonus are the
    server's. A gift can earn support if it matches a player's team, role and the
    current turn. The server counts a giver's item slot once per turn, so a
    modified client can still claim support for items it did not hold.
13. **T-G33:** a captain's doubled shots and the items given to it are its
    client's own work, so a modified client can fire extra shots, or use gifts it
    was not given. Checking them needs the server to count a shot's missiles and
    follow gifts, a later step.
14. **T-G31:** a match between teams starts with teams of any size, from any host,
    so a modified client can start one in which its side outnumbers the other. Every
    other player in the room must be ready first. Keeping uneven starts to game
    masters, as the client does, needs the server to remember who is one after login.
15. **T-G40:** the client counts how long its turns take, so a modified client can go
    first in every round of its own team. It gets no more turns for it.
16. **T-G42:** a guild's points count the Force medals of its members, which rest on
    the damage a client reports (T-G26), and two players can meet again and again for
    the points, as they can for the pay.
17. **T-G43:** a player who refused an invitation into a guild can be invited again at
    once, until connections have a packet limit (T-G2).
18. **T-G44:** places in the ranking come from experience and medals, which rest on
    the damage a client reports (T-G26), and two players can meet again and again to
    rise in it, as they can for the pay.
19. **T-G46:** the kills and the boxes a quest counts rest in part on the shots a
    client reports (T-G26, T-G29), and two players can meet again and again to finish
    their quests. Each quest pays once, and a daily one once a day.
20. **T-G47:** the server does not know the client's words for emotions, so a modified
    client can have a quest count while the others in its room only chat.
