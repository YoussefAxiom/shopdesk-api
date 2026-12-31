# ShopDesk API

Inventory and order management API for small shops, built with ASP.NET Core 8, EF Core and SQLite.
JWT authentication, product CRUD with a real low-stock workflow, an order lifecycle with an explicit
state machine, and an integration test suite that runs the whole HTTP pipeline.

![Swagger UI](docs/screenshots/swagger-ui.png)

## Why this exists

Small shops (grocery, pharmacy, hardware) usually track stock in a notebook or a spreadsheet. The
questions that cost them money are always the same: *what is about to run out*, *what did this
customer order*, and *did we already ship it*. ShopDesk answers those three questions with a small,
boring API that a phone app or a Google Sheet add-on can call.

## Features

- **JWT authentication** - register, login, and a `me` endpoint. Passwords are hashed with
  ASP.NET Core Identity's `PasswordHasher` (PBKDF2, 100k iterations), never stored in plain text.
- **Role-based authorization** - three roles with one job each: `Viewer` reads (the public demo
  account), `Staff` also creates products and orders, and `Admin` is the only role that can take a
  product off the shelf or put it back. Writes are guarded by an explicit `WriteAccess` policy, not
  by "any logged-in user".
- **Product catalogue** - create, read, update, deactivate, search by name or SKU, filter by
  category, page through results, and list everything at or below its own low-stock threshold.
- **Orders** - multi-line orders that validate stock, snapshot the price at the time of sale,
  decrement inventory and compute the total on the server.
- **Order lifecycle** - `Pending -> Paid -> Shipped` and `Pending/Paid -> Cancelled`. Illegal
  transitions are rejected with `409`, and cancelling returns the stock to the shelf.
- **Consistent error shape** - RFC 7807 `ProblemDetails` for every failure, with a human-readable
  `detail` that says what to fix.
- **Swagger UI** with a bearer-token `Authorize` button.
- **TTESTCOUNT integration tests** that boot the real pipeline against in-memory SQLite.

## Tech stack

| Layer | Choice |
| --- | --- |
| Runtime | .NET 8 (ASP.NET Core Web API) |
| Data | EF Core 8 + SQLite, code-first migrations |
| Auth | JWT bearer tokens (`Microsoft.AspNetCore.Authentication.JwtBearer`) |
| Docs | Swashbuckle / OpenAPI 3 |
| Tests | xUnit + `WebApplicationFactory` + SQLite in-memory |

SQLite keeps the project runnable with one command and no external service. The data layer is plain
EF Core, so moving to PostgreSQL or SQL Server means changing the provider and one connection string.

## Quick start

Requirements: [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0).

```bash
git clone <your-repo-url> shopdesk-api
cd shopdesk-api

dotnet restore
dotnet run --project src/ShopDesk.Api
```

The API starts on `http://localhost:5180` (the port from `Properties/launchSettings.json`; pass `--urls` to change it), creates
`shopdesk.db` on first run, applies the migration and seeds demo data.

- Swagger UI: <http://localhost:5180/swagger>
- Health check: <http://localhost:5180/health>

### Accounts

