# CLAUDE.md

Family Coordination App — ASP.NET Core (.NET 10) + PostgreSQL/EF Core backend (`/api` + static Razor Pages) and SvelteKit 3 / Svelte 5 SPA (`frontend/app/`, built to `wwwroot/`).

**Every push or merge to `master` deploys to production**: `.github/workflows/publish.yml` builds, signs and promotes the image, and the production host pulls it (`docs/deploy.md`). No workflow may run on a self-hosted runner.

## Commands (no `.sln` — target `.csproj` directly)

```bash
dotnet build src/FamilyCoordinationApp/FamilyCoordinationApp.csproj
dotnet test tests/FamilyCoordinationApp.Tests/FamilyCoordinationApp.Tests.csproj
dotnet test tests/FamilyCoordinationApp.Tests/FamilyCoordinationApp.Tests.csproj --filter "kind!=integration"
dotnet format src/FamilyCoordinationApp/FamilyCoordinationApp.csproj --verify-no-changes
cd frontend/app && npm ci && npm run check && npm test && npm run build
```

Architecture and security invariants are enforced by `tests/FamilyCoordinationApp.Tests/Architecture/` and `frontend/app/src/lib/api/`.
