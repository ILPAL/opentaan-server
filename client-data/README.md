# Client data

This folder can hold a local item drop table for a server that sets
`Matches:ItemDropsFile`, and the rows of the shop for a server that sets
`Shop:CatalogFile`. The default item pool comes from `Matches:ItemBoxItemIds` in
`appsettings.json`; with no shop file, the shop sells nothing. See [ADR 0010](../docs/adr/0010-no-game-client-files.md) for the
repository's handling of game-client files.

The server finds this folder by looking up from where it starts, so `dotnet run`
finds it from the repository. `docker-compose.yml` mounts it read-only into the game
server's container.

| File | Used for | Setting |
|---|---|---|
| `item-drops.json` | Optional override for server-drawn ghost box catches and bonuses in team matches | `Matches:ItemDropsFile` |
| `shop.json` | The rows of the shop, which the client's buy requests name | `Shop:CatalogFile` |

## `item-drops.json`

Set `Matches:ItemDropsFile` to `client-data/item-drops.json` to use a local table.
The server draws each distinct item ID with equal odds. The file uses the full row
format, including drop quality and weight fields.

```json
{
  "drops": [
    { "itemId": 2561, "minQuality": 0, "maxQuality": 100, "weightAtMin": 10, "weightAtMax": 20 },
    { "itemId": 2562, "minQuality": 40, "maxQuality": 100, "weightAtMin": 1, "weightAtMax": 5 }
  ]
}
```

This example uses invented item IDs for testing.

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
