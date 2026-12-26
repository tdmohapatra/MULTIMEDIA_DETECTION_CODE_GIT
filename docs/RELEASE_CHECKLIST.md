# STAR MULTIMEDIA v2.0 — Release Checklist

- [ ] All 7 `.NET 10` projects build in `Release` with `0` errors
- [ ] `dotnet list "TDM_MULTIMEDIA DOTNET CORE/ImgToText.sln" package --vulnerable --include-transitive` reports `0` vulnerable packages
- [ ] All xUnit + isolated SQL Server 2022 integration tests pass (`STAR_TEST_SQLSERVER` set)
- [ ] Idempotent EF Core 10 migration SQL script generates cleanly (`dotnet tool run dotnet-ef migrations script --idempotent`)
- [ ] `python-ai`: `ruff check app tests` and `pytest -v` pass
- [ ] `tests/e2e`: Playwright suite passes across all 8 unified modules + legacy routes (in CI or machine with Chromium)
- [ ] Redis integration verified against live Redis 7 container (CI `redis-service-check` or local Docker)
- [ ] `Security:RequireAuth=true`, strong `JwtSigningKey`, explicit `Cors:AllowedOrigins`, and `STAR_AI_INTERNAL_TOKEN` verified for non-dev environments
- [ ] `gitleaks` / secret scan clean (no credentials, tokens, or generated media committed)
- [ ] Advisory disclaimers confirmed on Safety Monitor alerts and FER+ expression outputs
- [ ] `scripts/soak-endurance.ps1 -DurationMinutes 60` executed on target hardware prior to production sign-off
- [ ] Operator review completed before pushing branches, merging to `master`, or deploying
