# Slotly

Multi-tenant appointment booking for small service businesses. One ASP.NET Core API and one SQL Server
database serve every tenant; tenant isolation is enforced in application code.

## Running the tests

```powershell
dotnet test Slotly.slnx
```

Integration tests create (and drop) a throwaway database on `(localdb)\MSSQLLocalDB`, or on the server in
`SLOTLY_TEST_SQLSERVER` (a connection string without a database).

## Tenant isolation

Shared database, shared schema, `TenantId` discriminator. That model puts the whole isolation guarantee
in our code, so it rests on four independent layers, each of which must fail before data leaks:

1. **Global query filters by convention.** Every `ITenantEntity` gets `TenantId == currentTenant`
   automatically. With no tenant resolved, queries return nothing.
2. **A SaveChanges interceptor** stamps `TenantId` on insert and throws on any write to another
   tenant's row.
3. **Architecture tests that fail the build**: every tenant entity has the filter; `IgnoreQueryFilters()`
   and raw SQL appear only in allow-listed files.
4. **Cross-tenant integration tests** that seed Tenant A and Tenant B with look-alike data (same customer
   name and phone at both) and actively try to break out over the real HTTP pipeline.

Tenant resolution runs before authentication: custom domain → subdomain → `X-Api-Key` → JWT tenant
claim → none (404 for tenant routes). When the host or an API key resolves a tenant and a token names a
different one, the request is rejected with 401 and logged as a security event.

### The isolation suite

Authenticated as Tenant A, by dashboard JWT, by A's own subdomain, and by A's API key:

| # | Attack | Expected |
|---|---|---|
| 1 | GET a Tenant B record by its id | **404, not 403**, indistinguishable from a record that does not exist. A 403 would confirm the record exists, which is itself a leak |
| 2 | List endpoints | exactly A's rows, none of B's |
| 3 | PUT / DELETE a Tenant B record | 404, and B's row is unchanged |
| 4 | A forged JWT carrying B's tenant claim (tampered claim, attacker-signed, `alg: none`) | 401 |
| 5 | A's token (or A's API key) sent to B's subdomain or custom domain | 401, logged as a security event |
| 6 | An entity loaded under A's context and saved under B's | the SaveChanges interceptor throws |
| 7 | A raw SQL query, which bypasses the filter | caught by the architecture scan, so it cannot ship |

Tests: `tests/Slotly.IntegrationTests/TenantIsolation/CrossTenantIsolationSuite.cs` and
`tests/Slotly.ArchitectureTests/TenantIsolation/`. Every new tenant-scoped endpoint adds its cases there.
