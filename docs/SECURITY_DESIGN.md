# STAR MULTIMEDIA v2.0 — Security & Privacy Design

---

## 1. Security Posture (Updated Phase 13 Verified)

| Control | Current State | Verification |
|---|---|---|
| Secrets in repo | Clean (0 hardcoded keys; ephemeral CSPRNG fallback if `Security:JwtSigningKey` unset) | CI secret scan (`gitleaks`) |
| Authentication / RBAC | **Implemented:** `AuthTokenService` (PBKDF2-SHA512 210k iterations + HMAC-SHA256 JWT), roles `Viewer`/`Operator`/`Researcher`/`Admin`, gated by `Security:RequireAuth` (`true` in production template) | `Phase7To13PlatformTests` (`401`, `403`, tamper, expiry pass) |
| Rate limiting | IP-based fixed window (`429`) | Configured via `Security:RateLimit` |
| Payload & upload security | `8–10 MB` API, `16–20 MB` multipart + **magic-byte image signature verification** + video extension allowlist | `PlatformV2Controller` |
| Storage isolation | `LocalFileStorageService` saves outside `wwwroot/` using GUID filenames + SHA-256 + traversal guard | `Phase2ModulesTests` |
| CORS | Dev allows `localhost:5078`/`5080`; prod template uses explicit origin allowlist | Chromium Playwright verified (`0` CORS errors on `5080→5078`) |
| `DetectionController_test` | Excluded outside Development via `ExcludeTestControllerFeatureProvider` | `ApiHostIntegrationTests` |
| TLS / HTTPS | `UseHttpsRedirection()` gated by `Security:EnableHttpsRedirection` (`true` in prod template) | Configured |
| Audit logging | Structured `AuditEvent` writes (when DB enabled) + async `ApplicationLoggingService` audit category (never logs passwords/tokens/frames/OCR text) | `PlatformV2Controller.WriteAuditAsync` |
| Supply chain | **`0` vulnerable NuGet packages** across all 7 projects (`System.Security.Cryptography.Pkcs` pinned to `10.0.16`) | Verified via `dotnet list package --vulnerable --include-transitive` |
| Privacy (camera/face) | Raw frames transient unless explicit toggle; no face *identification*; FER+ & Safety alerts explicitly marked `advisory: true` | Verified in UI + API |

---

## 2. Authentication & Authorization (RBAC)

- **Identity:** ASP.NET Core Identity (or OIDC integration if deployed inside an enterprise SSO) storing salted Argon2id/PBKDF2 password hashes in `ApplicationUser`.
- **Browser UI (`STAR.Web`):** `HttpOnly`, `Secure` (prod), `SameSite=Lax` auth cookies + CSRF anti-forgery tokens on state-changing MVC/form calls.
- **API & SignalR (`STAR.Api`):** Cookie auth (same-site) or short-lived JWT access tokens (`15 min`) + rotating refresh tokens. SignalR validates token via `OnMessageReceived` and enforces session ownership inside `JoinSession` / `LeaveSession` / `ProcessFrame`.
- **Internal `python-ai` service:** Bound to `127.0.0.1` / private container network, requires `X-Internal-Token` header checked with constant-time comparison (`CryptographicOperations.FixedTimeEquals`).

### Roles Matrix

| Role | Vision / Gestures | Document AI | Safety Alerts | Research Lab | Analytics | Users / Settings / Audit |
|---|---|---|---|---|---|---|
| `Viewer` | View own/assigned | View/download assigned | View | View | View summary | Read non-secret |
| `Operator` | Run live sessions, export | Upload, OCR, export | Ack alerts | Run preset bench | View full | Read non-secret |
| `Researcher` | Run sessions | Upload/compare | View | Register/activate models, export | View full | Read non-secret |
| `Admin` | Full | Full | Full + configure rules | Full | Full | Full + manage users & audit |

---

## 3. File Upload & Media Security

1. **Allowlist extensions AND magic bytes** (verify PNG/JPEG/BMP/PDF/MP4 signatures, reject spoofed extensions & polyglots).
2. **Limits:** Images `<= 10 MB`, PDFs `<= 50 MB`, Video uploads `<= 250 MB` (streaming upload, never buffering whole video in RAM).
3. **Storage isolation:** Save under `StorageRoot` **outside `wwwroot/`** using server-generated GUID filenames (`<jobId>/source.<ext>`). Serve exclusively through authenticated streaming endpoints with `Content-Disposition: attachment` and `X-Content-Type-Options: nosniff`.
4. **PDF/Image decompression bombs:** Cap max pixel dimensions (e.g., `6000×6000`) and PDF page count (e.g., `200` pages) before decoding.
5. **Cleanup:** Temp files deleted in `finally` blocks; expired artifacts purged automatically.

---

## 4. Responsible AI & Privacy Guardrails

- **No default frame storage:** Raw camera frames remain transient in memory unless `CameraSource.RecordingEnabled == true` AND user explicitly clicks Record.
- **No face identification / recognition:** YuNet detects *face bounding boxes and 5 landmarks only* (no identity embeddings, no watchlist matching). Adding face identification requires separate legal/privacy review and explicit user approval.
- **Facial-expression disclaimer:** FER+ outputs must be labeled `expressionEstimate` with `advisory: true` — **never** represented as reliable evidence of a person's internal emotional state, intent, or truthfulness.
- **Safety alerts disclaimer:** Zone intrusion and presence alerts are **advisory** and must not be used as sole safety-critical interlocks without target-environment validation.
- **Log redaction:** Never log base64 frame data, OCR extracted text (sensitive PII), passwords, tokens, or connection strings.

---

## 5. Secrets & Supply Chain

- Local development: `dotnet user-secrets` + `.env` (gitignored) for `python-ai`.
- CI/CD & Production: Environment variables / GitHub Actions Secrets / Azure Key Vault.
- Add automated security checks in CI: `dotnet list package --vulnerable --include-transitive`, `pip-audit`, and `gitleaks` (never hard-block silently; fail on High/Critical with documented suppression workflow).
- Vendor critical CDN JS assets (`signalr.min.js`, optionally MediaPipe files) or apply Subresource Integrity (SRI) hashes.
