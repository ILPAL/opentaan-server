# Client data

This folder can hold a local item drop table for a server that sets
`Matches:ItemDropsFile`, the rows of the shop for a server that sets
`Shop:CatalogFile`, and the client's items for a server that sets
`Items:DefinitionsFile`. The default item pool comes from `Matches:ItemBoxItemIds` in
`appsettings.json`; with no shop file, the shop sells nothing; with no items file, no
item can be used. See [ADR 0010](../docs/adr/0010-no-game-client-files.md) for the
repository's handling of game-client files.

The server finds this folder by looking up from where it starts, so `dotnet run`
finds it from the repository. `docker-compose.yml` mounts it read-only into the game
server's container.

| File | Used for | Setting |
|---|---|---|
| The item drop table | Optional override for server-drawn ghost box catches and bonuses in team matches | `Matches:ItemDropsFile` |
| `shop.json` | The rows of the shop, which the client's buy requests name | `Shop:CatalogFile` |
| `items.json` | What kind of item each of the client's items is, for the items players use | `Items:DefinitionsFile` |

## The item drop table

Set `Matches:ItemDropsFile` to a local copy of the client's item drop table, such as
`client-data/item-drops.json`. The server reads the table in any of three forms and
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

## `shop.json`

Set `Shop:CatalogFile` to `client-data/shop.json` to open the shop. The rows must be
the client's own: a buy request names only a row and the price the client shows for
it, so the server sells what the row says and refuses a request whose price differs.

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

This example uses invented IDs for testing.

## `items.json`

Set `Items:DefinitionsFile` to `client-data/items.json` to let players use items. The
items must be the client's own: a request to use an item names only the item, and what
using it does depends on the kind of item the client's game data says it is.

```json
{
  "items": [
    { "itemId": 510001, "type": 12 },
    { "itemId": 590001, "type": 40 }
  ]
}
```

Each item has a unique `itemId` and the `type` the client's game data gives it. The
server acts on one type: `40`, an item that renames its owner's character. Using one
takes one of the stack, as long as it has not expired and no other character has the
new name. Every other item a player uses is refused.

This example uses invented IDs for testing.
