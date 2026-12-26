# STAR MULTIMEDIA v2.0 — CI/CD Pipeline Design

> **Policy:** **Preserve the existing `.github/workflows/ci-quality-gates.yml` unchanged** until the replacement v2 workflow passes reliably on pushes and pull requests. No automatic deployment; no secret exposure; no silently skipped failed tests.

---

## 1. Current Workflow (`.github/workflows/ci-quality-gates.yml`)
- Runner: `windows-latest` (`pwsh`).
- SDKs: `8.0.x`, `9.0.x`.
- Steps: Restore `ImgToText.sln` → Build API (Release) → Build UI (Release) → Start API on `:5078` → Smoke check `/api/detection/health == 200` and `/ready ∈ {200, 503}` → Stop API.
- Gaps: Missing `.NET 10.0.x`, Python setup & `pytest`, .NET `xUnit` tests, Playwright E2E, static/security scans, and artifact publishing.

---

## 2. Proposed v2 Workflow (`.github/workflows/star-v2-ci.yml` — Additive)

```mermaid
flowchart LR
    subgraph WinJob["windows-latest (.NET 10.0 + OpenCV/Tesseract)"]
        W1["Checkout + Setup .NET 10.0.x"] --> W2["Restore & Release Build (All Projects)"]
        W2 --> W3["Analyzers & Vulnerable Package Audit"]
        W3 --> W4["xUnit Tests (STAR.Tests, fail on error)"]
        W4 --> W5["API Smoke Tests (/health, /ready, /api/v2/*)"]
        W5 --> W6["Playwright E2E (Fake Webcam Fixture)"]
        W6 --> W7["Publish Build & Test Artifacts"]
    end

    subgraph PyJob["ubuntu-latest (Portable Python 3.11+)"]
        P1["Checkout + Setup Python 3.11"] --> P2["Install requirements + dev tools"]
        P2 --> P3["Static Checks (ruff / mypy)"]
        P3 --> P4["Security Audit (pip-audit)"]
        P4 --> P5["pytest (python-ai/tests)"]
        P5 --> P6["Publish Coverage / JUnit Artifact"]
    end

    subgraph SecJob["ubuntu-latest (Repo Security)"]
        S1["Checkout (full history)"] --> S2["gitleaks Secret Scan"]
    end
```

### Detailed Stage Mapping (All 13 Required Stages)

| # | Stage | Runner | Tooling / Gate |
|---:|---|---|---|
| 1 | Repository checkout | Both | `actions/checkout@v4` |
| 2 | .NET SDK setup | `windows-latest` | `actions/setup-dotnet@v4` (`10.0.x`, respect `global.json`) |
| 3 | Python setup | `ubuntu-latest` | `actions/setup-python@v5` (`3.11`, pip cache) |
| 4 | Dependency restoration | Both | `dotnet restore --locked-mode` (once lockfiles enabled) + `pip install` |
| 5 | .NET build | `windows-latest` | `dotnet build --configuration Release --no-restore` |
| 6 | Python dependency installation | `ubuntu-latest` | `pip install -r python-ai/requirements.txt -r python-ai/requirements-dev.txt` |
| 7 | Static checks | Both | .NET Roslyn analyzers (`TreatWarningsAsErrors` introduced gradually) + `ruff check` + `mypy` |
| 8 | .NET unit tests | `windows-latest` | `dotnet test tests/STAR.Tests --configuration Release --no-build --logger trx` |
| 9 | Python unit tests | `ubuntu-latest` | `pytest python-ai/tests --junitxml=pytest.xml` |
| 10 | Frontend tests | `windows-latest` | `npx playwright test` (enabled once `tests/e2e/` is added in Phase 6) |
| 11 | Security scanning | Both | `gitleaks`, `dotnet list package --vulnerable --include-transitive`, `pip-audit` |
| 12 | API smoke tests | `windows-latest` | Start API in `Development` mode → assert `/api/detection/health == 200`, `/ready ∈ {200, 503}`, clean shutdown in `always()` |
| 13 | Build artifact publishing | Both | `actions/upload-artifact@v4` (`.trx`, `pytest.xml`, Playwright report, published binaries — **no secrets or raw media**) |

### Safety & Governance Rules
- Explicit least-privilege `permissions: contents: read`.
- **No deployment jobs** until separately designed and approved.
- Concurrency group cancels superseded PR runs (`cancel-in-progress: true`).
- Retire `ci-quality-gates.yml` **only after** `star-v2-ci.yml` runs green on `master` and PRs.
- **Note on `$pid` bug in existing CI:** Line 66 of `ci-quality-gates.yml` assigns `$pid = Get-Content "api.pid"` — `$PID` is a read-only automatic PowerShell variable! Fix in the v2 workflow by naming it `$apiProcessId`.


---

## Current Additive Pipeline (`star-v2-ci.yml`, `2026-12-27`)

Legacy `.github/workflows/ci-quality-gates.yml` remains untouched. `.github/workflows/star-v2-ci.yml` includes:
1. **`dotnet-build-test-smoke` (`windows-latest`):** `.NET 10` restore/build, idempotent EF Core 10 migration SQL script, isolated SQL Server LocalDB integration tests, failing NuGet vulnerability scan, API v1+v2 smoke checks, artifact upload.
2. **`python-ai-ci` (`ubuntu-latest`):** Python `3.11`, `ruff check`, `pytest -v`, advisory `pip-audit`.
3. **`redis-service-check` (`ubuntu-latest`):** Live `redis:7.4-alpine` service container `PING`/`PONG` verification.
4. **`playwright-e2e` (`windows-latest`):** Starts API (`5078`) + UI (`5080`), runs `tests/e2e/star-ui.spec.mjs` in Chromium.
5. **`secret-scan` (`ubuntu-latest`):** `gitleaks/gitleaks-action@v2`.
