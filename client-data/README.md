# Client data

This folder can hold a local item drop table for a server that sets
`Matches:ItemDropsFile`. The default pool comes from `Matches:ItemBoxItemIds` in
`appsettings.json`. See [ADR 0010](../docs/adr/0010-no-game-client-files.md) for the
repository's handling of game-client files.

The server finds this folder by looking up from where it starts, so `dotnet run`
finds it from the repository. `docker-compose.yml` mounts it read-only into the game
server's container.

| File | Used for | Setting |
|---|---|---|
| `item-drops.json` | Optional override for server-drawn ghost box catches and bonuses in team matches | `Matches:ItemDropsFile` |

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
