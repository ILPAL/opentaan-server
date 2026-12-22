# Client data

This folder can hold a local item drop table for a server that sets
`Matches:ItemDropsFile`, the client's shop table for a server that sets
`Shop:CatalogFile`, and the client's item table for a server that sets
`Items:DefinitionsFile`. The default item pool comes from `Matches:ItemBoxItemIds` in
`appsettings.json`; with no shop file, the shop sells nothing; with no items file, no
item can be used. See [ADR 0010](../docs/adr/0010-no-game-client-files.md) for the
repository's handling of game-client files.

The server finds this folder by looking up from where it starts, so `dotnet run`
finds it from the repository. `docker-compose.yml` mounts it read-only into the game
server's container.

| Table | The client's file | Used for | Setting |
|---|---|---|---|
| The item drop table | `data06.0m` | Optional override for server-drawn ghost box catches and bonuses in team matches | `Matches:ItemDropsFile` |
| The shop table | `data01.0m` | The rows of the shop, which the client's buy requests name | `Shop:CatalogFile` |
| The item table | `data00.0m` | What kind of item each of the client's items is, for the items players use | `Items:DefinitionsFile` |

## Using the client's files

The server reads its three tables from copies of the client's own data files, kept in
this folder. They are the client's files, so they stay on your machine: this folder's
`.gitignore` keeps everything but this README out of the repository.

1. Copy `data00.0m`, `data01.0m` and `data06.0m` from the `DataSub` folder of your
   client into this folder, as they are; the table above says which holds which.
   Those are the files of the client this server is built against. The server tells
   each table by its content, not by its name, so a client that names or numbers its
   files otherwise works too: copy its whole `DataSub` folder, and step 2 finds them.
2. Check which file holds which table, from `game-server/`:

   ```sh
   dotnet run --project src/OpenTaan.GameServer -- identify client-data
   ```

   It prints a line for each file, such as `…/client-data/data01.0m: the client's own
   file of the client's shop table`, and then stops: it needs no database and no
   settings. It says any other file holds no table the server reads.
3. Name each file in its setting. The server reads no file a setting does not name:
   without these settings it leaves the folder alone, the shop sells nothing, no item
   can be used, and item boxes give the items of `Matches:ItemBoxItemIds`. Leave
   `appsettings.json` as it is, as the repository keeps it, and give the settings where
   your way of running the server reads them:

   - **From a clone, with `dotnet run`,** as user secrets, which stay outside the
     repository and which `dotnet run` reads, as it runs the server in Development:

     ```sh
     dotnet user-secrets set Matches:ItemDropsFile client-data/data06.0m --project src/OpenTaan.GameServer
     dotnet user-secrets set Shop:CatalogFile client-data/data01.0m --project src/OpenTaan.GameServer
     dotnet user-secrets set Items:DefinitionsFile client-data/data00.0m --project src/OpenTaan.GameServer
     ```

     Environment variables, such as `Shop__CatalogFile=client-data/data01.0m`, do the
     same for one run.
   - **A published server** reads them from `appsettings.Production.json` beside it:

     ```json
     {
       "Matches": { "ItemDropsFile": "client-data/data06.0m" },
       "Shop": { "CatalogFile": "client-data/data01.0m" },
       "Items": { "DefinitionsFile": "client-data/data00.0m" }
     }
     ```

   - **With Docker,** from `docker-compose.override.yml`, as the next section shows.

   A relative path, in a setting or a command, is looked for from the folder the
   server starts in and then in each folder above it, so `client-data/…` is found from
   anywhere in the repository. At start the server logs how many rows or items it read
   from each file. A file that does not hold the table of its setting stops it, with a
   line that names the table the file holds.

Use the tables as the players' clients have them. A request names only a row of the
shop or an item, so a table that differs from theirs makes the server and their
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
      TZ: Asia/Ho_Chi_Minh
