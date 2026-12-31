# OpenTaan

**English** | [Tiếng Việt](README.vi.md)

[![game-server](https://github.com/ILPAL/opentaan-server/actions/workflows/game-server.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/game-server.yml)
[![admin-server](https://github.com/ILPAL/opentaan-server/actions/workflows/admin-server.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/admin-server.yml)
[![stack](https://github.com/ILPAL/opentaan-server/actions/workflows/stack.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/stack.yml)
[![security](https://github.com/ILPAL/opentaan-server/actions/workflows/security.yml/badge.svg)](https://github.com/ILPAL/opentaan-server/actions/workflows/security.yml)

An open server for the TAAN online game client: a .NET game server that speaks
the client's binary TCP protocol, and a Spring Boot back office that lets
operators look after accounts and the in-game economy.

> Read the [legal notice](#legal-notice) before you use or host this code. You
> must follow the intellectual property and copyright law that applies to you, in
> Vietnam that of the Socialist Republic of Vietnam, and you are responsible for
> what you use.

Two problems shape the design:

- **The protocol has no specification.** It has 343 packet types, and a wrong byte
  does not produce an error: the client hangs or quits. So correctness is defined
  as *byte-for-byte agreement* with reference sessions captured from the client,
  not by reading code. That reference data is derived from the client's own
  files, so it is supplied locally rather than committed.
- **The back office moves value.** Economy adjustments change what players own.
  It is built with the controls a bank would expect: an API contract written
  before the code, a permission check on every endpoint, four-eyes approval and
  idempotency keys on every gold adjustment, and an append-only, hash-chained
  audit trail of every operator action.

## Architecture

```mermaid
flowchart LR
    client["Game client"] -- "TCP :2180<br/>encrypted binary protocol" --> game["game-server<br/>.NET 10"]
    operator["Operator<br/>browser or CLI"] -- "OpenID Connect sign-in" --> keycloak["Keycloak"]
    operator -- "REST :8080<br/>bearer token" --> admin["admin-server<br/>Spring Boot 4 · Java 25"]
    admin -. "token signing keys" .-> keycloak
    admin --> db[("PostgreSQL 18")]
    flyway["Flyway"] -- "applies database/migrations" --> db
    game --> db
    admin -. "control channel (planned)<br/>kick, mute" .-> game
```

| Path | What it is |
|---|---|
| [`game-server/`](game-server) | .NET 10 solution: transport, protocol codecs, the game server with its PostgreSQL storage, and their tests |
| [`admin-server/`](admin-server) | Spring Boot 4 back office, generated from the OpenAPI contract |
| [`contracts/`](contracts) | What every implementation agrees on, starting with the admin API |
| [`database/`](database) | Flyway migrations; the only place tables are defined |
| [`deploy/`](deploy) | Keycloak realm and the script that adds operators |
| [`secrets/`](secrets) | Local secret files, mounted as Docker secrets; never committed |
| [`client-data/`](client-data) | Optional local game-client files, mounted into the game server's container |
| [`docker-compose.yml`](docker-compose.yml) | The whole stack on one machine |

## Run it

Install Docker, create the two local secrets, start the stack and add yourself as
an operator.

```sh
openssl rand -base64 32 | tr -d '\n' > secrets/db_password
openssl rand -base64 32 | tr -d '\n' > secrets/keycloak_admin_password
docker compose up --build -d
deploy/keycloak/add-operator.sh your-name admin
```

Then sign in and call the API:

```sh
TOKEN=$(curl -s http://localhost:8081/realms/opentaan/protocol/openid-connect/token \
  -d grant_type=password -d client_id=opentaan-cli -d username=your-name \
  --data-urlencode "password=<your password>" | jq -r .access_token)

curl -H "Authorization: Bearer $TOKEN" http://localhost:8080/api/accounts/1
```

| URL | What is there |
|---|---|
| http://localhost:8080/swagger-ui.html | The admin API contract, browsable |
| http://localhost:8080/actuator/health | Admin server health |
| http://localhost:8081 | Keycloak (user `admin`, password in `secrets/keycloak_admin_password`) |
| `localhost:2180` | Game server (TCP) |

The command-line client (`opentaan-cli`) uses the password grant and exists for
local development only; the browser client uses authorization code with PKCE.

## How correctness is checked

| Check | Where | What it catches |
|---|---|---|
| Transport framing | `game-server/tests/OpenTaan.Transport.Tests` | A length past what the client could receive, a truncated or split frame, a body its checksum does not cover, a seed advanced without the reserved-zero correction |
| Reference sessions | `game-server/tests/OpenTaan.Conformance.Tests` | A damaged or partial copy of the reference data: an unknown packet id, a fixed-size packet at the wrong length, a registry id that is not the checksum of its name, a frame the transport alters |
| Contract-first API | `admin-server` build | Code that drifts from `contracts/openapi/admin-api.yaml`: controllers implement generated interfaces |
| Permission tests | `AccountsControllerTest`, `AuditControllerTest`, `OperatorRolesTest` | 401 and 403 paths, role-to-permission mapping, secrets in responses |
| Architecture rules | ArchUnit, NetArchTest | An endpoint without a permission check, a controller reaching a repository, transport code depending on game code |
| Real database | Testcontainers | Mappings that do not match the schema the migrations produce; a retry racing the original request |
| Database constraints | `database/migrations` | A code path that lets an operator approve their own adjustment, a zero amount, a rejection with no reason, pay for a match a player gave up or left |
| Audit trail | `AuditTrailIT`, `AuditChainTest` | An audit entry changed or removed, even with the database trigger switched off; concurrent writers forking the chain; the Java verifier and the database disagreeing on a hash |
| Whole stack | `.github/workflows/stack.yml` | Wiring, on every pull request: operators sign in through Keycloak, read an account, take a large adjustment through four-eyes approval into the outbox, and an auditor checks the trail those actions left |
| Security scanning | `.github/workflows/security.yml`, `.github/dependabot.yml` | A fixable HIGH or CRITICAL vulnerability in either image, on every change and weekly; a HIGH or CRITICAL Dockerfile misconfiguration; outdated dependencies, base images and actions. Each image's SBOM is kept with the build |

## Develop

| | Build and test | Needs |
|---|---|---|
| Game server | `cd game-server && dotnet test --solution OpenTaan.GameServer.slnx` | .NET SDK 10.0.201+ |
| Game server, run alone | `cd game-server && dotnet run --project src/OpenTaan.GameServer` (Development: any login creates its account) | .NET SDK 10.0.201+, PostgreSQL 18 and Flyway. See [Run](game-server/README.md#run) for setup. |
| Admin server | `cd admin-server && ./mvnw verify` | JDK 25 (integration tests also need Docker) |

Each service has its own README with the details.

## Key decisions

Each is written up with its alternatives and consequences in
[`docs/adr`](docs/adr). What the system protects, and what is still open, is in
the [threat model](docs/security/threat-model.md); how each property is
checked, with what those checks caught, is in
[How correctness is checked](docs/correctness.md).

- **Two runtimes on purpose.** The game server needs low-level control over bytes
  and threads, so it is .NET. The back office is where enterprise conventions
  matter most, so it is Spring Boot. They share contracts, not code.
- **The schema belongs to neither service.** Both use one database, so Flyway owns
  the tables and each service only checks that its mappings match.
- **Roles live in the identity provider; permissions live in code.** Keycloak says
  who an operator is and which roles they hold; which permissions a role grants is
  a reviewed change in `application.yml`.
- **Secrets are files.** Every password is a Docker secret read from `secrets/`, so
  none is written in the compose file, baked into an image or visible in
  `docker inspect`.

## Status

| Area | State |
|---|---|
| Game server: host, listener, architecture tests | Done |
| Game server: transport framing, packet cipher and seed schedule | Done |
| Game protocol: reference sessions, supplied locally, not committed | In progress |
| Game server: reference sessions replayed through the transport | Done |
| Game server: packet codecs through the result screen, checked against the sessions | Done |
| Game server: accounts, characters, matches and their payouts in PostgreSQL | Done |
| Game server: result cards paying gold or experience on a pick | Done |
| Game server: scoreboard stats, team payouts based on play, and medals | Done |
| Game server: inventories, the shop, and moving, wearing, throwing away and using items | Done |
| Game server: bingo cards bought, filled and claimed for their reward | Done |
| Game server: the abilities of rings, bracelets and necklaces, with the bonuses they add to a match's pay and the Super room | Done |
| Game server: the bonuses of worn sets of clothes, items worn only as the part they are made for, and turns ordered by how long each took | Done |
| Game server: guilds with grades, invitations, a notice, a chat and points from the matches their members play | Done |
| Game server: a ranking of characters, updated every day at 3 in the morning or every hour, with pages, a search and a look at each | Done |
| Game server: quests from a file the host writes, counted by matches, levels and emotions, with daily ones and rewards to claim | Done |
| Game server: missions lost once a level runs out of turns, by the client's own files of the missions where the host has them | Done |
| Game server: the client's tables read from its own files, their XML or JSON, with commands that identify and convert them | Done |
| Game server: gifts between characters | Planned |
| Admin server: account lookup, contract-first API, permission model | Done |
| Admin server: economy adjustments with four-eyes approval and idempotency keys | Done |
| Admin server: append-only, hash-chained audit trail | Done |
| Delivering approved adjustments to the game server | Planned: needs game state in the game server |
| Local stack with Keycloak, tested end to end in CI | Done |

The full plan, what is done and what comes next: [docs/roadmap.md](docs/roadmap.md).

## Legal notice

OpenTaan is licensed under the [GNU General Public License v3.0](LICENSE). This
notice adds no term to that licence: it says who is responsible for what is done
with the code. The [Vietnamese notice](README.vi.md#thông-báo-pháp-lý) has the
same meaning.

- **You are responsible for how you use it.** Anyone who uses, changes, hosts or
  distributes this code is solely responsible for complying with every law that
  applies to them, including copyright and other intellectual property law,
  trademark law and the rules for providing online services. Hosting a server
  that other people play on may need permission from whoever holds the rights to
  the game, and in some countries a licence to provide online game services.
- **In Vietnam,** this means the laws of the Socialist Republic of Vietnam, among
  them:
  - the Law on Intellectual Property, No. 50/2005/QH11, amended in 2009, 2019 and
    2022, and most recently by Law No. 131/2025/QH15, in force since 1 April 2026;
  - Decree No. 147/2024/ND-CP on the management, provision and use of Internet
    services and online information, which governs online game services, with
    any decree that amends or replaces it.

  Users answer to the law for what they use and how they use it.
- **No game client files.** This repository contains no files from the game
  client: no executables, assets or data files, in their original form or
  converted (see [ADR 0010](docs/adr/0010-no-game-client-files.md)). Running the
  game server against a client requires your own, lawfully obtained copy. Do not
  redistribute the client or any of its files.
- **Not affiliated.** OpenTaan is an independent project. It is not affiliated
  with, endorsed by or sponsored by the game's publisher or any other rights
  holder. "TAAN" and related names and marks belong to their owners, and are used
  here only to say which client the server works with.
- **No warranty.** The code is provided "as is", without warranty of any kind,
  and its authors are not liable for any damage or claim arising from its use,
  as sections 15 and 16 of the licence state.
- **Not legal advice.** Nothing here is legal advice. If you are unsure whether
  what you plan to do is lawful, ask a lawyer.
- **Rights holders.** If you hold rights in the game and have a concern about this
  repository, please open an issue.
