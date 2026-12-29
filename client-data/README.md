# Client data

This folder can hold a local item drop table for a server that sets
`Matches:ItemDropsFile`, the client's shop table for a server that sets
`Shop:CatalogFile`, the client's item table for a server that sets
`Items:DefinitionsFile`, the client's item option table for a server that sets
`Items:SetBonusesFile`, the client's bingo card table for a server that sets
`Bingo:CardsFile`, the places where characters start on the client's maps for a server
that sets `Matches:StartPlacesFile`, and the client's own files of its missions for a
server that sets `Rooms:MissionFiles`. The default item pool comes from
`Matches:ItemBoxItemIds` in `appsettings.json`; with no shop file, the shop sells nothing;
with no items file, no item can be used; with no item option file, the server gives no
bonuses for sets of clothes; with no bingo card file, the shop sells no bingo
cards; with no file of start places, every match starts its characters in one place; with
no file of a mission, the clients say how many turns its levels allow. See
[ADR 0010](../docs/adr/0010-no-game-client-files.md) for the repository's handling of
game-client files.

The server finds this folder by looking up from where it starts, so `dotnet run`
finds it from the repository. `docker-compose.yml` mounts it read-only into the game
server's container.

| Table | The client's file | Used for | Setting |
|---|---|---|---|
| The item drop table | `data06.0m` | Optional override for server-drawn ghost box catches and bonuses in team matches | `Matches:ItemDropsFile` |
| The shop table | `data01.0m` | The rows of the shop, which the client's buy requests name | `Shop:CatalogFile` |
| The item table | `data00.0m` | What kind of item each of the client's items is, for the items players use and wear | `Items:DefinitionsFile` |
| The item option table | `data08.0m` | What wearing a set of clothes gives | `Items:SetBonusesFile` |
| The bingo card table | `data09.0m` | What fills each bingo card the shop sells, and what completing it gives | `Bingo:CardsFile` |

## Using the client's files

The server reads its five tables from copies of the client's own data files, kept in
this folder. They are the client's files, so they stay on your machine: this folder's
`.gitignore` keeps everything but this README out of the repository.

1. Copy `data00.0m`, `data01.0m`, `data06.0m`, `data08.0m` and `data09.0m` from the
   `DataSub` folder of your client into this folder, as they are; the table above says
   which holds which. Those are the files of the client this server is built against. The
   server tells each table by its content, not by its name, so a client that names or
   numbers its files otherwise works too: copy its whole `DataSub` folder, and step 2
   finds them.
2. Check which file holds which table, from `game-server/`:

   ```sh
   dotnet run --project src/OpenTaan.GameServer -- identify client-data
   ```

   It prints a line for each file, such as `…/client-data/data01.0m: the client's own
   file of the client's shop table`, and then stops: it needs no database and no
   settings. It also knows the start places and the missions' files below, and says any
   other file holds no table the server reads.
3. Name each file in its setting. The server reads no file a setting does not name:
   without these settings it leaves the folder alone, the shop sells nothing, no item
   can be used, sets of clothes give no bonuses from the server, there are no bingo cards,
   and item boxes give the items of `Matches:ItemBoxItemIds`. Leave
   `appsettings.json` as it is, as the repository keeps it, and give the settings where
   your way of running the server reads them:

   - **From a clone, with `dotnet run`,** as user secrets, which stay outside the
     repository and which `dotnet run` reads, as it runs the server in Development:

     ```sh
     dotnet user-secrets set Matches:ItemDropsFile client-data/data06.0m --project src/OpenTaan.GameServer
     dotnet user-secrets set Shop:CatalogFile client-data/data01.0m --project src/OpenTaan.GameServer
     dotnet user-secrets set Items:DefinitionsFile client-data/data00.0m --project src/OpenTaan.GameServer
     dotnet user-secrets set Items:SetBonusesFile client-data/data08.0m --project src/OpenTaan.GameServer
     dotnet user-secrets set Bingo:CardsFile client-data/data09.0m --project src/OpenTaan.GameServer
     ```

     Environment variables, such as `Shop__CatalogFile=client-data/data01.0m`, do the
     same for one run.
   - **A published server** reads them from `appsettings.Production.json` beside it:

     ```json
     {
       "Matches": { "ItemDropsFile": "client-data/data06.0m" },
       "Shop": { "CatalogFile": "client-data/data01.0m" },
       "Items": {
         "DefinitionsFile": "client-data/data00.0m",
         "SetBonusesFile": "client-data/data08.0m"
       },
       "Bingo": { "CardsFile": "client-data/data09.0m" }
     }
     ```

   - **With Docker,** from `docker-compose.override.yml`, as the next section shows.

   A relative path, in a setting or a command, is looked for from the folder the
   server starts in and then in each folder above it, so `client-data/…` is found from
   anywhere in the repository. At start the server logs how many rows, items, sets or
   cards it read from each file. A file that does not hold the table of its setting stops it, with a
   line that names the table the file holds.