```

`TZ` sets the time zone of the times the client is shown, which a container keeps in
UTC without it; see [Items and the shop](../game-server/README.md#items-and-the-shop).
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
lists; the server still leaves out those that give a bingo material when it has the
item table.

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
stock the shop lists that gives an item and sells no bingo card. An item that lasts
some days and has a quantity of 0 gives one, as the client shows such an item by its
days alone. A row the shop lists nowhere is not sold.

A row that gives a bingo material is not sold in any form, as the server keeps no bingo
cards yet. The server knows those items from `Items:DefinitionsFile`; without it, it
cannot tell them, and sells such rows like any other.

The JSON lists the rows under `rows`:

```json
{
  "rows": [
    { "shopItemId": 7001, "currency": "Gold", "price": 1500, "items": [ { "itemId": 520001, "quantity": 1, "days": 7 } ] },
    { "shopItemId": 7002, "currency": "Cash", "price": 900, "items": [ { "itemId": 520002, "quantity": 1 }, { "itemId": 530001, "quantity": 5 } ] }
  ]
}
```

Each row has a unique `shopItemId`, a `currency` of `Gold`, `Cash` or `LeagueMoney`,
a `price`, and one or two `items`. An item has an `itemId`, a `quantity` from 1 to
65535 and, if it lasts a number of days from its purchase, `days`; without it, the item
never expires. Gold and league money are the character's, cash is the account's.

The XML holds the stocks the shop lists, each with its rows, and then every row by its
id, in the client's order, each field an attribute:

```xml
<ShopTable compressed="true" scrambleKey="0x0BADF00D">
  <Stocks>
    <Stock id="7000" field18="10" field1C="Rose" field20="rose" field24="A red rose" field28="1" field2A="0">
      <Row id="7001" firstItemId="520001" firstQuantity="1" firstDays="7" secondItemId="0" secondQuantity="0" secondDays="0" bingoCardId="0" field24="0" currency="0" price="1500" field30="0" field34="" field38="1" />
    </Stock>
  </Stocks>
  <Rows>
    <RowRef id="7001" />
    <Row id="7003" stock="7000" firstItemId="520003" firstQuantity="1" firstDays="0" secondItemId="0" secondQuantity="0" secondDays="0" bingoCardId="0" field24="0" currency="1" price="200" field30="0" field34="" field38="0" />
  </Rows>
</ShopTable>
```

The root says how the client's own file wraps the records. A `Row` in a `Stock` is a
row of that stock; one anywhere else names its stock by its id in `stock`, or holds the
`Stock` where the client's file writes it first. A `RowRef` or a `StockRef` names a row
or a stock written before it, by its `id`. A row's `currency` is 0 for gold, 1 for cash
and 2 for league money, and an item of id 0 is none. A field named by an offset, such
as `field18`, is one whose order and width are known but not its meaning. A `key` and
an `objectKey` are written only where they differ from what the client's table gives
them: the object's `id`, and its place among the objects written, from 0. A number is
decimal, or hexadecimal after `0x`.

These examples use invented IDs for testing.

## The item table

Set `Items:DefinitionsFile` to a local copy of the client's item table, such as
`client-data/data00.0m`, to let players use items. The server reads the table in any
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
    { "itemId": 510001, "type": 12 },
    { "itemId": 590001, "type": 40 }
  ]
}
```

Each item has a unique `itemId` and the `type` the client's game data gives it. The
server acts on two types. `40` is an item that renames its owner's character: using one
takes one of the stack, as long as it has not expired and no other character has the
new name. Every other item a player uses is refused. `28` is a bingo material, and the
shop sells no row that gives one, as the server keeps no bingo cards yet.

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
by its `objectKey` or its `treeKey`.

A field named by an offset, such as `field10`, is one whose order and width are known
but not its meaning. An item's `key`, which the client finds the item by and the server
names it by, is written only where it differs from its `id`. An `objectKey` or a
`treeKey` is written where it differs from the object's or the tree's place among those
written, from 0, and wherever a reference names it. A number is decimal, or hexadecimal
after `0x`.

These examples use invented IDs for testing.