The seeder creates a demo admin, a demo staff account and a read-only viewer **for local development
only**, with the credentials defined in `src/ShopDesk.Api/Data/DbSeeder.cs`. They are never written
into a production database (see [Deploy on Render](#deploy-on-render-free-tier)), so they cannot be
used against a deployed instance.

Sign in locally with the admin account from that file, and replace `Jwt:Key` in `appsettings.json`
with a secret from your environment.

## Try it in 60 seconds

```bash
# 1. get a token (use the demo admin credentials from DbSeeder.cs)
TOKEN=$(curl -s -X POST http://localhost:5180/api/auth/login \
  -H 'Content-Type: application/json' \
  -d "{\"email\":\"$SHOPDESK_EMAIL\",\"password\":\"$SHOPDESK_PASSWORD\"}" | jq -r .token)

# 2. what is about to run out?
curl -s http://localhost:5180/api/products/low-stock -H "Authorization: Bearer $TOKEN"

# 3. create an order for two units of the first product
PID=$(curl -s "http://localhost:5180/api/products?pageSize=1" -H "Authorization: Bearer $TOKEN" | jq -r '.items[0].id')
curl -s -X POST http://localhost:5180/api/orders -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' \
  -d "{\"customerName\":\"Mona Hassan\",\"customerPhone\":\"01012345678\",\"items\":[{\"productId\":\"$PID\",\"quantity\":2}]}"

# 4. mark it paid
curl -s -X PATCH http://localhost:5180/api/orders/<order-id>/status -H "Authorization: Bearer $TOKEN" \
  -H 'Content-Type: application/json' -d '{"status":"Paid"}'
```

Verified output from a local run:

```json
{"orderNumber":"ORD-20261230-0001","total":149,"status":"Pending","next":["Paid","Cancelled"]}
```

## Endpoints

| Method | Route | Auth | Description |
| --- | --- | --- | --- |
| `GET` | `/health` | anonymous | Liveness probe |
| `POST` | `/api/auth/register` | anonymous | Create a Staff account, returns a JWT |
| `POST` | `/api/auth/login` | anonymous | Exchange credentials for a JWT |
| `GET` | `/api/auth/me` | bearer | Current user profile |
| `GET` | `/api/products` | bearer | List with `search`, `category`, `lowStock`, `includeInactive`, `page`, `pageSize` |
| `GET` | `/api/products/low-stock` | bearer | Products at or below their threshold |
| `GET` | `/api/products/{id}` | bearer | Single product |
| `POST` | `/api/products` | bearer + Staff/Admin | Create a product |
| `PUT` | `/api/products/{id}` | bearer + Staff/Admin | Update a product (activation state is not editable here) |
| `POST` | `/api/products/{id}/activate` | bearer + Admin | Put a deactivated product back on the shelf |
| `POST` | `/api/products/{id}/deactivate` | bearer + Admin | Take a product off the shelf |
| `DELETE` | `/api/products/{id}` | bearer + Admin | Deactivate a product (soft delete) |
| `GET` | `/api/orders` | bearer | List with `status`, `page`, `pageSize` |
| `GET` | `/api/orders/{id}` | bearer | Single order with its lines |
| `POST` | `/api/orders` | bearer + Staff/Admin | Create an order (validates stock, decrements it) |
| `PATCH` | `/api/orders/{id}/status` | bearer + Staff/Admin | Move an order through its lifecycle |

Every `GET` needs a bearer token; a `Viewer` token can call those and nothing else, and gets `403`
on every write.

## Tests

```bash
dotnet test
```

```
Passed!  - Failed: 0, Passed: TTESTCOUNT, Skipped: 0, Total: TTESTCOUNT
```

The suite is integration-level on purpose: each test sends real HTTP requests through the real
middleware pipeline, against a private SQLite in-memory database. Covered:

- registration, duplicate email (`409`), weak password (`400`), wrong password (`401`), missing token (`401`)
- product create/update, duplicate SKU (`409`), negative price (`400`), low-stock filter
- staff blocked from delete (`403`), admin deactivation hides the product from the default list
- order total computation, stock decrement, duplicate line merging, unique order numbers under load
- four concurrent orders for the last unit: exactly one succeeds (no oversell)
- insufficient stock (`400`) leaves inventory untouched
- cancel restores stock, illegal transition (`409`), unknown status (`400`), status filtering
- four concurrent cancellations of one order return the stock exactly once (one `200`, three `409`)
- a read-only viewer can read and is refused (`403`) on every write path
- activation state cannot be changed through `PUT`, and the admin-only activate/deactivate pair works
- production seeding modes: development accounts, public demo (no write account survives), and none

## Security notes

- **Production refuses the sample signing key.** The app throws at startup if `Jwt:Key` still contains
  the placeholder while `ASPNETCORE_ENVIRONMENT=Production`.
- **Self-registration is off in production.** Open sign-up is a development convenience; a public shop
  API must not let a stranger create an account that can read every order. Switch it with
  `Auth:AllowSelfRegistration`.
- **Login is rate limited** to 10 attempts per minute per IP (fixed window), returning `429`.
- **CORS is explicit in production.** The wildcard is development-only; production serves only the
  origins listed in `Cors:AllowedOrigins`.
- **A production database never holds a write account.** `Seed:Enabled` is ignored in Production.
  The only seeding a production instance can opt into is `Seed:PublicDemo`, which writes a
  read-only `Viewer` plus the sample catalogue and deletes any demo `Admin`/`Staff` account an older
  build left behind. A public instance therefore cannot start with the development credentials.
- **The public demo is read-only by construction.** Writes require the `WriteAccess` policy
  (`Admin` or `Staff`); the seeded viewer holds neither, so every create/update/deactivate/cancel
  answers `403` while reads keep working. Tested.
- **Proxy-aware.** `X-Forwarded-For`/`X-Forwarded-Proto` are honoured and HSTS is sent in
  production, so the app sees the real scheme behind the platform's TLS terminator.
- **The API explorer is opt-in in production.** `Swagger:Enabled=true` turns it on; the default in
  production is off.
- **Registration does not confirm which addresses exist.** A duplicate email answers `409` with a
  generic body.
- **Stock cannot be oversold.** The decrement is a single conditional `UPDATE ... WHERE Stock >= n`
  inside a transaction, and four concurrent orders for the last unit leave exactly one winner (tested).
- **Unexpected errors return RFC 7807 `ProblemDetails`** without stack traces.

See [SECURITY.md](SECURITY.md) for how to report a vulnerability.

## Design decisions worth knowing

- **Money is stored as integer minor units** (piastres/cents) through an EF value converter, so
  SQLite never rounds a price and totals stay exact. The C# model still works with `decimal`.
- **Timestamps are stored as UTC ticks.** SQLite cannot `ORDER BY` a `DateTimeOffset` column; storing
  ticks keeps sorting and comparisons in SQL correct instead of falling back to client-side sorting.
- **Prices are snapshotted on the order line.** Changing a product price later never rewrites
  yesterday's invoice.
- **Products are deactivated, not deleted.** Order history references products, and a hard delete
  would break past orders.
- **The order state machine is explicit** (`Domain/OrderStatusTransitions.cs`) instead of a free-form
  status string, which is the bug that ships a cancelled order.
- **Stock moves inside the same `SaveChanges` as the order**, so an order and its inventory effect
  cannot disagree.

## Project structure

```
shopdesk-api/
├── src/ShopDesk.Api/
│   ├── Auth/            JWT options and token service
│   ├── Contracts/       request/response DTOs with validation
│   ├── Controllers/     auth, products, orders
│   ├── Data/            DbContext, seeder, value converters
│   ├── Domain/          entities and the order state machine
│   ├── Migrations/      EF Core code-first migration
│   └── Program.cs       composition root, auth, Swagger, startup migration
├── tests/ShopDesk.Api.Tests/
│   ├── ApiFactory.cs    WebApplicationFactory with in-memory SQLite
│   ├── AuthTests.cs
│   ├── ProductsTests.cs
│   └── OrdersTests.cs
└── docs/screenshots/
```

## Docker

```bash
docker build -t shopdesk-api .
docker run -p 8080:8080 -e Jwt__Key="a-production-secret-at-least-32-characters" shopdesk-api
```

## Deploy on Render (free tier)

`render.yaml` describes a Docker web service with a generated JWT secret, the **read-only** public
demo seed switched on (`Seed__PublicDemo`), the API explorer enabled and self-registration off, so a
fresh deploy is usable immediately and cannot be written to:

```bash
# in the Render dashboard: New -> Blueprint -> pick this repository
```

Free instances sleep after inactivity and their disk is ephemeral, so the SQLite database resets on
restart. That is acceptable for a demo because the seed runs at startup; a real shop needs a managed
database and a persistent plan.

### Live instance

<https://shopdesk-api-c7xa.onrender.com> - Docker web service on Render's free plan, Oregon, running the
read-only public demo seed (`Seed__PublicDemo=true`, `Auth__AllowSelfRegistration=false`). Checked on
31 Dec 2026:

| request | answer |
| --- | --- |
| `GET /health` | `200` |
| `POST /api/auth/login` with the demo admin credentials | `401` |
| `POST /api/auth/login` with the viewer account from `DbSeeder.cs` | `200` and a token |
| `GET /api/products` with no token | `401` |
| `GET /api/products` with the viewer token | `200`, the seeded catalogue |
| `POST /api/products` with the viewer token | `403` |

A free instance sleeps after about 15 minutes without traffic, and the first request afterwards can
hang rather than merely be slow: measured on 31 Dec 2026, repeated requests did not wake it and a
redeploy did. It stays awake because `healthwatch` probes its `/health` every 60 seconds and an
external keep-alive pings `healthwatch` every 5 minutes. If it is asleep anyway, trigger a deploy.
The SQLite file is ephemeral, so a redeploy resets it to the seed.

## Configuration

| Setting | Default | Notes |
| --- | --- | --- |
| `ConnectionStrings:Default` | `Data Source=shopdesk.db` | Any EF Core SQLite connection string |
| `Jwt:Issuer` / `Jwt:Audience` | `shopdesk-api` / `shopdesk-clients` | Token validation |
| `Jwt:Key` | dev key in `appsettings.json` | **Must be replaced**; at least 32 characters |
| `Jwt:ExpiryMinutes` | `60` | Token lifetime |
| `Auth:AllowSelfRegistration` | `true` in development, `false` in production | Whether `POST /api/auth/register` is open |
| `Seed:Enabled` | `true` outside production | Seed the demo accounts and products. **Ignored in Production.** |
| `Seed:PublicDemo` | `false` | Production only: seed the read-only viewer and the catalogue, and remove any demo write account |
| `Swagger:Enabled` | `false` in production | Serve `/swagger` in Production |
| `Cors:AllowedOrigins` | empty | Origins allowed in production |

## Known advisories

`dotnet list package --vulnerable` used to report **CVE-2025-6965** against
`SQLitePCLRaw.lib.e_sqlite3`, the native SQLite binary bundled by EF Core's SQLite provider. Every
published version up to 2.1.11 is affected and **there is no patched release**, so there is nothing to
upgrade to.

The fix is to stop shipping that binary: the API references `Microsoft.EntityFrameworkCore.Sqlite.Core`
plus `SQLitePCLRaw.provider.sqlite3` and uses the operating system's SQLite instead
(`libsqlite3-0`, resolved at startup in `src/ShopDesk.Api/Data/SqliteProvider.cs`). The Docker runtime
stage installs `libsqlite3-0`, and CI installs it before the tests run, so the tests exercise the same
SQLite the container does. `dotnet list package --vulnerable --include-transitive` now reports nothing
for either project.

A deployment that stores real data should still move to PostgreSQL: the EF model is provider-agnostic,
only the connection string and the provider package change.

## Roadmap

- Refresh tokens and logout (current tokens simply expire)
- Optimistic concurrency on stock (`RowVersion`) for two cashiers selling the last unit at once
- Per-shop multi-tenancy
- A tiny HTML admin page for shop owners who will not use Swagger