Use the tables as the players' clients have them. A request names only a row of the
shop, an item or a card, so a table that differs from theirs makes the server and their
clients disagree.

### With Docker

`docker-compose.yml` mounts this folder read-only at `/app/client-data` in the game
server's container. Name the files in a `docker-compose.override.yml` beside it:

```yaml
services:
  game-server:
    environment:
      Matches__ItemDropsFile: client-data/data06.0m
      Shop__CatalogFile: client-data/data01.0m
      Items__DefinitionsFile: client-data/data00.0m
      Items__SetBonusesFile: client-data/data08.0m
      Bingo__CardsFile: client-data/data09.0m
      TZ: Asia/Ho_Chi_Minh
```

`TZ` sets the time zone of the times the client is shown, and of the time the characters are
[ranked at](../game-server/README.md#ranking). A container keeps both in UTC without it; see
[Items and the shop](../game-server/README.md#items-and-the-shop).
The commands run in the container too, without the database:

```sh
docker compose run --rm --no-deps game-server identify client-data
```

### Converting a table

`convert` writes the table a file holds in another form, here as XML:

```sh
dotnet run --project src/OpenTaan.GameServer -- convert client-data/data01.0m client-data/shop.xml --to xml
```

`--to` takes `original`, for the client's own file, `xml` or `json`. The client's own
file and its XML convert to each other and keep every record. Either converts to the
JSON of what the server uses, which holds nothing else and so converts to no other
form. Before writing, a conversion reads back what it would write, and it never writes
over a file that is there already. The JSON of the shop table holds every row the shop
lists.

In Docker the folder is read-only, so give a conversion a folder it can write in for
that one run. On Linux, also add `--user "$(id -u):$(id -g)"` before `game-server`, so
that the container may write in your folder:

```sh
docker compose run --rm --no-deps -v ./client-data:/app/converted game-server \
  convert client-data/data01.0m converted/shop.xml --to xml
```

## The item drop table

Set `Matches:ItemDropsFile` to a local copy of the client's item drop table, such as
`client-data/data06.0m`. The server reads the table in any of three forms and
tells them apart by their content, whatever the file is called:

- the client's own file of the table, copied as it is from the client's data;
- its XML, which keeps every field of every record, and converts back to the client's
  own file;
- the JSON of its rows, which holds only what the server uses.

A file in none of them, or the client's own file of another table, stops the server
at start with a line that says so. The server draws each distinct item ID of the rows
with equal odds.

The JSON lists the rows under `drops`, each with every field the client gives a row:

```json
{
  "drops": [
    { "itemId": 2561, "minQuality": 0, "maxQuality": 100, "weightAtMin": 10, "weightAtMax": 20 },
    { "itemId": 2562, "minQuality": 40, "maxQuality": 100, "weightAtMin": 1, "weightAtMax": 5 }
  ]
}
```

The XML holds the item definitions the client's table starts with and then its rows,
each field an attribute, in the client's order:

```xml
<ItemDropTable compressed="true" scrambleKey="0x0BADF00D">
  <Items>
    <Item itemId="2561" field0A="3" field0C="2" field10="599" field14="damage" field18="7" field1C="9" />
  </Items>
  <Drops>
    <Drop itemId="2561" minQuality="0" maxQuality="100" weightAtMin="10" weightAtMax="20" />
  </Drops>
</ItemDropTable>
```

The root says how the client's own file wraps the records. A field named by an
offset, such as `field0A`, is one whose order and width are known but not its meaning.
An item's `key` and `objectKey` are written only where they differ from what the
client's table gives them: its `itemId`, and its place among the items from 0. A
number is decimal, or hexadecimal after `0x`.

These examples use invented item IDs for testing.

## The shop table

Set `Shop:CatalogFile` to a local copy of the client's shop table, such as
`client-data/data01.0m`, to open the shop. The server reads the table in any of three
forms and tells them apart by their content, whatever the file is called:

- the client's own file of the table, copied as it is from the client's data;
- its XML, which keeps every field of every record, and converts back to the client's
  own file;
- the JSON of the rows the server sells, which holds only what the server uses.

A file in none of them, or the client's own file of another table, stops the server
at start with a line that says so. The rows must be the client's own: a buy request
names only a row and the price the client shows for it, so the server sells what the
row says and refuses a request whose price differs.

The client's table holds stocks, each a thing the shop shows, and their rows, each a
way to buy one. From the client's own file or its XML, the server sells every row of a
stock the shop lists that gives an item, a bingo card or both. An item that lasts some
days and has a quantity of 0 gives one, as the client shows such an item by its
days alone. A row the shop lists nowhere is not sold.

A row that sells a bingo card names it by its id in the client's bingo card table, so it
is sold only with that table too; see [The bingo card table](#the-bingo-card-table). A
stock may be for characters of some level and up: the client offers it to no lower one,
and the server refuses it. A row may also give gold with its item, which the client lists
among what the buyer gets at once.

A bingo material a row gives, such as the gems most rows paid in cash give with their
item, goes in the buyer's bingo inventory. The server tells those items from the item
table, so `Shop:CatalogFile` needs `Items:DefinitionsFile` too: with one and not the
other, the server does not start.

The JSON lists the rows under `rows`:

```json
{
  "rows": [
    { "shopItemId": 7001, "currency": "Gold", "price": 1500, "items": [ { "itemId": 520001, "quantity": 1, "days": 7 } ] },
    { "shopItemId": 7002, "currency": "Cash", "price": 900, "items": [ { "itemId": 520002, "quantity": 1 }, { "itemId": 530001, "quantity": 5 } ], "givenGold": 27000 },
    { "shopItemId": 7010, "currency": "Gold", "price": 100, "items": [], "bingoCardId": 81, "minimumLevel": 5 }
  ]
}
```

Each row has a unique `shopItemId`, a `currency` of `Gold`, `Cash` or `LeagueMoney`,
a `price`, and one or two `items`, or a `bingoCardId`, or both. One for characters of
some level and up has a `minimumLevel`, and one that gives gold a `givenGold`. An item has an `itemId`, a `quantity` from 1 to
65535 and, if it lasts a number of days from its purchase, `days`; without it, the item
never expires. Gold and league money are the character's, cash is the account's.

The XML holds the stocks the shop lists, each with its rows, and then every row by its
id, in the client's order, each field an attribute:

```xml
<ShopTable compressed="true" scrambleKey="0x0BADF00D">
  <Stocks>
    <Stock id="7000" field18="10" field1C="Rose" field20="rose" field24="A red rose" minimumLevel="1" field2A="0">
      <Row id="7001" firstItemId="520001" firstQuantity="1" firstDays="7" secondItemId="0" secondQuantity="0" secondDays="0" bingoCardId="0" givenGold="0" currency="0" price="1500" field30="0" field34="" field38="1" />
    </Stock>
  </Stocks>
  <Rows>
    <RowRef id="7001" />
    <Row id="7003" stock="7000" firstItemId="520003" firstQuantity="1" firstDays="0" secondItemId="0" secondQuantity="0" secondDays="0" bingoCardId="0" givenGold="0" currency="1" price="200" field30="0" field34="" field38="0" />
  </Rows>
</ShopTable>
```

The root says how the client's own file wraps the records. A `Row` in a `Stock` is a
row of that stock; one anywhere else names its stock by its id in `stock`, or holds the
`Stock` where the client's file writes it first. A `RowRef` or a `StockRef` names a row
or a stock written before it, by its `id`. A row's `currency` is 0 for gold, 1 for cash
and 2 for league money, and an item or a bingo card of id 0 is none. A stock's
`minimumLevel` is the lowest level that may buy its rows, and a row's `givenGold` the gold
it gives. An XML or a JSON of the table made before `givenGold` was read must be converted
again: such an XML is refused, and such a JSON gives no gold. A field named by an offset, such
as `field18`, is one whose order and width are known but not its meaning. A `key` and
an `objectKey` are written only where they differ from what the client's table gives
them: the object's `id`, and its place among the objects written, from 0. A number is
decimal, or hexadecimal after `0x`.

These examples use invented IDs for testing.

## The item table

Set `Items:DefinitionsFile` to a local copy of the client's item table, such as
`client-data/data00.0m`, to let players use items, and to have the server check what they
wear. The server reads the table in any
of three forms and tells them apart by their content, whatever the file is called:

- the client's own file of the table, copied as it is from the client's data;
- its XML, which keeps every field of every record, and converts back to the client's
  own file;
- the JSON of its items, which holds only what the server uses.

A file in none of them, or the client's own file of another table, stops the server
at start with a line that says so. The items must be the client's own: a request to use
an item names only the item, and what using it does depends on the kind of item the
client's game data says it is.

The JSON lists the items under `items`:

```json
{
  "items": [
    { "itemId": 510001, "type": 12, "category": 1 },
    { "itemId": 590001, "type": 40, "category": 0 },
    { "itemId": 591001, "type": 41, "category": 0, "soulPoints": 600 },
    {
      "itemId": 525001,
      "type": 25,
      "optionGroups": [
        [ { "type": 7, "from": 5, "to": 25 }, { "type": 9, "from": -5, "to": -25 } ],
        []
      ],
      "category": 3
    }
  ]
}
```

Each item has a unique `itemId` and the `type` the client's game data gives it. The types
`10` to `18` and `20` to `26` are worn, each as one part of the appearance, and the server
lets an item be worn as no other. It acts on three more. `40` is an item that renames its owner's character: using one
takes one of the stack, as long as it has not expired and no other character has the
new name. `41` is an item that gives its owner's character Soul Points, as many as its
`soulPoints` says: using one takes one of the stack, as long as it has not expired and
the character then has no more than 10,000, the most the client lets an item bring it to.
Every other item a player uses is refused. `28` is a bingo material, which a
purchase from the shop or a completed bingo card puts in the character's bingo
inventory. JSON converted before the server read `soulPoints` has none, so no item of
type `41` can be used until it is converted again; the server says so at start.

An item's `optionGroups`, such as those of a ring, a bracelet or a necklace, say which
abilities it can be given: one drawn from each group, and for each empty group one more
from any of the item's groups that it does not have yet. An ability has the `type` the
client knows it by, from 0 to 255, and a value drawn between `from` and `to`, either of
which may be the larger. An item without `optionGroups` is given no abilities, so JSON
converted before the server read them, or when it read only those of rings, has to be
converted again. The client's own file and its XML hold them already.

An item's `category` says whether it is worn, and as what: `1` is normal clothes and `2`
premium ones, which make the sets that [the item option table](#the-item-option-table)
gives bonuses for. JSON converted before the server read it has none, so no clothes make a
set until it is converted again; the server says so at start.

The XML holds the items in the client's order, each an element named by its class and
each field an attribute:

```xml
<ItemDefTable compressed="true" scrambleKey="0x0BADF00D">
  <Items>
    <ItemDef id="590001" name="Rename card" field10="0" type="40" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="rename" field30="Renames a character" soulPoints="0" field28="0" field2C="" />
    <ItemDefPart id="510001" name="Red cap" field10="1" type="12" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="redcap" field30="" soulPoints="0" field28="0" field2C="" field44="1" field46="411" field48="0" field4A="0">
      <OptionGroup objectKey="2">
        <Entry field00="9" field04="1084227584" field08="1094713344" />
      </OptionGroup>
      <Tree>
        <option>
          <bonus>
            <alive exp="0.072" gold="0.5" />
          </bonus>
        </option>
      </Tree>
    </ItemDefPart>
    <ItemDefCostume id="530001" name="Idol" field10="4" type="22" field14="0" field18="0" field1C="1" field1E="0" field1F="0" field20="" field30="" soulPoints="0" field28="0" field2C="" field44="0" field46="0" field48="0" field4A="0">
      <OptionGroupRef objectKey="2" />
      <Costume field08="11" field0C="head_a" field10="skin_a" field14="" field18="" />
    </ItemDefCostume>
  </Items>
</ItemDefTable>
```

The root says how the client's own file wraps the records. An item is an `ItemDef`, an
`ItemDefPart` for an item a character wears, an `ItemDefCostume` for one that dresses a
character in a whole costume, or an `ItemDefPartner`. It holds its option groups, then
its tree, then, for the last two classes, the pieces of its costume, in that order. A
tree is written as plain XML: each node is an element named by its tag, with its
attributes and either its text or its child nodes. An `OptionGroupRef`, a `CostumeRef`
or a `TreeRef` names an option group, a piece of costume or a tree written before it,
by its `objectKey` or its `treeKey`. In an `Entry` of an option group, `field00` is the
ability's type, and `field04` and `field08` are the `from` and `to` of its value, each
written as the 32 bits of a single-precision number: `1084227584` is 5. `field10` is the
item's category, as in the JSON.

A field named by an offset, such as `field14`, is one whose order and width are known
but not its meaning. An item's `key`, which the client finds the item by and the server
names it by, is written only where it differs from its `id`. An `objectKey` or a
`treeKey` is written where it differs from the object's or the tree's place among those
written, from 0, and wherever a reference names it. A number is decimal, or hexadecimal
after `0x`.

These examples use invented IDs for testing.

## The item option table

Set `Items:SetBonusesFile` to a local copy of the client's item option table, such as
`client-data/data08.0m`, to have the server give the bonuses of the sets of clothes that
characters wear. The server reads the table in any of three forms and tells them apart by
their content, whatever the file is called:

- the client's own file of the table, copied as it is from the client's data;
- its XML, which keeps every field of every record, and converts back to the client's
  own file;
- the JSON of its sets, which holds only what the server uses.

A file in none of them, or the client's own file of another table, stops the server
at start with a line that says so. The sets must be the client's own: the client works out
from its own table what a set does to its player's shots, and shows its player the
bonuses from there.

The server tells from the item table which clothes make a set, so `Items:SetBonusesFile`
needs `Items:DefinitionsFile` too: with one and not the other, the server does not start.

The JSON lists the sets under `sets`:

```json
{
  "sets": [
    {
      "category": 1,
      "bonuses": [ { "type": 3, "value": -15 }, { "type": 2, "value": 150 }, { "type": 4, "value": 25 } ]
    },
    { "category": 2, "bonuses": [ { "type": 3, "value": -35 } ] }
  ]
}
```

A set is of a `category` of clothes, `1` for normal ones and `2` for premium ones; any
other is never given. Its `bonuses` are in the order a character comes to have them, and
only the first six count. How many pieces each takes is in the client's code, not in its
table: 1, 2, 3, 4, 5 and 6 for a normal set, and 1, 2, 2, 3, 4 and 4 for a premium one. A
bonus has a `type`, which says what it changes:

| `type` | Changes |
|---|---|
| `1` | How fast its wearer's ghost moves |
| `2` | How far its wearer walks in a turn |
| `3` | The damage its wearer does to its own team, in per cent: a negative `value` makes it less |
| `4` | Its wearer's health |
| `5` | How far the gauge of its wearer's special shot is filled when a match starts |
| `6` | The damage of its wearer's shots |

The XML holds the whole table in the client's order: what the client says of each
ability, the groups abilities come in, and the sets, each field an attribute:

```xml
<OptionTable compressed="true" scrambleKey="0x0BADF00D">
  <Options>
    <Option type="7" text="Reach %+3.f" decimals="0" rangeMin="5" rangeMax="25" />
  </Options>
  <Groups>
    <Group key="300">
      <Entry type="13" from="0.01" to="0.03" />
    </Group>
  </Groups>
  <Sets>
    <Set key="1">
      <Ability type="3" field09="0" value="-15" />
      <Ability type="2" field09="0" value="150" />
    </Set>
  </Sets>
</OptionTable>
```

The root says how the client's own file wraps the records. A set's `key` is its category.
The server uses the sets alone: what a ring can be given comes from the item table. An
option's `key` and an `objectKey` are written only where they differ from what the
client's table gives them: the option's `type`, and the object's place among the objects
written, from 0. `field09` is one whose order and width are known but not its meaning. A
number is decimal, or hexadecimal after `0x`, which for one that may have a fraction is its
32 bits.

These examples use invented values for testing.

## The bingo card table

Set `Bingo:CardsFile` to a local copy of the client's bingo card table, such as
`client-data/data09.0m`, to let the shop sell bingo cards. The server reads the table in
any of three forms and tells them apart by their content, whatever the file is called:

- the client's own file of the table, copied as it is from the client's data;
- its XML, which keeps every field of every record, and converts back to the client's
  own file;
- the JSON of its cards, which holds only what the server uses.

A file in none of them, or the client's own file of another table, stops the server
at start with a line that says so. So does a card that could never be completed, or
whose reward could not be given. The cards must be the client's own: a row of the shop
names only the card it sells, and the client draws the card from its own table.

The server tells from the item table which rewards are bingo materials, so
`Bingo:CardsFile` needs `Items:DefinitionsFile` too: with one and not the other, the
server does not start. Without a card table the shop leaves out the rows that sell a
card, and the server logs how many at start.

The JSON lists the cards under `cards`:

```json
{
  "cards": [
    {
      "cardId": 81, "gridSize": 3, "requiredLines": 2,
      "cells": [
        { "position": 0, "kind": "Material", "objectiveId": 11, "materialItemId": 540001, "required": 1 },
        { "position": 1, "kind": "Material", "objectiveId": 12, "materialItemId": 540002, "required": 1 },
        { "position": 2, "kind": "Material", "objectiveId": 13, "materialItemId": 540003, "required": 1 },
        { "position": 3, "kind": "Material", "objectiveId": 14, "materialItemId": 540002, "required": 1 },
        { "position": 4, "kind": "Free", "objectiveId": 0, "materialItemId": 0, "required": 0 },
        { "position": 5, "kind": "Material", "objectiveId": 16, "materialItemId": 540001, "required": 1 },
        { "position": 6, "kind": "Material", "objectiveId": 17, "materialItemId": 540003, "required": 1 },
        { "position": 7, "kind": "Material", "objectiveId": 18, "materialItemId": 540001, "required": 1 },
        { "position": 8, "kind": "Ring", "objectiveId": 19, "materialItemId": 510001, "required": 1 }
      ],
      "rewards": [
        { "kind": "Item", "itemIdOrAmount": 520001, "weight": 75, "quantity": 1, "variant1": 0, "variant2": 0, "variant3": 0, "days": 30 },
        { "kind": "Gold", "itemIdOrAmount": 9000, "weight": 25, "quantity": 0, "variant1": 0, "variant2": 0, "variant3": 0 }
      ]
    }
  ]
}
```

A card is `gridSize` cells wide and high, from 3 to 5, and has every cell once, by its
`position` from 0, row by row. A cell of the `kind` `Material` takes a bingo material,
`Ring` takes an item of the items page and `Free` takes nothing, as it is full from the
start. The others take `required` of the item `materialItemId`, all at once.
`requiredLines` is how many full lines, across, down or corner to corner, complete the
card; every `Ring` cell has to be full too, in a line or not.

A card gives one of its `rewards`, drawn when it is bought: each is as likely as its
`weight` is of all the card's weights, which need not add up to 100. Its `kind` is
`Item`, `Gold` or `Experience`, and `itemIdOrAmount` is the item, or how much. An item
that expires has `days`, which it lasts from the claim, or `expires`, a time it expires
at whenever it is won, such as `2030-01-31T23:59:00`, in the time zone the client is
shown; with both, the days count. An item has room for a variant up to 65535: a larger
one, as the client's table has where it gives none, is given as 0.

The XML holds the cards in the client's order, each with the items its cells ask for,
its cells and its rewards, each field an attribute:

```xml
<BingoCardTable compressed="true" scrambleKey="0x0BADF00D">
  <Cards>
    <Card id="81" title="Ring" field10="1" gridSize="3" requiredLines="2" texture="ring" field18="0">
      <Items>
        <Item id="19" itemId="510001" quantity="1" text="A ring" />
      </Items>
      <Cells>
        <Cell position="0" kind="0" objectiveId="11" materialItemId="540001" required="1" />
        <Cell position="1" kind="0" objectiveId="12" materialItemId="540002" required="1" />
        <Cell position="2" kind="0" objectiveId="13" materialItemId="540003" required="1" />
        <Cell position="3" kind="0" objectiveId="14" materialItemId="540002" required="1" />
        <Cell position="4" kind="1" objectiveId="0" materialItemId="0" required="0" />
        <Cell position="5" kind="0" objectiveId="16" materialItemId="540001" required="1" />
        <Cell position="6" kind="0" objectiveId="17" materialItemId="540003" required="1" />
        <Cell position="7" kind="0" objectiveId="18" materialItemId="540001" required="1" />
        <Cell position="8" kind="2" objectiveId="19" materialItemId="510001" required="1" />
      </Cells>
      <Rewards>
        <Reward kind="1" itemIdOrAmount="520001" weight="100" quantity="1" variant1="0" variant2="0" variant3="0" days="30" expires="0x0000FFFF" />
      </Rewards>
    </Card>
  </Cards>
</BingoCardTable>
```

The root says how the client's own file wraps the records. A cell's `kind` is 0 for a
bingo material, 1 for a free cell and 2 for a ring, and a reward's is 1 for an item, 2
for gold and 3 for experience. A reward's `expires` is the client's own number for a
time, and one that ends in `FFFF`, such as `0x0000FFFF`, is none. A field named by an offset, such as `field10`, is one
whose order and width are known but not its meaning. A `key` and an `objectKey` are
written only where they differ from what the client's table gives them. A number is
decimal, or hexadecimal after `0x`.

These examples use invented IDs for testing.

## The start places

Set `Matches:StartPlacesFile` to a file of the places where characters start on the
client's maps, such as `client-data/start-places.json`, to start every match between teams
at its map's own places. Without it every character starts in one place, whatever the map.
That place is inside the ground of some maps and over none on others, where a match cannot
be played. A mission's characters start in that one place either way.

The client's map files hold the places, each behind all the pictures of its map, so the
server reads them only from JSON that holds nothing else. It has no command that writes
the JSON, so extract the places from the map data of your own client:

- Each map is an archive in the client's `Data/map` folder, and the places are at the end
  of the `map.0m` inside it: a count, then for each place its `x`, its `y`, a byte for the
  team, which is 0 for either, and a byte for the number that is its `group` here.
- The table of maps, `data07.0m` in the `DataSub` folder, says which id each archive's map
  has.

What you extract is the client's data, so it stays on your machine as the client's files do.

The JSON lists the maps under `maps`, each by its id with its `places`:

```json
{
  "maps": [
    {
      "mapId": 901,
      "places": [
        { "x": 120, "y": 640, "team": 1 },
        { "x": 500, "y": 610 },
        { "x": 880, "y": 655, "team": 2 },
        { "x": 260, "y": 630, "team": 1, "group": 1 },
        { "x": 740, "y": 645, "team": 2, "group": 1 }
      ]
    }
  ]
}
```

A place is an `x` across and a `y` down the map, on the ground. One with a `team`, 1 or 2,
is for that team's characters alone, and one without for either team's, as the client's own
code has it. Its `group` is 0 when it is left out. The client's map files number their
places so, and nothing in the client uses the number. This server takes it for the group of
places a match is laid out in, since those with one number are always for both teams.

Each match draws one of its map's groups, and every character takes one of the group's
places at random: one of its team's own as long as there is any, then one for either team.
A character the group has no place left for takes one of another group, and characters
share a place only once the map has none left. Everyone starts facing the middle of the
map's places.

On a map the file does not list, everyone starts in the one place. A file that is not
there or cannot be read, lists no map or one of them twice, or leaves a team without a
place on a map stops the server at start with a line that says so.

This example uses an invented map.

## The missions' files

Set `Rooms:MissionFiles` to the client's own file of each mission, by the mission's number,
for the server to know how many turns the mission's levels allow. A mission is lost when a
level runs out of them. Without its file the server takes the number each client says as it
asks for a level. The client's own number is the same, but a changed client could say any.

Each mission is an archive in the client's `Data/mission` folder, and the file is the
`mission.xml` inside it. Extract it from your own client, keep it as it is, and name it so
that you can tell one from the other. The file does not say which mission it is: that is in
the `list.xml` of `mission.jmd`, in the same folder. For the client this server is built
against, mission `0` is in `mission_scarecrow1.jmd` and mission `1` in
`mission_scarecrow2.jmd`:

```json
{
  "Rooms": {
    "MissionFiles": {
      "0": "client-data/mission_scarecrow1.xml",
      "1": "client-data/mission_scarecrow2.xml"
    }
  }
}
```

In `docker-compose.override.yml` the first is
`Rooms__MissionFiles__0: client-data/mission_scarecrow1.xml`. `identify` says how many
levels each file's mission has. The server does not start with a file whose mission has
another number of levels than `Rooms:Missions` gives it, so two files given to each other's
mission are found out. It does not start either with a file that is missing or cannot be
read, or one named for anything but the number of a mission in `Rooms:Missions`.

This is what the server reads of the file, and it skips the rest:

```xml
<mission>
  <level>
    <index>1</index>
    <baseturn>20</baseturn>
    <playerturn>3</playerturn>
  </level>
  <difficulty>
    <grade>easy</grade>
    <baseturn>1.0</baseturn>
    <playerturn>1.0</playerturn>
  </difficulty>
  <difficulty>
    <grade>normal</grade>
    <baseturn>0.9</baseturn>
    <playerturn>0.9</playerturn>
  </difficulty>
  <difficulty>
    <grade>hard</grade>
    <baseturn>0.7</baseturn>
    <playerturn>0.7</playerturn>
  </difficulty>
</mission>
```

A level allows its `baseturn`, and its `playerturn` for each character that started the
match, up to four. The difficulty scales both, and each is rounded down by itself before
they are added. So this level allows two characters 26 turns at the easiest difficulty, and
18 and twice 2, which is 22, at the next.

Leave the numbers as they are. Every client shows the limit from its own copy of the
mission, so with others the match would end at a turn no player expects.

This example uses invented numbers.
